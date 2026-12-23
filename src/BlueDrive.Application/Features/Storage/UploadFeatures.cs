using BlueDrive.Application.Abstractions;
using BlueDrive.Application.Common;
using BlueDrive.Application.Security;
using BlueDrive.Application.Settings;
using BlueDrive.Domain.Entities;
using BlueDrive.Domain.Enums;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace BlueDrive.Application.Features.Storage;

/// <summary>Metadata sent with an upload (tus Upload-Metadata or multipart fields).</summary>
public sealed record UploadMetadata(
    string FileName, Guid WorkspaceId, Guid? FolderId, string? RelativePath, Guid? TargetFileId,
    string? Title, string? Description, IReadOnlyList<string>? Tags, IReadOnlyList<Guid>? CatalogItemIds, string? ChangeNote,
    // Desktop sync: version uploads are based on BaseETag (412 when the server copy changed), ContentHash (SHA-256 hex) is verified
    // once all chunks are assembled, and FailOnConflict answers 409 instead of auto-renaming "Tên (1).ext".
    string? BaseETag = null, string? ContentHash = null, bool FailOnConflict = false,
    // Files brought in from a file server keep the date they were last changed there (the audit log keeps the day they came).
    DateTime? ModifiedAt = null);

public sealed record UploadResult(Guid FileId, Guid VersionId, int VersionNo, string Name, ApprovalStatus ApprovalStatus);

/// <summary>Pre-flight checks done before any byte is accepted (tus OnBeforeCreate): rights, type, size, quota.</summary>
public sealed record ValidateUploadCommand(UploadMetadata Meta, long Length) : IRequest<Unit>;

public sealed class ValidateUploadHandler(IAppDbContext db, ICurrentUser me, IResourceAuthorizationService auth, IPermissionService perms,
    IFileTypeInspector types, ISettingsService settings, QuotaService quota, Libraries.Libraries libraries, Monitoring.IDiskInfo disk, TimeProvider clock) : IRequestHandler<ValidateUploadCommand, Unit>
{
    public async Task<Unit> Handle(ValidateUploadCommand cmd, CancellationToken ct)
    {
        var uid = me.RequireUserId();
        await SuspiciousChanges.NewFileAsync(db, auth, types, uid, cmd.Meta, clock.GetUtcNow().UtcDateTime, ct);
        await UploadRules.CheckAsync(db, uid, cmd.Meta, cmd.Length, auth, perms, types, settings, quota, libraries, ct);
        // Received, encrypted and stored: three copies at the peak.
        Monitoring.DiskRoom.Ensure(disk, cmd.Length * 3);
        return Unit.Value;
    }
}

public static class UploadRules
{
    public static async Task CheckAsync(IAppDbContext db, Guid uid, UploadMetadata meta, long length, IResourceAuthorizationService auth, IPermissionService perms,
        IFileTypeInspector types, ISettingsService settings, QuotaService quota, Libraries.Libraries libraries, CancellationToken ct)
    {
        // Where it goes decides (EnsureCanUploadAsync / the file's edit right below), not the role alone: like Google Drive.
        var name = FileNameSanitizer.Sanitize(meta.FileName);
        var ext = Path.GetExtension(name).TrimStart('.').ToLowerInvariant();
        if (types.IsBlockedExtension(ext)) throw new AppException($"Không cho phép tải lên tệp thực thi/kịch bản (.{ext}).", 415) { Code = ErrorCodes.FileTypeBlocked };
        var allowed = await settings.GetAsync(SettingKeys.UploadAllowedExtensions, SettingKeys.DefaultAllowedExtensions, ct);
        if (!allowed.Contains(ext, StringComparer.OrdinalIgnoreCase))
            throw new AppException($"Định dạng .{(ext.Length == 0 ? "(không có phần mở rộng)" : ext)} chưa được phép tải lên. Các định dạng cho phép: {string.Join(", ", allowed)}.", 415) { Code = ErrorCodes.FileTypeBlocked };
        var maxMb = await settings.GetAsync(SettingKeys.UploadMaxSizeMb, 5120, ct);
        if (maxMb > 0 && length > maxMb * 1024L * 1024L) throw new AppException($"Tệp vượt quá kích thước tối đa cho phép ({maxMb} MB).", 413) { Code = ErrorCodes.FileTooLarge };

        if (meta.TargetFileId is { } target)
        {
            var a = await auth.EnsureAsync(uid, ResourceType.File, target, AccessLevel.Edit, ct);
            var f = await db.Files.AsNoTracking().FirstAsync(x => x.Id == target, ct);
            if (!string.IsNullOrWhiteSpace(meta.BaseETag) && !Sync.SyncIds.Matches(meta.BaseETag, f.Revision)) throw new PreconditionFailedException(null);
            if (!string.Equals(f.Extension, ext, StringComparison.OrdinalIgnoreCase)) throw new AppException($"Phiên bản mới phải cùng định dạng .{f.Extension} với tệp hiện tại.");
            await libraries.EnsureMayChangeContentAsync(f, uid, ct);
            await libraries.CheckUploadAsync(f.WorkspaceId, f.FolderId, ext, length, ct);
            await quota.EnsureAvailableAsync(f.WorkspaceId, length, ct);
            return;
        }
        await auth.EnsureCanUploadAsync(uid, meta.WorkspaceId, meta.FolderId, ct);
        if (meta.FolderId.HasValue && !await db.Folders.AnyAsync(x => x.Id == meta.FolderId && x.WorkspaceId == meta.WorkspaceId && !x.IsDeleted, ct))
            throw new NotFoundException("Không tìm thấy thư mục đích.");
        await libraries.CheckUploadAsync(meta.WorkspaceId, meta.FolderId, ext, length, ct);
        if (meta.FailOnConflict && string.IsNullOrEmpty(meta.RelativePath) && await NameTakenAsync(db, meta.WorkspaceId, meta.FolderId, name, ct))
            throw new ConflictException($"Đã có tệp \"{name}\" trong thư mục này.");
        await quota.EnsureAvailableAsync(meta.WorkspaceId, length, ct);
    }

    public static Task<bool> NameTakenAsync(IAppDbContext db, Guid workspaceId, Guid? folderId, string name, CancellationToken ct)
    {
        var lower = name.ToLower();
        return db.Files.AnyAsync(f => f.WorkspaceId == workspaceId && f.FolderId == folderId && !f.IsDeleted && f.Name.ToLower() == lower, ct);
    }
}

/// <summary>Dates of files that existed somewhere else before (a file server, Microsoft 365).</summary>
public static class FileDates
{
    /// <summary>Written past the change tracker, which stamps every change with the present time. Dates that can't be true are not kept.</summary>
    public static async Task KeepAsync(IAppDbContext db, Guid fileId, Guid versionId, DateTime modified, DateTime now, bool isNew, CancellationToken ct, DateTime? created = null)
    {
        var at = modified.Kind == DateTimeKind.Unspecified ? DateTime.SpecifyKind(modified, DateTimeKind.Utc) : modified.ToUniversalTime();
        if (at > now || at.Year < 1980) return;
        await db.FileVersions.Where(v => v.Id == versionId).ExecuteUpdateAsync(s => s.SetProperty(v => v.CreatedAt, at), ct);
        if (isNew)
        {
            var from = created is { Year: >= 1980 } c && c < at ? c : at;
            await db.Files.Where(f => f.Id == fileId).ExecuteUpdateAsync(s => s.SetProperty(f => f.CreatedAt, from).SetProperty(f => f.UpdatedAt, at), ct);
        }
        else await db.Files.Where(f => f.Id == fileId).ExecuteUpdateAsync(s => s.SetProperty(f => f.UpdatedAt, at), ct);
    }
}

/// <summary>Turns a fully received temp file into a stored file/version: magic bytes, encryption, approval, quota, audit.</summary>
public sealed record CompleteUploadCommand(string TempFilePath, UploadMetadata Meta) : IRequest<UploadResult>;

public sealed class CompleteUploadHandler(
    IAppDbContext db, ICurrentUser me, IResourceAuthorizationService auth, IPermissionService perms, IFileTypeInspector types, ISettingsService settings,
    QuotaService quota, IFileContentService content, IBackgroundJobs jobs, IMalwareScanPolicy scan, IUserNotifier notify, IAuditLogger audit, TimeProvider clock,
    Libraries.Libraries libraries, Monitoring.IDiskInfo disk)
    : IRequestHandler<CompleteUploadCommand, UploadResult>
{
    public async Task<UploadResult> Handle(CompleteUploadCommand cmd, CancellationToken ct)
    {
        var uid = me.RequireUserId();
        var length = new FileInfo(cmd.TempFilePath).Length;
        await SuspiciousChanges.NewFileAsync(db, auth, types, uid, cmd.Meta, clock.GetUtcNow().UtcDateTime, ct);
        await UploadRules.CheckAsync(db, uid, cmd.Meta, length, auth, perms, types, settings, quota, libraries, ct);
        // The received copy is already there: the encrypted one and the stored one are still to come.
        Monitoring.DiskRoom.Ensure(disk, length * 2);

        var name = FileNameSanitizer.Sanitize(cmd.Meta.FileName);
        var header = new byte[64];
        int read;
        await using (var probe = File.OpenRead(cmd.TempFilePath)) read = await probe.ReadAsync(header, ct);
        var refused = types.ValidateContent(name, header.AsSpan(0, read));
        if (cmd.Meta.TargetFileId is { } changed && (refused is not null || SuspiciousChanges.TextTurnedBinary(name, header.AsSpan(0, read))))
            await SuspiciousChanges.ContentAsync(db, uid, changed, clock.GetUtcNow().UtcDateTime, ct);
        if (refused is { } error) throw new AppException(error, 415) { Code = ErrorCodes.FileTypeBlocked };
        var info = types.FromName(name);
        var now = clock.GetUtcNow().UtcDateTime;

        StoredContent stored;
        await using (var src = new FileStream(cmd.TempFilePath, FileMode.Open, FileAccess.Read, FileShare.Read, 1 << 16, true))
            stored = await content.SaveAsync(src, "files", ct);
        if (!string.IsNullOrWhiteSpace(cmd.Meta.ContentHash) && !string.Equals(cmd.Meta.ContentHash.Trim(), stored.Sha256, StringComparison.OrdinalIgnoreCase))
        {
            // Blobs may be shared (copy-on-write): only remove one that no version references.
            if (!await db.FileVersions.AnyAsync(v => v.StorageKey == stored.StorageKey, ct)) await content.DeleteAsync(stored.StorageKey, ct);
            throw new AppException("Nội dung nhận được không khớp mã băm SHA-256 của tệp gửi lên. Vui lòng tải lên lại.", 422);
        }

        // Review C4: the bytes are taken from the quota now (one conditional update), given back if the version is not saved.
        var workspaceId = cmd.Meta.TargetFileId is { } tid ? await db.Files.Where(f => f.Id == tid).Select(f => f.WorkspaceId).FirstAsync(ct) : cmd.Meta.WorkspaceId;
        try
        {
            await quota.ReserveAsync(workspaceId, stored.SizeBytes, ct);
        }
        catch (AppException)
        {
            if (!await db.FileVersions.AnyAsync(v => v.StorageKey == stored.StorageKey, ct)) await content.DeleteAsync(stored.StorageKey, ct);
            throw;
        }
        try
        {
            return await SaveAsync(cmd, uid, name, info, now, stored, ct);
        }
        catch when (!_saved)
        {
            await quota.AddUsageAsync(workspaceId, -stored.SizeBytes, CancellationToken.None);
            if (!await db.FileVersions.AsNoTracking().AnyAsync(v => v.StorageKey == stored.StorageKey, CancellationToken.None))
                await content.DeleteAsync(stored.StorageKey, CancellationToken.None);
            throw;
        }
    }

    /// <summary>The version is in the database: a later failure keeps its bytes counted.</summary>
    private bool _saved;

    private async Task<UploadResult> SaveAsync(CompleteUploadCommand cmd, Guid uid, string name, FileTypeInfo info, DateTime now, StoredContent stored, CancellationToken ct)
    {
        StoredFile file;
        FileVersion version;
        if (cmd.Meta.TargetFileId is { } targetId)
        {
            // Review C2: the row is locked and the sync ETag checked again right before the write — two devices pushing from the same
            // revision both passed the check made before encryption; the second now gets 412 and keeps its edit as a conflict copy.
            await using var tx = await db.Database.BeginTransactionAsync(ct);
            var revision = await db.Database.SqlQuery<long>($"SELECT revision AS \"Value\" FROM files WHERE id = {targetId} AND tenant_id = {db.TenantId} FOR UPDATE").FirstAsync(ct);
            if (!string.IsNullOrWhiteSpace(cmd.Meta.BaseETag) && !Sync.SyncIds.Matches(cmd.Meta.BaseETag, revision)) throw new PreconditionFailedException(null);
            file = await db.Files.FirstAsync(f => f.Id == targetId, ct);
            version = NewVersion(file.Id, 0, stored, uid, now, cmd.Meta.ChangeNote);
            db.FileVersions.Add(version);
            file.SizeBytes = stored.SizeBytes;
            file.ChecksumSha256 = stored.Sha256;
            file.ThumbnailKey = null;
            file.PreviewKey = null;
            file.ScanStatus = scan.InitialStatus(stored.SizeBytes);
            await libraries.SaveNewVersionAsync(file, version, publish: false, ct);
            await tx.CommitAsync(ct);
            _saved = true;
            await libraries.PruneAsync(file, ct);
            await audit.LogAsync(new AuditEntry(AuditAction.Upload, ResourceType.File, file.Id, file.Name, file.WorkspaceId, new { version = Libraries.Libraries.Label(version), size = stored.SizeBytes, newVersion = true }), ct);
        }
        else
        {
            var folder = await FolderChain.EnsureAsync(db, cmd.Meta.WorkspaceId, cmd.Meta.FolderId, Path.GetDirectoryName(cmd.Meta.RelativePath ?? "")?.Replace('\\', '/'), ct);
            var access = folder is not null ? await auth.GetAccessAsync(uid, ResourceType.Folder, folder.Id, ct) : await auth.GetAccessAsync(uid, ResourceType.Workspace, cmd.Meta.WorkspaceId, ct);
            // Content approval: the folder's flag, or the library's at its top (spec 1.4).
            var approvalHere = folder?.RequiresApproval == true || (folder is null && (await libraries.ForAsync(cmd.Meta.WorkspaceId, null, ct)).ContentApproval);
            var needsApproval = approvalHere && !access.CanApprove && !await perms.HasAsync(uid, Perm.DocApprove, ct);
            file = new StoredFile
            {
                WorkspaceId = cmd.Meta.WorkspaceId, FolderId = folder?.Id,
                Name = cmd.Meta.FailOnConflict
                    ? (await UploadRules.NameTakenAsync(db, cmd.Meta.WorkspaceId, folder?.Id, name, ct) ? throw new ConflictException($"Đã có tệp \"{name}\" trong thư mục này.") : name)
                    : await StorageNames.UniqueFileNameAsync(db, cmd.Meta.WorkspaceId, folder?.Id, name, null, ct),
                Extension = info.Extension, MimeType = info.MimeType, MediaType = info.MediaType, SizeBytes = stored.SizeBytes, ChecksumSha256 = stored.Sha256,
                Title = string.IsNullOrWhiteSpace(cmd.Meta.Title) ? null : cmd.Meta.Title.Trim(), Description = string.IsNullOrWhiteSpace(cmd.Meta.Description) ? null : cmd.Meta.Description.Trim(),
                Tags = cmd.Meta.Tags?.Select(t => t.Trim()).Where(t => t.Length > 0).Distinct().ToList() ?? [],
                ApprovalStatus = needsApproval ? ApprovalStatus.Pending : ApprovalStatus.Approved, ScanStatus = scan.InitialStatus(stored.SizeBytes),
                UploaderOrganizationId = await db.Users.Where(u => u.Id == uid).Select(u => u.OrganizationId).FirstAsync(ct),
            };
            version = NewVersion(file.Id, 1, stored, uid, now, cmd.Meta.ChangeNote ?? "Tải lên lần đầu");
            await libraries.StampAsync(file, version, publish: false, ct);
            file.Versions.Add(version);
            if (cmd.Meta.CatalogItemIds is { Count: > 0 })
                foreach (var ci in await db.CatalogItems.Where(i => cmd.Meta.CatalogItemIds.Contains(i.Id)).Select(i => i.Id).ToListAsync(ct))
                    file.CatalogItems.Add(new FileCatalogItem { FileId = file.Id, CatalogItemId = ci });
            db.Files.Add(file);
            // Review C1: a sibling of the same name saved meanwhile (unique index) → the next free name, or 409 when asked to fail.
            for (var attempt = 1; ; attempt++)
            {
                try
                {
                    await db.SaveChangesAsync(ct);
                    break;
                }
                catch (DbUpdateException) when (attempt < 10 && db.ChangeTracker.Entries<StoredFile>().Any(e => e.Entity == file && e.State == EntityState.Added))
                {
                    if (cmd.Meta.FailOnConflict && await UploadRules.NameTakenAsync(db, cmd.Meta.WorkspaceId, folder?.Id, name, ct))
                        throw new ConflictException($"Đã có tệp \"{name}\" trong thư mục này.");
                    // Uploads racing together would pick the same next name again: spread them out.
                    await Task.Delay(Random.Shared.Next(5, 25 * attempt), ct);
                    file.Name = await StorageNames.UniqueFileNameAsync(db, cmd.Meta.WorkspaceId, folder?.Id, name, file.Id, ct);
                }
            }
            _saved = true;
            await libraries.ApplyDefaultsAsync(file, ct);
            await audit.LogAsync(new AuditEntry(AuditAction.Upload, ResourceType.File, file.Id, file.Name, file.WorkspaceId,
                new { size = stored.SizeBytes, folder = folder?.Id, relativePath = cmd.Meta.RelativePath, approval = file.ApprovalStatus }), ct);
            if (needsApproval) await notify.NotifyPermissionAsync(Perm.DocApprove, "approval", $"Tư liệu \"{file.Name}\" chờ phê duyệt", null, "/approvals", ct);
        }
        await RecentTracker.TouchAsync(db, uid, file.Id, "upload", now, ct);
        if (cmd.Meta.ModifiedAt is { } at) await FileDates.KeepAsync(db, file.Id, version.Id, at, now, isNew: cmd.Meta.TargetFileId is null, ct);
        jobs.EnqueueFileProcessing(file.Id, version.Id);
        return new UploadResult(file.Id, version.Id, version.VersionNo, file.Name, file.ApprovalStatus);
    }

    private static FileVersion NewVersion(Guid fileId, int no, StoredContent s, Guid uid, DateTime now, string? note) => new()
    {
        FileId = fileId, VersionNo = no, StorageKey = s.StorageKey, SizeBytes = s.SizeBytes, Checksum = s.Sha256, CreatedBy = uid, CreatedAt = now,
        ChangeNote = string.IsNullOrWhiteSpace(note) ? null : note.Trim(), IsEncrypted = s.IsEncrypted, WrappedKey = s.WrappedKey,
    };
}
