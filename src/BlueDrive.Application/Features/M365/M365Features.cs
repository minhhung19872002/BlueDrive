using BlueDrive.Application.Localization;
using System.Security.Cryptography;
using System.Text.Json;
using BlueDrive.Application.Abstractions;
using BlueDrive.Application.Common;
using BlueDrive.Application.Security;
using BlueDrive.Domain.Entities;
using BlueDrive.Domain.Enums;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace BlueDrive.Application.Features.M365;

// docs/chuyen-tu-microsoft365.md: connections (the customer's Entra application), migrations, scan (inventory).

public sealed record M365ConnectionDto(Guid Id, string Name, string DirectoryId, string ClientId, bool HasSecret, DateTime? SecretExpiresAt, DateTime CreatedAt,
    DateTime? CheckedAt, M365Check? Check, bool HasCertificate = false, string? CertificateThumbprint = null, DateTime? CertificateExpiresAt = null);

/// <summary>What the application could read at the last check.</summary>
public sealed record M365Check(bool SignedIn, string? SignInError, bool CanReadUsers, bool CanListSites, string? Detail);

public sealed record ListM365ConnectionsQuery : IRequest<IReadOnlyList<M365ConnectionDto>>;

/// <summary>Creates (no <paramref name="Id"/>) or updates a connection; a null <paramref name="Secret"/> on update keeps the stored one.</summary>
public sealed record SaveM365ConnectionCommand(Guid? Id, string Name, string DirectoryId, string ClientId, string? Secret, DateTime? SecretExpiresAt)
    : IRequest<M365ConnectionDto>;

/// <summary>Forgets the client secret and the certificate (after the migration, spec 2): the connection and the reports stay.</summary>
public sealed record RemoveM365SecretCommand(Guid Id) : IRequest<M365ConnectionDto>;

public sealed record DeleteM365ConnectionCommand(Guid Id) : IRequest<Unit>;

/// <summary>Makes a new certificate for the connection (replacing one it had); the administrator uploads its public part to the Entra application.</summary>
public sealed record CreateM365CertificateCommand(Guid Id, int Months = 6) : IRequest<M365ConnectionDto>;

/// <summary>The public part (.cer, DER) of the connection's certificate.</summary>
public sealed record GetM365CertificateQuery(Guid Id) : IRequest<byte[]>;

public sealed record CheckM365ConnectionCommand(Guid Id) : IRequest<M365ConnectionDto>;

/// <summary>A SharePoint site; <c>TargetSiteId</c> is the BlueSite site a run made for it.</summary>
public sealed record M365SiteRef(string Id, string Url, string Name, Guid? TargetSiteId = null);

/// <summary>A site by its address (<c>https://contoso.sharepoint.com/sites/x</c>): proves the application can read it (Sites.Selected).</summary>
public sealed record ResolveM365SiteQuery(Guid ConnectionId, string Url) : IRequest<M365SiteRef>;

public sealed record M365Scope(List<M365SiteRef> Sites, List<string> OneDrives);

public sealed record M365MigrationOptions(int Versions = 0, bool Permissions = false);

public sealed record M365MigrationDto(Guid Id, Guid ConnectionId, string Name, string Status, M365Scope Scope, M365MigrationOptions Options, int Progress, [property: Localized] string? Error,
    DateTime CreatedAt, DateTime UpdatedAt, DateTime? FinishedAt, M365Inventory? Inventory);

public sealed record ListM365MigrationsQuery : IRequest<IReadOnlyList<M365MigrationDto>>;

public sealed record GetM365MigrationQuery(Guid Id) : IRequest<M365MigrationDto>;

public sealed record CreateM365MigrationCommand(Guid ConnectionId, string Name, IReadOnlyList<string> SiteUrls, IReadOnlyList<string> OneDrives, M365MigrationOptions? Options)
    : IRequest<M365MigrationDto>;

/// <summary>Queues the scan (inventory) of a migration.</summary>
public sealed record StartM365ScanCommand(Guid Id) : IRequest<M365MigrationDto>;

/// <summary>Queues the long work of a migration (scan, dry run, transfer) for the Worker.</summary>
public interface IM365Queue
{
    void EnqueueScan(Guid migrationId);
    void EnqueueTransfer(Guid migrationId, bool dryRun);
}

public sealed class M365Handlers(IAppDbContext db, ICurrentUser me, IPermissionService perms, ISensitiveDataProtector protector, IM365Graph graph,
    IM365Queue queue, IAuditLogger audit, TimeProvider clock)
    : IRequestHandler<ListM365ConnectionsQuery, IReadOnlyList<M365ConnectionDto>>, IRequestHandler<SaveM365ConnectionCommand, M365ConnectionDto>,
      IRequestHandler<RemoveM365SecretCommand, M365ConnectionDto>, IRequestHandler<DeleteM365ConnectionCommand, Unit>,
      IRequestHandler<CheckM365ConnectionCommand, M365ConnectionDto>,
      IRequestHandler<CreateM365CertificateCommand, M365ConnectionDto>, IRequestHandler<GetM365CertificateQuery, byte[]>, IRequestHandler<ResolveM365SiteQuery, M365SiteRef>,
      IRequestHandler<ListM365MigrationsQuery, IReadOnlyList<M365MigrationDto>>, IRequestHandler<GetM365MigrationQuery, M365MigrationDto>,
      IRequestHandler<CreateM365MigrationCommand, M365MigrationDto>, IRequestHandler<StartM365ScanCommand, M365MigrationDto>
{
    internal static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    private async Task<Guid> RequireAsync(CancellationToken ct)
    {
        var uid = me.RequireUserId();
        if (!await perms.HasAsync(uid, Perm.SiteAdmin, ct)) throw new ForbiddenException("Chỉ quản trị BlueSite được chuyển dữ liệu từ Microsoft 365.");
        return uid;
    }

    private static M365ConnectionDto ToDto(M365Connection c) => new(c.Id, c.Name, c.DirectoryId, c.ClientId, c.ProtectedSecret is not null, c.SecretExpiresAt,
        c.CreatedAt, c.CheckedAt, c.CheckJson is null ? null : JsonSerializer.Deserialize<M365Check>(c.CheckJson, Json),
        c.ProtectedCertificate is not null, c.CertificateThumbprint, c.CertificateExpiresAt);

    private async Task<M365Connection> ConnectionAsync(Guid id, CancellationToken ct) =>
        await db.M365Connections.FirstOrDefaultAsync(c => c.Id == id, ct) ?? throw new NotFoundException("Không tìm thấy kết nối Microsoft 365.");

    /// <summary>A Graph session for the connection (its certificate, else its secret); fails when it has neither.</summary>
    public M365Session Session(M365Connection c) => M365Credentials.Session(c, protector);

    public async Task<IReadOnlyList<M365ConnectionDto>> Handle(ListM365ConnectionsQuery q, CancellationToken ct)
    {
        await RequireAsync(ct);
        return (await db.M365Connections.AsNoTracking().OrderBy(c => c.Name).ToListAsync(ct)).Select(ToDto).ToList();
    }

    public async Task<M365ConnectionDto> Handle(SaveM365ConnectionCommand cmd, CancellationToken ct)
    {
        var uid = await RequireAsync(ct);
        var name = cmd.Name?.Trim() ?? "";
        if (name.Length is < 1 or > 200) throw new AppException("Tên kết nối từ 1 đến 200 ký tự.");
        if (!Guid.TryParse(cmd.DirectoryId?.Trim(), out var directory)) throw new AppException("Directory (tenant) ID phải là một GUID.");
        if (!Guid.TryParse(cmd.ClientId?.Trim(), out var client)) throw new AppException("Application (client) ID phải là một GUID.");
        var secret = string.IsNullOrWhiteSpace(cmd.Secret) ? null : cmd.Secret.Trim();
        if (secret is { Length: > 500 }) throw new AppException("Client secret quá dài.");
        var now = clock.GetUtcNow().UtcDateTime;
        M365Connection c;
        if (cmd.Id is { } id)
        {
            c = await ConnectionAsync(id, ct);
        }
        else
        {
            c = new M365Connection { CreatedBy = uid, CreatedAt = now };
            db.M365Connections.Add(c);
        }
        var changedApp = c.DirectoryId != directory.ToString() || c.ClientId != client.ToString() || secret is not null;
        c.Name = name;
        c.DirectoryId = directory.ToString();
        c.ClientId = client.ToString();
        c.SecretExpiresAt = cmd.SecretExpiresAt;
        if (secret is not null) c.ProtectedSecret = protector.Protect(secret);
        if (changedApp) { c.CheckedAt = null; c.CheckJson = null; }
        await db.SaveChangesAsync(ct);
        await audit.LogAsync(new AuditEntry(AuditAction.ConfigChange, ResourceId: c.Id, ResourceName: $"Kết nối Microsoft 365 \"{c.Name}\"",
            Detail: new { entity = "m365_connection", c.DirectoryId, c.ClientId, secretChanged = secret is not null }), ct);
        return ToDto(c);
    }

    public async Task<M365ConnectionDto> Handle(CreateM365CertificateCommand cmd, CancellationToken ct)
    {
        await RequireAsync(ct);
        var c = await ConnectionAsync(cmd.Id, ct);
        var (pkcs12, thumbprint, expiresAt) = M365Credentials.Create(c.Name, cmd.Months, clock.GetUtcNow());
        c.ProtectedCertificate = protector.Protect(Convert.ToBase64String(pkcs12));
        CryptographicOperations.ZeroMemory(pkcs12);
        c.CertificateThumbprint = thumbprint;
        c.CertificateExpiresAt = expiresAt;
        c.CheckedAt = null;
        c.CheckJson = null;
        await db.SaveChangesAsync(ct);
        await audit.LogAsync(new AuditEntry(AuditAction.ConfigChange, ResourceId: c.Id, ResourceName: $"Kết nối Microsoft 365 \"{c.Name}\"",
            Detail: new { entity = "m365_connection", certificateCreated = thumbprint, expiresAt }), ct);
        return ToDto(c);
    }

    public async Task<byte[]> Handle(GetM365CertificateQuery q, CancellationToken ct)
    {
        await RequireAsync(ct);
        var c = await ConnectionAsync(q.Id, ct);
        return M365Credentials.PublicPart(c.ProtectedCertificate ?? throw new NotFoundException("Kết nối chưa có chứng chỉ."), protector);
    }

    public async Task<M365ConnectionDto> Handle(RemoveM365SecretCommand cmd, CancellationToken ct)
    {
        await RequireAsync(ct);
        var c = await ConnectionAsync(cmd.Id, ct);
        c.ProtectedSecret = null;
        c.ProtectedCertificate = null;
        c.CertificateThumbprint = null;
        c.CertificateExpiresAt = null;
        await db.SaveChangesAsync(ct);
        await audit.LogAsync(new AuditEntry(AuditAction.ConfigChange, ResourceId: c.Id, ResourceName: $"Kết nối Microsoft 365 \"{c.Name}\"",
            Detail: new { entity = "m365_connection", secretRemoved = true }), ct);
        return ToDto(c);
    }

    public async Task<Unit> Handle(DeleteM365ConnectionCommand cmd, CancellationToken ct)
    {
        await RequireAsync(ct);
        var c = await ConnectionAsync(cmd.Id, ct);
        if (await db.M365Migrations.AnyAsync(m => m.ConnectionId == c.Id, ct))
            throw new ConflictException("Kết nối đã dùng cho lượt chuyển: chỉ xoá được client secret, báo cáo của lượt chuyển vẫn cần kết nối.");
        db.M365Connections.Remove(c);
        await db.SaveChangesAsync(ct);
        await audit.LogAsync(new AuditEntry(AuditAction.ConfigChange, ResourceId: c.Id, ResourceName: $"Kết nối Microsoft 365 \"{c.Name}\"",
            Detail: new { entity = "m365_connection", deleted = true }), ct);
        return Unit.Value;
    }

    public async Task<M365ConnectionDto> Handle(CheckM365ConnectionCommand cmd, CancellationToken ct)
    {
        await RequireAsync(ct);
        var c = await ConnectionAsync(cmd.Id, ct);
        var session = Session(c);
        M365Check check;
        try
        {
            await graph.SignInAsync(session, ct);
            var users = await CanAsync(session, "/users?$top=1&$select=id", ct);
            var sites = await CanAsync(session, "/sites/getAllSites?$top=1&$select=id", ct);
            check = new M365Check(true, null, users, sites, null);
        }
        catch (M365GraphException e) when (e.Code == "auth_failed")
        {
            check = new M365Check(false, e.Message, false, false, null);
        }
        c.CheckedAt = clock.GetUtcNow().UtcDateTime;
        c.CheckJson = JsonSerializer.Serialize(check, Json);
        await db.SaveChangesAsync(ct);
        return ToDto(c);
    }

    private async Task<bool> CanAsync(M365Session session, string path, CancellationToken ct)
    {
        try
        {
            await graph.GetAsync(session, path, ct);
            return true;
        }
        catch (M365GraphException e) when (e.IsForbidden || e.IsNotFound || e.Status == 400)
        {
            return false;
        }
    }

    public async Task<M365SiteRef> Handle(ResolveM365SiteQuery q, CancellationToken ct)
    {
        await RequireAsync(ct);
        return await ResolveAsync(Session(await ConnectionAsync(q.ConnectionId, ct)), q.Url, ct);
    }

    /// <summary><c>https://host/sites/x</c> → <c>GET /sites/host:/sites/x</c>; the root site → <c>GET /sites/host</c>.</summary>
    private async Task<M365SiteRef> ResolveAsync(M365Session session, string url, CancellationToken ct)
    {
        if (!Uri.TryCreate(url?.Trim(), UriKind.Absolute, out var uri) || uri.Scheme != Uri.UriSchemeHttps || !uri.Host.EndsWith(".sharepoint.com", StringComparison.OrdinalIgnoreCase))
            throw new AppException($"\"{url}\" không phải địa chỉ site SharePoint Online (https://<tên>.sharepoint.com/sites/…).");
        var path = uri.AbsolutePath.TrimEnd('/');
        // A page or a library address: the site is the first two segments (/sites/x, /teams/x).
        var segments = path.Split('/', StringSplitOptions.RemoveEmptyEntries);
        var sitePath = segments.Length >= 2 && segments[0] is "sites" or "teams" ? $"/{segments[0]}/{segments[1]}" : "";
        try
        {
            var site = await graph.GetAsync(session, sitePath.Length == 0 ? $"/sites/{uri.Host}?$select=id,webUrl,displayName" : $"/sites/{uri.Host}:{sitePath}?$select=id,webUrl,displayName", ct);
            return new M365SiteRef(site.GetProperty("id").GetString()!, site.GetProperty("webUrl").GetString() ?? url!,
                site.TryGetProperty("displayName", out var n) ? n.GetString() ?? "" : "");
        }
        catch (M365GraphException e) when (e.IsForbidden)
        {
            throw new AppException($"Ứng dụng chưa được cấp quyền đọc site {uri.Host}{sitePath} (Sites.Selected: cần gán vai trò cho site này).");
        }
        catch (M365GraphException e) when (e.IsNotFound)
        {
            throw new AppException($"Không tìm thấy site {uri.Host}{sitePath}.");
        }
        catch (M365GraphException e) when (e.Code == "auth_failed")
        {
            throw new AppException($"Không đăng nhập được Microsoft 365: {e.Message}");
        }
    }

    internal static M365MigrationDto ToDto(M365Migration m) => new(m.Id, m.ConnectionId, m.Name, m.Status,
        JsonSerializer.Deserialize<M365Scope>(m.ScopeJson, Json) ?? new M365Scope([], []), JsonSerializer.Deserialize<M365MigrationOptions>(m.OptionsJson, Json) ?? new M365MigrationOptions(),
        m.Progress, m.Error, m.CreatedAt, m.UpdatedAt, m.FinishedAt, M365Inventory.Read(m.StatsJson));

    public async Task<IReadOnlyList<M365MigrationDto>> Handle(ListM365MigrationsQuery q, CancellationToken ct)
    {
        await RequireAsync(ct);
        return (await db.M365Migrations.AsNoTracking().OrderByDescending(m => m.CreatedAt).Take(200).ToListAsync(ct)).Select(ToDto).ToList();
    }

    public async Task<M365MigrationDto> Handle(GetM365MigrationQuery q, CancellationToken ct)
    {
        await RequireAsync(ct);
        return ToDto(await db.M365Migrations.AsNoTracking().FirstOrDefaultAsync(m => m.Id == q.Id, ct) ?? throw new NotFoundException("Không tìm thấy lượt chuyển."));
    }

    public async Task<M365MigrationDto> Handle(CreateM365MigrationCommand cmd, CancellationToken ct)
    {
        var uid = await RequireAsync(ct);
        var name = cmd.Name?.Trim() ?? "";
        if (name.Length is < 1 or > 200) throw new AppException("Tên lượt chuyển từ 1 đến 200 ký tự.");
        var connection = await ConnectionAsync(cmd.ConnectionId, ct);
        var urls = (cmd.SiteUrls ?? []).Select(u => u.Trim()).Where(u => u.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        var oneDrives = (cmd.OneDrives ?? []).Select(u => u.Trim().ToLowerInvariant()).Where(u => u.Length > 0).Distinct().ToList();
        if (urls.Count == 0 && oneDrives.Count == 0) throw new AppException("Chọn ít nhất một site hoặc một OneDrive.");
        if (urls.Count > 100 || oneDrives.Count > 1000) throw new AppException("Một lượt chuyển tối đa 100 site và 1000 OneDrive.");
        if (oneDrives.FirstOrDefault(u => !u.Contains('@')) is { } bad) throw new AppException($"\"{bad}\" không phải tên đăng nhập Microsoft 365 (UPN).");
        var options = cmd.Options ?? new M365MigrationOptions();
        if (options.Versions is < 0 or > 50) throw new AppException("Số phiên bản giữ lại từ 0 đến 50.");
        // Every site must be readable now: a mistake shows here, not in the night's job.
        var session = Session(connection);
        var sites = new List<M365SiteRef>();
        foreach (var url in urls)
        {
            var site = await ResolveAsync(session, url, ct);
            if (sites.All(s => s.Id != site.Id)) sites.Add(site);
        }
        var now = clock.GetUtcNow().UtcDateTime;
        var m = new M365Migration
        {
            ConnectionId = connection.Id, Name = name, CreatedBy = uid, CreatedAt = now, UpdatedAt = now,
            ScopeJson = JsonSerializer.Serialize(new M365Scope(sites, oneDrives), Json), OptionsJson = JsonSerializer.Serialize(options, Json),
        };
        db.M365Migrations.Add(m);
        await db.SaveChangesAsync(ct);
        await audit.LogAsync(new AuditEntry(AuditAction.ConfigChange, ResourceId: m.Id, ResourceName: $"Lượt chuyển Microsoft 365 \"{m.Name}\"",
            Detail: new { entity = "m365_migration", sites = sites.Select(s => s.Url), oneDrives = oneDrives.Count }), ct);
        return ToDto(m);
    }

    public async Task<M365MigrationDto> Handle(StartM365ScanCommand cmd, CancellationToken ct)
    {
        await RequireAsync(ct);
        var m = await db.M365Migrations.FirstOrDefaultAsync(x => x.Id == cmd.Id, ct) ?? throw new NotFoundException("Không tìm thấy lượt chuyển.");
        if (m.Status is "scanning" or "dry_running" or "running") throw new ConflictException("Lượt chuyển đang chạy.");
        m.Status = "scanning";
        m.Progress = 0;
        m.Error = null;
        m.UpdatedAt = clock.GetUtcNow().UtcDateTime;
        await db.SaveChangesAsync(ct);
        queue.EnqueueScan(m.Id);
        return ToDto(m);
    }
}
