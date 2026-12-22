using System.Text.Json;
using BlueDrive.Application.Abstractions;
using BlueDrive.Application.Common;
using BlueDrive.Application.Features.Access;
using BlueDrive.Application.Features.Office;
using BlueDrive.Application.Features.Storage;
using BlueDrive.Application.Security;
using BlueDrive.Domain.Entities;
using BlueDrive.Domain.Enums;
using BlueDrive.Domain.Permissions;
using FluentValidation;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace BlueDrive.Application.Features.Libraries;

// SP-172: a document set is a folder handled as one piece of work — a description, column values shared by all its files, versions of the
// whole set.

public sealed record DocumentSetColumnDto(LibraryColumnDto Column, bool Shared, JsonElement? Value);

public sealed record DocumentSetVersionDto(Guid Id, int Number, string? Comment, DateTime CreatedAt, string? CreatedByName, int FileCount);

public sealed record DocumentSetDto(Guid Id, string Name, string? Description, bool CanEdit, IReadOnlyList<DocumentSetColumnDto> Columns, IReadOnlyList<DocumentSetVersionDto> Versions);

/// <param name="State">same, changed (a newer version since), gone (deleted or moved out).</param>
public sealed record DocumentSetFileDto(Guid FileId, string Name, string Path, string State);

public sealed record DocumentSetRestoreDto(int Restored, IReadOnlyList<string> Skipped);

/// <summary>A file in a captured version of a set.</summary>
public sealed record CapturedFile(Guid Id, Guid VersionId, string Name, string Path);

public sealed record GetDocumentSetQuery(Guid FolderId) : IRequest<DocumentSetDto>;

public sealed record CreateDocumentSetCommand(Guid WorkspaceId, Guid? ParentId, string Name, string? Description) : IRequest<DriveItemDto>;

/// <summary>Saves the description and the shared columns with their values (key → JSON); a plain folder becomes a set.</summary>
public sealed record SaveDocumentSetCommand(Guid FolderId, string? Description, IReadOnlyDictionary<string, JsonElement>? Shared) : IRequest<Unit>;

/// <summary>Back to a plain folder: the files keep their values, the versions of the set go.</summary>
public sealed record RemoveDocumentSetCommand(Guid FolderId) : IRequest<Unit>;

public sealed record CaptureDocumentSetCommand(Guid FolderId, string? Comment) : IRequest<int>;

public sealed record GetDocumentSetVersionQuery(Guid FolderId, Guid VersionId) : IRequest<IReadOnlyList<DocumentSetFileDto>>;

public sealed record RestoreDocumentSetCommand(Guid FolderId, Guid VersionId) : IRequest<DocumentSetRestoreDto>;

public sealed class CreateDocumentSetValidator : AbstractValidator<CreateDocumentSetCommand>
{
    public CreateDocumentSetValidator()
    {
        RuleFor(x => x.Name).ValidItemName();
        RuleFor(x => x.Description).MaximumLength(DocumentSets.MaxDescription).WithMessage("Mô tả tối đa 2000 ký tự.");
    }
}

public sealed class SaveDocumentSetValidator : AbstractValidator<SaveDocumentSetCommand>
{
    public SaveDocumentSetValidator() => RuleFor(x => x.Description).MaximumLength(DocumentSets.MaxDescription).WithMessage("Mô tả tối đa 2000 ký tự.");
}

public sealed class CaptureDocumentSetValidator : AbstractValidator<CaptureDocumentSetCommand>
{
    public CaptureDocumentSetValidator() => RuleFor(x => x.Comment).MaximumLength(500).WithMessage("Ghi chú tối đa 500 ký tự.");
}

/// <summary>What the sets give their files; used wherever a file comes to a place or its values change.</summary>
public sealed class DocumentSets(IAppDbContext db)
{
    public const int MaxDescription = 2000;

    /// <summary>The set a folder is in (or is), null when none.</summary>
    public async Task<Guid?> SetOfAsync(Guid? folderId, CancellationToken ct)
    {
        if (folderId is not { } id) return null;
        var path = await db.Folders.AsNoTracking().Where(f => f.Id == id).Select(f => f.Path).FirstOrDefaultAsync(ct);
        if (path is null) return null;
        var chain = LegacyResourceAuthorizationService.PathIds(path);
        return await db.Folders.AsNoTracking().Where(f => chain.Contains(f.Id) && f.IsDocumentSet).OrderByDescending(f => f.Path.Length).Select(f => (Guid?)f.Id).FirstOrDefaultAsync(ct);
    }

    /// <summary>Columns whose value is the set's, not the file's.</summary>
    public async Task<HashSet<Guid>> SharedColumnsAsync(Guid? folderId, CancellationToken ct) =>
        await SetOfAsync(folderId, ct) is { } set ? (await db.DocumentSetValues.AsNoTracking().Where(v => v.FolderId == set).Select(v => v.ColumnId).ToListAsync(ct)).ToHashSet() : [];

    /// <summary>Gives a file that came to a folder the values of the set it is now in.</summary>
    public async Task ApplyToFileAsync(Guid fileId, Guid? folderId, CancellationToken ct)
    {
        if (await SetOfAsync(folderId, ct) is { } set) await PushAsync(set, db.Files.Where(f => f.Id == fileId), ct);
    }

    /// <summary>The same for a folder that came to a place, with all it contains.</summary>
    public async Task ApplyToFolderAsync(Folder folder, CancellationToken ct)
    {
        if (await SetOfAsync(folder.Id, ct) is { } set)
            await PushAsync(set, db.Files.Where(f => f.FolderId != null && db.Folders.Any(d => d.Id == f.FolderId && d.Path.StartsWith(folder.Path))), ct);
    }

    /// <summary>A copied set is a set too, with its description and shared values; its versions stay with the original. Saved by the caller.</summary>
    public async Task CopyAsync(IReadOnlyList<Folder> sources, IReadOnlyDictionary<Guid, Folder> copyOf, CancellationToken ct)
    {
        foreach (var src in sources.Where(s => s.IsDocumentSet && copyOf.ContainsKey(s.Id)))
        {
            var copy = copyOf[src.Id];
            copy.IsDocumentSet = true;
            copy.SetDescription = src.SetDescription;
            db.DocumentSetValues.AddRange((await db.DocumentSetValues.AsNoTracking().Where(v => v.FolderId == src.Id).ToListAsync(ct))
                .Select(v => new DocumentSetValue { FolderId = copy.Id, ColumnId = v.ColumnId, Value = v.Value }));
        }
    }

    /// <summary>Copied files start without values: those of the set they are in, or of the sets copied with them, are given.</summary>
    public async Task ApplyToCopyAsync(Folder root, CancellationToken ct)
    {
        await ApplyToFolderAsync(root, ct);
        foreach (var set in await db.Folders.AsNoTracking().Where(f => f.IsDocumentSet && f.Id != root.Id && f.Path.StartsWith(root.Path)).ToListAsync(ct)) await ApplyToFolderAsync(set, ct);
    }

    /// <summary>A set holds no other set: which values would its files have?</summary>
    public async Task EnsureNoSetInSetAsync(Folder moved, Guid? targetFolderId, CancellationToken ct)
    {
        if (await SetOfAsync(targetFolderId, ct) is not null && await db.Folders.AnyAsync(f => f.IsDocumentSet && !f.IsDeleted && f.Path.StartsWith(moved.Path), ct))
            throw new AppException("Không đặt được bộ tài liệu bên trong một bộ tài liệu khác.");
    }

    /// <summary>The shared values onto files, in bulk: a set may hold thousands of them.</summary>
    public async Task PushAsync(Guid setId, IQueryable<StoredFile> files, CancellationToken ct)
    {
        var shared = await (from v in db.DocumentSetValues.AsNoTracking() where v.FolderId == setId join c in db.LibraryColumns.AsNoTracking() on v.ColumnId equals c.Id select new { v.Value, Column = c }).ToListAsync(ct);
        if (shared.Count == 0) return;
        var ids = await files.Select(f => f.Id).ToListAsync(ct);
        foreach (var s in shared)
        {
            var (json, text, number, date) = Normalize(s.Column, ColumnValues.Parse(s.Value));
            foreach (var part in ids.Chunk(1000))
            {
                if (json == "null")
                {
                    await db.FileColumnValues.Where(v => part.Contains(v.FileId) && v.ColumnId == s.Column.Id).ExecuteDeleteAsync(ct);
                    continue;
                }
                await db.FileColumnValues.Where(v => part.Contains(v.FileId) && v.ColumnId == s.Column.Id).ExecuteUpdateAsync(u => u
                    .SetProperty(v => v.Value, json).SetProperty(v => v.TextValue, text).SetProperty(v => v.NumberValue, number).SetProperty(v => v.DateValue, date), ct);
                var have = (await db.FileColumnValues.Where(v => part.Contains(v.FileId) && v.ColumnId == s.Column.Id).Select(v => v.FileId).ToListAsync(ct)).ToHashSet();
                db.FileColumnValues.AddRange(part.Where(id => !have.Contains(id)).Select(id => new FileColumnValue
                    { FileId = id, ColumnId = s.Column.Id, Value = json, TextValue = text, NumberValue = number, DateValue = date }));
                await db.SaveChangesAsync(ct);
            }
        }
    }

    /// <summary>As the column asks, but an empty value is allowed: it may be filled in later, for the whole set.</summary>
    public static (string Json, string? Text, decimal? Number, DateTime? Date) Normalize(LibraryColumn c, JsonElement? value) => value is { } v
        ? ColumnValues.Normalize(new LibraryColumn { Name = c.Name, Type = c.Type, Choices = c.Choices, Validation = c.Validation, ValidationMessage = c.ValidationMessage, Multi = c.Multi }, v)
        : ("null", null, null, null);
}

public sealed class DocumentSetHandlers(IAppDbContext db, ICurrentUser me, IItemPermissionService engine, Libraries libraries, DocumentSets sets, AccessFilter filter, ISender sender,
    IAuditLogger audit, TimeProvider clock)
    : IRequestHandler<GetDocumentSetQuery, DocumentSetDto>, IRequestHandler<CreateDocumentSetCommand, DriveItemDto>, IRequestHandler<SaveDocumentSetCommand, Unit>,
      IRequestHandler<RemoveDocumentSetCommand, Unit>, IRequestHandler<CaptureDocumentSetCommand, int>,
      IRequestHandler<GetDocumentSetVersionQuery, IReadOnlyList<DocumentSetFileDto>>, IRequestHandler<RestoreDocumentSetCommand, DocumentSetRestoreDto>
{
    private const int MaxFiles = 5000;
    private const int MaxVersions = 500;

    private async Task<Folder> FolderAsync(Guid id, AccessRight right, bool mustBeSet, CancellationToken ct)
    {
        var rights = await engine.DemandAsync(me.RequireUserId(), id, AccessRight.ViewItems, ct);
        var folder = await db.Folders.FirstOrDefaultAsync(f => f.Id == id && !f.IsDeleted, ct) ?? throw new NotFoundException("Không tìm thấy thư mục.");
        if (!rights.Has(right)) throw new ForbiddenException("Bạn không có quyền sửa bộ tài liệu này.");
        if (mustBeSet && !folder.IsDocumentSet) throw new NotFoundException("Thư mục này không phải bộ tài liệu.");
        return folder;
    }

    private IQueryable<StoredFile> FilesOf(Folder set) =>
        db.Files.Where(f => !f.IsDeleted && f.FolderId != null && db.Folders.Any(d => d.Id == f.FolderId && d.Path.StartsWith(set.Path)));

    public async Task<DocumentSetDto> Handle(GetDocumentSetQuery q, CancellationToken ct)
    {
        var folder = await FolderAsync(q.FolderId, AccessRight.ViewItems, false, ct);
        var library = await libraries.ForAsync(folder.WorkspaceId, folder.Id, ct);
        var columns = await db.LibraryColumns.AsNoTracking().Where(c => c.LibraryId == library.Id && !c.Hidden).OrderBy(c => c.SortOrder).ThenBy(c => c.Name).ToListAsync(ct);
        var values = await db.DocumentSetValues.AsNoTracking().Where(v => v.FolderId == folder.Id).ToDictionaryAsync(v => v.ColumnId, v => v.Value, ct);
        var versions = await db.DocumentSetVersions.AsNoTracking().Where(v => v.FolderId == folder.Id).OrderByDescending(v => v.Number)
            .Select(v => new DocumentSetVersionDto(v.Id, v.Number, v.Comment, v.CreatedAt, db.Users.Where(u => u.Id == v.CreatedBy).Select(u => u.FullName).FirstOrDefault(), v.FileCount)).ToListAsync(ct);
        var rights = await engine.GetEffectiveAsync(me.RequireUserId(), folder.Id, ct);
        return new DocumentSetDto(folder.Id, folder.Name, folder.SetDescription, rights.Has(AccessRight.EditItems),
            columns.Select(c => new DocumentSetColumnDto(ColumnValues.ToDto(c), values.ContainsKey(c.Id), ColumnValues.Parse(values.GetValueOrDefault(c.Id)))).ToList(), versions);
    }

    public async Task<DriveItemDto> Handle(CreateDocumentSetCommand cmd, CancellationToken ct)
    {
        if (await sets.SetOfAsync(cmd.ParentId, ct) is not null) throw new AppException("Không đặt được bộ tài liệu bên trong một bộ tài liệu khác.");
        // The same checks as any folder: rights of the place, name taken.
        var item = await sender.Send(new CreateFolderCommand(cmd.WorkspaceId, cmd.ParentId, cmd.Name), ct);
        var folder = await db.Folders.FirstAsync(f => f.Id == item.Id, ct);
        folder.IsDocumentSet = true;
        folder.SetDescription = Clean(cmd.Description);
        await db.SaveChangesAsync(ct);
        return item with { IsDocumentSet = true };
    }

    private static string? Clean(string? s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim();

    public async Task<Unit> Handle(SaveDocumentSetCommand cmd, CancellationToken ct)
    {
        var folder = await FolderAsync(cmd.FolderId, AccessRight.EditItems, false, ct);
        if (!folder.IsDocumentSet)
        {
            if (folder.IsLibrary) throw new AppException("Thư viện không thể là bộ tài liệu.");
            if (await sets.SetOfAsync(folder.Id, ct) is not null || await db.Folders.AnyAsync(f => f.IsDocumentSet && !f.IsDeleted && f.Path.StartsWith(folder.Path), ct))
                throw new AppException("Không đặt được bộ tài liệu bên trong một bộ tài liệu khác.");
        }
        var library = await libraries.ForAsync(folder.WorkspaceId, folder.Id, ct);
        var columns = await db.LibraryColumns.AsNoTracking().Where(c => c.LibraryId == library.Id && !c.Hidden).ToDictionaryAsync(c => c.Key, ct);
        var rows = new List<DocumentSetValue>();
        foreach (var (key, raw) in cmd.Shared ?? new Dictionary<string, JsonElement>())
        {
            if (!columns.TryGetValue(key, out var column)) throw new AppException($"Thư viện không có cột \"{key}\".");
            if (column.Unique) throw new AppException($"Cột \"{column.Name}\" không cho trùng giá trị nên không dùng chung cho cả bộ được.");
            rows.Add(new DocumentSetValue { FolderId = folder.Id, ColumnId = column.Id, Value = DocumentSets.Normalize(column, raw).Json });
        }
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        folder.IsDocumentSet = true;
        folder.SetDescription = Clean(cmd.Description);
        await db.DocumentSetValues.Where(v => v.FolderId == folder.Id).ExecuteDeleteAsync(ct);
        db.DocumentSetValues.AddRange(rows);
        await db.SaveChangesAsync(ct);
        await sets.PushAsync(folder.Id, FilesOf(folder), ct);
        await audit.LogAsync(new AuditEntry(AuditAction.Edit, ResourceType.Folder, folder.Id, folder.Name, folder.WorkspaceId, new { documentSet = true, shared = (cmd.Shared ?? new Dictionary<string, JsonElement>()).Keys }), ct);
        await tx.CommitAsync(ct);
        return Unit.Value;
    }

    public async Task<Unit> Handle(RemoveDocumentSetCommand cmd, CancellationToken ct)
    {
        var folder = await FolderAsync(cmd.FolderId, AccessRight.EditItems, true, ct);
        folder.IsDocumentSet = false;
        folder.SetDescription = null;
        await db.DocumentSetValues.Where(v => v.FolderId == folder.Id).ExecuteDeleteAsync(ct);
        await db.DocumentSetVersions.Where(v => v.FolderId == folder.Id).ExecuteDeleteAsync(ct);
        await db.SaveChangesAsync(ct);
        await audit.LogAsync(new AuditEntry(AuditAction.Edit, ResourceType.Folder, folder.Id, folder.Name, folder.WorkspaceId, new { documentSet = false }), ct);
        return Unit.Value;
    }

    public async Task<int> Handle(CaptureDocumentSetCommand cmd, CancellationToken ct)
    {
        var uid = me.RequireUserId();
        var folder = await FolderAsync(cmd.FolderId, AccessRight.EditItems, true, ct);
        var folders = await db.Folders.AsNoTracking().Where(d => !d.IsDeleted && d.Path.StartsWith(folder.Path)).Select(d => new { d.Id, d.Name, d.Path }).ToListAsync(ct);
        var names = folders.ToDictionary(d => d.Id, d => d.Name);
        // Where each folder is below the set: "Hồ sơ/2026".
        var below = folders.ToDictionary(d => d.Id, d => string.Join('/', LegacyResourceAuthorizationService.PathIds(d.Path[folder.Path.Length..]).Select(i => names.GetValueOrDefault(i, "?"))));
        var files = await FilesOf(folder).AsNoTracking().Where(f => f.CurrentVersionId != null).OrderBy(f => f.Name).Select(f => new { f.Id, Version = f.CurrentVersionId!.Value, f.Name, f.FolderId }).Take(MaxFiles + 1).ToListAsync(ct);
        if (files.Count > MaxFiles) throw new AppException($"Bộ tài liệu có hơn {MaxFiles} tệp, không ghi phiên bản cả bộ được.");
        var captured = files.Select(f => new CapturedFile(f.Id, f.Version, f.Name, below.GetValueOrDefault(f.FolderId!.Value, ""))).ToList();
        var values = await db.DocumentSetValues.AsNoTracking().Where(v => v.FolderId == folder.Id).ToDictionaryAsync(v => v.ColumnId, v => v.Value, ct);
        // Two people at once: the numbers are taken in turn.
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        await db.Database.ExecuteSqlInterpolatedAsync($"SELECT pg_advisory_xact_lock(hashtext({"document-set:" + folder.Id}))", ct);
        if (await db.DocumentSetVersions.CountAsync(v => v.FolderId == folder.Id, ct) >= MaxVersions) throw new AppException($"Bộ tài liệu đã có {MaxVersions} phiên bản.");
        var number = (await db.DocumentSetVersions.Where(v => v.FolderId == folder.Id).MaxAsync(v => (int?)v.Number, ct) ?? 0) + 1;
        db.DocumentSetVersions.Add(new DocumentSetVersion
        {
            FolderId = folder.Id, Number = number, Comment = Clean(cmd.Comment), CreatedBy = uid, CreatedAt = clock.GetUtcNow().UtcDateTime, FileCount = captured.Count,
            Files = JsonSerializer.Serialize(captured), Values = JsonSerializer.Serialize(values),
        });
        await db.SaveChangesAsync(ct);
        await audit.LogAsync(new AuditEntry(AuditAction.Create, ResourceType.Folder, folder.Id, folder.Name, folder.WorkspaceId, new { documentSetVersion = number, files = captured.Count }), ct);
        await tx.CommitAsync(ct);
        return number;
    }

    private async Task<(DocumentSetVersion Version, List<CapturedFile> Files, Dictionary<Guid, bool> Same)> VersionAsync(Folder folder, Guid versionId, CancellationToken ct)
    {
        var version = await db.DocumentSetVersions.AsNoTracking().FirstOrDefaultAsync(v => v.Id == versionId && v.FolderId == folder.Id, ct) ?? throw new NotFoundException("Không tìm thấy phiên bản.");
        var files = JsonSerializer.Deserialize<List<CapturedFile>>(version.Files) ?? [];
        var ids = files.Select(f => f.Id).ToList();
        // What the person may not see is not named, whatever the version holds.
        var viewer = await filter.ForAsync(me.RequireUserId(), ct);
        var visible = (await filter.Files(db.Files.AsNoTracking().Where(f => ids.Contains(f.Id) && !f.IsDeleted), viewer).Select(f => f.Id).ToListAsync(ct)).ToHashSet();
        var here = await FilesOf(folder).AsNoTracking().Where(f => ids.Contains(f.Id)).Select(f => new { f.Id, f.CurrentVersionId }).ToDictionaryAsync(f => f.Id, f => f.CurrentVersionId, ct);
        // The same content is the same version, whatever its number: restoring makes a new version of the old content.
        var wanted = files.Where(f => here.ContainsKey(f.Id)).ToDictionary(f => f.Id, f => f.VersionId);
        var versionIds = wanted.Values.Concat(here.Values.OfType<Guid>()).Distinct().ToList();
        var content = await db.FileVersions.AsNoTracking().Where(v => versionIds.Contains(v.Id)).ToDictionaryAsync(v => v.Id, v => v.StorageKey, ct);
        var same = wanted.ToDictionary(w => w.Key, w => here[w.Key] == w.Value
            || (here[w.Key] is { } current && content.TryGetValue(w.Value, out var old) && content.TryGetValue(current, out var now) && old == now));
        // Gone from the set: whether this person could see it then is no longer known, so only who looks after the set is told.
        var keeper = (await engine.GetEffectiveAsync(me.RequireUserId(), folder.Id, ct)).Has(AccessRight.EditItems);
        return (version, files.Where(f => here.ContainsKey(f.Id) ? visible.Contains(f.Id) : keeper).ToList(), same);
    }

    public async Task<IReadOnlyList<DocumentSetFileDto>> Handle(GetDocumentSetVersionQuery q, CancellationToken ct)
    {
        var folder = await FolderAsync(q.FolderId, AccessRight.ViewItems, true, ct);
        var (_, files, same) = await VersionAsync(folder, q.VersionId, ct);
        return files.Select(f => new DocumentSetFileDto(f.Id, f.Name, f.Path, !same.TryGetValue(f.Id, out var unchanged) ? "gone" : unchanged ? "same" : "changed")).ToList();
    }

    public async Task<DocumentSetRestoreDto> Handle(RestoreDocumentSetCommand cmd, CancellationToken ct)
    {
        var folder = await FolderAsync(cmd.FolderId, AccessRight.EditItems, true, ct);
        var (version, files, same) = await VersionAsync(folder, cmd.VersionId, ct);
        var restored = 0;
        var skipped = new List<string>();
        foreach (var f in files)
        {
            // Deleted or moved since: it stays where it is (the trash gives it back with its versions).
            if (!same.TryGetValue(f.Id, out var unchanged)) { skipped.Add(f.Name); continue; }
            if (unchanged) continue;
            try
            {
                await sender.Send(new RestoreVersionCommand(f.Id, f.VersionId), ct);
                restored++;
            }
            // Checked out by someone, read only for this person, or the version was cleaned up: the others are still restored.
            catch (AppException) { skipped.Add(f.Name); }
        }
        var values = JsonSerializer.Deserialize<Dictionary<Guid, string>>(version.Values) ?? [];
        var keys = values.Keys.ToList();
        var columns = await db.LibraryColumns.AsNoTracking().Where(c => keys.Contains(c.Id)).Select(c => c.Id).ToListAsync(ct);
        await db.DocumentSetValues.Where(v => v.FolderId == folder.Id).ExecuteDeleteAsync(ct);
        db.DocumentSetValues.AddRange(columns.Select(c => new DocumentSetValue { FolderId = folder.Id, ColumnId = c, Value = values[c] }));
        await db.SaveChangesAsync(ct);
        await sets.PushAsync(folder.Id, FilesOf(folder), ct);
        await audit.LogAsync(new AuditEntry(AuditAction.VersionRestore, ResourceType.Folder, folder.Id, folder.Name, folder.WorkspaceId, new { documentSetVersion = version.Number, restored, skipped = skipped.Count }), ct);
        return new DocumentSetRestoreDto(restored, skipped);
    }
}
