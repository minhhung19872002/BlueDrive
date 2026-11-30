using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using BlueDrive.Application.Abstractions;
using BlueDrive.Application.Common;
using BlueDrive.Application.Features.Lists;
using BlueDrive.Application.Features.Sites;
using BlueDrive.Application.Security;
using BlueDrive.Domain.Common;
using BlueDrive.Domain.Entities;
using BlueDrive.Domain.Enums;
using BlueDrive.Domain.Permissions;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace BlueDrive.Application.Features.Extensibility;

// Phase 10 (spec 6.3 "Tuỳ chỉnh", 8 "Bảo mật"): third-party web parts (manifest + one HTML document, sandboxed iframe of opaque origin, short-lived
// token over postMessage carrying only the declared scopes, approved by an administrator), a public API for sites, pages and lists (personal
// tokens or web part tokens, same permission engine) and list webhooks (signed, no item data, validated on creation, expiring).

public static class AppScopes
{
    public const string SitesRead = "sites.read", PagesRead = "pages.read", ListsRead = "lists.read", ListsWrite = "lists.write", ListsManage = "lists.manage";
    public static readonly string[] All = [SitesRead, PagesRead, ListsRead, ListsWrite, ListsManage];
}

/// <summary>Who an API call acts for: a person's personal token, or a web part token bound to one site.</summary>
/// <param name="TenantId">The tenant the token belongs to (step B8a): the request runs in it.</param>
public sealed record AppPrincipal(Guid UserId, string Kind, Guid TokenId, IReadOnlyList<string> Scopes, IReadOnlyList<Guid> SiteIds, Guid TenantId);

public interface IAppTokenValidator
{
    Task<AppPrincipal?> ValidateAsync(string token, CancellationToken ct);
}

/// <summary>Sends a webhook request (Infrastructure: blocks internal addresses, no redirects, short timeouts).</summary>
public interface IWebhookTransport
{
    Task<(int Status, string Body)> PostAsync(string url, string json, IReadOnlyDictionary<string, string> headers, TimeSpan timeout, CancellationToken ct);
}

public interface IWebhookQueue
{
    void Enqueue(Guid subscriptionId, string payload);
}

/// <summary>Signed self-contained tokens: web part API tokens (<c>bsw_</c>) and web part frame addresses.</summary>
public sealed class WebPartTokens(ITokenService tokens, TimeProvider clock, ITenantContext tenant)
{
    public static readonly TimeSpan Lifetime = TimeSpan.FromMinutes(10);

    /// <summary>Keys are the tenant's own (step B8a): a token signed for one tenant is worthless in another.</summary>
    private byte[] Key(string purpose, Guid tenantId) => Encoding.UTF8.GetBytes(tokens.DeriveToken("bluesite-" + purpose, tenantId));

    private static string B64(byte[] b) => Convert.ToBase64String(b).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    private static byte[] Unb64(string s)
    {
        var p = s.Replace('-', '+').Replace('_', '/');
        return Convert.FromBase64String(p.PadRight(p.Length + (4 - p.Length % 4) % 4, '='));
    }

    /// <summary>T: the tenant (step B8a) — read before the signature is checked, then the signature is checked with that tenant's key.</summary>
    private sealed record Payload(Guid U, Guid W, Guid S, Guid? P, string[] Sc, long E, Guid T);

    public (string Token, DateTime ExpiresAt) Issue(Guid userId, Guid webPartId, Guid siteId, Guid? pageId, IReadOnlyList<string> scopes)
    {
        var exp = clock.GetUtcNow().Add(Lifetime);
        var tenantId = tenant.TenantId;
        var body = B64(JsonSerializer.SerializeToUtf8Bytes(new Payload(userId, webPartId, siteId, pageId, [.. scopes], exp.ToUnixTimeSeconds(), tenantId)));
        var sig = B64(HMACSHA256.HashData(Key("webpart-token", tenantId), Encoding.ASCII.GetBytes(body)));
        return ($"bsw_{body}.{sig}", exp.UtcDateTime);
    }

    public (Guid UserId, Guid WebPartId, Guid SiteId, string[] Scopes, Guid TenantId)? Verify(string token)
    {
        if (!token.StartsWith("bsw_", StringComparison.Ordinal)) return null;
        var parts = token[4..].Split('.');
        if (parts.Length != 2) return null;
        try
        {
            var p = JsonSerializer.Deserialize<Payload>(Unb64(parts[0]));
            if (p is null || p.T == Guid.Empty) return null;
            var expected = HMACSHA256.HashData(Key("webpart-token", p.T), Encoding.ASCII.GetBytes(parts[0]));
            if (!CryptographicOperations.FixedTimeEquals(expected, Unb64(parts[1]))) return null;
            if (DateTimeOffset.FromUnixTimeSeconds(p.E) < clock.GetUtcNow()) return null;
            return (p.U, p.W, p.S, p.Sc, p.T);
        }
        catch (Exception e) when (e is FormatException or JsonException)
        {
            return null;
        }
    }

    /// <summary>The frame address of an approved package version: signed and expiring, so the HTML is not public.</summary>
    public string FrameUrl(Guid webPartId)
    {
        var exp = clock.GetUtcNow().AddHours(1).ToUnixTimeSeconds();
        return $"/api/v1/webparts/{webPartId}/frame?exp={exp}&sig={FrameSig(webPartId, exp)}";
    }

    private string FrameSig(Guid id, long exp) => B64(HMACSHA256.HashData(Key("webpart-frame", tenant.TenantId), Encoding.ASCII.GetBytes($"{id:N}:{exp}")));

    public bool VerifyFrame(Guid id, long exp, string sig) =>
        DateTimeOffset.FromUnixTimeSeconds(exp) > clock.GetUtcNow() && CryptographicOperations.FixedTimeEquals(Encoding.ASCII.GetBytes(FrameSig(id, exp)), Encoding.ASCII.GetBytes(sig ?? ""));

    /// <summary>The HMAC key of a webhook subscription (derived, so it is never stored).</summary>
    public string WebhookSecret(Guid subscriptionId) => tokens.DeriveToken("bluesite-webhook", subscriptionId);
}

public sealed class AppTokenValidator(IAppDbContext db, ITokenService tokens, WebPartTokens webParts, TimeProvider clock) : IAppTokenValidator
{
    public async Task<AppPrincipal?> ValidateAsync(string token, CancellationToken ct)
    {
        var now = clock.GetUtcNow().UtcDateTime;
        if (token.StartsWith("bsw_", StringComparison.Ordinal))
        {
            if (webParts.Verify(token) is not { } w) return null;
            // Runs before the request knows its tenant (the token tells it): every lookup names the token's tenant itself.
            // A disabled package stops working at once, whatever tokens are still out.
            if (!await db.CustomWebParts.IgnoreQueryFilters([Tenancy.QueryFilter])
                    .AnyAsync(p => p.Id == w.WebPartId && p.TenantId == w.TenantId && p.Status == CustomWebPartStatus.Approved && p.DeletedAt == null, ct)) return null;
            if (!await ActiveUserAsync(w.UserId, w.TenantId, ct)) return null;
            return new AppPrincipal(w.UserId, "webpart", w.WebPartId, w.Scopes, [w.SiteId], w.TenantId);
        }
        if (!token.StartsWith("bsa_", StringComparison.Ordinal)) return null;
        var hash = tokens.HashToken(token);
        // A token hash is unique across tenants (docs/00 section 32): found in any tenant, the request then runs in that one.
        var row = await db.AppTokens.IgnoreQueryFilters([Tenancy.QueryFilter])
            .FirstOrDefaultAsync(t => t.TokenHash == hash && t.RevokedAt == null && t.DeletedAt == null && t.ExpiresAt > now, ct);
        if (row is null || !await ActiveUserAsync(row.UserId, row.TenantId, ct)) return null;
        if (row.LastUsedAt is null || row.LastUsedAt < now.AddMinutes(-5))
        {
            row.LastUsedAt = now;
            await db.SaveChangesAsync(ct);
        }
        return new AppPrincipal(row.UserId, "personal", row.Id, row.Scopes, row.SiteIds, row.TenantId);
    }

    private Task<bool> ActiveUserAsync(Guid userId, Guid tenantId, CancellationToken ct) =>
        db.Users.IgnoreQueryFilters([Tenancy.QueryFilter]).AnyAsync(u => u.Id == userId && EF.Property<Guid>(u, "TenantId") == tenantId && u.IsActive, ct);
}

// ------------------------------------------------------------------ personal tokens

public sealed record AppTokenDto(Guid Id, string Name, string Prefix, IReadOnlyList<string> Scopes, IReadOnlyList<Guid> SiteIds, DateTime CreatedAt, DateTime ExpiresAt,
    DateTime? LastUsedAt, bool Revoked);

public sealed record AppTokenCreated(Guid Id, string Token, DateTime ExpiresAt);

public sealed record CreateAppTokenCommand(string Name, IReadOnlyList<string> Scopes, IReadOnlyList<Guid>? SiteIds, int Days = 90) : IRequest<AppTokenCreated>;

public sealed record ListMyAppTokensQuery : IRequest<IReadOnlyList<AppTokenDto>>;

public sealed record RevokeAppTokenCommand(Guid Id) : IRequest<Unit>;

// ------------------------------------------------------------------ web parts

public sealed record CustomWebPartProperty(string Key, string Label, string Type);

public sealed record CustomWebPartManifest(string Id, string Name, string? Description, string Version, IReadOnlyList<string>? Scopes, IReadOnlyList<CustomWebPartProperty>? Properties,
    int? Height);

public sealed record CustomWebPartDto(Guid Id, string Key, string Name, string? Description, string Version, IReadOnlyList<string> Scopes, IReadOnlyList<CustomWebPartProperty> Properties,
    int Height, CustomWebPartStatus Status, DateTime CreatedAt, string? SubmittedBy, string? DecidedBy, DateTime? DecidedAt, string? DecisionNote, int SizeBytes);

public sealed record SubmitCustomWebPartCommand(CustomWebPartManifest Manifest, string Html) : IRequest<Guid>;

/// <param name="All">Administrators: every package and version. Otherwise the toolbox: the latest approved version of each package.</param>
public sealed record ListCustomWebPartsQuery(bool All = false) : IRequest<IReadOnlyList<CustomWebPartDto>>;

public sealed record DecideCustomWebPartCommand(Guid Id, CustomWebPartStatus Status, string? Note) : IRequest<Unit>;

public sealed record WebPartSession(Guid WebPartId, string Version, string FrameUrl, string Token, DateTime ExpiresAt, IReadOnlyList<string> Scopes, int Height);

public sealed record StartWebPartSessionCommand(string Key, Guid SiteId, Guid? PageId) : IRequest<WebPartSession>;

public sealed record GetWebPartFrameQuery(Guid Id, long Exp, string Sig) : IRequest<string>;

// ------------------------------------------------------------------ webhooks

public sealed record ListWebhookDto(Guid Id, Guid ListId, string Url, string? ClientState, DateTime CreatedAt, DateTime ExpiresAt, int ConsecutiveFailures, DateTime? LastDeliveryAt,
    string? LastError, bool Disabled);

public sealed record ListWebhookCreated(Guid Id, string Secret, DateTime ExpiresAt);

public sealed record CreateListWebhookCommand(Guid ListId, string Url, string? ClientState, DateTime? ExpiresAt) : IRequest<ListWebhookCreated>;

public sealed record ListListWebhooksQuery(Guid ListId) : IRequest<IReadOnlyList<ListWebhookDto>>;

public sealed record RenewListWebhookCommand(Guid Id, DateTime ExpiresAt) : IRequest<Unit>;

public sealed record DeleteListWebhookCommand(Guid Id) : IRequest<Unit>;

public sealed partial class ExtensibilityHandlers(IAppDbContext db, ICurrentUser me, SiteAccess sites, ListAccess lists, ITokenService tokens, WebPartTokens webParts,
    IWebhookTransport transport, IAuditLogger audit, TimeProvider clock)
    : IRequestHandler<CreateAppTokenCommand, AppTokenCreated>, IRequestHandler<ListMyAppTokensQuery, IReadOnlyList<AppTokenDto>>, IRequestHandler<RevokeAppTokenCommand, Unit>,
      IRequestHandler<SubmitCustomWebPartCommand, Guid>, IRequestHandler<ListCustomWebPartsQuery, IReadOnlyList<CustomWebPartDto>>,
      IRequestHandler<DecideCustomWebPartCommand, Unit>, IRequestHandler<StartWebPartSessionCommand, WebPartSession>, IRequestHandler<GetWebPartFrameQuery, string>,
      IRequestHandler<CreateListWebhookCommand, ListWebhookCreated>, IRequestHandler<ListListWebhooksQuery, IReadOnlyList<ListWebhookDto>>,
      IRequestHandler<RenewListWebhookCommand, Unit>, IRequestHandler<DeleteListWebhookCommand, Unit>
{
    public const int MaxHtmlBytes = 2 * 1024 * 1024;
    public static readonly TimeSpan MaxWebhookLifetime = TimeSpan.FromDays(180);

    private DateTime Now => clock.GetUtcNow().UtcDateTime;

    private static List<string> CleanScopes(IEnumerable<string>? scopes)
    {
        var list = (scopes ?? []).Select(s => s.Trim().ToLowerInvariant()).Distinct().ToList();
        var unknown = list.Except(AppScopes.All).ToList();
        if (unknown.Count > 0) throw new AppException($"Phạm vi không hợp lệ: {string.Join(", ", unknown)}.");
        return list;
    }

    // ---------------- personal tokens

    public async Task<AppTokenCreated> Handle(CreateAppTokenCommand cmd, CancellationToken ct)
    {
        var uid = me.RequireUserId();
        if (string.IsNullOrWhiteSpace(cmd.Name) || cmd.Name.Length > 100) throw new AppException("Tên thẻ từ 1 đến 100 ký tự.");
        var scopes = CleanScopes(cmd.Scopes);
        if (scopes.Count == 0) throw new AppException("Chọn ít nhất một phạm vi.");
        if (cmd.Days is < 1 or > 365) throw new AppException("Thời hạn từ 1 đến 365 ngày.");
        if (await db.AppTokens.CountAsync(t => t.UserId == uid && t.RevokedAt == null && t.ExpiresAt > Now, ct) >= 20) throw new AppException("Tối đa 20 thẻ đang hiệu lực.");
        var siteIds = (cmd.SiteIds ?? []).Distinct().ToList();
        foreach (var id in siteIds)
        {
            var (site, _) = await sites.LoadAsync(id, ct);
            await sites.DemandReadAsync(site, ct);
        }
        var token = "bsa_" + tokens.GenerateOpaqueToken(32);
        var row = new AppToken
        {
            UserId = uid, Name = cmd.Name.Trim(), TokenHash = tokens.HashToken(token), Prefix = token[..10], Scopes = scopes, SiteIds = siteIds,
            ExpiresAt = Now.AddDays(cmd.Days),
        };
        db.AppTokens.Add(row);
        await db.SaveChangesAsync(ct);
        await audit.LogAsync(new AuditEntry(AuditAction.Create, ResourceName: row.Name, Detail: new { action = "app_token_created", row.Id, scopes, sites = siteIds }), ct);
        return new AppTokenCreated(row.Id, token, row.ExpiresAt);
    }

    public async Task<IReadOnlyList<AppTokenDto>> Handle(ListMyAppTokensQuery q, CancellationToken ct)
    {
        var uid = me.RequireUserId();
        return await db.AppTokens.AsNoTracking().Where(t => t.UserId == uid && t.DeletedAt == null).OrderByDescending(t => t.CreatedAt)
            .Select(t => new AppTokenDto(t.Id, t.Name, t.Prefix, t.Scopes, t.SiteIds, t.CreatedAt, t.ExpiresAt, t.LastUsedAt, t.RevokedAt != null)).ToListAsync(ct);
    }

    public async Task<Unit> Handle(RevokeAppTokenCommand cmd, CancellationToken ct)
    {
        var uid = me.RequireUserId();
        var row = await db.AppTokens.FirstOrDefaultAsync(t => t.Id == cmd.Id && t.UserId == uid && t.DeletedAt == null, ct) ?? throw new NotFoundException("Không tìm thấy thẻ.");
        row.RevokedAt ??= Now;
        await db.SaveChangesAsync(ct);
        await audit.LogAsync(new AuditEntry(AuditAction.Delete, ResourceName: row.Name, Detail: new { action = "app_token_revoked", row.Id }), ct);
        return Unit.Value;
    }

    // ---------------- web parts

    [GeneratedRegex(@"^[a-z0-9]+(\.[a-z0-9-]+){1,5}$")]
    private static partial Regex KeyPattern();

    [GeneratedRegex(@"^\d{1,5}\.\d{1,5}\.\d{1,5}$")]
    private static partial Regex VersionPattern();

    [GeneratedRegex(@"^[a-zA-Z][a-zA-Z0-9_]{0,39}$")]
    private static partial Regex PropertyPattern();

    private static CustomWebPartManifest ReadManifest(string json)
    {
        try
        {
            return JsonSerializer.Deserialize<CustomWebPartManifest>(json, SiteJson.Options) ?? new CustomWebPartManifest("", "", null, "", null, null, null);
        }
        catch (JsonException)
        {
            return new CustomWebPartManifest("", "", null, "", null, null, null);
        }
    }

    private static CustomWebPartDto ToDto(CustomWebPart p, IReadOnlyDictionary<Guid, string> names)
    {
        var m = ReadManifest(p.Manifest);
        return new CustomWebPartDto(p.Id, p.Key, p.Name, p.Description, p.Version, p.Scopes, m.Properties ?? [], Math.Clamp(m.Height ?? 300, 80, 2000), p.Status, p.CreatedAt,
            p.CreatedBy is { } c ? names.GetValueOrDefault(c) : null, p.DecidedBy is { } d ? names.GetValueOrDefault(d) : null, p.DecidedAt, p.DecisionNote, Encoding.UTF8.GetByteCount(p.Html));
    }

    public async Task<Guid> Handle(SubmitCustomWebPartCommand cmd, CancellationToken ct)
    {
        me.RequireUserId();
        var m = cmd.Manifest;
        if (m.Id is null || !KeyPattern().IsMatch(m.Id)) throw new AppException("Mã khối (id) phải dạng tên miền ngược, ví dụ com.congty.thoitiet.");
        if (string.IsNullOrWhiteSpace(m.Name) || m.Name.Length > 100) throw new AppException("Tên khối từ 1 đến 100 ký tự.");
        if (m.Version is null || !VersionPattern().IsMatch(m.Version)) throw new AppException("Phiên bản phải dạng a.b.c.");
        if (m.Description is { Length: > 500 }) throw new AppException("Mô tả tối đa 500 ký tự.");
        var scopes = CleanScopes(m.Scopes);
        var props = m.Properties ?? [];
        if (props.Count > 20 || props.Any(p => !PropertyPattern().IsMatch(p.Key ?? "") || p.Type is not ("text" or "number" or "boolean") || string.IsNullOrWhiteSpace(p.Label)))
            throw new AppException("Thuộc tính: tối đa 20, khoá chữ-số, kiểu text/number/boolean.");
        if (string.IsNullOrWhiteSpace(cmd.Html) || Encoding.UTF8.GetByteCount(cmd.Html) > MaxHtmlBytes) throw new AppException("Gói phải có một tài liệu HTML tối đa 2 MB.");
        if (await db.CustomWebParts.AnyAsync(p => p.Key == m.Id && p.Version == m.Version && p.DeletedAt == null, ct)) throw new ConflictException("Phiên bản này của khối đã được gửi.");
        var row = new CustomWebPart
        {
            Key = m.Id, Name = m.Name.Trim(), Description = m.Description?.Trim(), Version = m.Version, Scopes = scopes, Html = cmd.Html,
            Manifest = JsonSerializer.Serialize(m with { Scopes = scopes, Properties = props }, SiteJson.Options), Status = CustomWebPartStatus.Pending,
        };
        db.CustomWebParts.Add(row);
        await db.SaveChangesAsync(ct);
        await audit.LogAsync(new AuditEntry(AuditAction.Create, ResourceName: $"{row.Key} {row.Version}", Detail: new { action = "webpart_submitted", row.Id, scopes }), ct);
        return row.Id;
    }

    public async Task<IReadOnlyList<CustomWebPartDto>> Handle(ListCustomWebPartsQuery q, CancellationToken ct)
    {
        me.RequireUserId();
        List<CustomWebPart> rows;
        if (q.All)
        {
            await sites.DemandAdminAsync(ct);
            rows = await db.CustomWebParts.AsNoTracking().Where(p => p.DeletedAt == null).OrderBy(p => p.Key).ThenByDescending(p => p.CreatedAt).ToListAsync(ct);
        }
        else
        {
            var approved = await db.CustomWebParts.AsNoTracking().Where(p => p.DeletedAt == null && p.Status == CustomWebPartStatus.Approved).ToListAsync(ct);
            rows = approved.GroupBy(p => p.Key).Select(g => g.OrderByDescending(p => p.DecidedAt).First()).OrderBy(p => p.Name).ToList();
        }
        var people = rows.SelectMany(r => new[] { r.CreatedBy, r.DecidedBy }).Where(x => x.HasValue).Select(x => x!.Value).Distinct().ToList();
        var names = await db.Users.AsNoTracking().Where(u => people.Contains(u.Id)).ToDictionaryAsync(u => u.Id, u => u.FullName, ct);
        return rows.Select(r => ToDto(r, names)).ToList();
    }

    public async Task<Unit> Handle(DecideCustomWebPartCommand cmd, CancellationToken ct)
    {
        await sites.DemandAdminAsync(ct);
        var row = await db.CustomWebParts.FirstOrDefaultAsync(p => p.Id == cmd.Id && p.DeletedAt == null, ct) ?? throw new NotFoundException("Không tìm thấy khối.");
        if (cmd.Status == CustomWebPartStatus.Pending) throw new AppException("Chọn duyệt, từ chối hoặc tắt.");
        if (cmd.Status == CustomWebPartStatus.Disabled && row.Status != CustomWebPartStatus.Approved) throw new AppException("Chỉ tắt được khối đã duyệt.");
        row.Status = cmd.Status;
        row.DecidedBy = me.RequireUserId();
        row.DecidedAt = Now;
        row.DecisionNote = string.IsNullOrWhiteSpace(cmd.Note) ? null : cmd.Note.Trim()[..Math.Min(500, cmd.Note.Trim().Length)];
        await db.SaveChangesAsync(ct);
        await audit.LogAsync(new AuditEntry(AuditAction.ConfigChange, ResourceName: $"{row.Key} {row.Version}", Detail: new { action = "webpart_decided", row.Id, cmd.Status }), ct);
        return Unit.Value;
    }

    public async Task<WebPartSession> Handle(StartWebPartSessionCommand cmd, CancellationToken ct)
    {
        var uid = me.RequireUserId();
        var (site, _) = await sites.LoadAsync(cmd.SiteId, ct);
        await sites.DemandReadAsync(site, ct);
        var part = await db.CustomWebParts.AsNoTracking().Where(p => p.Key == cmd.Key && p.Status == CustomWebPartStatus.Approved && p.DeletedAt == null)
                       .OrderByDescending(p => p.DecidedAt).FirstOrDefaultAsync(ct)
                   ?? throw new NotFoundException("Khối không có hoặc chưa được duyệt.");
        var (token, exp) = webParts.Issue(uid, part.Id, site.Id, cmd.PageId, part.Scopes);
        return new WebPartSession(part.Id, part.Version, webParts.FrameUrl(part.Id), token, exp, part.Scopes, Math.Clamp(ReadManifest(part.Manifest).Height ?? 300, 80, 2000));
    }

    public async Task<string> Handle(GetWebPartFrameQuery q, CancellationToken ct)
    {
        if (!webParts.VerifyFrame(q.Id, q.Exp, q.Sig)) throw new NotFoundException("Không tìm thấy khối.");
        return await db.CustomWebParts.AsNoTracking().Where(p => p.Id == q.Id && p.Status == CustomWebPartStatus.Approved && p.DeletedAt == null).Select(p => p.Html)
                   .FirstOrDefaultAsync(ct)
               ?? throw new NotFoundException("Không tìm thấy khối.");
    }

    // ---------------- webhooks

    private async Task<SiteList> ManagedListAsync(Guid listId, CancellationToken ct)
    {
        var (list, _) = await lists.LoadAsync(listId, ct);
        await lists.DemandManageAsync(list, ct);
        return list;
    }

    public async Task<ListWebhookCreated> Handle(CreateListWebhookCommand cmd, CancellationToken ct)
    {
        var list = await ManagedListAsync(cmd.ListId, ct);
        if (!Uri.TryCreate(cmd.Url, UriKind.Absolute, out var url) || url.Scheme != Uri.UriSchemeHttps || url.UserInfo.Length > 0)
            throw new AppException("Địa chỉ nhận thông báo phải là https, không chứa tên đăng nhập.");
        if (cmd.ClientState is { Length: > 255 }) throw new AppException("clientState tối đa 255 ký tự.");
        var expires = cmd.ExpiresAt?.ToUniversalTime() ?? Now.Add(MaxWebhookLifetime);
        if (expires <= Now || expires > Now.Add(MaxWebhookLifetime)) throw new AppException("Thời hạn từ bây giờ đến tối đa 180 ngày.");
        if (await db.ListWebhooks.CountAsync(w => w.ListId == list.Id && w.DeletedAt == null, ct) >= 20) throw new AppException("Tối đa 20 webhook cho một danh sách.");
        // Validation handshake (as SharePoint): the receiver echoes the token within 5 seconds.
        var challenge = tokens.GenerateOpaqueToken(16);
        var target = url + (url.Query.Length > 0 ? "&" : "?") + "validationToken=" + Uri.EscapeDataString(challenge);
        int status;
        string body;
        try
        {
            (status, body) = await transport.PostAsync(target, "{}", new Dictionary<string, string>(), TimeSpan.FromSeconds(5), ct);
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException or IOException)
        {
            throw new AppException("Không gọi được địa chỉ nhận thông báo: " + e.Message);
        }
        if (status != 200 || body.Trim() != challenge) throw new AppException("Địa chỉ nhận thông báo không trả lại validationToken (cần HTTP 200 và đúng chuỗi trong 5 giây).");
        var row = new ListWebhook { ListId = list.Id, Url = url.ToString(), ClientState = cmd.ClientState, ExpiresAt = expires };
        db.ListWebhooks.Add(row);
        await db.SaveChangesAsync(ct);
        await audit.LogAsync(new AuditEntry(AuditAction.Create, ResourceName: list.Title, Detail: new { action = "webhook_created", row.Id, host = url.Host }), ct);
        return new ListWebhookCreated(row.Id, webParts.WebhookSecret(row.Id), row.ExpiresAt);
    }

    public async Task<IReadOnlyList<ListWebhookDto>> Handle(ListListWebhooksQuery q, CancellationToken ct)
    {
        var list = await ManagedListAsync(q.ListId, ct);
        return await db.ListWebhooks.AsNoTracking().Where(w => w.ListId == list.Id && w.DeletedAt == null).OrderBy(w => w.CreatedAt)
            .Select(w => new ListWebhookDto(w.Id, w.ListId, w.Url, w.ClientState, w.CreatedAt, w.ExpiresAt, w.ConsecutiveFailures, w.LastDeliveryAt, w.LastError, w.DisabledAt != null))
            .ToListAsync(ct);
    }

    private async Task<ListWebhook> WebhookAsync(Guid id, CancellationToken ct)
    {
        var row = await db.ListWebhooks.FirstOrDefaultAsync(w => w.Id == id && w.DeletedAt == null, ct) ?? throw new NotFoundException("Không tìm thấy webhook.");
        await ManagedListAsync(row.ListId, ct);
        return row;
    }

    public async Task<Unit> Handle(RenewListWebhookCommand cmd, CancellationToken ct)
    {
        var row = await WebhookAsync(cmd.Id, ct);
        var expires = cmd.ExpiresAt.ToUniversalTime();
        if (expires <= Now || expires > Now.Add(MaxWebhookLifetime)) throw new AppException("Thời hạn từ bây giờ đến tối đa 180 ngày.");
        row.ExpiresAt = expires;
        row.DisabledAt = null;
        row.ConsecutiveFailures = 0;
        await db.SaveChangesAsync(ct);
        return Unit.Value;
    }

    public async Task<Unit> Handle(DeleteListWebhookCommand cmd, CancellationToken ct)
    {
        var row = await WebhookAsync(cmd.Id, ct);
        row.DeletedAt = Now;
        await db.SaveChangesAsync(ct);
        await audit.LogAsync(new AuditEntry(AuditAction.Delete, ResourceName: row.Url, Detail: new { action = "webhook_deleted", row.Id }), ct);
        return Unit.Value;
    }
}

/// <summary>Queues one notification per active subscription of the list (called by the item store after each change).</summary>
public sealed class ListWebhookDispatcher(IAppDbContext db, IWebhookQueue queue, TimeProvider clock)
{
    public async Task ItemChangedAsync(Guid listId, Guid itemId, ListChangeKind kind, CancellationToken ct)
    {
        var now = clock.GetUtcNow().UtcDateTime;
        var subs = await db.ListWebhooks.AsNoTracking().Where(w => w.ListId == listId && w.DeletedAt == null && w.DisabledAt == null && w.ExpiresAt > now)
            .Select(w => new { w.Id, w.ClientState }).ToListAsync(ct);
        if (subs.Count == 0) return;
        var siteId = await db.Lists.Where(l => l.Id == listId).Select(l => l.SiteId).FirstAsync(ct);
        foreach (var s in subs)
        {
            var payload = JsonSerializer.Serialize(new
            {
                value = new[]
                {
                    new { subscriptionId = s.Id, clientState = s.ClientState, siteId, listId, itemId, changeType = kind.ToString().ToLowerInvariant(), occurredAt = now },
                },
            });
            queue.Enqueue(s.Id, payload);
        }
    }
}

/// <summary>Delivers one notification (Worker): signed with HMAC-SHA256; 20 failures in a row disable the subscription.</summary>
public sealed class ListWebhookDelivery(IAppDbContext db, IWebhookTransport transport, WebPartTokens keys, TimeProvider clock)
{
    public const int DisableAfter = 20;

    public async Task<bool> DeliverAsync(Guid subscriptionId, string payload, CancellationToken ct)
    {
        var now = clock.GetUtcNow().UtcDateTime;
        var sub = await db.ListWebhooks.FirstOrDefaultAsync(w => w.Id == subscriptionId, ct);
        if (sub is null || sub.DeletedAt is not null || sub.DisabledAt is not null || sub.ExpiresAt <= now) return false;
        var signature = Convert.ToHexStringLower(HMACSHA256.HashData(Encoding.UTF8.GetBytes(keys.WebhookSecret(sub.Id)), Encoding.UTF8.GetBytes(payload)));
        var headers = new Dictionary<string, string> { ["X-BlueSite-Signature"] = "sha256=" + signature, ["X-BlueSite-Subscription"] = sub.Id.ToString() };
        string? error;
        try
        {
            var (status, _) = await transport.PostAsync(sub.Url, payload, headers, TimeSpan.FromSeconds(10), ct);
            error = status is >= 200 and < 300 ? null : $"HTTP {status}";
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException or IOException)
        {
            error = e.Message;
        }
        if (error is null)
        {
            sub.ConsecutiveFailures = 0;
            sub.LastDeliveryAt = now;
            sub.LastError = null;
        }
        else
        {
            sub.ConsecutiveFailures++;
            sub.LastError = error.Length > 500 ? error[..500] : error;
            if (sub.ConsecutiveFailures >= DisableAfter) sub.DisabledAt = now;
        }
        await db.SaveChangesAsync(ct);
        return error is null;
    }
}

/// <summary>The site of a list, list item or page (the public API checks a token's site limit with it).</summary>
public sealed record SiteOfQuery(string Kind, Guid Id) : IRequest<Guid>;

public sealed class SiteOfHandler(IAppDbContext db) : IRequestHandler<SiteOfQuery, Guid>
{
    public async Task<Guid> Handle(SiteOfQuery q, CancellationToken ct)
    {
        Guid? site = q.Kind switch
        {
            "list" => await db.Lists.Where(l => l.Id == q.Id).Select(l => (Guid?)l.SiteId).FirstOrDefaultAsync(ct),
            "item" => await db.ListItems.Where(i => i.Id == q.Id).Join(db.Lists, i => i.ListId, l => l.Id, (i, l) => (Guid?)l.SiteId).FirstOrDefaultAsync(ct),
            "page" => await db.Pages.Where(p => p.Id == q.Id).Select(p => (Guid?)p.SiteId).FirstOrDefaultAsync(ct),
            "webhook" => await db.ListWebhooks.Where(w => w.Id == q.Id).Join(db.Lists, w => w.ListId, l => l.Id, (w, l) => (Guid?)l.SiteId).FirstOrDefaultAsync(ct),
            _ => null,
        };
        return site ?? throw new NotFoundException("Không tìm thấy.");
    }
}
