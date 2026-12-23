using System.Text.Json;
using BlueDrive.Application.Abstractions;
using BlueDrive.Application.Common;
using BlueDrive.Application.Features.M365;
using BlueDrive.Application.Features.Storage;
using BlueDrive.Application.Features.Workspaces;
using BlueDrive.Application.Settings;
using BlueDrive.Domain.Entities;
using BlueDrive.Domain.Enums;
using MediatR;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace BlueDrive.Application.Features.CloudImport;

/// <summary>The run itself, in the Worker.</summary>
public sealed record RunCloudMigrationCommand(Guid MigrationId, bool DryRun) : IRequest<Unit>;

/// <summary>
/// Moves each source to its target. Everything moved has a <see cref="CloudMigrationItem"/>: the next run skips what is unchanged, brings what
/// changed as a new version, and tries again what failed. Nothing is deleted in BlueDrive when it disappears at the source.
/// </summary>
public sealed class RunCloudMigrationHandler(IAppDbContext db, ICloudStorage storage, ISensitiveDataProtector protector, ISettingsService settings, IFileContentService content,
    IFileTypeInspector types, QuotaService quota, Libraries.Libraries libraries, IBackgroundJobs jobs, IMalwareScanPolicy scan, IAuditLogger audit, TimeProvider clock, Access.AclEditor acl,
    ILogger<RunCloudMigrationHandler> logger) : IRequestHandler<RunCloudMigrationCommand, Unit>
{
    /// <summary>A run that has shown no sign of life for this long was interrupted (the Worker restarted): it may be started again.</summary>
    public static readonly TimeSpan Silent = TimeSpan.FromHours(1);
    private const int ProblemsShown = 200;

    private CloudMigration _m = null!;
    private ICloudReader _reader = null!;
    private bool _dry;
    private Guid? _actorOrganization;
    private CloudMoveOptions _options = new();
    /// <summary>Address at the source → address in BlueDrive, where they differ.</summary>
    private Dictionary<string, string> _moved = [];
    /// <summary>Shared folders already moved in this run, and where: everyone in one sees the same folder.</summary>
    private readonly Dictionary<string, string> _shared = [];

    public async Task<Unit> Handle(RunCloudMigrationCommand cmd, CancellationToken ct)
    {
        _m = await db.CloudMigrations.FirstOrDefaultAsync(x => x.Id == cmd.MigrationId, ct) ?? throw new NotFoundException("Không tìm thấy lượt chuyển.");
        _dry = cmd.DryRun;
        _actorOrganization = await db.Users.Where(u => u.Id == _m.CreatedBy).Select(u => u.OrganizationId).FirstOrDefaultAsync(ct);
        var mappings = JsonSerializer.Deserialize<List<CloudMapping>>(_m.MappingJson, CloudMigrationHandlers.Json) ?? [];
        _options = JsonSerializer.Deserialize<CloudMoveOptions>(_m.OptionsJson, CloudMigrationHandlers.Json) ?? new();
        _moved = mappings.Where(m => !m.Shared && m.TargetEmail is not null).ToDictionary(m => m.Source, m => m.TargetEmail!);
        var started = clock.GetUtcNow().UtcDateTime;
        var results = new List<CloudRunSource>();
        string? error = null;
        try
        {
            using var reader = _reader = CloudMigrationHandlers.Reader(await db.CloudConnections.AsNoTracking().FirstAsync(c => c.Id == _m.ConnectionId, ct), storage, protector);
            await reader.CheckAsync(ct);
            for (var i = 0; i < mappings.Count; i++)
            {
                results.Add(await SourceAsync(mappings[i], ct));
                _m.Progress = Math.Min(99, (i + 1) * 100 / mappings.Count);
                await AliveAsync(ct, always: true);
            }
        }
        catch (Exception e) when (e is AppException or CloudStorageException or HttpRequestException or IOException)
        {
            logger.LogWarning("Lượt chuyển {Migration} dừng: {Message}", _m.Id, e.Message);
            error = e.Message;
        }
        var totals = new CloudRunStats();
        foreach (var r in results) totals.Add(r.Stats);
        var stats = JsonSerializer.Deserialize<Dictionary<string, JsonElement>>(_m.StatsJson, CloudMigrationHandlers.Json) ?? [];
        var now = clock.GetUtcNow().UtcDateTime;
        stats[_dry ? "dryRun" : "lastRun"] = JsonSerializer.SerializeToElement(new CloudRunResult(started, now, totals, results), CloudMigrationHandlers.Json);
        _m.StatsJson = JsonSerializer.Serialize(stats, CloudMigrationHandlers.Json);
        _m.Status = error is not null ? "failed" : _dry ? "dry_run_done" : "completed";
        _m.Error = error;
        _m.Progress = 100;
        _m.UpdatedAt = now;
        if (!_dry && error is null) _m.FinishedAt = now;
        await db.SaveChangesAsync(ct);
        if (!_dry)
            await audit.LogAsync(new AuditEntry(AuditAction.Upload, ResourceId: _m.Id, ResourceName: $"Chuyển dữ liệu \"{_m.Name}\"",
                Detail: new { entity = "cloud_migration", totals.Files, totals.Updated, totals.Folders, totals.Bytes, totals.Failed, totals.Shared, totals.Versions, status = _m.Status }, UserId: _m.CreatedBy), ct);
        return Unit.Value;
    }

    private async Task AliveAsync(CancellationToken ct, bool always = false)
    {
        var now = clock.GetUtcNow().UtcDateTime;
        if (!always && now - _m.UpdatedAt < TimeSpan.FromSeconds(30)) return;
        _m.UpdatedAt = now;
        await db.SaveChangesAsync(ct);
    }

    private async Task<User?> TargetPersonAsync(string email, CancellationToken ct)
    {
        var user = await db.Users.FirstOrDefaultAsync(u => u.Username.ToLower() == email && !u.IsGuest && !u.IsApp, ct);
        if (user is not null) return user;
        var hash = protector.Hash(email);
        return await db.Users.FirstOrDefaultAsync(u => u.EmailHash == hash && !u.IsGuest && !u.IsApp, ct);
    }

    private async Task<CloudRunSource> SourceAsync(CloudMapping map, CancellationToken ct)
    {
        var stats = new CloudRunStats();
        var problems = new List<string>();
        void Problem(string text)
        {
            if (problems.Count < ProblemsShown) problems.Add(text);
        }
        var name = map.SourceName ?? map.Source;
        CloudRunSource Refused(string target, string why)
        {
            stats.Failed++;
            Problem(why);
            return new CloudRunSource(name, target, stats, problems);
        }

        Workspace? workspace = null;
        Guid? owner = null;
        string target;
        if (map.Shared)
        {
            workspace = await db.Workspaces.FirstOrDefaultAsync(w => w.Id == map.TargetWorkspaceId, ct);
            if (workspace is null) return Refused("", "Space nhận dữ liệu không còn.");
            target = workspace.Name;
        }
        else
        {
            var email = map.TargetEmail ?? map.Source;
            var person = await TargetPersonAsync(email, ct);
            if (person is null) return Refused(email, $"Không có người dùng {email} trong BlueDrive.");
            target = person.FullName;
            owner = person.Id;
            if (!_dry)
            {
                workspace = await WorkspaceProvisioning.EnsurePersonalWorkspaceAsync(db, settings, person, ct);
                await db.SaveChangesAsync(ct);
            }
        }

        try
        {
            var drive = map.Shared ? new CloudDrive(map.Source, true, name) : await _reader.PersonAsync(map.Source, ct);
            if (drive is null) return Refused(target, $"Không có {map.Source} ở nguồn.");
            if (map.Shared) _shared.TryAdd(map.Source, name);

            var entries = new Dictionary<string, CloudEntry>();
            await foreach (var e in _reader.ListAsync(drive, ct))
            {
                entries[e.Id] = e;
                if (entries.Count % 1000 == 0) await AliveAsync(ct);
            }
            // A parent that is not listed (a folder of somebody else): the item goes to the top.
            var children = entries.Values.ToLookup(e => e.ParentId is { } p && entries.ContainsKey(p) ? p : "");
            var known = await db.CloudMigrationItems.AsNoTracking().Where(i => i.MigrationId == _m.Id && i.Source == map.Source).ToDictionaryAsync(i => i.SourceKey, ct);
            var sharing = new CloudSharingMover(db, acl, _reader, TargetPersonAsync, _moved, _m.CreatedBy, ProviderName, _dry, clock.GetUtcNow().UtcDateTime);
            var waiting = new Stack<(string Key, Guid? Folder, string Path, CloudSharingMover.Access Access)>([("", null, "", [])]);
            while (waiting.TryPop(out var at))
                foreach (var e in children[at.Key].OrderBy(e => e.Name, StringComparer.Ordinal))
                {
                    var path = $"{at.Path}/{e.Name}";
                    await AliveAsync(ct);
                    if (e.SharedFolderId is { } shared && !_shared.TryAdd(shared, name))
                    {
                        stats.Skipped++;
                        Problem($"Bỏ qua thư mục chia sẻ {path}: đã chuyển cùng \"{_shared[shared]}\".");
                        continue;
                    }
                    if (e.Skip is { } why)
                    {
                        stats.Skipped++;
                        Problem($"Bỏ qua {path}: {why}");
                        if (!_dry) await RecordAsync(map, known, e, path, null, 0, "skipped", why, ct);
                        continue;
                    }
                    try
                    {
                        var folder = e.IsFolder ? await FolderAsync(map, known, e, workspace, at.Folder, path, stats, Problem, ct) : null;
                        if (!e.IsFolder) await FileAsync(map, known, drive, e, workspace, at.Folder, path, stats, Problem, ct);
                        var access = at.Access;
                        if (_options.Sharing)
                        {
                            var row = known.GetValueOrDefault(e.Id);
                            try { access = await sharing.ApplyAsync(drive, e, _dry ? null : row?.TargetId, owner, at.Access, row, stats, ct); }
                            catch (Exception x) when (x is AppException or CloudStorageException or IOException or HttpRequestException)
                            {
                                Problem($"Không chuyển được quyền chia sẻ của {path}: {x.Message}");
                            }
                            finally { Forget(); }
                        }
                        if (e.IsFolder) waiting.Push((e.Id, folder, path, access));
                    }
                    catch (Exception x) when (x is AppException or CloudStorageException { Status: not 401 } or IOException or HttpRequestException)
                    {
                        stats.Failed++;
                        Problem($"Lỗi: {path} — {x.Message}");
                        // What the failed step left half made must not be saved with the next one.
                        Forget();
                        if (!_dry) await RecordAsync(map, known, e, path, known.GetValueOrDefault(e.Id)?.TargetId, 0, "failed", x.Message, ct);
                    }
                }
            foreach (var p in sharing.Problems()) Problem(p);
        }
        catch (CloudStorageException e) when (e.Status is not 401)
        {
            // This source cannot be read; the others may.
            return Refused(target, e.Message);
        }
        return new CloudRunSource(name, target, stats, problems);
    }

    private async Task<Guid?> FolderAsync(CloudMapping map, Dictionary<string, CloudMigrationItem> known, CloudEntry e, Workspace? workspace, Guid? parent, string path, CloudRunStats stats,
        Action<string> problem, CancellationToken ct)
    {
        if (known.TryGetValue(e.Id, out var before) && before.TargetId is { } made && await db.Folders.AnyAsync(f => f.Id == made && !f.IsDeleted, ct)) return made;
        stats.Folders++;
        var (clean, changed) = M365Names.Clean(e.Name);
        if (_dry)
        {
            if (changed) { stats.Renamed++; problem($"Sẽ đổi tên: {path} → {clean}"); }
            return null;
        }
        var folder = new Folder { WorkspaceId = workspace!.Id, ParentId = parent };
        folder.Name = await StorageNames.UniqueFolderNameAsync(db, workspace.Id, parent, clean, folder.Id, ct);
        folder.Path = StorageNames.FolderPath(parent is { } p ? await db.Folders.FirstAsync(f => f.Id == p, ct) : null, folder.Id);
        db.Folders.Add(folder);
        await db.SaveChangesAsync(ct);
        changed |= folder.Name != e.Name;
        if (changed) { stats.Renamed++; problem($"Đổi tên: {path} → {folder.Name}"); }
        await RecordAsync(map, known, e, path, folder.Id, 0, changed ? "renamed" : "done", changed ? folder.Name : null, ct);
        return folder.Id;
    }

    private async Task FileAsync(CloudMapping map, Dictionary<string, CloudMigrationItem> known, CloudDrive drive, CloudEntry e, Workspace? workspace, Guid? parent, string path,
        CloudRunStats stats, Action<string> problem, CancellationToken ct)
    {
        known.TryGetValue(e.Id, out var before);
        if (before is { Status: "done" or "renamed" } && before.Tag == e.Tag)
        {
            stats.Unchanged++;
            return;
        }
        var (clean, changed) = M365Names.Clean(e.Name);
        if (_dry)
        {
            if (before?.TargetId is null) stats.Files++;
            else stats.Updated++;
            stats.Bytes += e.Size ?? 0;
            if (changed) { stats.Renamed++; problem($"Sẽ đổi tên: {path} → {clean}"); }
            return;
        }
        await quota.EnsureAvailableAsync(workspace!.Id, e.Size ?? 0, ct);
        var (stored, hash) = await DownloadAsync(drive, e, ct);
        if (e.Size is null) await quota.EnsureAvailableAsync(workspace.Id, stored.SizeBytes, ct);

        var file = before?.TargetId is { } existing ? await db.Files.FirstOrDefaultAsync(f => f.Id == existing && !f.IsDeleted, ct) : null;
        var isNew = file is null;
        if (file is null)
        {
            var info = types.FromName(clean);
            file = new StoredFile
            {
                WorkspaceId = workspace.Id, FolderId = parent, Name = await StorageNames.UniqueFileNameAsync(db, workspace.Id, parent, clean, null, ct),
                Extension = info.Extension, MimeType = info.MimeType, MediaType = info.MediaType, ApprovalStatus = ApprovalStatus.Approved, UploaderOrganizationId = _actorOrganization,
            };
            changed |= file.Name != e.Name;
        }
        else changed = false;
        var now = clock.GetUtcNow().UtcDateTime;
        var next = isNew ? 1 : (await db.FileVersions.Where(v => v.FileId == file.Id).MaxAsync(v => (int?)v.VersionNo, ct) ?? 0) + 1;
        var older = isNew && _options.Versions > 0 ? await OlderAsync(drive, e, file.Id, workspace.Id, path, problem, ct) : [];
        foreach (var v in older) v.VersionNo = next++;
        var version = new FileVersion
        {
            FileId = file.Id, VersionNo = next,
            StorageKey = stored.StorageKey, SizeBytes = stored.SizeBytes, Checksum = stored.Sha256, CreatedBy = _m.CreatedBy, CreatedAt = e.Modified ?? now,
            ChangeNote = $"Chuyển từ {ProviderName}", IsEncrypted = stored.IsEncrypted, WrappedKey = stored.WrappedKey,
        };
        file.SizeBytes = stored.SizeBytes;
        file.ChecksumSha256 = stored.Sha256;
        file.ThumbnailKey = null;
        file.PreviewKey = null;
        file.ScanStatus = scan.InitialStatus(stored.SizeBytes);
        foreach (var v in older.Append(version))
        {
            await libraries.StampAsync(file, v, publish: true, ct);
            if (isNew) file.Versions.Add(v);
            else db.FileVersions.Add(v);
        }
        if (isNew) db.Files.Add(file);
        await db.SaveChangesAsync(ct);
        if (isNew) await libraries.ApplyDefaultsAsync(file, ct);
        await libraries.PruneAsync(file, ct);
        if (e.Modified is { } modified) await FileDates.KeepAsync(db, file.Id, version.Id, modified, now, isNew, ct, e.Created);
        await quota.AddUsageAsync(workspace.Id, stored.SizeBytes + older.Sum(v => v.SizeBytes), ct);
        stats.Versions += older.Count;
        jobs.EnqueueFileProcessing(file.Id, version.Id);

        var mismatch = e.Hash is not null && !string.Equals(hash, e.Hash, StringComparison.OrdinalIgnoreCase);
        if (changed) { stats.Renamed++; problem($"Đổi tên: {path} → {file.Name}"); }
        if (isNew) stats.Files++;
        else stats.Updated++;
        stats.Bytes += stored.SizeBytes;
        if (mismatch)
        {
            stats.Failed++;
            problem($"Nội dung khác nguồn sau hai lần tải: {path}");
        }
        await RecordAsync(map, known, e, path, file.Id, stored.SizeBytes, mismatch ? "failed" : changed ? "renamed" : "done",
            mismatch ? "Nội dung khác nguồn sau hai lần tải." : changed ? file.Name : null, ct);
    }

    /// <summary>The versions before the current one, oldest first; one that cannot be had is reported and left out.</summary>
    private async Task<List<FileVersion>> OlderAsync(CloudDrive drive, CloudEntry e, Guid fileId, Guid workspace, string path, Action<string> problem, CancellationToken ct)
    {
        var older = new List<FileVersion>();
        try
        {
            var listed = await _reader.VersionsAsync(drive, e, _options.Versions, ct);
            // Some services may count the current one among them.
            foreach (var v in listed.SkipWhile(v => v.Hash is not null && string.Equals(v.Hash, e.Hash, StringComparison.OrdinalIgnoreCase)).Reverse())
            {
                await quota.EnsureAvailableAsync(workspace, older.Sum(o => o.SizeBytes) + (v.Size ?? 0), ct);
                var entry = e with { Version = v.Id, Size = v.Size, Hash = v.Hash };
                var (stored, hash) = await DownloadAsync(drive, entry, ct);
                if (v.Hash is not null && !string.Equals(hash, v.Hash, StringComparison.OrdinalIgnoreCase))
                {
                    if (!await db.FileVersions.AnyAsync(x => x.StorageKey == stored.StorageKey, ct)) await content.DeleteAsync(stored.StorageKey, ct);
                    problem($"Một phiên bản cũ của {path} khác nguồn nên không được chuyển.");
                    continue;
                }
                older.Add(new FileVersion
                {
                    FileId = fileId, StorageKey = stored.StorageKey, SizeBytes = stored.SizeBytes, Checksum = stored.Sha256, CreatedBy = _m.CreatedBy,
                    CreatedAt = v.Modified ?? e.Modified ?? clock.GetUtcNow().UtcDateTime, ChangeNote = $"Phiên bản cũ từ {ProviderName}", IsEncrypted = stored.IsEncrypted, WrappedKey = stored.WrappedKey,
                });
            }
        }
        catch (Exception x) when (x is CloudStorageException or IOException or HttpRequestException or AppException)
        {
            // The file itself matters more than its history.
            problem($"Không chuyển hết phiên bản cũ của {path}: {x.Message}");
        }
        return older;
    }

    private string ProviderName => _reader.Hash switch { CloudHashKind.Md5 => "Google Drive", CloudHashKind.Sha1 => "Box", _ => "Dropbox" };

    /// <summary>Into BlueDrive's store like an upload; a content whose hash differs from the source's is fetched once more.</summary>
    private async Task<(StoredContent Stored, string Hash)> DownloadAsync(CloudDrive drive, CloudEntry e, CancellationToken ct)
    {
        for (var attempt = 1; ; attempt++)
        {
            await using var stream = new CloudDownload(_reader, drive, e);
            var stored = await content.SaveAsync(stream, "files", ct);
            var hash = stream.Hash;
            if (e.Hash is null || string.Equals(hash, e.Hash, StringComparison.OrdinalIgnoreCase) || attempt == 2) return (stored, hash);
            if (!await db.FileVersions.AnyAsync(v => v.StorageKey == stored.StorageKey, ct)) await content.DeleteAsync(stored.StorageKey, ct);
        }
    }

    private async Task RecordAsync(CloudMapping map, Dictionary<string, CloudMigrationItem> known, CloudEntry e, string path, Guid? target, long size, string status, string? note, CancellationToken ct)
    {
        if (!known.TryGetValue(e.Id, out var row))
        {
            row = new CloudMigrationItem { MigrationId = _m.Id, Source = map.Source, SourceKey = e.Id };
            db.CloudMigrationItems.Add(row);
            known[e.Id] = row;
        }
        else db.CloudMigrationItems.Update(row);
        row.Kind = e.IsFolder ? "folder" : "file";
        row.Path = path.Length > 2000 ? path[..2000] : path;
        // Made anew: its sharing is given anew.
        if (row.TargetId != target) row.Unshared = null;
        row.TargetId = target;
        row.Tag = status is "failed" ? null : e.Tag;
        row.Size = size;
        row.Status = status;
        row.Note = note is { Length: > 1000 } ? note[..1000] : note;
        row.UpdatedAt = clock.GetUtcNow().UtcDateTime;
        await db.SaveChangesAsync(ct);
        Forget();
    }

    /// <summary>Only the migration stays tracked: with every file moved still tracked, each save would get slower than the last.</summary>
    private void Forget()
    {
        foreach (var entry in db.ChangeTracker.Entries().Where(t => t.Entity is not CloudMigration).ToList()) entry.State = EntityState.Detached;
    }
}
