using System.Security.Claims;
using System.Text.Json;
using System.Text.Json.Serialization;
using BlueDrive.Api.Infrastructure;
using BlueDrive.Application.Abstractions;
using BlueDrive.Application.Features.Identity;

namespace BlueDrive.Api.BlueAdmin;

/// <summary>
/// The BlueAdmin product administration contract (BlueAdmin docs/05, "hợp đồng quản trị sản phẩm") as BlueDrive serves it under
/// <c>/blueadmin/v1</c>: envelope, contract header, error codes, and who the caller is.
/// </summary>
public static class BlueAdminContract
{
    public const string Version = "1.0";
    public const string Header = "BlueAdmin-Contract";
    public const string Prefix = "/blueadmin/v1";
    public const string Product = "DRIVE";
    /// <summary>Scope of the delegated token BlueAdmin gets for BlueDrive (BlueID contract 1.23 section 3.5).</summary>
    public const string AdminScope = "drive.admin";
    /// <summary>App role of the BlueAdmin application's own token (read-only background calls).</summary>
    public const string ReaderRole = "AdminCenter.Read";

    internal static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };

    public static bool Applies(HttpContext ctx) => ctx.Request.Path.StartsWithSegments(Prefix);

    /// <summary>Contract 3.1: <c>{ success, data, message, errors }</c>.</summary>
    public static object Ok(object? data) => new Envelope(true, data, null, []);

    public static Task WriteAsync(HttpContext ctx, int status, object body)
    {
        ctx.Response.StatusCode = status;
        ctx.Response.ContentType = "application/json; charset=utf-8";
        return ctx.Response.WriteAsync(JsonSerializer.Serialize(body, Json));
    }

    public static Task WriteErrorAsync(HttpContext ctx, BlueAdminException error)
    {
        foreach (var (name, value) in error.Headers) ctx.Response.Headers[name] = value;
        return WriteAsync(ctx, error.Status, error.Body(BlueAdminText.Language(ctx)));
    }

    public sealed record Envelope(bool Success, object? Data, string? Message, IReadOnlyList<ErrorItem> Errors)
    {
        [JsonIgnore(Condition = JsonIgnoreCondition.Never)] public object? Data { get; init; } = Data;
        [JsonIgnore(Condition = JsonIgnoreCondition.Never)] public string? Message { get; init; } = Message;
    }

    public sealed record ErrorItem(string Code, string? Field)
    {
        [JsonIgnore(Condition = JsonIgnoreCondition.Never)] public string? Field { get; init; } = Field;
    }
}

/// <summary>An error answer of the contract (section 14): HTTP status, stable code, translated message, field errors.</summary>
public sealed class BlueAdminException(int status, string code, string textKey, IReadOnlyList<BlueAdminContract.ErrorItem>? fieldErrors = null) : Exception(code)
{
    public int Status { get; } = status;
    public string Code { get; } = code;
    public string TextKey { get; } = textKey;
    public IReadOnlyList<BlueAdminContract.ErrorItem> FieldErrors { get; } = fieldErrors ?? [];
    public List<(string Name, string Value)> Headers { get; } = [];

    public object Body(string language) =>
        new BlueAdminContract.Envelope(false, null, BlueAdminText.Get(TextKey, language), [new(Code, null), .. FieldErrors]);

    public static BlueAdminException Unauthorized() =>
        new(401, "unauthorized", "error.unauthorized") { Headers = { ("WWW-Authenticate", "Bearer") } };

    public static BlueAdminException InsufficientScope() =>
        new(403, "insufficient_scope", "error.insufficientScope")
        {
            Headers = { ("WWW-Authenticate", $"Bearer error=\"insufficient_scope\", scope=\"{BlueAdminContract.AdminScope}\"") },
        };

    public static BlueAdminException Forbidden() => new(403, "forbidden", "error.forbidden");
    public static BlueAdminException SupportReadOnly() => new(403, "support_session_read_only", "error.supportReadOnly");
    public static BlueAdminException NotFound(string code) => new(404, code, "error." + code);
    public static BlueAdminException BadRequest(string code) => new(400, code, "error." + code);

    public static BlueAdminException Validation(IEnumerable<(string Code, string Field)> errors) =>
        new(400, "validation_failed", "error.validation_failed", errors.Select(e => new BlueAdminContract.ErrorItem(e.Code, e.Field)).ToList());
}

/// <summary>Who calls (contract 2.2–2.3), set by <see cref="BlueAdminGate"/> for the request.</summary>
public sealed record BlueAdminCaller(bool IsApp, Guid? Sub, bool DriveAdmin, bool SiteAdmin, bool SupportSession)
{
    private const string ItemKey = "bd-blueadmin-caller";

    /// <summary>Writes are refused to support sessions (contract 2.3) and to the read-only application token.</summary>
    public bool CanWrite => !IsApp && !SupportSession;

    public static BlueAdminCaller Of(HttpContext ctx) =>
        ctx.Items[ItemKey] as BlueAdminCaller ?? throw BlueAdminException.Unauthorized();

    internal void Attach(HttpContext ctx) => ctx.Items[ItemKey] = this;

    public void DemandWrite()
    {
        if (IsApp) throw BlueAdminException.InsufficientScope();
        if (SupportSession) throw BlueAdminException.SupportReadOnly();
    }

    public void DemandDriveAdmin()
    {
        if (!DriveAdmin) throw BlueAdminException.Forbidden();
    }
}

/// <summary>
/// Authenticates and authorizes <c>/blueadmin/v1</c> (contract 2.2–2.3) before anything else of BlueDrive sees the request:
/// <list type="bullet">
/// <item>a person's token with scope <c>drive.admin</c> whose person is a BlueDrive or BlueSite administrator (or a global administrator
/// of the tenant), or</item>
/// <item>the BlueAdmin application's token with the app role <c>AdminCenter.Read</c>, for <c>GET /health</c>, <c>/summary</c>,
/// <c>/reports…</c> only.</item>
/// </list>
/// Every answer carries <c>BlueAdmin-Contract</c>. Elsewhere in BlueDrive a <c>drive.admin</c> token is refused: it is made for this
/// contract, not to act on the person's files.
/// </summary>
public static class BlueAdminGate
{
    private static readonly string[] AppPaths = ["/health", "/summary", "/reports"];

    public static async Task HandleAsync(HttpContext ctx, Func<Task> next)
    {
        ctx.Response.OnStarting(() =>
        {
            ctx.Response.Headers[BlueAdminContract.Header] = BlueAdminContract.Version;
            return Task.CompletedTask;
        });
        try
        {
            await AuthorizeAsync(ctx);
        }
        catch (BlueAdminException e)
        {
            await BlueAdminContract.WriteErrorAsync(ctx, e);
            return;
        }
        await next();
    }

    private static async Task AuthorizeAsync(HttpContext ctx)
    {
        var user = ctx.User;
        var bearer = ctx.Request.Headers.Authorization.ToString().StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase);
        // Only BlueID access tokens: the BFF cookie of the web app is not a way in (BlueAdmin never holds it).
        if (!bearer || user.Identity?.IsAuthenticated != true) throw BlueAdminException.Unauthorized();
        if (Tenancy.FromBlueId(user.FindFirstValue("tid")) is not { } tenant) throw BlueAdminException.Unauthorized();
        var services = ctx.RequestServices;

        if (user.FindFirstValue("idtyp") == "app")
        {
            if (!BlueIdSetup.Values(user, "roles").Contains(BlueAdminContract.ReaderRole, StringComparer.Ordinal)) throw BlueAdminException.InsufficientScope();
            var rest = ctx.Request.Path.Value![BlueAdminContract.Prefix.Length..];
            if (!HttpMethods.IsGet(ctx.Request.Method) || !AppPaths.Any(p => rest == p || rest.StartsWith(p + "/", StringComparison.Ordinal)))
                throw BlueAdminException.InsufficientScope();
            await services.GetRequiredService<ITenantStore>().EnsureAsync(tenant, null, ctx.RequestAborted);
            new BlueAdminCaller(true, null, false, false, false).Attach(ctx);
            return;
        }

        if (!Scopes(user).Contains(BlueAdminContract.AdminScope)) throw BlueAdminException.InsufficientScope();
        var who = BlueIdSetup.Identity(user) ?? throw BlueAdminException.Unauthorized();
        if (!who.IsDriveAdmin && !who.IsSiteAdmin) throw BlueAdminException.Forbidden();
        await services.GetRequiredService<ITenantStore>().EnsureAsync(tenant, null, ctx.RequestAborted);
        if (await services.GetRequiredService<global::BlueDrive.Infrastructure.MultiTenancy.TenantProvisioner>().EnsureAsync(ctx.RequestAborted))
            services.GetRequiredService<BlueIdDirectorySync>().RequestRun();
        // The administrator's local copy (actor of the audit rows, local administrator roles the shared handlers check).
        await services.GetRequiredService<BlueIdUsers>().SyncAsync(who, ctx.RequestAborted);
        new BlueAdminCaller(false, who.Sub, who.IsDriveAdmin, who.IsSiteAdmin, IsSupportSession(user)).Attach(ctx);
    }

    /// <summary>A person's token made for this contract (outside <c>/blueadmin/v1</c> it is refused).</summary>
    public static bool IsAdminToken(ClaimsPrincipal user) =>
        user.FindFirstValue("idtyp") != "app" && Scopes(user).Contains(BlueAdminContract.AdminScope);

    /// <summary><c>scp</c> (space separated) and <c>scope</c> (RFC 9068) are both read (BlueID contract 5.3).</summary>
    private static HashSet<string> Scopes(ClaimsPrincipal user) =>
        user.FindAll("scp").Concat(user.FindAll("scope"))
            .SelectMany(c => c.Value.Split(' ', StringSplitOptions.RemoveEmptyEntries))
            .ToHashSet(StringComparer.Ordinal);

    /// <summary>A support session of the platform operator: <c>act.bid_support = true</c> (BlueID contract 5.3).</summary>
    private static bool IsSupportSession(ClaimsPrincipal user)
    {
        if (user.FindFirstValue("act") is not { Length: > 0 } act) return false;
        try
        {
            using var doc = JsonDocument.Parse(act);
            return doc.RootElement.ValueKind == JsonValueKind.Object
                && doc.RootElement.TryGetProperty("bid_support", out var v) && v.ValueKind == JsonValueKind.True;
        }
        catch (JsonException)
        {
            return false;
        }
    }
}
