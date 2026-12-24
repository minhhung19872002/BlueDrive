using System.Text.Json;
using BlueDrive.Application.Abstractions;
using BlueDrive.Application.Common;
using BlueDrive.Application.Security;
using BlueDrive.Application.Settings;
using BlueDrive.Domain.Enums;
using MediatR;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;

namespace BlueDrive.Application.Features.Storage;

/// <summary>Short-lived signed payload behind /api/v1/content/{token} (works for &lt;video src&gt;, downloads, ONLYOFFICE).</summary>
/// <param name="FromVault">Made by the Worker for a picture of the document: reads it whether or not the person's vault is open (OD-013).</param>
/// <param name="SessionId">The sign-in it was given to (set by <see cref="ContentTicketService"/>): files of the vault are read with it only while that session has the vault open.</param>
/// <param name="IssuedAt">Unix seconds (set by <see cref="ContentTicketService"/>): the address ends when the person's sign-ins from before a later moment are revoked.</param>
public sealed record ContentTicket(Guid UserId, string Kind, Guid? FileId, Guid? VersionId, bool Inline, IReadOnlyList<ItemRef>? Items, string? ZipName, bool FromVault = false,
    string? SessionId = null, long? IssuedAt = null);

public interface IContentTicketService
{
    string Issue(ContentTicket ticket, TimeSpan lifetime);
    ContentTicket? Read(string token);
}

public sealed class ContentTicketService(IDataProtectionProvider provider, ICurrentUser me, TimeProvider clock) : IContentTicketService
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    private readonly ITimeLimitedDataProtector _protector = provider.CreateProtector("BlueDrive.ContentTicket.v1").ToTimeLimitedDataProtector();

    public string Issue(ContentTicket ticket, TimeSpan lifetime) =>
        _protector.Protect(JsonSerializer.Serialize(ticket with { SessionId = me.SignIn?.SessionId, IssuedAt = clock.GetUtcNow().ToUnixTimeSeconds() }, Json), lifetime);

    public ContentTicket? Read(string token)
    {
        try { return JsonSerializer.Deserialize<ContentTicket>(_protector.Unprotect(token), Json); }
        catch (Exception ex) when (ex is System.Security.Cryptography.CryptographicException or JsonException or FormatException) { return null; }
    }
}

public sealed record DownloadUrlDto(string Url, DateTime ExpiresAt, string FileName, string MimeType, long SizeBytes);

/// <summary>#23/#45: issue a signed URL for viewing inline (needs View) or downloading (needs Download). Audits view/download.</summary>
public sealed record GetDownloadUrlQuery(Guid FileId, Guid? VersionId, bool Inline) : IRequest<DownloadUrlDto>;

public sealed class GetDownloadUrlHandler(IAppDbContext db, ICurrentUser me, IResourceAuthorizationService auth, IContentTicketService tickets, IAuditLogger audit, TimeProvider clock,
    Access.IItemPermissionService engine)
    : IRequestHandler<GetDownloadUrlQuery, DownloadUrlDto>
{
    public async Task<DownloadUrlDto> Handle(GetDownloadUrlQuery q, CancellationToken ct)
    {
        var uid = me.RequireUserId();
        await auth.EnsureAsync(uid, ResourceType.File, q.FileId, q.Inline ? AccessLevel.View : AccessLevel.Download, ct);
        var f = await db.Files.AsNoTracking().FirstAsync(x => x.Id == q.FileId, ct);
        // Drafts (minor versions) only for who may see them; the others get the latest published version (spec 1.4).
        var rights = await engine.GetEffectiveAsync(uid, f.Id, ct);
        var versionId = q.VersionId ?? Libraries.Libraries.VersionFor(f, rights) ?? throw new NotFoundException("Không tìm thấy tài liệu.");
        var seesDrafts = Domain.Permissions.AccessRights.Has(rights, Domain.Permissions.AccessRight.ViewDrafts);
        if (q.VersionId.HasValue && !seesDrafts && !await db.FileVersions.AnyAsync(x => x.Id == q.VersionId && x.IsPublished, ct))
            throw new NotFoundException("Không tìm thấy phiên bản.");
        await ScanGate.EnsureAsync(db, f, versionId, uid, ct);
        var v = await db.FileVersions.AsNoTracking().FirstOrDefaultAsync(x => x.Id == versionId && x.FileId == f.Id, ct) ?? throw new NotFoundException("Không tìm thấy phiên bản.");
        var lifetime = TimeSpan.FromHours(q.Inline ? 4 : 1);
        var token = tickets.Issue(new ContentTicket(uid, "file", f.Id, v.Id, q.Inline, null, null), lifetime);
        var now = clock.GetUtcNow().UtcDateTime;
        await RecentTracker.TouchAsync(db, uid, f.Id, q.Inline ? "view" : "download", now, ct);
        await audit.LogAsync(new AuditEntry(q.Inline ? AuditAction.View : AuditAction.Download, ResourceType.File, f.Id, f.Name, f.WorkspaceId,
            new { version = v.VersionNo, size = v.SizeBytes }), ct);
        return new DownloadUrlDto($"/api/v1/content/{Uri.EscapeDataString(token)}", now.Add(lifetime), f.Name, f.MimeType, v.SizeBytes);
    }
}

/// <summary>
/// Review B11: a zip holds at most <see cref="SettingKeys.DownloadZipMaxFiles"/> files and <see cref="SettingKeys.DownloadZipMaxGb"/> GB
/// (OneDrive's limits for downloading a selection: 10,000 files, 20 GB). Larger downloads go through the desktop app; past either limit
/// the request is refused with the reason, before any byte is sent.
/// </summary>
public sealed record ZipLimits(long MaxFiles, long MaxBytes)
{
    public static async Task<ZipLimits> ReadAsync(ISettingsService settings, CancellationToken ct) => new(
        Math.Max(1, await settings.GetAsync(SettingKeys.DownloadZipMaxFiles, 10_000L, ct)),
        (long)(Math.Max(0.001, await settings.GetAsync(SettingKeys.DownloadZipMaxGb, 20d, ct)) * 1024 * 1024 * 1024));

    public AppException TooLarge() => new(
        $"Vùng chọn quá lớn để tải thành một tệp zip (tối đa {MaxFiles:N0} tệp, {MaxBytes / 1024d / 1024 / 1024:0.##} GB). Hãy chọn ít mục hơn hoặc đồng bộ bằng BlueDrive Desktop.", 413);

    /// <summary>Files under the selection (before access checks, an upper bound): refused early when it is already too large.</summary>
    public async Task EnsureAsync(IAppDbContext db, IReadOnlyList<ItemRef> items, CancellationToken ct)
    {
        var fileIds = items.Where(i => i.IsFile).Select(i => i.Id).ToList();
        var folderIds = items.Where(i => !i.IsFile).Select(i => i.Id).ToList();
        var paths = await db.Folders.AsNoTracking().Where(f => folderIds.Contains(f.Id)).Select(f => f.Path).ToListAsync(ct);
        long count = 0, bytes = 0;
        foreach (var path in paths)
        {
            var under = db.Files.AsNoTracking().Where(f => !f.IsDeleted && f.FolderId != null
                && db.Folders.Any(d => d.Id == f.FolderId && !d.IsDeleted && d.Path.StartsWith(path)));
            count += await under.CountAsync(ct);
            bytes += await under.SumAsync(f => (long?)f.SizeBytes, ct) ?? 0;
        }
        var direct = db.Files.AsNoTracking().Where(f => fileIds.Contains(f.Id) && !f.IsDeleted);
        count += await direct.CountAsync(ct);
        bytes += await direct.SumAsync(f => (long?)f.SizeBytes, ct) ?? 0;
        if (count > MaxFiles || bytes > MaxBytes) throw TooLarge();
    }
}

/// <summary>#23: several files/folders → one streamed zip.</summary>
public sealed record GetZipUrlCommand(IReadOnlyList<ItemRef> Items) : IRequest<DownloadUrlDto>;

public sealed class GetZipUrlHandler(IAppDbContext db, ICurrentUser me, IResourceAuthorizationService auth, IContentTicketService tickets, IAuditLogger audit, TimeProvider clock,
    ISettingsService settings)
    : IRequestHandler<GetZipUrlCommand, DownloadUrlDto>
{
    public async Task<DownloadUrlDto> Handle(GetZipUrlCommand cmd, CancellationToken ct)
    {
        var uid = me.RequireUserId();
        if (cmd.Items.Count == 0) throw new AppException("Vui lòng chọn mục cần tải xuống.");
        string? firstName = null;
        foreach (var i in cmd.Items)
        {
            await auth.EnsureAsync(uid, i.IsFile ? ResourceType.File : ResourceType.Folder, i.Id, AccessLevel.Download, ct);
            firstName ??= i.IsFile ? await db.Files.Where(f => f.Id == i.Id).Select(f => f.Name).FirstAsync(ct) : await db.Folders.Where(f => f.Id == i.Id).Select(f => f.Name).FirstAsync(ct);
        }
        await (await ZipLimits.ReadAsync(settings, ct)).EnsureAsync(db, cmd.Items, ct);
        var zipName = cmd.Items.Count == 1 && !cmd.Items[0].IsFile ? $"{firstName}.zip" : $"BlueDrive_{clock.GetUtcNow().UtcDateTime.AddHours(7):yyyyMMdd_HHmm}.zip";
        var token = tickets.Issue(new ContentTicket(uid, "zip", null, null, false, cmd.Items, zipName), TimeSpan.FromMinutes(30));
        foreach (var i in cmd.Items)
            await audit.LogAsync(new AuditEntry(AuditAction.Download, i.IsFile ? ResourceType.File : ResourceType.Folder, i.Id, i.IsFile ? null : firstName, Detail: new { zip = zipName }), ct);
        return new DownloadUrlDto($"/api/v1/content/{Uri.EscapeDataString(token)}", clock.GetUtcNow().UtcDateTime.AddMinutes(30), zipName, "application/zip", 0);
    }
}

public sealed record ZipEntrySource(string EntryPath, Guid VersionId, DateTime ModifiedAt);

/// <summary>Resolves zip entries (re-checking access at download time) for the content endpoint.</summary>
public sealed record ResolveZipEntriesQuery(Guid UserId, IReadOnlyList<ItemRef> Items) : IRequest<IReadOnlyList<ZipEntrySource>>;

public sealed class ResolveZipEntriesHandler(IAppDbContext db, IResourceAuthorizationService auth, Access.IItemPermissionService engine, ISettingsService settings)
    : IRequestHandler<ResolveZipEntriesQuery, IReadOnlyList<ZipEntrySource>>
{
    public async Task<IReadOnlyList<ZipEntrySource>> Handle(ResolveZipEntriesQuery q, CancellationToken ct)
    {
        var list = new List<ZipEntrySource>();
        var limits = await ZipLimits.ReadAsync(settings, ct);
        long bytes = 0;
        void Add(ZipEntrySource entry, long size)
        {
            // Checked again here: the link may have been made before the folder grew.
            if (list.Count + 1 > limits.MaxFiles || (bytes += size) > limits.MaxBytes) throw limits.TooLarge();
            list.Add(entry);
        }
        var used = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        string Unique(string path)
        {
            var p = path;
            for (var i = 1; !used.Add(p); i++) p = Path.Combine(Path.GetDirectoryName(path) ?? "", $"{Path.GetFileNameWithoutExtension(path)} ({i}){Path.GetExtension(path)}").Replace('\\', '/');
            return p;
        }
        foreach (var item in q.Items)
        {
            if (item.IsFile)
            {
                if (!await auth.CanAsync(q.UserId, ResourceType.File, item.Id, AccessLevel.Download, ct)) continue;
                var f = await db.Files.AsNoTracking().FirstAsync(x => x.Id == item.Id, ct);
                if (await ScanGate.BlockReasonAsync(db, f, null, q.UserId, ct) is not null) continue;
                if (Libraries.Libraries.VersionFor(f, await engine.GetEffectiveAsync(q.UserId, f.Id, ct)) is { } vid)
                    Add(new ZipEntrySource(Unique(f.Name), vid, f.UpdatedAt ?? f.CreatedAt), f.SizeBytes);
                continue;
            }
            if (!await auth.CanAsync(q.UserId, ResourceType.Folder, item.Id, AccessLevel.Download, ct)) continue;
            var root = await db.Folders.AsNoTracking().FirstAsync(x => x.Id == item.Id, ct);
            var folders = await db.Folders.AsNoTracking().Where(x => x.Path.StartsWith(root.Path) && !x.IsDeleted).ToDictionaryAsync(x => x.Id, ct);
            string RelPath(Guid folderId)
            {
                var parts = new List<string>();
                for (Guid? cur = folderId; cur is { } c && folders.TryGetValue(c, out var fo); cur = fo.Id == root.Id ? null : fo.ParentId) parts.Insert(0, fo.Name);
                return string.Join('/', parts);
            }
            var folderIds = folders.Keys.ToList();
            var files = await db.Files.AsNoTracking().Where(x => x.FolderId != null && folderIds.Contains(x.FolderId.Value) && !x.IsDeleted).ToListAsync(ct);
            foreach (var f in files)
            {
                // Quarantined files and files still waiting for their scan (uploaded by someone else) stay out of the zip.
                if (!await auth.CanAsync(q.UserId, ResourceType.File, f.Id, AccessLevel.Download, ct) || await ScanGate.BlockReasonAsync(db, f, null, q.UserId, ct) is not null) continue;
                if (Libraries.Libraries.VersionFor(f, await engine.GetEffectiveAsync(q.UserId, f.Id, ct)) is { } vid)
                    Add(new ZipEntrySource(Unique($"{RelPath(f.FolderId!.Value)}/{f.Name}"), vid, f.UpdatedAt ?? f.CreatedAt), f.SizeBytes);
            }
            if (files.Count == 0) used.Add(root.Name + "/");
        }
        return list;
    }
}
