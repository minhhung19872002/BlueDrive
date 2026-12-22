using BlueDrive.Application.Abstractions;
using BlueDrive.Application.Common;
using BlueDrive.Application.Features.Access;
using BlueDrive.Application.Features.Office;
using BlueDrive.Application.Security;
using BlueDrive.Application.Settings;
using BlueDrive.Domain.Entities;
using BlueDrive.Domain.Enums;
using BlueDrive.Domain.Permissions;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace BlueDrive.Application.Features.Storage;

// OD-098, SP-271: a drive (or the library of a Space) as it was at a moment of the last 30 days. The change journal says what changed since:
// the "previous" columns of an item's first change after the moment are the item at that moment. Nothing is lost by a restore: what was added
// since goes to the trash, an earlier content becomes a new version — so a restore can itself be undone by restoring to a later moment.

public sealed record RestoreDayDto(DateOnly Day, int Changes);

/// <param name="Op">create, update_content, rename, move, delete, restore.</param>
public sealed record RestoreChangeDto(long Seq, ChangeOp Op, ChangeItemType ItemType, string? Name, string? PreviousName, string? By, DateTime OccurredAt);

public sealed record RestoreChangesDto(IReadOnlyList<RestoreChangeDto> Items, long? NextBefore);

/// <param name="Unavailable">Deleted for good since, or in the second stage of the trash.</param>
public sealed record RestorePreviewDto(int ToTrash, int FromTrash, int Moved, int Renamed, int Content, int Unavailable);

/// <param name="More">The time of one request is up: the client calls again with the same moment for the rest.</param>
/// <param name="Failed">Items that stay as they are (checked out by someone else, no right on them…).</param>
public sealed record RestoreRunDto(int Done, bool More, int Failed, IReadOnlyList<string> FailedNames);

/// <param name="OffsetMinutes">The viewer's clock ahead of UTC, to count by their own days.</param>
public sealed record RestoreDaysQuery(Guid WorkspaceId, int OffsetMinutes = 0) : IRequest<IReadOnlyList<RestoreDayDto>>;

public sealed record RestoreChangesQuery(Guid WorkspaceId, long? Before = null) : IRequest<RestoreChangesDto>;

public sealed record RestorePreviewQuery(Guid WorkspaceId, DateTime At) : IRequest<RestorePreviewDto>;

public sealed record RestoreToPointCommand(Guid WorkspaceId, DateTime At) : IRequest<RestoreRunDto>;

public sealed class PointInTimeRestoreHandlers(IAppDbContext db, ICurrentUser me, IItemPermissionService engine, IResourceAuthorizationService auth, AccessFilter filter,
    ISettingsService settings, ISender mediator, IAuditLogger audit, TimeProvider clock)
    : IRequestHandler<RestoreDaysQuery, IReadOnlyList<RestoreDayDto>>, IRequestHandler<RestoreChangesQuery, RestoreChangesDto>,
      IRequestHandler<RestorePreviewQuery, RestorePreviewDto>, IRequestHandler<RestoreToPointCommand, RestoreRunDto>
{
    public const int MaxDays = 30;
    private const int ChangePage = 100;
    private const int MaxFailedNames = 20;
    private static readonly TimeSpan Budget = TimeSpan.FromSeconds(8);
    private static readonly ChangeOp[] Ops = [ChangeOp.Create, ChangeOp.UpdateContent, ChangeOp.Rename, ChangeOp.Move, ChangeOp.Delete, ChangeOp.Restore];

    // ---------- what changed ----------

    public async Task<IReadOnlyList<RestoreDayDto>> Handle(RestoreDaysQuery q, CancellationToken ct)
    {
        await EnsureMayRestoreAsync(q.WorkspaceId, ct);
        var offset = Math.Clamp(q.OffsetMinutes, -14 * 60, 14 * 60);
        var since = await OldestAsync(ct);
        var rows = await Changes(q.WorkspaceId).Where(c => c.OccurredAt > since).GroupBy(c => c.OccurredAt.AddMinutes(offset).Date)
            .Select(g => new { Day = g.Key, Count = g.Count() }).ToListAsync(ct);
        return rows.OrderBy(r => r.Day).Select(r => new RestoreDayDto(DateOnly.FromDateTime(r.Day), r.Count)).ToList();
    }

    public async Task<RestoreChangesDto> Handle(RestoreChangesQuery q, CancellationToken ct)
    {
        await EnsureMayRestoreAsync(q.WorkspaceId, ct);
        var since = await OldestAsync(ct);
        var rows = await Changes(q.WorkspaceId).Where(c => c.OccurredAt > since && (q.Before == null || c.Seq < q.Before)).OrderByDescending(c => c.Seq).Take(ChangePage)
            .Select(c => new { c.Seq, c.Op, c.ItemType, c.ItemId, c.Name, c.PreviousName, By = db.Users.Where(u => u.Id == c.ModifiedBy).Select(u => u.FullName).FirstOrDefault(), c.OccurredAt })
            .ToListAsync(ct);
        // An item kept from who manages the Space (its own permissions) does not show its name here either.
        var ids = rows.Select(r => r.ItemId).Distinct().ToList();
        var live = await db.Securables.Where(s => ids.Contains(s.Id) && !s.IsDeleted).Select(s => s.Id).ToListAsync(ct);
        var seen = await filter.WhereVisible(db.Securables.Where(s => ids.Contains(s.Id)), await filter.ForAsync(me.RequireUserId(), ct)).Select(s => s.Id).ToListAsync(ct);
        var hidden = live.Except(seen).ToHashSet();
        return new RestoreChangesDto(rows.Where(r => !hidden.Contains(r.ItemId))
            .Select(r => new RestoreChangeDto(r.Seq, r.Op, r.ItemType, r.Name, r.PreviousName, r.By, r.OccurredAt)).ToList(), rows.Count == ChangePage ? rows[^1].Seq : null);
    }

    public async Task<RestorePreviewDto> Handle(RestorePreviewQuery q, CancellationToken ct)
    {
        await EnsureMayRestoreAsync(q.WorkspaceId, ct);
        var targets = await TargetsAsync(q.WorkspaceId, await PointAsync(q.At, ct), ct);
        var now = await CurrentAsync(q.WorkspaceId, targets, ct);
        var contents = await ContentsAsync(targets, now, q.At, ct);
        int Count(Func<Target, Item, bool> test) => targets.Count(t => now.TryGetValue(t.Id, out var i) && test(t, i));
        return new RestorePreviewDto(
            Count((t, i) => !i.IsDeleted && (!t.Existed || t.Deleted)),
            Count((t, i) => t.Alive && i.InTrash),
            Count((t, i) => t.Alive && t.PlaceKnown && !i.Unavailable && i.ParentId != t.ParentId),
            Count((t, i) => t.Alive && t.PlaceKnown && !i.Unavailable && i.Name != t.Name),
            contents.Count(c => now[c.Key] is { Unavailable: false }),
            targets.Count(t => t.Alive && (!now.TryGetValue(t.Id, out var i) || i.Unavailable)));
    }

    // ---------- the restore ----------

    public async Task<RestoreRunDto> Handle(RestoreToPointCommand cmd, CancellationToken ct)
    {
        var uid = me.RequireUserId();
        var ws = cmd.WorkspaceId;
        await EnsureMayRestoreAsync(ws, ct);
        // Refused as a whole when the Space is locked or archived.
        await auth.EnsureCanUploadAsync(uid, ws, null, ct);
        var at = await PointAsync(cmd.At, ct);
        var targets = await TargetsAsync(ws, at, ct);
        var fresh = targets.Where(t => !t.Existed).Select(t => t.Id).ToHashSet();
        var started = clock.GetTimestamp();
        var done = 0;
        var failed = new HashSet<Guid>();
        var failedNames = new List<string>();
        bool TimeUp() => clock.GetElapsedTime(started) > Budget;

        // One change at a time through the same commands as by hand (rights, quotas, trash, audit, sync); one that is refused does not stop the rest.
        async Task<bool> TryAsync(Item item, Func<Task<bool>> change)
        {
            if (failed.Contains(item.Id)) return false;
            try
            {
                if (!await change()) return false;
                done++;
                return true;
            }
            catch (AppException e)
            {
                db.ChangeTracker.Clear();
                failed.Add(item.Id);
                if (e is not NotFoundException && failedNames.Count < MaxFailedNames) failedNames.Add(item.Name);
                return false;
            }
        }
        async Task<bool> RunAsync(IEnumerable<Item> items, Func<Item, Task<bool>> change)
        {
            foreach (var i in items)
            {
                if (TimeUp()) return false;
                await TryAsync(i, () => change(i));
            }
            return true;
        }
        ItemRef Ref(Item i) => new(i.IsFile ? "file" : "folder", i.Id);
        async Task<bool> TrashAsync(Item i) => await mediator.Send(new DeleteItemsCommand([Ref(i)]), ct) > 0;
        Task<Dictionary<Guid, Item>> NowAsync() => CurrentAsync(ws, targets, ct);
        List<(Target T, Item I)> Pick(Dictionary<Guid, Item> now, Func<Target, Item, bool> test)
            => targets.Where(t => now.TryGetValue(t.Id, out var i) && test(t, i)).Select(t => (t, now[t.Id])).ToList();

        async Task<bool> AllAsync()
        {
            // Files added since: first, so that their names are free again.
            var now = await NowAsync();
            if (!await RunAsync(Pick(now, (t, i) => !t.Existed && i.IsFile && !i.IsDeleted).Select(x => x.I), TrashAsync)) return false;

            // Out of the trash, from the top down: a folder brings back what was deleted with it.
            var trashed = Pick(now, (t, i) => t.Alive && i.InTrash).Select(x => x.I).OrderBy(i => i.IsFile).ThenBy(i => i.TrashDepth);
            if (!await RunAsync(trashed, async i => await mediator.Send(new RestoreItemsCommand([Ref(i)]), ct) > 0)) return false;

            // Back to their folders. A folder may have to wait for another one (two folders put into each other): again while something moves,
            // then one of them goes through the root.
            for (var viaRoot = false; ; )
            {
                now = await NowAsync();
                var misplaced = Pick(now, (t, i) => t.Alive && t.PlaceKnown && !i.IsDeleted && i.ParentId != t.ParentId && !failed.Contains(t.Id));
                if (misplaced.Count == 0) break;
                var paths = await db.Folders.Where(f => f.WorkspaceId == ws && !f.IsDeleted).Select(f => new { f.Id, f.Path }).ToDictionaryAsync(f => f.Id, f => f.Path, ct);
                var moved = 0;
                foreach (var (t, i) in misplaced)
                {
                    if (TimeUp()) return false;
                    if (t.ParentId is { } p && !paths.ContainsKey(p)) { failed.Add(t.Id); if (failedNames.Count < MaxFailedNames) failedNames.Add(i.Name); continue; }
                    var inside = !t.IsFile && t.ParentId is { } q && await db.Folders.AnyAsync(f => f.Id == q && f.Path.Contains(t.Id.ToString()), ct);
                    if (inside && !viaRoot) continue;
                    if (await TryAsync(i, async () => await mediator.Send(new MoveItemsCommand([Ref(i)], ws, inside ? null : t.ParentId), ct) > 0)) moved++;
                    if (inside) break;
                }
                if (moved == 0 && viaRoot) break;
                viaRoot = moved == 0;
            }

            // Folders added since, unless they now hold something that is older.
            now = await NowAsync();
            foreach (var (_, i) in Pick(now, (t, i) => !t.Existed && !i.IsFile && !i.IsDeleted).OrderBy(x => x.I.Path!.Length))
            {
                if (TimeUp()) return false;
                if (!await db.Folders.AnyAsync(f => f.Id == i.Id && !f.IsDeleted, ct)) continue;
                var inside = await db.Folders.Where(f => f.Path.StartsWith(i.Path!) && !f.IsDeleted).Select(f => f.Id)
                    .Concat(db.Files.Where(f => f.Folder != null && f.Folder.Path.StartsWith(i.Path!) && !f.IsDeleted).Select(f => f.Id)).ToListAsync(ct);
                if (inside.All(fresh.Contains)) await TryAsync(i, () => TrashAsync(i));
            }

            // What was in the trash at that moment.
            now = await NowAsync();
            if (!await RunAsync(Pick(now, (t, i) => t is { Existed: true, Deleted: true } && !i.IsDeleted).Select(x => x.I), TrashAsync)) return false;

            // Names. Two items may have swapped theirs: again while a name gets free, then one of them steps aside.
            for (var aside = false; ; )
            {
                now = await NowAsync();
                var renamed = Pick(now, (t, i) => t.Alive && t.PlaceKnown && !i.IsDeleted && i.ParentId == t.ParentId && i.Name != t.Name && !failed.Contains(t.Id));
                if (renamed.Count == 0) break;
                var waiting = renamed.Select(x => x.T.Id).ToHashSet();
                var changed = 0;
                foreach (var (t, i) in renamed)
                {
                    if (TimeUp()) return false;
                    var lower = t.Name!.ToLowerInvariant();
                    var holder = i.IsFile
                        ? await db.Files.Where(f => f.WorkspaceId == ws && f.FolderId == t.ParentId && !f.IsDeleted && f.Id != t.Id && f.Name.ToLower() == lower).Select(f => (Guid?)f.Id).FirstOrDefaultAsync(ct)
                        : await db.Folders.Where(f => f.WorkspaceId == ws && f.ParentId == t.ParentId && !f.IsDeleted && f.Id != t.Id && f.Name.ToLower() == lower).Select(f => (Guid?)f.Id).FirstOrDefaultAsync(ct);
                    if (holder is { } h)
                    {
                        // The name belongs to an item that keeps it: this one stays as it is called now.
                        if (!waiting.Contains(h)) { failed.Add(t.Id); if (failedNames.Count < MaxFailedNames) failedNames.Add(i.Name); continue; }
                        if (!aside) continue;
                    }
                    if (await TryAsync(i, () => RenameAsync(uid, i, holder is null ? t.Name! : $"{t.Id:N}{Path.GetExtension(t.Name)}", ct))) changed++;
                    if (holder is not null) break;
                }
                if (changed == 0 && aside) break;
                aside = changed == 0;
            }

            // Contents: the version of that moment becomes the newest one.
            now = await NowAsync();
            var contents = await ContentsAsync(targets, now, at, ct);
            return await RunAsync(contents.Keys.Select(id => now[id]).Where(i => !i.IsDeleted), async i =>
            {
                await mediator.Send(new RestoreVersionCommand(i.Id, contents[i.Id]), ct);
                return true;
            });
        }

        var finished = await AllAsync();
        if (done > 0)
            await audit.LogAsync(new AuditEntry(AuditAction.Restore, ResourceType.Workspace, ws, await db.Workspaces.Where(w => w.Id == ws).Select(w => w.Name).FirstAsync(ct), ws,
                new { pointInTime = at, changes = done, failed = failed.Count }), ct);
        return new RestoreRunDto(done, !finished, failed.Count, failedNames);
    }

    private async Task<bool> RenameAsync(Guid uid, Item i, string name, CancellationToken ct)
    {
        await auth.EnsureAsync(uid, i.IsFile ? ResourceType.File : ResourceType.Folder, i.Id, AccessLevel.Edit, ct);
        Guid ws;
        if (i.IsFile)
        {
            var f = await db.Files.FirstAsync(x => x.Id == i.Id, ct);
            f.Name = name;
            ws = f.WorkspaceId;
        }
        else
        {
            var f = await db.Folders.FirstAsync(x => x.Id == i.Id, ct);
            f.Name = name;
            ws = f.WorkspaceId;
        }
        await db.SaveChangesAsync(ct);
        await audit.LogAsync(new AuditEntry(AuditAction.Rename, i.IsFile ? ResourceType.File : ResourceType.Folder, i.Id, name, ws, new { from = i.Name, to = name }), ct);
        return true;
    }

    // ---------- the moment ----------

    /// <summary>The owner of a drive; in a Space, who manages it.</summary>
    private async Task EnsureMayRestoreAsync(Guid workspaceId, CancellationToken ct)
    {
        var uid = me.RequireUserId();
        var ws = await db.Workspaces.AsNoTracking().Where(w => w.Id == workspaceId).Select(w => new { w.Type, w.OwnerId }).FirstOrDefaultAsync(ct);
        if (ws?.Type == WorkspaceType.Personal && ws.OwnerId == uid) return;
        var rights = ws is null || ws.Type == WorkspaceType.Personal ? AccessRight.None : await engine.GetEffectiveAsync(uid, workspaceId, ct);
        if (rights == AccessRight.None) throw new NotFoundException("Không tìm thấy nhóm tài nguyên.");
        if (!AccessRights.Has(rights, AccessRight.ManageSpace)) throw new ForbiddenException("Chỉ Quản lý Space khôi phục được cả thư viện về thời điểm trước.");
    }

    private async Task<DateTime> OldestAsync(CancellationToken ct)
    {
        var journal = await settings.GetAsync(SettingKeys.SyncJournalRetentionDays, 90, ct);
        return clock.GetUtcNow().UtcDateTime.AddDays(-(journal <= 0 ? MaxDays : Math.Min(MaxDays, journal)));
    }

    private async Task<DateTime> PointAsync(DateTime at, CancellationToken ct)
    {
        // A minute's grace: the page offers "30 days ago" and asks a little later.
        if (at < (await OldestAsync(ct)).AddMinutes(-1) || at >= clock.GetUtcNow().UtcDateTime) throw new AppException("Chỉ khôi phục được về một thời điểm trong 30 ngày qua.");
        return at;
    }

    private IQueryable<ChangeJournalEntry> Changes(Guid ws) => db.ChangeJournal.AsNoTracking()
        .Where(c => c.WorkspaceId == ws && c.ItemType != ChangeItemType.Workspace && Ops.Contains(c.Op));

    /// <summary>An item as it was at the moment.</summary>
    private sealed record Target(Guid Id, bool IsFile, bool Existed, bool Deleted, bool PlaceKnown, string? Name, Guid? ParentId, Guid? VersionId)
    {
        public bool Alive => Existed && !Deleted;
    }

    /// <summary>An item as it is now.</summary>
    private sealed record Item(Guid Id, bool IsFile, string Name, Guid? ParentId, string? Path, bool IsDeleted, bool IsTrashRoot, bool SecondStage, string? OriginalPath, Guid? VersionId)
    {
        public bool InTrash => IsDeleted && IsTrashRoot && !SecondStage;
        public bool Unavailable => IsDeleted && SecondStage;
        public int TrashDepth => string.IsNullOrEmpty(OriginalPath) ? 0 : OriginalPath.Count(c => c == '/') + 1;
    }

    private async Task<List<Target>> TargetsAsync(Guid ws, DateTime at, CancellationToken ct)
    {
        var rows = await Changes(ws).Where(c => c.OccurredAt > at).OrderBy(c => c.Seq)
            .Select(c => new { c.Seq, c.ItemId, c.ItemType, c.Op, c.PreviousWorkspaceId, c.PreviousName, c.PreviousParentId, c.PreviousVersionId }).ToListAsync(ct);
        // Moved in from elsewhere since: not this drive's to put back, it stays.
        var first = rows.DistinctBy(r => r.ItemId).Where(r => r.PreviousWorkspaceId is null || r.PreviousWorkspaceId == ws).ToList();
        // Changes recorded before the journal kept the previous state: the item's change before that one says how it was.
        var old = first.Where(r => r.Op != ChangeOp.Create && r.PreviousName is null).Select(r => r.ItemId).ToList();
        var earlier = old.Count == 0 ? [] : (await Changes(ws).Where(c => old.Contains(c.ItemId) && c.OccurredAt <= at).OrderByDescending(c => c.Seq)
            .Select(c => new { c.ItemId, c.Name, c.ParentId, c.VersionId }).ToListAsync(ct)).DistinctBy(c => c.ItemId).ToDictionary(c => c.ItemId);
        return first.Select(r =>
        {
            var file = r.ItemType == ChangeItemType.File;
            if (r.Op == ChangeOp.Create) return new Target(r.ItemId, file, false, false, false, null, null, null);
            var deleted = r.Op == ChangeOp.Restore;
            if (r.PreviousName is not null) return new Target(r.ItemId, file, true, deleted, true, r.PreviousName, r.PreviousParentId, r.PreviousVersionId);
            return earlier.TryGetValue(r.ItemId, out var e) && e.Name is not null
                ? new Target(r.ItemId, file, true, deleted, true, e.Name, e.ParentId, e.VersionId)
                : new Target(r.ItemId, file, true, deleted, false, null, null, null);
        }).ToList();
    }

    /// <summary>The items still in the drive; what was moved elsewhere since stays there and is not in the answer.</summary>
    private async Task<Dictionary<Guid, Item>> CurrentAsync(Guid ws, List<Target> targets, CancellationToken ct)
    {
        var result = new Dictionary<Guid, Item>();
        foreach (var ids in targets.Select(t => t.Id).Chunk(5000))
        {
            foreach (var f in await db.Files.AsNoTracking().Where(f => ids.Contains(f.Id) && f.WorkspaceId == ws && f.PreservedAt == null)
                         .Select(f => new Item(f.Id, true, f.Name, f.FolderId, null, f.IsDeleted, f.IsTrashRoot, f.SecondStageAt != null, f.OriginalPath, f.CurrentVersionId)).ToListAsync(ct))
                result[f.Id] = f;
            foreach (var f in await db.Folders.AsNoTracking().Where(f => ids.Contains(f.Id) && f.WorkspaceId == ws && f.PreservedAt == null)
                         .Select(f => new Item(f.Id, false, f.Name, f.ParentId, f.Path, f.IsDeleted, f.IsTrashRoot, f.SecondStageAt != null, f.OriginalPath, null)).ToListAsync(ct))
                result[f.Id] = f;
        }
        return result;
    }

    /// <summary>Files whose content differs from that of the moment, with the version to bring back (a restored version is a new one with the same stored content).</summary>
    private async Task<Dictionary<Guid, Guid>> ContentsAsync(List<Target> targets, Dictionary<Guid, Item> now, DateTime at, CancellationToken ct)
    {
        var result = new Dictionary<Guid, Guid>();
        foreach (var chunk in targets.Where(t => t.IsFile && t.Alive && now.ContainsKey(t.Id)).Chunk(5000))
        {
            var ids = chunk.Select(t => t.Id).ToList();
            var versions = (await db.FileVersions.AsNoTracking().Where(v => ids.Contains(v.FileId)).Select(v => new { v.Id, v.FileId, v.VersionNo, v.StorageKey, v.CreatedAt }).ToListAsync(ct)).ToLookup(v => v.FileId);
            foreach (var t in chunk)
            {
                var current = versions[t.Id].FirstOrDefault(v => v.Id == now[t.Id].VersionId);
                var wanted = versions[t.Id].FirstOrDefault(v => v.Id == t.VersionId)
                    ?? versions[t.Id].Where(v => v.CreatedAt <= at).MaxBy(v => v.VersionNo);
                if (wanted is not null && current is not null && wanted.StorageKey != current.StorageKey) result[t.Id] = wanted.Id;
            }
        }
        return result;
    }
}
