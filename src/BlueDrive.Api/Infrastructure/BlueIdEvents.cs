using System.Collections.Concurrent;
using System.Net.Http.Json;
using System.Text.Json;
using BlueDrive.Application.Abstractions;
using BlueDrive.Application.Features.Identity;
using BlueDrive.Domain.Enums;
using BlueID.AspNetCore;
using Microsoft.AspNetCore.Authentication.OpenIdConnect;
using Microsoft.AspNetCore.SignalR;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Protocols.OpenIdConnect;
using Microsoft.IdentityModel.Tokens;

namespace BlueDrive.Api.Infrastructure;

/// <summary>
/// What BlueDrive does with BlueID security events (docs/chuyen-sang-blueid.md 3.4, contract 7). Relies only on the guarantees of BlueID
/// docs/11 section 7 (package reference, 1.20): the listed events' revocations are recorded before the handler (tenant.deleted included);
/// duplicates and older <c>Seq</c> of a subject are dropped; an exception here → 500, not marked, every handler runs again — each pinned
/// by <c>BlueIdPackageContractTests</c>. Idempotent and independent of order beyond one subject's order: the same event twice, or on two
/// API nodes at once, ends the same ("at least once", no distributed lock in the package).
/// </summary>
public sealed class BlueDriveEventHandler(IServiceScopeFactory scopes, IBlueIdRevocations revocations, HubConnections hubs, ITenantStore tenants,
    ISiteAddresses addresses, ILogger<BlueDriveEventHandler> log) : IBlueIdEventHandler
{
    public async Task HandleAsync(BlueIdEvent e, CancellationToken ct)
    {
        var tenantId = Tenancy.FromBlueId(e.TenantId);
        switch (e.Type)
        {
            case "tenant.suspended" or "tenant.resumed" when tenantId is { } suspendedOrResumed:
                // The package refuses or accepts the tenant's tokens again (docs/11 7); the tenant row follows for jobs and reports.
                await tenants.SetStatusAsync(suspendedOrResumed, e.Type == "tenant.suspended" ? TenantStatus.Suspended : TenantStatus.Active, ct);
                await hubs.CloseRevokedAsync(revocations, ct);
                return;
            case "tenant.slug_changed" when tenantId is { } renamed:
                // The organisation's name in BlueSite's addresses (contract 1.80, 13.53).
                if (!await addresses.FollowAsync(renamed, Text(e.Payload, "slug"), Text(e.Payload, "previousSlug") is { } previous ? [previous] : [], ct))
                    log.LogWarning("Tên ngắn mới của tổ chức {Tid} đang thuộc tổ chức khác ở đây: giữ tên cũ", renamed);
                return;
            case "tenant.subscription_changed":
                // Perhaps a new organisation: the round reads its name, so its BlueSite address works from the start.
                await using (var scope = scopes.CreateAsyncScope()) scope.ServiceProvider.GetRequiredService<BlueIdDirectorySync>().RequestRun();
                break;
            case "tenant.deleted":
                // Every token of the tenant is refused for good (recorded by the package, docs/11 7); its data, files and key go in a
                // background job (step B8d) — once: a duplicate event finds the tenant already deleted.
                if (tenantId is { } deleted && await tenants.FindAsync(deleted, ct) is { Status: not TenantStatus.Deleted } && deleted != Tenancy.DefaultTenantId)
                {
                    await tenants.SetStatusAsync(deleted, TenantStatus.Deleted, ct);
                    await using var scope = scopes.CreateAsyncScope();
                    scope.ServiceProvider.GetRequiredService<ITenantSwitch>().Use(deleted);
                    Hangfire.BackgroundJobClientExtensions.Enqueue<BlueDrive.Infrastructure.MultiTenancy.TenantPurger>(
                        scope.ServiceProvider.GetRequiredService<Hangfire.IBackgroundJobClient>(), p => p.RunAsync(deleted, CancellationToken.None));
                }
                log.LogCritical("BlueID báo tenant {Tid} đã bị xoá: mọi đăng nhập của tenant bị từ chối", e.TenantId);
                await hubs.CloseRevokedAsync(revocations, ct);
                return;
        }
        // Contract 7.1: events of a tenant BlueDrive does not serve are ignored — here, a tenant never met (not provisioned, step B8c).
        if (tenantId is not { } tenant || await tenants.FindAsync(tenant, ct) is not { ProvisionedAt: not null, Status: not TenantStatus.Deleted })
        {
            log.LogDebug("Bỏ qua sự kiện BlueID {Type} của tenant {Tid} (chưa phục vụ)", e.Type, e.TenantId);
            return;
        }
        // The event runs in its tenant (step B8c): a scope of its own, whatever scope the package called this handler in.
        await using (var scope = scopes.CreateAsyncScope())
        {
            scope.ServiceProvider.GetRequiredService<ITenantSwitch>().Use(tenant);
            await HandleInTenantAsync(e, scope.ServiceProvider, ct);
        }
        // Revocations close open connections on this node at once (the sweeper does it on the other nodes within a second).
        await hubs.CloseRevokedAsync(revocations, ct);
    }

    private async Task HandleInTenantAsync(BlueIdEvent e, IServiceProvider sp, CancellationToken ct)
    {
        var users = sp.GetRequiredService<BlueIdUsers>();
        var person = e.SubjectType == "user" && BlueIdIds.TryParse(e.SubjectId, out var sub) ? sub : (Guid?)null;
        switch (e.Type)
        {
            case "user.disabled" when person is { } p:
                await users.SetActiveAsync(p, false, e.Toe, ct);
                break;
            case "user.enabled" or "user.restored" when person is { } p:
                await users.SetActiveAsync(p, true, e.Toe, ct);
                break;
            case "user.deleted" when person is { } p:
                if (Bool(e.Payload, "permanent")) await users.MarkDeletedAsync(p, e.Toe, ct);
                else
                {
                    await users.SetActiveAsync(p, false, e.Toe, ct);
                    // Still restorable at BlueID: a person under legal hold here must not disappear there for good (contract 10).
                    await sp.GetRequiredService<BlueIdLegalHolds>().ReportAsync(p, ct);
                }
                break;
            case "user.license_changed" when person is { } p:
                // Losing the last BlueDrive / BlueSite licence: tokens issued before still say otherwise, so they stop now.
                if (await users.ApplyLicencesAsync(p, Strings(e.Payload, "added"), Strings(e.Payload, "removed"), e.Toe, ct))
                    await revocations.RevokeUserAsync(e.TenantId, e.SubjectId, e.Toe, "policy", ct);
                break;
            case "role.assignment_changed" when person is { } p:
                await users.ApplyRolesAsync(p, Strings(e.Payload, "added"), Strings(e.Payload, "removed"), e.Toe, ct);
                break;
            default:
                // Units, groups, people's directory fields (step B3).
                await sp.GetRequiredService<BlueIdDirectoryEvents>().HandleAsync(e, ct);
                break;
        }
    }

    private static string? Text(JsonElement payload, string name) =>
        payload.ValueKind == JsonValueKind.Object && payload.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;

    private static bool Bool(JsonElement payload, string name) =>
        payload.ValueKind == JsonValueKind.Object && payload.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.True;

    private static List<string> Strings(JsonElement payload, string name) =>
        payload.ValueKind == JsonValueKind.Object && payload.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Array
            ? v.EnumerateArray().Where(x => x.ValueKind == JsonValueKind.String).Select(x => x.GetString()!).ToList()
            : [];
}

/// <summary>Tells BlueID to keep the minimal record of a person under a BlueDrive legal hold (<c>PUT /internal/v1/users/{sub}/legal-hold</c>).</summary>
public sealed class BlueIdLegalHolds(IAppDbContext db, BlueIdTokenClient tokens, IHttpClientFactory http, BlueIdSettings settings, TimeProvider clock)
{
    /// <summary>A BlueDrive hold has no end date; BlueID wants one: a year, renewed whenever the person's deletion comes up again.</summary>
    public static readonly TimeSpan HoldFor = TimeSpan.FromDays(365);

    public async Task ReportAsync(Guid sub, CancellationToken ct)
    {
        if (!await db.LegalHolds.AsNoTracking().AnyAsync(h => h.ScopeKind == HoldScope.User && h.ScopeId == sub && h.ReleasedAt == null, ct)) return;
        var issuer = settings.Issuer.EndsWith('/') ? settings.Issuer : settings.Issuer + "/";
        // The package's app token client and HttpClient (docs/11 7 "BlueIdTokenClient và metadata").
        var token = await tokens.GetAsync(issuer + "directory", "internal.users.legal_hold", ct);
        using var client = http.CreateClient(BlueIdDefaults.HttpClient);
        using var req = new HttpRequestMessage(HttpMethod.Put, $"{issuer}internal/v1/users/{sub}/legal-hold")
        {
            Content = JsonContent.Create(new { until = clock.GetUtcNow().Add(HoldFor).UtcDateTime.ToString("yyyy-MM-dd'T'HH:mm:ss'Z'") }),
        };
        req.Headers.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", token);
        using var res = await client.SendAsync(req, ct);
        // Failing here fails the event: BlueID sends it again.
        if (!res.IsSuccessStatusCode)
            throw new InvalidOperationException($"BlueID từ chối giữ pháp lý cho {sub}: {(int)res.StatusCode} {await res.Content.ReadAsStringAsync(ct)}");
    }
}

/// <summary>
/// The open SignalR connections of this node (both hubs). A connection whose token or session BlueID revoked is closed: the web
/// reconnects and is asked to sign in again; desktop sync stops and asks for a new sign-in (contract 7.5 "close open connections").
/// </summary>
public sealed class HubConnections : IHubFilter
{
    private readonly ConcurrentDictionary<string, HubCallerContext> _open = new(StringComparer.Ordinal);

    public int Count => _open.Count;

    public async Task OnConnectedAsync(HubLifetimeContext context, Func<HubLifetimeContext, Task> next)
    {
        _open[context.Context.ConnectionId] = context.Context;
        await next(context);
    }

    public async Task OnDisconnectedAsync(HubLifetimeContext context, Exception? exception, Func<HubLifetimeContext, Exception?, Task> next)
    {
        _open.TryRemove(context.Context.ConnectionId, out _);
        await next(context, exception);
    }

    public async Task<int> CloseRevokedAsync(IBlueIdRevocations revocations, CancellationToken ct)
    {
        var closed = 0;
        foreach (var (id, c) in _open)
        {
            if (c.User is not { } user || await revocations.CheckAsync(user, ct) is null) continue;
            c.Abort();
            _open.TryRemove(id, out _);
            closed++;
        }
        return closed;
    }
}

/// <summary>Every second: closes connections revoked by an event another node received (the revocation table is shared).</summary>
public sealed class HubRevocationSweeper(HubConnections hubs, IBlueIdRevocations revocations, ILogger<HubRevocationSweeper> log) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(1));
        while (await timer.WaitForNextTickAsync(stoppingToken))
        {
            if (hubs.Count == 0) continue;
            try
            {
                if (await hubs.CloseRevokedAsync(revocations, stoppingToken) is > 0 and var n) log.LogInformation("Đóng {Count} kết nối realtime bị BlueID thu hồi", n);
            }
            catch (Exception e) when (e is not OperationCanceledException)
            {
                log.LogWarning(e, "Không kiểm được thu hồi của các kết nối realtime");
            }
        }
    }
}

/// <summary>Tenant status for BlueID's platform operators (contract 7.7).</summary>
public sealed class BlueDriveTenantStatus(IServiceScopeFactory scopes, ITenantStore tenants) : IBlueIdTenantStatusProvider
{
    public async Task<BlueIdTenantStatus> GetAsync(string tenantId, CancellationToken ct)
    {
        // Provisioned = BlueDrive has met the tenant (its row exists and it is not deleted).
        if (Tenancy.FromBlueId(tenantId) is not { } id || await tenants.FindAsync(id, ct) is not { Status: not TenantStatus.Deleted })
            return new BlueIdTenantStatus(false);
        // The counts of the tenant asked about (step B8c): a scope in that tenant.
        await using var scope = scopes.CreateAsyncScope();
        scope.ServiceProvider.GetRequiredService<ITenantSwitch>().Use(id);
        var db = scope.ServiceProvider.GetRequiredService<IAppDbContext>();
        var activeUsers = await db.Users.AsNoTracking().LongCountAsync(u => u.IsActive && u.Licenses.Count > 0, ct);
        var storage = await db.Workspaces.AsNoTracking().SumAsync(w => (long?)w.UsedBytes, ct) ?? 0;
        return new BlueIdTenantStatus(true, activeUsers, storage);
    }
}

/// <summary>OpenID Connect Back-Channel Logout 1.0 (contract 6): BlueID ends a session, BlueDrive ends what belongs to it.</summary>
public static class BlueIdBackchannelLogout
{
    private const string LogoutEvent = "http://schemas.openid.net/event/backchannel-logout";

    public static async Task<IResult> HandleAsync(HttpContext http, BlueIdSettings settings, IOptionsMonitor<OpenIdConnectOptions> oidc,
        IBlueIdRevocations revocations, HubConnections hubs, TimeProvider clock, ILoggerFactory logs)
    {
        // BlueID's metadata and keys through BlueDrive's own OIDC handler (as samples/SampleProduct does), not through the package.
        var config = oidc.Get(BlueIdSetup.OidcScheme).ConfigurationManager!;
        var log = logs.CreateLogger("BlueId");
        if (!http.Request.HasFormContentType) return Results.BadRequest();
        var token = (await http.Request.ReadFormAsync(http.RequestAborted))["logout_token"].ToString();
        var metadata = await config.GetConfigurationAsync(http.RequestAborted);
        var parameters = new TokenValidationParameters
        {
            ValidIssuer = metadata.Issuer,
            ValidAudience = settings.ClientId,
            IssuerSigningKeys = metadata.SigningKeys,
            ValidAlgorithms = [SecurityAlgorithms.RsaSha256, SecurityAlgorithms.EcdsaSha256],
            ValidTypes = ["logout+jwt"],
            ClockSkew = TimeSpan.FromSeconds(60),
        };
        var result = await new JsonWebTokenHandler().ValidateTokenAsync(token, parameters);
        if (!result.IsValid && result.Exception is SecurityTokenSignatureKeyNotFoundException)
        {
            config.RequestRefresh();
            parameters.IssuerSigningKeys = (await config.GetConfigurationAsync(http.RequestAborted)).SigningKeys;
            result = await new JsonWebTokenHandler().ValidateTokenAsync(token, parameters);
        }
        // Back-Channel Logout 1.0 section 2.6: the logout event, no nonce, and (backchannel_logout_session_required) a sid.
        if (!result.IsValid || result.SecurityToken is not JsonWebToken jwt || !HasLogoutEvent(jwt) || jwt.TryGetPayloadValue<string>("nonce", out _)
            || !jwt.TryGetPayloadValue<string>("sid", out var sid) || string.IsNullOrEmpty(sid))
        {
            log.LogWarning("Từ chối logout token của BlueID: {Error}", result.Exception?.Message ?? "thiếu sự kiện / sid hoặc có nonce");
            return Results.BadRequest();
        }
        await revocations.RevokeSessionsAsync([sid], clock.GetUtcNow(), "sessions_revoked", http.RequestAborted);
        await hubs.CloseRevokedAsync(revocations, http.RequestAborted);
        return Results.Ok();
    }

    private static bool HasLogoutEvent(JsonWebToken jwt)
    {
        if (!jwt.TryGetClaim("events", out var claim)) return false;
        try
        {
            using var doc = JsonDocument.Parse(claim.Value);
            return doc.RootElement.ValueKind == JsonValueKind.Object && doc.RootElement.TryGetProperty(LogoutEvent, out _);
        }
        catch (JsonException)
        {
            return false;
        }
    }
}
