using System.Text.Json;
using BlueDrive.Application.Abstractions;
using BlueDrive.Application.Common;
using BlueDrive.Application.Reporting;
using BlueDrive.Application.Security;
using BlueDrive.Domain.Entities;
using BlueDrive.Domain.Enums;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace BlueDrive.Application.Features.CloudImport;

public sealed record CloudConnectionDto(Guid Id, string Name, string Provider, string Account, bool HasCredential, DateTime CreatedAt, DateTime? CheckedAt, string? CheckError);

/// <summary>A person's files to a person's own Drive (<paramref name="TargetWorkspaceId"/> null), or a shared drive to a Space.</summary>
/// <param name="Source">Address of the person, or id of the shared drive.</param>
/// <param name="SourceName">Name of the shared drive.</param>
/// <param name="TargetEmail">The person in BlueDrive when their address there differs.</param>
public sealed record CloudMapping(string Source, bool Shared = false, string? SourceName = null, string? TargetEmail = null, Guid? TargetWorkspaceId = null);

/// <param name="Sharing">People and groups keep their access.</param>
/// <param name="Versions">So many older versions of each file.</param>
public sealed record CloudMoveOptions(bool Sharing = true, int Versions = 0);

public sealed class CloudRunStats
{
    public int Folders { get; set; }
    public int Files { get; set; }
    public long Bytes { get; set; }
    public int Updated { get; set; }
    public int Unchanged { get; set; }
    public int Renamed { get; set; }
    public int Skipped { get; set; }
    public int Failed { get; set; }
    /// <summary>Folders and files that got sharing of their own.</summary>
    public int Shared { get; set; }
    /// <summary>Older versions.</summary>
    public int Versions { get; set; }

    public void Add(CloudRunStats o)
    {
        Folders += o.Folders; Files += o.Files; Bytes += o.Bytes; Updated += o.Updated; Unchanged += o.Unchanged; Renamed += o.Renamed; Skipped += o.Skipped; Failed += o.Failed;
        Shared += o.Shared; Versions += o.Versions;
    }
}

public sealed record CloudRunSource(string Source, string Target, CloudRunStats Stats, List<string> Problems);

public sealed record CloudRunResult(DateTime StartedAt, DateTime FinishedAt, CloudRunStats Totals, List<CloudRunSource> Sources);

public sealed record CloudMigrationDto(Guid Id, Guid ConnectionId, string Provider, string Name, string Status, IReadOnlyList<CloudMapping> Mappings, int Progress, string? Error,
    DateTime CreatedAt, DateTime UpdatedAt, DateTime? FinishedAt, CloudRunResult? DryRun, CloudRunResult? LastRun, CloudMoveOptions Options);

public sealed record ListCloudConnectionsQuery : IRequest<IReadOnlyList<CloudConnectionDto>>;
/// <summary>Creates (no <paramref name="Id"/>) or changes a connection; no <paramref name="Credential"/> on a change keeps the stored one.</summary>
public sealed record SaveCloudConnectionCommand(Guid? Id, string Name, string Provider, CloudCredential? Credential) : IRequest<CloudConnectionDto>;
public sealed record CheckCloudConnectionCommand(Guid Id) : IRequest<CloudConnectionDto>;
/// <summary>Forgets the credential once the migration is over; the connection and the reports stay.</summary>
public sealed record RemoveCloudCredentialCommand(Guid Id) : IRequest<CloudConnectionDto>;
public sealed record DeleteCloudConnectionCommand(Guid Id) : IRequest<Unit>;
public sealed record ListCloudSharedDrivesQuery(Guid ConnectionId) : IRequest<IReadOnlyList<CloudSharedDrive>>;
public sealed record ListCloudMigrationsQuery : IRequest<IReadOnlyList<CloudMigrationDto>>;
public sealed record CreateCloudMigrationCommand(Guid ConnectionId, string Name, IReadOnlyList<CloudMapping> Mappings, CloudMoveOptions? Options = null) : IRequest<CloudMigrationDto>;
public sealed record StartCloudMigrationCommand(Guid Id, bool DryRun) : IRequest<CloudMigrationDto>;
/// <summary>Every folder and file of the migration, as a table.</summary>
public sealed record ExportCloudMigrationQuery(Guid Id, string Format) : IRequest<ExportedFile>;

public interface ICloudMigrationQueue
{
    void Enqueue(Guid migrationId, bool dryRun);
}

public sealed class CloudMigrationHandlers(IAppDbContext db, ICurrentUser me, IPermissionService perms, ISensitiveDataProtector protector, ICloudStorage storage,
    ICloudMigrationQueue queue, ITableExporter exporter, IAuditLogger audit, TimeProvider clock)
    : IRequestHandler<ListCloudConnectionsQuery, IReadOnlyList<CloudConnectionDto>>, IRequestHandler<SaveCloudConnectionCommand, CloudConnectionDto>,
      IRequestHandler<CheckCloudConnectionCommand, CloudConnectionDto>, IRequestHandler<RemoveCloudCredentialCommand, CloudConnectionDto>,
      IRequestHandler<DeleteCloudConnectionCommand, Unit>, IRequestHandler<ListCloudSharedDrivesQuery, IReadOnlyList<CloudSharedDrive>>,
      IRequestHandler<ListCloudMigrationsQuery, IReadOnlyList<CloudMigrationDto>>, IRequestHandler<CreateCloudMigrationCommand, CloudMigrationDto>,
      IRequestHandler<StartCloudMigrationCommand, CloudMigrationDto>, IRequestHandler<ExportCloudMigrationQuery, ExportedFile>
{
    internal static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    private const int ExportMax = 100_000;
    public static readonly string[] Providers = ["google", "dropbox", "box"];

    private async Task<Guid> RequireAsync(CancellationToken ct)
    {
        var uid = me.RequireUserId();
        if (!await perms.HasAsync(uid, Perm.WorkspaceAdmin, ct)) throw new ForbiddenException("Chỉ quản trị viên được chuyển dữ liệu từ dịch vụ khác.");
        return uid;
    }

    private async Task<CloudConnection> ConnectionAsync(Guid id, CancellationToken ct) =>
        await db.CloudConnections.FirstOrDefaultAsync(c => c.Id == id, ct) ?? throw new NotFoundException("Không tìm thấy kết nối.");

    private static CloudConnectionDto ToDto(CloudConnection c) => new(c.Id, c.Name, c.Provider, c.Account, c.ProtectedCredential is not null, c.CreatedAt, c.CheckedAt, c.CheckError);

    internal static ICloudReader Reader(CloudConnection c, ICloudStorage storage, ISensitiveDataProtector protector)
    {
        var plain = protector.Unprotect(c.ProtectedCredential ?? throw new AppException("Kết nối không còn khoá đăng nhập: nhập lại khoá để dùng tiếp."));
        return storage.Open(c.Provider, JsonSerializer.Deserialize<CloudCredential>(plain!, Json)!);
    }

    public async Task<IReadOnlyList<CloudConnectionDto>> Handle(ListCloudConnectionsQuery q, CancellationToken ct)
    {
        await RequireAsync(ct);
        return [.. (await db.CloudConnections.AsNoTracking().OrderBy(c => c.Name).ToListAsync(ct)).Select(ToDto)];
    }

    /// <summary>Only the fields of the provider are kept; returns what names the credential.</summary>
    private static (CloudCredential Kept, string Account) Validate(string provider, CloudCredential c)
    {
        static string Need(string? v, string what) => string.IsNullOrWhiteSpace(v) ? throw new AppException($"Thiếu {what}.") : v.Trim().Length > 4000 ? throw new AppException($"{what} quá dài.") : v.Trim();
        static string Email(string? v) => Need(v, "email quản trị viên") is var e && e.Contains('@') ? e.ToLowerInvariant() : throw new AppException("Email quản trị viên không hợp lệ.");
        switch (provider)
        {
            case "google":
                string account, key;
                try
                {
                    using var doc = JsonDocument.Parse(Need(c.ServiceAccountJson, "tệp khoá JSON của service account"));
                    account = doc.RootElement.GetProperty("client_email").GetString() ?? "";
                    key = doc.RootElement.GetProperty("private_key").GetString() ?? "";
                    using var rsa = System.Security.Cryptography.RSA.Create();
                    rsa.ImportFromPem(key);
                }
                catch (Exception e) when (e is JsonException or KeyNotFoundException or InvalidOperationException or ArgumentException or System.Security.Cryptography.CryptographicException)
                {
                    throw new AppException("Đây không phải tệp khoá JSON của service account Google.");
                }
                // Only what is used is stored: the addresses inside the file are never followed.
                return (new CloudCredential(JsonSerializer.Serialize(new { client_email = account, private_key = key }), string.IsNullOrWhiteSpace(c.AdminEmail) ? null : Email(c.AdminEmail)), account);
            case "dropbox":
                var app = Need(c.ClientId, "App key");
                return (new CloudCredential(null, Email(c.AdminEmail), app, Need(c.ClientSecret, "App secret"), Need(c.RefreshToken, "Refresh token")), app);
            default:
                var client = Need(c.ClientId, "Client ID");
                return (new CloudCredential(null, null, client, Need(c.ClientSecret, "Client secret"), null, Need(c.EnterpriseId, "Enterprise ID")), client);
        }
    }

    public async Task<CloudConnectionDto> Handle(SaveCloudConnectionCommand cmd, CancellationToken ct)
    {
        var uid = await RequireAsync(ct);
        var name = cmd.Name?.Trim() ?? "";
        if (name.Length is < 1 or > 200) throw new AppException("Tên kết nối từ 1 đến 200 ký tự.");
        CloudConnection c;
        if (cmd.Id is { } id) c = await ConnectionAsync(id, ct);
        else
        {
            if (!Providers.Contains(cmd.Provider)) throw new AppException("Chọn Google Workspace, Dropbox hoặc Box.");
            c = new CloudConnection { Provider = cmd.Provider, CreatedBy = uid, CreatedAt = clock.GetUtcNow().UtcDateTime };
            db.CloudConnections.Add(c);
        }
        c.Name = name;
        if (cmd.Credential is not null || cmd.Id is null)
        {
            var (kept, account) = Validate(c.Provider, cmd.Credential ?? new CloudCredential());
            c.ProtectedCredential = protector.Protect(JsonSerializer.Serialize(kept, Json));
            c.Account = account;
            c.CheckedAt = null;
            c.CheckError = null;
        }
        await db.SaveChangesAsync(ct);
        await LogAsync(c, new { entity = "cloud_connection", c.Provider, c.Account, credentialChanged = cmd.Credential is not null }, ct);
        return ToDto(c);
    }

    private Task LogAsync(CloudConnection c, object detail, CancellationToken ct) =>
        audit.LogAsync(new AuditEntry(AuditAction.ConfigChange, ResourceId: c.Id, ResourceName: $"Kết nối chuyển dữ liệu \"{c.Name}\"", Detail: detail), ct);

    public async Task<CloudConnectionDto> Handle(CheckCloudConnectionCommand cmd, CancellationToken ct)
    {
        await RequireAsync(ct);
        var c = await ConnectionAsync(cmd.Id, ct);
        using var reader = Reader(c, storage, protector);
        try
        {
            await reader.CheckAsync(ct);
            c.CheckError = null;
        }
        catch (CloudStorageException e)
        {
            c.CheckError = e.Message.Length > 1000 ? e.Message[..1000] : e.Message;
        }
        c.CheckedAt = clock.GetUtcNow().UtcDateTime;
        await db.SaveChangesAsync(ct);
        return ToDto(c);
    }

    public async Task<CloudConnectionDto> Handle(RemoveCloudCredentialCommand cmd, CancellationToken ct)
    {
        await RequireAsync(ct);
        var c = await ConnectionAsync(cmd.Id, ct);
        c.ProtectedCredential = null;
        await db.SaveChangesAsync(ct);
        await LogAsync(c, new { entity = "cloud_connection", credentialRemoved = true }, ct);
        return ToDto(c);
    }

    public async Task<Unit> Handle(DeleteCloudConnectionCommand cmd, CancellationToken ct)
    {
        await RequireAsync(ct);
        var c = await ConnectionAsync(cmd.Id, ct);
        if (await db.CloudMigrations.AnyAsync(m => m.ConnectionId == c.Id, ct))
            throw new ConflictException("Kết nối đã dùng cho lượt chuyển: chỉ xoá được khoá đăng nhập, báo cáo vẫn cần kết nối.");
        db.CloudConnections.Remove(c);
        await db.SaveChangesAsync(ct);
        await LogAsync(c, new { entity = "cloud_connection", deleted = true }, ct);
        return Unit.Value;
    }

    public async Task<IReadOnlyList<CloudSharedDrive>> Handle(ListCloudSharedDrivesQuery q, CancellationToken ct)
    {
        await RequireAsync(ct);
        using var reader = Reader(await ConnectionAsync(q.ConnectionId, ct), storage, protector);
        try
        {
            return [.. (await reader.SharedDrivesAsync(ct)).OrderBy(d => d.Name, StringComparer.CurrentCultureIgnoreCase)];
        }
        catch (CloudStorageException e)
        {
            throw new AppException(e.Message);
        }
    }

    private static CloudMigrationDto ToDto(CloudMigration m, string provider)
    {
        using var stats = JsonDocument.Parse(m.StatsJson);
        CloudRunResult? Run(string key) => stats.RootElement.TryGetProperty(key, out var r) ? r.Deserialize<CloudRunResult>(Json) : null;
        return new CloudMigrationDto(m.Id, m.ConnectionId, provider, m.Name, m.Status, JsonSerializer.Deserialize<List<CloudMapping>>(m.MappingJson, Json) ?? [], m.Progress, m.Error,
            m.CreatedAt, m.UpdatedAt, m.FinishedAt, Run("dryRun"), Run("lastRun"), JsonSerializer.Deserialize<CloudMoveOptions>(m.OptionsJson, Json) ?? new());
    }

    private async Task<CloudMigrationDto> ToDtoAsync(CloudMigration m, CancellationToken ct) =>
        ToDto(m, await db.CloudConnections.Where(c => c.Id == m.ConnectionId).Select(c => c.Provider).FirstAsync(ct));

    public async Task<IReadOnlyList<CloudMigrationDto>> Handle(ListCloudMigrationsQuery q, CancellationToken ct)
    {
        await RequireAsync(ct);
        var providers = await db.CloudConnections.AsNoTracking().ToDictionaryAsync(c => c.Id, c => c.Provider, ct);
        return [.. (await db.CloudMigrations.AsNoTracking().OrderByDescending(m => m.CreatedAt).Take(200).ToListAsync(ct)).Select(m => ToDto(m, providers[m.ConnectionId]))];
    }

    public async Task<CloudMigrationDto> Handle(CreateCloudMigrationCommand cmd, CancellationToken ct)
    {
        var uid = await RequireAsync(ct);
        var name = cmd.Name?.Trim() ?? "";
        if (name.Length is < 1 or > 200) throw new AppException("Tên lượt chuyển từ 1 đến 200 ký tự.");
        var connection = await ConnectionAsync(cmd.ConnectionId, ct);
        var mappings = new List<CloudMapping>();
        foreach (var m in cmd.Mappings ?? [])
        {
            var source = m.Source?.Trim() ?? "";
            if (m.Shared)
            {
                if (source.Length is < 1 or > 200) throw new AppException("Chọn ổ chung ở nguồn.");
                if (m.TargetWorkspaceId is not { } space || !await db.Workspaces.AnyAsync(w => w.Id == space && (w.Type == WorkspaceType.Group || w.Type == WorkspaceType.Organization), ct))
                    throw new AppException($"Chọn Space nhận dữ liệu của \"{m.SourceName ?? source}\".");
                mappings.Add(new CloudMapping(source, true, m.SourceName?.Trim() is { Length: > 0 } n ? n : source, null, space));
            }
            else
            {
                source = source.ToLowerInvariant();
                var target = string.IsNullOrWhiteSpace(m.TargetEmail) ? null : m.TargetEmail.Trim().ToLowerInvariant();
                if (!source.Contains('@') || source.Length > 320 || target is not null && !target.Contains('@')) throw new AppException($"\"{(source.Contains('@') ? target : source)}\" không phải địa chỉ email.");
                mappings.Add(new CloudMapping(source, false, null, target));
            }
        }
        mappings = [.. mappings.DistinctBy(m => (m.Shared, m.Source))];
        if (mappings.Count == 0) throw new AppException("Chọn ít nhất một người hoặc một ổ chung.");
        if (mappings.Count > 1000) throw new AppException("Một lượt chuyển tối đa 1000 người và ổ chung.");
        var options = cmd.Options ?? new();
        if (options.Versions is < 0 or > 50) throw new AppException("Số phiên bản cũ từ 0 đến 50.");
        var now = clock.GetUtcNow().UtcDateTime;
        var migration = new CloudMigration
        {
            ConnectionId = connection.Id, Name = name, CreatedBy = uid, CreatedAt = now, UpdatedAt = now,
            // Shared drives first: what people see of them is then known to have moved.
            OptionsJson = JsonSerializer.Serialize(options, Json),
            MappingJson = JsonSerializer.Serialize(mappings.OrderByDescending(m => m.Shared), Json),
        };
        db.CloudMigrations.Add(migration);
        await db.SaveChangesAsync(ct);
        await audit.LogAsync(new AuditEntry(AuditAction.ConfigChange, ResourceId: migration.Id, ResourceName: $"Lượt chuyển dữ liệu \"{name}\"",
            Detail: new { entity = "cloud_migration", connection.Provider, people = mappings.Count(m => !m.Shared), shared = mappings.Count(m => m.Shared) }), ct);
        return ToDto(migration, connection.Provider);
    }

    public async Task<CloudMigrationDto> Handle(StartCloudMigrationCommand cmd, CancellationToken ct)
    {
        await RequireAsync(ct);
        var m = await db.CloudMigrations.FirstOrDefaultAsync(x => x.Id == cmd.Id, ct) ?? throw new NotFoundException("Không tìm thấy lượt chuyển.");
        if (m.Status is "dry_running" or "running" && m.UpdatedAt > clock.GetUtcNow().UtcDateTime - RunCloudMigrationHandler.Silent) throw new ConflictException("Lượt chuyển đang chạy.");
        m.Status = cmd.DryRun ? "dry_running" : "running";
        m.Progress = 0;
        m.Error = null;
        m.UpdatedAt = clock.GetUtcNow().UtcDateTime;
        await db.SaveChangesAsync(ct);
        queue.Enqueue(m.Id, cmd.DryRun);
        return await ToDtoAsync(m, ct);
    }

    public async Task<ExportedFile> Handle(ExportCloudMigrationQuery q, CancellationToken ct)
    {
        await RequireAsync(ct);
        var m = await db.CloudMigrations.AsNoTracking().FirstOrDefaultAsync(x => x.Id == q.Id, ct) ?? throw new NotFoundException("Không tìm thấy lượt chuyển.");
        var items = await db.CloudMigrationItems.AsNoTracking().Where(i => i.MigrationId == m.Id).OrderBy(i => i.Source).ThenBy(i => i.Path).Take(ExportMax).ToListAsync(ct);
        var names = (JsonSerializer.Deserialize<List<CloudMapping>>(m.MappingJson, Json) ?? []).ToDictionary(x => x.Source, x => x.SourceName ?? x.Source);
        var rows = items.Select(i => (IReadOnlyList<string?>)
        [
            names.GetValueOrDefault(i.Source, i.Source), i.Kind == "folder" ? "Thư mục" : "Tệp", i.Path,
            i.Status switch { "done" => "Đã chuyển", "renamed" => "Đã chuyển, đổi tên", "skipped" => "Bỏ qua", _ => "Lỗi" },
            i.Size > 0 ? i.Size.ToString() : null, i.Note, i.Unshared?.Replace("\n", ", "), i.UpdatedAt.ToString("yyyy-MM-dd HH:mm"),
        ]).ToList();
        var by = await db.Users.Where(u => u.Id == me.RequireUserId()).Select(u => u.FullName).FirstAsync(ct);
        await audit.LogAsync(new AuditEntry(AuditAction.Export, ResourceId: m.Id, ResourceName: $"Báo cáo chuyển dữ liệu \"{m.Name}\"", Detail: new { rows = rows.Count }), ct);
        return await exporter.ExportAsync(new TableExport($"Đối chiếu chuyển dữ liệu — {m.Name}",
            [new("Nguồn", 2), new("Loại", Labels: true), new("Đường dẫn", 3), new("Kết quả", Labels: true), new("Byte"), new("Ghi chú", 2, Labels: true), new("Chưa chia sẻ được với", 2), new("Lúc")],
            rows, items.Count >= ExportMax ? $"Chỉ {ExportMax} dòng đầu" : null, by), ExportFormat.Normalize(q.Format), ct);
    }
}
