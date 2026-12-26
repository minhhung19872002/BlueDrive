using System.Security.Cryptography;
using System.Text.Json;

namespace BlueDrive.Sync.Core;

public sealed class SyncEngineOptions
{
    /// <summary>Shown in conflict copy names ("Bản xung đột - &lt;Họ tên&gt; - &lt;Tên máy&gt; - …").</summary>
    public string UserDisplayName { get; init; } = Tr("Người dùng");
    public string DeviceName { get; init; } = Environment.MachineName;
    /// <summary>Safe mass delete (spec 6.3): ask before deleting more than this many files on the server…</summary>
    public int MassDeleteCount { get; init; } = 100;
    /// <summary>…or more than this share of a root's files (when at least <see cref="MassDeleteMinimum"/> files).</summary>
    public double MassDeleteShare { get; init; } = 0.30;
    public int MassDeleteMinimum { get; init; } = 10;
    /// <summary>Plan / execute rounds per pass; each round re-scans so operations always act on fresh state.</summary>
    public int MaxRounds { get; init; } = 12;
    /// <summary>Converts the local time used in conflict names (tests pass a fixed zone).</summary>
    public TimeZoneInfo TimeZone { get; init; } = TimeZoneInfo.Local;
    /// <summary>Where large files are snapshotted before upload (null = in memory, tests).</summary>
    public string? SnapshotDirectory { get; init; }
    /// <summary>Files up to this size are snapshotted in memory.</summary>
    public long MemorySnapshotLimit { get; init; } = 32L * 1024 * 1024;

    /// <summary>
    /// "Số luồng tải song song" (spec 8.3): full sync mode downloads the content of up to this many files at once before the steps run
    /// (one after the other, as always). 1 = no prefetch (default; the app sets it from Cài đặt → Mạng). The remote store must accept
    /// concurrent downloads (HttpRemoteStore does).
    /// </summary>
    public int ParallelDownloads { get; init; } = 1;

    /// <summary>
    /// A file deleted on this computer is deleted on the server only when a later pass, at least this long after, still sees it deleted
    /// (0 = at once). While the user is deleting many files one by one, an early pass (pushed by the server, or before the file system
    /// events arrived) would otherwise see fewer than 100 deletes and skip the "Xóa cả trên BlueDrive?" question.
    /// </summary>
    public TimeSpan DeleteSettleTime { get; init; } = TimeSpan.Zero;

    /// <summary>Only files up to this size are prefetched (larger ones stream straight into place), at most <see cref="PrefetchBudget"/> per round.</summary>
    public long PrefetchMaxFile { get; init; } = 64L * 1024 * 1024;
    public long PrefetchBudget { get; init; } = 1024L * 1024 * 1024;
}

/// <summary>Write-through stream that hashes what passes (downloads are verified without a second read).</summary>
public sealed class HashingStream(Stream inner) : Stream
{
    private readonly IncrementalHash _sha = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);

    public string Hash() => Convert.ToHexStringLower(_sha.GetCurrentHash());
    public override bool CanRead => false;
    public override bool CanSeek => false;
    public override bool CanWrite => true;
    public override long Length => inner.Length;
    public override long Position { get => inner.Position; set => throw new NotSupportedException(); }
    public override void Flush() => inner.Flush();
    public override Task FlushAsync(CancellationToken ct) => inner.FlushAsync(ct);
    public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
    public override void SetLength(long value) => throw new NotSupportedException();

    public override void Write(byte[] buffer, int offset, int count)
    {
        _sha.AppendData(buffer, offset, count);
        inner.Write(buffer, offset, count);
    }

    public override async ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken ct = default)
    {
        _sha.AppendData(buffer.Span);
        await inner.WriteAsync(buffer, ct);
    }

    public override Task WriteAsync(byte[] buffer, int offset, int count, CancellationToken ct) => WriteAsync(buffer.AsMemory(offset, count), ct).AsTask();

    protected override void Dispose(bool disposing)
    {
        if (disposing) _sha.Dispose(); // the destination belongs to the caller
        base.Dispose(disposing);
    }
}

public sealed record SyncPassResult(int Operations, int MassDeletePending, IReadOnlyList<string> Errors)
{
    /// <summary>Local deletions seen for the first time this pass and not sent yet (<see cref="SyncEngineOptions.DeleteSettleTime"/>): run again soon.</summary>
    public bool DeletesDeferred { get; init; }

    /// <summary>A newer server copy waits for a file a program holds open (<see cref="ILocalFileSystem.IsOpenForWriting"/>): run again soon.</summary>
    public bool WaitingForOpenFiles { get; init; }
}

/// <summary>
/// Two-way sync of one account: remote tree (snapshot + change feed) × local tree (scan) × base (SQLite), reconciled item by item with
/// <see cref="Reconciler"/>. Every operation re-checks its preconditions right before running and records the new base in the same
/// step, so the engine can be killed at any point: the next pass sees either the old or the new state and converges without loss.
/// </summary>
public sealed class SyncEngine(
    SyncStateDb state, IRemoteStore remote, ILocalFileSystem fs, IClock clock, SyncEngineOptions? options = null, IPlaceholderProvider? placeholders = null)
{
    private const string CursorKey = "cursor";

    /// <summary>The next pass lists every root again (as after a 410) and reconciles: nothing is deleted locally before it is done.</summary>
    public void RequestFullSnapshot() => state.SetAccount(CursorKey, null);
    private const string RevokedKey = "revoked";
    private const string RestoreKey = "restore_local_deletions";

    /// <summary>
    /// Items missing locally were not deleted by the user (the OS removed the placeholders): the next pass puts them back instead of deleting
    /// them on the server. Kept in the state database until a pass has run.
    /// </summary>
    public void RestoreLocalDeletions() => state.SetAccount(RestoreKey, "1");
    private readonly SyncEngineOptions _o = options ?? new();
    private readonly IPlaceholderProvider _placeholders = placeholders ?? NoPlaceholders.Instance;
    /// <summary>Content downloaded ahead in parallel: remote id → (verified temporary file, revision).</summary>
    private readonly Dictionary<string, (string Path, long Revision)> _prefetched = [];
    /// <summary>Local deletions waiting to settle: (root, base remote id) → first seen.</summary>
    private readonly Dictionary<(string Root, string Id), DateTime> _deleteSeen = [];
    private bool _deletesDeferred;
    private bool _waitingForOpenFiles;
    private SyncClientPolicy _policy = SyncClientPolicy.Default;

    /// <summary>Server sync policy (GET /sync/policy, refreshed by the agent between passes): upload / download limits, "Mở trên web" links.</summary>
    public SyncClientPolicy Policy
    {
        get => Volatile.Read(ref _policy);
        set => Volatile.Write(ref _policy, value ?? SyncClientPolicy.Default);
    }

    /// <summary>Operations executed since the engine was created (tests check that a converged state stays quiet).</summary>
    public int TotalOperations { get; private set; }

    public event Action<string, string>? Activity;

    /// <summary>Diagnostics: the last planned steps and whether each one ran (tests and the diagnostic package).</summary>
    /// <summary>Plan of the last pass (diagnostics, tests); capped so a first sync of 100 000 files does not keep 200 000 strings.</summary>
    internal List<string> LastPlan { get; } = [];

    private const SyncAction Transfers = SyncAction.UploadVersion | SyncAction.UploadNew | SyncAction.Download | SyncAction.CreateLocal
                                         | SyncAction.Conflict | SyncAction.RestoreLocal | SyncAction.ReuploadAsNew;
    private int _remainingFiles;
    private long _remainingBytes;

    /// <summary>Files still to upload / download in the running round and their bytes (the flyout: "Đang đồng bộ 12 tệp (35 MB còn lại…)").</summary>
    public (int Files, long Bytes) Remaining => (Volatile.Read(ref _remainingFiles), Interlocked.Read(ref _remainingBytes));

    private long TransferBytes(Step s) =>
        s.Decision.Has(SyncAction.UploadVersion) || s.Decision.Has(SyncAction.UploadNew) || s.Decision.Has(SyncAction.Conflict) || s.Decision.Has(SyncAction.ReuploadAsNew)
            ? s.LocalEntry?.Size ?? 0
            : _placeholders.OnDemand ? 0 : s.Remote?.Size ?? 0; // Files On-Demand: a placeholder, the content comes when opened
    private const int LastPlanLimit = 2000;

    private void Plan(string line)
    {
        if (LastPlan.Count < LastPlanLimit) LastPlan.Add(line);
    }

    // ================================================================= remote tree

    /// <summary>Brings the stored remote trees up to date: full snapshot the first time (or after 410), then the change feed.</summary>
    public async Task RefreshRemoteAsync(CancellationToken ct)
    {
        var cursorText = state.GetAccount(CursorKey);
        if (cursorText is null || !long.TryParse(cursorText, out var cursor))
        {
            await FullSnapshotAsync(ct);
            return;
        }
        var revoked = Revoked();
        while (true)
        {
            RemoteChangePage page;
            try { page = await remote.ChangesAsync(cursor, ct); }
            catch (RemoteCursorExpiredException)
            {
                await FullSnapshotAsync(ct);
                return;
            }
            foreach (var c in page.Changes) await ApplyChangeAsync(c, revoked, ct);
            cursor = page.NextCursor;
            if (!page.HasMore) PruneOrphans(revoked);
            SaveViewOnly();
            state.SetAccount(CursorKey, cursor.ToString());
            state.SetAccount(RevokedKey, JsonSerializer.Serialize(revoked));
            if (!page.HasMore) break;
        }
    }

    /// <summary>
    /// Deletes only remove the item itself while a batch of changes is applied: a child may have been moved out of a deleted
    /// folder by a later change of the same batch. Once the batch is complete, items whose parent chain is broken are gone.
    /// </summary>
    private void PruneOrphans(HashSet<string> revoked)
    {
        foreach (var root in state.Roots().Where(r => r.Enabled))
        {
            var tree = state.RemoteTree(root.RootId);
            var orphans = new List<string>();
            foreach (var item in tree.Values)
            {
                var cur = item.ParentId;
                var revokedAncestor = false;
                var broken = false;
                for (var guard = 0; cur is not null && guard < 256; guard++)
                {
                    if (revoked.Contains(cur)) revokedAncestor = true;
                    if (!tree.TryGetValue(cur, out var p)) { broken = true; break; }
                    cur = p.ParentId;
                }
                if (!broken) continue;
                orphans.Add(item.Id);
                if (revokedAncestor) revoked.Add(item.Id);
            }
            if (orphans.Count > 0)
            {
                if (Diagnostics) state.Log(Tr("Gỡ mục mồ côi"), root.RootId, string.Join(",", orphans));
                state.DeleteRemote(orphans);
            }
            var viewOnly = ViewOnly(root.RootId);
            var orphanSet = orphans.ToHashSet();
            var orphanLinks = viewOnly.Values.Where(v => v.ParentId is { } p && (!tree.ContainsKey(p) || orphanSet.Contains(p))).Select(v => v.Id).ToList();
            foreach (var id in orphanLinks) viewOnly.Remove(id);
            if (orphanLinks.Count > 0) _viewOnlyDirty.Add(root.RootId);
        }
    }

    private async Task FullSnapshotAsync(CancellationToken ct)
    {
        long? cursor = null;
        foreach (var root in state.Roots().Where(r => r.Enabled))
        {
            var items = new List<RemoteItem>();
            string? token = null;
            do
            {
                var page = await remote.SnapshotAsync(root.RootId, token, null, ct);
                items.AddRange(page.Items);
                cursor = cursor is null ? page.Cursor : Math.Min(cursor.Value, page.Cursor);
                token = page.NextPageToken;
            } while (token is not null);
            state.ReplaceRemoteTree(root.RootId, items.Where(i => i.CanDownload || i.IsFolder));
            var viewOnly = ViewOnly(root.RootId);
            viewOnly.Clear();
            foreach (var i in items.Where(i => !i.CanDownload && !i.IsFolder)) viewOnly[i.Id] = i;
            _viewOnlyDirty.Add(root.RootId);
            state.SetCursor(root.RootId, cursor ?? 0, fullSync: true);
        }
        SaveViewOnly();
        state.SetAccount(CursorKey, (cursor ?? 0).ToString());
    }

    private async Task ApplyChangeAsync(RemoteChange c, HashSet<string> revoked, CancellationToken ct)
    {
        if (Diagnostics) state.Log(Tr("Thay đổi"), $"{c.Seq}:{c.Kind}:{c.ItemId}", c.Item is { } it ? $"parent={it.ParentId} name={it.Name}" : null);
        var roots = state.Roots().Where(r => r.Enabled).ToList();
        var owner = roots.FirstOrDefault(r => state.RemoteTree(r.RootId).ContainsKey(c.ItemId));
        switch (c.Kind)
        {
            case RemoteChangeKind.Upsert when c.Item is { } item:
            {
                var rootId = c.RootId ?? owner?.RootId;
                if (rootId is null || roots.All(r => r.RootId != rootId)) return;
                ForgetViewOnly(roots, c.ItemId);
                if (!item.CanDownload && !item.IsFolder)
                {
                    // Downgraded to view only: never kept on the computer (a "Mở trên web" link instead).
                    RemoveSubtree(rootId, c.ItemId);
                    revoked.Add(c.ItemId);
                    ViewOnly(rootId)[c.ItemId] = item;
                    _viewOnlyDirty.Add(rootId);
                    return;
                }
                if (owner is not null && owner.RootId != rootId) RemoveSubtree(owner.RootId, c.ItemId);
                state.UpsertRemote(rootId, item);
                revoked.Remove(c.ItemId);
                return;
            }
            case RemoteChangeKind.Delete:
                ForgetViewOnly(roots, c.ItemId);
                if (owner is not null) state.DeleteRemote([c.ItemId]); // descendants: see PruneOrphans
                return;
            case RemoteChangeKind.AccessRevoked:
                ForgetViewOnly(roots, c.ItemId);
                if (owner is not null)
                {
                    revoked.Add(c.ItemId);
                    state.DeleteRemote([c.ItemId]);
                }
                return;
            case RemoteChangeKind.PermissionChanged:
            {
                var rootId = c.RootId ?? owner?.RootId;
                if (rootId is null || roots.All(r => r.RootId != rootId)) return;
                // Re-list the subtree: items may have appeared, disappeared or changed rights.
                var listed = new List<RemoteItem>();
                string? token = null;
                do
                {
                    var page = await remote.SnapshotAsync(rootId, token, c.ItemId, ct);
                    listed.AddRange(page.Items);
                    token = page.NextPageToken;
                } while (token is not null);
                var before = Subtree(state.RemoteTree(rootId), c.ItemId).ToHashSet();
                var keep = listed.Where(i => i.CanDownload || i.IsFolder).ToList();
                foreach (var gone in before.Except(keep.Select(i => i.Id))) revoked.Add(gone);
                state.DeleteRemote(before);
                foreach (var i in keep) state.UpsertRemote(rootId, i);
                var viewOnly = ViewOnly(rootId);
                foreach (var v in viewOnly.Values.Where(v => v.Id == c.ItemId || (v.ParentId is { } p && before.Contains(p))).ToList()) viewOnly.Remove(v.Id);
                foreach (var i in listed.Where(i => !i.CanDownload && !i.IsFolder)) viewOnly[i.Id] = i;
                _viewOnlyDirty.Add(rootId);
                return;
            }
        }
    }

    /// <summary>
    /// Spec "Move giữa các root": an item dragged from one root to another on the computer ("Nhóm\A" → "Nhóm\B") is moved on the server — the same
    /// item, with its versions, shares and comments — instead of being uploaded again there and deleted here (the rounds work one root at a
    /// time and would see a new item and a deleted one). Refused by the server (no right to add in the destination) → put back where it was.
    /// </summary>
    private async Task MoveAcrossRootsAsync(List<RootState> roots, CancellationToken ct)
    {
        roots = roots.Where(r => r.LocalPath.Length > 0).ToList();
        if (roots.Count < 2) return;
        // Where each file / folder is on the disk now, by file id.
        var now = new Dictionary<string, (RootState Root, LocalEntry Entry)>();
        foreach (var r in roots)
            foreach (var e in fs.Scan(r.LocalPath))
            {
                var rel = Rel(r.LocalPath, e.Path);
                if (!string.IsNullOrEmpty(e.FileId) && !IsExcludedPath(rel)) now.TryAdd(e.FileId, (r, e with { Path = rel }));
            }
        var items = roots.ToDictionary(r => r.RootId, r => state.Items(r.RootId));
        foreach (var from in roots)
        {
            var byRemote = items[from.RootId].ToDictionary(i => i.RemoteId);
            foreach (var b in items[from.RootId].ToList())
            {
                if (b.LocalFileId is not { } fid || !now.TryGetValue(fid, out var at) || at.Root.RootId == from.RootId) continue;
                if (items[at.Root.RootId].Any(t => t.LocalFileId == fid)) continue; // already known there
                // Inside a folder that moved with it: the folder's move carries it.
                if (b.ParentRemoteId is { } p && byRemote.TryGetValue(p, out var pb) && pb.LocalFileId is { } pf && now.TryGetValue(pf, out var pat) && pat.Root.RootId == at.Root.RootId) continue;
                var oldPath = PathIn(byRemote, b);
                if (oldPath is null || fs.Stat(NameMapper.Combine(from.LocalPath, oldPath)) is not null) continue; // still there: a copy, not a move
                var parentPath = NameMapper.ParentOf(at.Entry.Path);
                string? parentId = null;
                if (parentPath is not null)
                {
                    var targetByRemote = items[at.Root.RootId].ToDictionary(i => i.RemoteId);
                    if (items[at.Root.RootId].FirstOrDefault(t => t.IsFolder && string.Equals(PathIn(targetByRemote, t), parentPath, StringComparison.OrdinalIgnoreCase)) is not { } parent)
                        continue; // into a folder not on the server yet: uploaded there and deleted here, as before
                    parentId = parent.RemoteId;
                }
                var name = NameMapper.NameOf(at.Entry.Path);
                var remoteName = name == NameMapper.ToLocal(b.RemoteName) ? b.RemoteName : name;
                RemoteItem moved;
                try { moved = await remote.MoveAsync(b.RemoteId, b.RemoteRevision, at.Root.RootId, parentId, remoteName, ct); }
                catch (RemotePermanentException ex)
                {
                    // Not allowed there (view-only group…): the item goes back, nothing is uploaded or deleted.
                    try
                    {
                        fs.Move(NameMapper.Combine(at.Root.LocalPath, at.Entry.Path), NameMapper.Combine(from.LocalPath, oldPath));
                        Log(Tr("Hoàn tác"), NameMapper.Combine(at.Root.LocalPath, at.Entry.Path), Tr($"Không chuyển được sang đây ({ex.Message}), trả về {NameMapper.Combine(from.LocalPath, oldPath)}"));
                    }
                    catch (Exception io) when (io is IOException or UnauthorizedAccessException) { } // open: the rounds handle it
                    continue;
                }
                catch (Exception ex) when (ex is RemotePreconditionFailedException or RemoteNameConflictException or RemoteNotFoundException) { continue; } // the rounds sort it out

                // The same item now belongs to the other root: its base rows and server copies (with everything inside) follow.
                var tree = state.RemoteTree(from.RootId);
                var subtree = Subtree(tree, b.RemoteId).ToHashSet();
                var moving = items[from.RootId].Where(i => subtree.Contains(i.RemoteId)).ToList();
                state.MoveItemsToRoot(moving.Select(i => i.LocalId), at.Root.RootId);
                foreach (var id in subtree) state.UpsertRemote(at.Root.RootId, id == moved.Id ? moved : tree[id]);
                if (!tree.ContainsKey(moved.Id)) state.UpsertRemote(at.Root.RootId, moved);
                b.RootId = at.Root.RootId;
                b.ParentRemoteId = moved.ParentId;
                b.Name = name;
                b.RemoteName = moved.Name;
                b.RemoteRevision = moved.Revision;
                b.LastSyncedAt = clock.UtcNow;
                state.SaveItem(b);
                items[from.RootId].RemoveAll(moving.Contains);
                items[at.Root.RootId].AddRange(moving);
                Log(Tr("Đổi tên/di chuyển"), NameMapper.Combine(at.Root.LocalPath, at.Entry.Path), Tr($"Từ {NameMapper.Combine(from.LocalPath, oldPath)}"));
            }
        }
    }

    /// <summary>Path of a base item inside its root (null when a parent is missing).</summary>
    private static string? PathIn(Dictionary<string, BaseItem> byRemote, BaseItem b)
    {
        var parts = new List<string> { b.Name };
        for (var (cur, guard) = (b.ParentRemoteId, 0); cur is not null && guard < 256; guard++)
        {
            if (!byRemote.TryGetValue(cur, out var p)) return null;
            parts.Add(p.Name);
            cur = p.ParentRemoteId;
        }
        parts.Reverse();
        return string.Join('/', parts);
    }

    private void RemoveSubtree(string rootId, string id)
    {
        var ids = Subtree(state.RemoteTree(rootId), id).ToList();
        if (Diagnostics) state.Log(Tr("Gỡ khỏi cây"), id, string.Join(",", ids));
        state.DeleteRemote(ids);
    }

    /// <summary>Verbose activity entries for tests / the diagnostic package.</summary>
    internal bool Diagnostics { get; set; }

    private static IEnumerable<string> Subtree(Dictionary<string, RemoteItem> tree, string id)
    {
        var stack = new Stack<string>([id]);
        var children = tree.Values.Where(i => i.ParentId is not null).ToLookup(i => i.ParentId!);
        while (stack.Count > 0)
        {
            var cur = stack.Pop();
            yield return cur;
            foreach (var ch in children[cur]) stack.Push(ch.Id);
        }
    }

    private HashSet<string> Revoked() =>
        state.GetAccount(RevokedKey) is { } json ? JsonSerializer.Deserialize<HashSet<string>>(json) ?? [] : [];

    // View-only files (CanDownload = false) are not part of the remote tree (nothing is downloaded); they are kept aside per root so that
    // "Mở trên web" links can be written for them. Loaded once, saved together with the change feed cursor.
    private readonly Dictionary<string, Dictionary<string, RemoteItem>> _viewOnly = [];
    private readonly HashSet<string> _viewOnlyDirty = [];

    private static string ViewOnlyKey(string rootId) => "viewonly:" + rootId;

    private Dictionary<string, RemoteItem> ViewOnly(string rootId)
    {
        if (!_viewOnly.TryGetValue(rootId, out var items))
            _viewOnly[rootId] = items = state.GetAccount(ViewOnlyKey(rootId)) is { } json
                ? JsonSerializer.Deserialize<Dictionary<string, RemoteItem>>(json) ?? [] : [];
        return items;
    }

    private void ForgetViewOnly(IEnumerable<RootState> roots, string id)
    {
        foreach (var r in roots)
            if (ViewOnly(r.RootId).Remove(id)) _viewOnlyDirty.Add(r.RootId);
    }

    private void SaveViewOnly()
    {
        foreach (var rootId in _viewOnlyDirty) state.SetAccount(ViewOnlyKey(rootId), JsonSerializer.Serialize(ViewOnly(rootId)));
        _viewOnlyDirty.Clear();
    }

    // ================================================================= sync pass

    /// <summary>Refreshes the remote trees and reconciles every enabled root until nothing is left to do.</summary>
    public async Task<SyncPassResult> SyncAsync(CancellationToken ct)
    {
        LastPlan.Clear();
        var started = clock.UtcNow;
        await RefreshRemoteAsync(ct);
        var total = 0;
        var errors = new List<string>();
        var pendingMass = 0;
        await MoveAcrossRootsAsync(state.Roots().Where(r => r.Enabled).ToList(), ct);
        foreach (var root in state.Roots().Where(r => r.Enabled))
        {
            fs.CreateDirectory(root.LocalPath);
            var errorsBefore = errors.Count;
            var rootMass = 0;
            for (var round = 0; round < _o.MaxRounds; round++)
            {
                var (ops, mass) = await RoundAsync(root.RootId, errors, ct);
                total += ops;
                rootMass = mass;
                pendingMass = Math.Max(pendingMass, mass);
                if (ops == 0) break;
            }
            if (_placeholders.OnDemand) await MarkSyncedAsync(root, started, errors.Count == errorsBefore && rootMass == 0, ct);
            MarkReadOnly(root);
            await MaterializeLinksAsync(root, ct);
            // Clear processed revocations: the items are gone from the base now.
            var revoked = Revoked();
            var known = state.Items(root.RootId).Select(i => i.RemoteId).ToHashSet();
            revoked.RemoveWhere(id => !known.Contains(id));
            state.SetAccount(RevokedKey, JsonSerializer.Serialize(revoked));
            state.ClearOperations(root.RootId);
        }
        ClearPrefetch();
        Volatile.Write(ref _remainingFiles, 0);
        Interlocked.Exchange(ref _remainingBytes, 0);
        if (state.GetAccount(RestoreKey) is not null) state.SetAccount(RestoreKey, null);
        var deferred = _deletesDeferred;
        _deletesDeferred = false;
        var waiting = _waitingForOpenFiles;
        _waitingForOpenFiles = false;
        return new SyncPassResult(total, pendingMass, errors.Distinct().ToList()) { DeletesDeferred = deferred, WaitingForOpenFiles = waiting };
    }

    /// <summary>
    /// View-only files are read-only on the disk (spec 7.2); the attribute follows permission changes. Only the files whose state changes are
    /// touched (the set marked last time is kept in the state database).
    /// </summary>
    private void MarkReadOnly(RootState root)
    {
        var key = "readonly:" + root.RootId;
        var marked = state.GetAccount(key) is { } json ? JsonSerializer.Deserialize<HashSet<string>>(json) ?? [] : [];
        var tree = state.RemoteTree(root.RootId);
        var items = state.Items(root.RootId);
        var byRemote = items.ToDictionary(i => i.RemoteId);
        var target = items.Where(b => !b.IsFolder && tree.TryGetValue(b.RemoteId, out var r) && !r.CanEdit).Select(b => b.RemoteId).ToHashSet();
        foreach (var id in target.Union(marked))
        {
            var want = target.Contains(id);
            if (want == marked.Contains(id) || !byRemote.TryGetValue(id, out var b)) continue;
            var parts = new List<string> { b.Name };
            var cur = b.ParentRemoteId;
            for (var guard = 0; cur is not null && guard < 256 && byRemote.TryGetValue(cur, out var p); guard++)
            {
                parts.Add(p.Name);
                cur = p.ParentRemoteId;
            }
            parts.Reverse();
            try { fs.SetReadOnly(NameMapper.Combine(root.LocalPath.Length == 0 ? null : root.LocalPath, string.Join('/', parts)), want); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { target.Remove(id); } // retried next pass
        }
        if (target.Count > 0 || marked.Count > 0) state.SetAccount(key, JsonSerializer.Serialize(target));
    }

    /// <summary>Server files of this tree the policy keeps off the computer ("Đuôi tệp không đồng bộ xuống máy", size limit).</summary>
    private List<string> PolicyBlocked(Dictionary<string, RemoteItem> tree)
    {
        var policy = Policy;
        return tree.Values.Where(i => !i.IsFolder && policy.DownloadRefusal(i.Name, i.Size) is not null).Select(i => i.Id).ToList();
    }

    private static string LinksKey(string rootId) => "links:" + rootId;

    /// <summary>
    /// "&lt;tên&gt; - Mở trên web.url" where a file would be, for view-only files (when the policy shows them as links) and files the policy
    /// does not download (spec 7.2). Links are ignored by the scan (never uploaded); links no longer wanted are removed. Plain files, not
    /// placeholders: in Files On-Demand they are never dehydrated nor fetched.
    /// </summary>
    private async Task MaterializeLinksAsync(RootState root, CancellationToken ct)
    {
        var written = new HashSet<string>(
            state.GetAccount(LinksKey(root.RootId)) is { } json ? JsonSerializer.Deserialize<List<string>>(json) ?? [] : [], StringComparer.OrdinalIgnoreCase);
        var policy = Policy;
        var want = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase); // link path (relative to the root) → web address
        if (policy.WebBaseUrl is { Length: > 0 } web)
        {
            var tree = state.RemoteTree(root.RootId);
            var names = LocalNames(tree);
            var excluded = new HashSet<string>();
            foreach (var id in ExcludedFolders(root.RootId).Where(tree.ContainsKey)) excluded.UnionWith(Subtree(tree, id));
            var blocked = PolicyBlocked(tree).ToHashSet();
            var candidates = tree.Values.Where(i => blocked.Contains(i.Id))
                .Concat(policy.ViewOnlyAsLink ? ViewOnly(root.RootId).Values.Where(v => !tree.ContainsKey(v.Id)) : []);
            var folderPaths = new Dictionary<string, string?>();
            foreach (var i in candidates)
            {
                if (excluded.Contains(i.Id) || (i.ParentId is { } pid && excluded.Contains(pid))) continue;
                var parent = i.ParentId is null ? "" : FolderPath(i.ParentId);
                if (parent is null) continue;
                if (parent.Length > 0 && !(fs.Exists(RootPath(root, parent), out var isFolder) && isFolder)) continue; // folder not there yet
                var localName = names.GetValueOrDefault(i.Id) ?? NameMapper.ToLocal(i.Name);
                if (blocked.Contains(i.Id) && fs.Exists(RootPath(root, NameMapper.Combine(parent, localName)), out _)) continue; // copy kept from before
                want[NameMapper.Combine(parent, SyncClientPolicy.LinkName(localName))] = $"{web}/files/{i.Id}";
            }

            string? FolderPath(string id)
            {
                if (folderPaths.TryGetValue(id, out var known)) return known;
                var parts = new List<string>();
                string? cur = id;
                for (var guard = 0; cur is not null; guard++)
                {
                    if (guard >= 256 || !tree.TryGetValue(cur, out var f) || !f.IsFolder) return folderPaths[id] = null;
                    parts.Add(names.GetValueOrDefault(f.Id, f.Name));
                    cur = f.ParentId;
                }
                parts.Reverse();
                return folderPaths[id] = string.Join('/', parts);
            }
        }
        var kept = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var (path, url) in want)
        {
            ct.ThrowIfCancellationRequested();
            try
            {
                if (!written.Contains(path) || !fs.Exists(RootPath(root, path), out _))
                {
                    var bytes = System.Text.Encoding.UTF8.GetBytes(SyncClientPolicy.LinkContent(url));
                    await fs.WriteAtomicAsync(RootPath(root, path), dest => dest.WriteAsync(bytes, ct).AsTask(), clock.UtcNow, ct);
                }
                kept.Add(path);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { } // next pass
        }
        foreach (var path in written.Where(p => !want.ContainsKey(p)))
        {
            if (!SyncClientPolicy.IsLinkName(NameMapper.NameOf(path))) continue;
            try
            {
                if (fs.Exists(RootPath(root, path), out var isFolder) && !isFolder) fs.Delete(RootPath(root, path));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { kept.Add(path); } // removed next pass
        }
        if (!kept.SetEquals(written))
            state.SetAccount(LinksKey(root.RootId), kept.Count == 0 ? null : JsonSerializer.Serialize(kept.Order(StringComparer.Ordinal).ToList()));
    }

    private static string RootPath(RootState root, string rel) => NameMapper.Combine(root.LocalPath.Length == 0 ? null : root.LocalPath, rel);

    /// <summary>
    /// Files On-Demand: everything recorded during this pass is shown as synced in Explorer (status icon); so is the root's own folder
    /// ("Tài liệu của tôi"…, not an item of the server) once the root had no problem this pass.
    /// </summary>
    private async Task MarkSyncedAsync(RootState root, DateTime since, bool rootClean, CancellationToken ct)
    {
        var items = state.Items(root.RootId);
        var byRemote = items.ToDictionary(i => i.RemoteId);
        foreach (var b in items.Where(i => i.SyncState == "in_sync" && i.LastSyncedAt >= since))
        {
            var parts = new List<string> { b.Name };
            var cur = b.ParentRemoteId;
            for (var guard = 0; cur is not null && guard < 256 && byRemote.TryGetValue(cur, out var p); guard++)
            {
                parts.Add(p.Name);
                cur = p.ParentRemoteId;
            }
            parts.Reverse();
            await MarkAsync(NameMapper.Combine(root.LocalPath.Length == 0 ? null : root.LocalPath, string.Join('/', parts)), b.RemoteId);
        }
        if (rootClean && root.LocalPath.Length > 0)
        {
            await MarkAsync(root.LocalPath, root.RootId);
            // The folder holding it ("Nhóm"), not an item of the server either.
            for (var parent = NameMapper.ParentOf(root.LocalPath); parent is not null; parent = NameMapper.ParentOf(parent)) await MarkAsync(parent, "");
        }

        async Task MarkAsync(string path, string remoteId)
        {
            if (!fs.Exists(path, out _)) return;
            try { await _placeholders.MarkInSyncAsync(path, remoteId, ct); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { } // open elsewhere: next pass
        }
    }

    /// <summary>The user answered the mass delete question: delete on BlueDrive too, or restore the files.</summary>
    public void ResolveMassDelete(string rootId, bool deleteOnServer) => state.SetMassDelete(rootId, 0, deleteOnServer ? "confirm" : "restore");

    // ----------------------------------------------------------------- one round: snapshot of all three trees, plan, execute

    private sealed class Ctx
    {
        public required string RootId;
        public required string Dir;
        public required Dictionary<string, RemoteItem> Tree;
        public required Dictionary<string, string> RemoteLocalName; // remote id → local name (mapped, case collisions resolved)
        public required List<BaseItem> Base;
        public required Dictionary<string, BaseItem> BaseByRemote;
        public required List<LocalEntry> Local;
        public required Dictionary<long, LocalEntry?> Match; // base local id → local entry (null = deleted locally)
        public required HashSet<string> Revoked;
        public readonly Dictionary<string, string> HashCache = new();
        /// <summary>Local files that could not be read while planning: left alone this round.</summary>
        public readonly HashSet<string> Busy = new(StringComparer.OrdinalIgnoreCase);
    }

    private async Task<(int Ops, int MassPending)> RoundAsync(string rootId, List<string> errors, CancellationToken ct)
    {
        var root = state.GetRoot(rootId)!;
        var c = Load(root);
        var plan = Plan(c);
        if (c.Busy.Count > 0)
        {
            plan = plan.Select(p => p.LocalEntry is { } l && c.Busy.Contains(l.Path) ? p with { Decision = new(SyncAction.None, Tr("Tệp đang được mở.")) } : p).ToList();
            foreach (var path in c.Busy) errors.Add(Tr($"{path}: Tệp đang được mở hoặc bị khóa, sẽ đồng bộ khi tệp được đóng."));
        }

        if (state.GetAccount(RestoreKey) is not null)
            plan = plan.Select(p => p.Decision.Has(SyncAction.DeleteRemote)
                ? p with { Decision = new(SyncAction.RestoreLocal, Tr("Windows đã gỡ tệp giữ chỗ khi mất đăng ký thư mục: tải lại.")) } : p).ToList();

        // Safe mass delete: pause server deletions and ask the user.
        var deletes = plan.Where(p => p.Decision.Has(SyncAction.DeleteRemote) && p.Base is { IsFolder: false }).ToList();
        var baseFiles = c.Base.Count(b => !b.IsFolder);
        var tooMany = deletes.Count > _o.MassDeleteCount || (deletes.Count >= _o.MassDeleteMinimum && deletes.Count > _o.MassDeleteShare * baseFiles);
        var massPending = 0;
        if (tooMany && root.MassDeleteDecision != "confirm")
        {
            if (root.MassDeleteDecision == "restore")
            {
                plan = plan.Select(p => p.Decision.Has(SyncAction.DeleteRemote) ? p with { Decision = new(SyncAction.RestoreLocal, Tr("Người dùng chọn khôi phục các tệp đã xóa.")) } : p).ToList();
                state.SetMassDelete(rootId, 0, null);
            }
            else
            {
                massPending = deletes.Count;
                state.SetMassDelete(rootId, deletes.Count, null);
                plan = plan.Where(p => !p.Decision.Has(SyncAction.DeleteRemote)).ToList();
            }
        }
        else if (root.MassDeleteDecision is not null && deletes.Count == 0) state.SetMassDelete(rootId, 0, null);

        var transfers = plan.Where(p => (p.Decision.Actions & Transfers) != 0 && !(p.Remote?.IsFolder ?? p.LocalEntry?.IsFolder ?? false)).ToList();
        Volatile.Write(ref _remainingFiles, transfers.Count);
        Interlocked.Exchange(ref _remainingBytes, transfers.Sum(TransferBytes));
        await PrefetchAsync(plan, ct);
        var settled = SettledDeletes(rootId, plan, root.MassDeleteDecision == "confirm");
        var ops = 0;
        var stuckMoves = new List<Step>();
        Plan(Tr($"-- vòng {rootId}: {plan.Count} mục, {plan.Count(p => p.Decision.Actions != SyncAction.None)} cần xử lý"));
        foreach (var step in Order(plan))
        {
            ct.ThrowIfCancellationRequested();
            if (step.Decision.Actions == SyncAction.None) continue;
            using var counted = transfers.Contains(step) ? new Countdown(this, TransferBytes(step)) : null;
            if (step.Decision.Has(SyncAction.DeleteRemote) && step.Base is { } gone && !settled.Contains(gone.RemoteId))
            {
                _deletesDeferred = true; // seen for the first time: wait for the next pass
                continue;
            }
            var opId = state.Enqueue(rootId, step.Decision.Actions.ToString(), step.Base?.RemoteId ?? step.Remote?.Id ?? step.LocalEntry?.Path ?? "", step.Decision.Reason);
            Plan($".. {step.Decision.Actions} {step.Path} [{step.Base?.RemoteId}/{step.Remote?.Id}]");
            try
            {
                var ran = await ExecuteAsync(c, step, ct);
                if (ran) ops++;
                else if (step.Decision.Has(SyncAction.MoveRemote) || (step.Decision.Has(SyncAction.MoveLocal) && step.LocalEntry is not null && step.Base is not null
                         && step.LocalEntry.Path != BasePath(c, step.Base))) stuckMoves.Add(step);
                Plan($"{(ran ? "OK " : "-- ")}{step.Decision.Actions} {step.Path} [{step.Base?.RemoteId}/{step.Remote?.Id}]");
                state.CompleteOperation(opId);
            }
            catch (RemotePermanentException ex) when (ex.Status == 403 && step.Base is null && step.Remote is null && step.LocalEntry is { } created)
            {
                // Created where the user may not add anything (a view-only folder, the top of "Được chia sẻ với tôi"): moved aside, not retried forever.
                try
                {
                    QuarantineNew(c, created, ex.Message);
                    state.CompleteOperation(opId);
                    ops++;
                }
                catch (Exception io) when (io is IOException or UnauthorizedAccessException)
                {
                    // Something inside is open (a share taken back while a file is being edited): moved aside once it is closed.
                    state.FailOperation(opId, "retry");
                    var why = Tr("Tệp đang được mở hoặc bị khóa, sẽ đồng bộ khi tệp được đóng.");
                    errors.Add($"{step.Path}: {why}");
                    state.Log(Tr("Chờ"), step.Path, why);
                }
            }
            catch (RemotePermanentException ex)
            {
                state.FailOperation(opId, "failed");
                errors.Add($"{step.Path}: {ex.Message}");
                state.Log(Tr("Lỗi"), step.Path, ex.Message);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // The file is open in an editor, locked, or changed under us: skip it this time. Every step is safe to stop at
                // any point (as after a crash), and the next pass plans again from fresh scans.
                state.FailOperation(opId, "retry");
                var why = ex is UnauthorizedAccessException || IsSharingViolation(ex)
                    ? Tr("Tệp đang được mở hoặc bị khóa, sẽ đồng bộ khi tệp được đóng.")
                    : ex.Message;
                errors.Add($"{step.Path}: {why}");
                state.Log(Tr("Chờ"), step.Path, why);
            }
            catch (RemoteNotFoundException ex)
            {
                // Gone on the server meanwhile (the item, or the destination folder): forget exactly that one, re-plan next round.
                state.CompleteOperation(opId);
                if (c.Tree.ContainsKey(ex.Id))
                {
                    RemoveSubtree(rootId, ex.Id);
                    ops++;
                }
                else errors.Add($"{step.Path}: {ex.Message}");
            }
            catch (RemotePreconditionFailedException ex)
            {
                // Progress only when the server taught us something new; otherwise the same 412 would repeat forever.
                state.CompleteOperation(opId);
                if (ex.Current is { } cur && (!c.Tree.TryGetValue(cur.Id, out var known) || known.Revision != cur.Revision))
                {
                    state.UpsertRemote(rootId, cur);
                    ops++;
                }
                else errors.Add(Tr($"{step.Path}: máy chủ từ chối thay đổi (412), sẽ thử lại ở lần đồng bộ sau."));
            }
        }
        // Deadlock between a local move and a server move (e.g. each side moved a folder into the other): the server wins,
        // the local move is undone so the server layout can be applied next round.
        if (ops == 0)
            foreach (var step in stuckMoves.OrderBy(x => x.Depth))
            {
                var l = step.LocalEntry!;
                var target = step.Remote is { } r ? RemotePath(c, r.Id) : step.Base is { } b ? BasePath(c, b) : null;
                if (target is null || string.Equals(target, l.Path, StringComparison.OrdinalIgnoreCase) || fs.Stat(Abs(c, l.Path)) is null) continue;
                if (fs.Stat(Abs(c, target)) is not null || NameMapper.IsUnder(target, l.Path)) continue;
                var parent = NameMapper.ParentOf(target);
                if (parent is not null && fs.Stat(Abs(c, parent)) is not { IsFolder: true }) continue;
                fs.Move(Abs(c, l.Path), Abs(c, target));
                Log(Tr("Hoàn tác"), l.Path, Tr($"Đổi tên/di chuyển trên máy xung đột với máy chủ, trả về {target}"));
                ops++;
                break; // one at a time, then re-plan
            }
        if (ops == 0 && ParkBlockingOccupant(c, plan)) ops++;
        TotalOperations += ops;
        return (ops, massPending);
    }

    // ERROR_SHARING_VIOLATION (32) / ERROR_LOCK_VIOLATION (33) on Windows.
    private static bool IsSharingViolation(Exception ex) => (ex.HResult & 0xFFFF) is 32 or 33;

    /// <summary>Selective sync (folder level): folders of this root the user chose not to have on this computer.</summary>
    public static string ExcludedFoldersKey(string rootId) => "excluded_folders:" + rootId;

    public HashSet<string> ExcludedFolders(string rootId) =>
        state.GetAccount(ExcludedFoldersKey(rootId)) is { } json ? JsonSerializer.Deserialize<HashSet<string>>(json) ?? [] : [];

    private Ctx Load(RootState root)
    {
        var tree = state.RemoteTree(root.RootId);
        var names = LocalNames(tree);
        var items = state.Items(root.RootId);
        // Excluded folders (with everything inside) and files the policy keeps off this computer (blocked type, too large) are left out of
        // all three trees: never downloaded, never seen as deleted.
        var excludedPaths = new List<string>();
        var excluded = ExcludedFolders(root.RootId);
        excluded.UnionWith(PolicyBlocked(tree));
        if (excluded.Count > 0)
        {
            var gone = new HashSet<string>();
            foreach (var id in excluded.Where(tree.ContainsKey))
            {
                var parts = new List<string>();
                for (var (cur, guard) = ((string?)id, 0); cur is not null && guard < 256 && tree.TryGetValue(cur, out var t); cur = t.ParentId, guard++)
                    parts.Add(names.GetValueOrDefault(t.Id, t.Name));
                parts.Reverse();
                excludedPaths.Add(string.Join('/', parts));
                gone.UnionWith(Subtree(tree, id));
            }
            tree = tree.Where(kv => !gone.Contains(kv.Key)).ToDictionary();
            names = LocalNames(tree);
            items = items.Where(i => !gone.Contains(i.RemoteId)).ToList();
        }
        var local = fs.Scan(root.LocalPath)
            .Select(e => e with { Path = Rel(root.LocalPath, e.Path) })
            .Where(e => !IsExcludedPath(e.Path))
            .Where(e => !excludedPaths.Any(x => string.Equals(e.Path, x, StringComparison.OrdinalIgnoreCase) || NameMapper.IsUnder(e.Path, x)))
            .ToList();
        var c = new Ctx
        {
            RootId = root.RootId, Dir = root.LocalPath, Tree = tree, RemoteLocalName = names, Base = items,
            BaseByRemote = items.ToDictionary(i => i.RemoteId), Local = local, Match = [], Revoked = Revoked(),
        };
        // Match base ↔ local: file id first (survives renames / moves), then the base path (editors that save through a new file).
        var byId = local.Where(l => !string.IsNullOrEmpty(l.FileId)).GroupBy(l => l.FileId).ToDictionary(g => g.Key, g => g.First());
        var used = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var b in items)
            if (b.LocalFileId is { } id && byId.TryGetValue(id, out var l) && l.IsFolder == b.IsFolder && used.Add(l.Path)) c.Match[b.LocalId] = l;
        var byPath = local.Where(l => !used.Contains(l.Path)).ToDictionary(l => l.Path, StringComparer.OrdinalIgnoreCase);
        foreach (var b in items.Where(b => !c.Match.ContainsKey(b.LocalId)))
        {
            var path = BasePath(c, b);
            if (path is not null && byPath.TryGetValue(path, out var l) && l.IsFolder == b.IsFolder && used.Add(l.Path)) c.Match[b.LocalId] = l;
            else c.Match[b.LocalId] = null;
        }
        return c;
    }

    private static bool IsExcludedPath(string path) =>
        path.Split('/').Any(seg => IgnoreRules.IsIgnored(seg)) || IgnoreRules.IsNotSyncedFolder(path.Split('/')[0]);

    private static string Rel(string rootDir, string path) =>
        string.IsNullOrEmpty(rootDir) ? path : path.StartsWith(rootDir + "/", StringComparison.Ordinal) ? path[(rootDir.Length + 1)..] : path;

    private static string Abs(Ctx c, string rel) => string.IsNullOrEmpty(c.Dir) ? rel : c.Dir + "/" + rel;

    /// <summary>Windows-safe names; a sibling that differs only in case gets a suffix (spec 6.4).</summary>
    private static Dictionary<string, string> LocalNames(Dictionary<string, RemoteItem> tree)
    {
        var result = new Dictionary<string, string>();
        foreach (var group in tree.Values.GroupBy(i => i.ParentId ?? ""))
        {
            var taken = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var i in group.OrderBy(i => i.Id, StringComparer.Ordinal))
            {
                var name = NameMapper.ToLocal(i.Name);
                if (!taken.Add(name))
                {
                    name = NameMapper.NextFree(NameMapper.CaseCollisionName(name), n => taken.Contains(n));
                    taken.Add(name);
                }
                result[i.Id] = name;
            }
        }
        return result;
    }

    /// <summary>Local name of a server item (items added during the round get the plain mapped name).</summary>
    private static string LocalName(Ctx c, RemoteItem i) => c.RemoteLocalName.GetValueOrDefault(i.Id) ?? NameMapper.ToLocal(i.Name);

    private static string? RemotePath(Ctx c, string id)
    {
        var parts = new List<string>();
        var cur = id;
        for (var guard = 0; cur is not null && guard < 256; guard++)
        {
            if (!c.Tree.TryGetValue(cur, out var i)) return null;
            parts.Add(LocalName(c, i));
            cur = i.ParentId;
        }
        parts.Reverse();
        return string.Join('/', parts);
    }

    private static string? BasePath(Ctx c, BaseItem b)
    {
        var parts = new List<string> { b.Name };
        var cur = b.ParentRemoteId;
        for (var guard = 0; cur is not null && guard < 256; guard++)
        {
            if (!c.BaseByRemote.TryGetValue(cur, out var p)) return null;
            parts.Add(p.Name);
            cur = p.ParentRemoteId;
        }
        parts.Reverse();
        return string.Join('/', parts);
    }

    // ----------------------------------------------------------------- planning

    private sealed record Step(string Path, int Depth, SyncDecision Decision, BaseItem? Base, RemoteItem? Remote, LocalEntry? LocalEntry, string? NewParentRemoteId);

    /// <summary>One transfer of <see cref="Remaining"/> is over (done, failed or skipped).</summary>
    private sealed class Countdown(SyncEngine engine, long bytes) : IDisposable
    {
        public void Dispose()
        {
            Interlocked.Decrement(ref engine._remainingFiles);
            Interlocked.Add(ref engine._remainingBytes, -bytes);
        }
    }

    private List<Step> Plan(Ctx c)
    {
        var steps = new List<Step>();
        // Local path → base item matched there (to resolve the parent of local entries).
        var baseAtLocalPath = new Dictionary<string, BaseItem>(StringComparer.OrdinalIgnoreCase);
        foreach (var b in c.Base)
            if (c.Match[b.LocalId] is { } l) baseAtLocalPath[l.Path] = b;
        var matchedPaths = baseAtLocalPath.Keys.ToHashSet(StringComparer.OrdinalIgnoreCase);

        string? LocalParentRemote(string path, out bool parentKnown)
        {
            var parent = NameMapper.ParentOf(path);
            parentKnown = parent is null || baseAtLocalPath.ContainsKey(parent);
            return parent is not null && baseAtLocalPath.TryGetValue(parent, out var p) ? p.RemoteId : null;
        }

        var restoredFolders = new HashSet<string>();
        // Files first, then folders deepest first (a folder's delete depends on what happens to its children).
        foreach (var b in c.Base.OrderBy(b => b.IsFolder).ThenByDescending(b => Depth(BasePath(c, b) ?? b.Name)))
        {
            var l = c.Match[b.LocalId];
            c.Tree.TryGetValue(b.RemoteId, out var r);
            var localDelta = l is null ? LocalDelta.Deleted : b.IsFolder ? LocalDelta.Unchanged : LocalFileDelta(c, b, l);
            var remoteDelta = r is null
                ? c.Revoked.Contains(b.RemoteId) ? RemoteDelta.AccessRevoked : RemoteDelta.Deleted
                : !b.IsFolder && r.Hash != b.Hash ? RemoteDelta.Modified : RemoteDelta.Unchanged;
            var localParent = l is null ? null : LocalParentRemote(l.Path, out var known) is var lp && known ? lp : "\0new";
            var localMoved = l is not null && (localParent != b.ParentRemoteId || NameMapper.NameOf(l.Path) != b.Name);
            var remoteMoved = r is not null && (r.ParentId != b.ParentRemoteId || r.Name != b.RemoteName);
            if (r is not null && remoteDelta == RemoteDelta.Unchanged && !remoteMoved && r.Revision != b.RemoteRevision)
            {
                // Metadata-only change on the server (moved there and back, rights…): adopt the revision so If-Match stays valid.
                b.RemoteRevision = r.Revision;
                state.SaveItem(b);
            }
            var sameLocation = localMoved && remoteMoved && r is not null && localParent == r.ParentId && NameMapper.NameOf(l!.Path) == LocalName(c, r);
            var sameContent = localDelta == LocalDelta.Modified && remoteDelta == RemoteDelta.Modified && r is not null && Hash(c, l!) == r.Hash;
            var keepsChildren = b.IsFolder && localDelta == LocalDelta.Deleted && r is not null &&
                (Children(c, r.Id).Any(ch => !c.BaseByRemote.ContainsKey(ch.Id)) || restoredFolders.Contains(b.RemoteId)
                 || c.Base.Any(x => x.ParentRemoteId == b.RemoteId && c.Match[x.LocalId] is not null));
            var d = Reconciler.Decide(new ItemFacts(b.IsFolder, localDelta, localMoved, remoteDelta, remoteMoved, sameContent, sameLocation,
                r?.CanEdit ?? true, keepsChildren));
            if (d.Has(SyncAction.RestoreLocal) && b.ParentRemoteId is { } pid) restoredFolders.Add(pid);
            var path = l?.Path ?? BasePath(c, b) ?? b.Name;
            steps.Add(new Step(path, Depth(path), d, b, r, l, localParent));
        }

        // New on the server (not in base), paired with new local entries at the same path.
        var newLocal = c.Local.Where(l => !matchedPaths.Contains(l.Path)).ToDictionary(l => l.Path, StringComparer.OrdinalIgnoreCase);
        foreach (var r in c.Tree.Values.Where(r => !c.BaseByRemote.ContainsKey(r.Id)))
        {
            var path = RemotePath(c, r.Id);
            if (path is null) continue;
            newLocal.Remove(path, out var l);
            if (l is not null && l.IsFolder != r.IsFolder) l = null; // different kinds: handled as two separate items, local renamed on create
            var same = l is not null && (r.IsFolder || Hash(c, l) == r.Hash);
            var d = Reconciler.Decide(new ItemFacts(r.IsFolder, l is null ? LocalDelta.Absent : LocalDelta.New, false, RemoteDelta.New, false, same));
            steps.Add(new Step(path, Depth(path), d, null, r, l, r.ParentId));
        }
        foreach (var l in newLocal.Values)
        {
            var parent = LocalParentRemote(l.Path, out _);
            steps.Add(new Step(l.Path, Depth(l.Path), Reconciler.Decide(new ItemFacts(l.IsFolder, LocalDelta.New, false, RemoteDelta.Absent, false)), null, null, l, parent));
        }
        return steps;
    }

    private static int Depth(string path) => path.Count(ch => ch == '/');

    private static IEnumerable<RemoteItem> Children(Ctx c, string id) => c.Tree.Values.Where(i => i.ParentId == id);

    private LocalDelta LocalFileDelta(Ctx c, BaseItem b, LocalEntry l)
    {
        if (l.Size == b.LocalSize && l.MTime == b.LocalMtime && l.FileId == b.LocalFileId) return LocalDelta.Unchanged;
        if (Hash(c, l) == b.Hash)
        {
            // Touched or saved without changes: refresh the stored stats only.
            b.LocalSize = l.Size;
            b.LocalMtime = l.MTime;
            b.LocalFileId = l.FileId;
            state.SaveItem(b);
            return LocalDelta.Unchanged;
        }
        return LocalDelta.Modified;
    }

    /// <summary>SHA-256 of a local file; null when it cannot be read now (open in an editor, locked): the item then waits (<see cref="Ctx.Busy"/>).</summary>
    private string? Hash(Ctx c, LocalEntry l)
    {
        if (c.HashCache.TryGetValue(l.Path, out var h)) return h;
        try
        {
            using var s = fs.OpenRead(Abs(c, l.Path));
            h = Convert.ToHexStringLower(SHA256.HashData(s));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            c.Busy.Add(l.Path);
            return null;
        }
        c.HashCache[l.Path] = h;
        return h;
    }

    /// <summary>Folders before content, local moves before remote moves, deletions last (files, then deepest folders).</summary>
    private static IEnumerable<Step> Order(List<Step> plan)
    {
        static int Phase(Step s)
        {
            var a = s.Decision.Actions;
            var folder = s.Base?.IsFolder ?? s.Remote?.IsFolder ?? s.LocalEntry?.IsFolder ?? false;
            if (folder && (a.HasFlag(SyncAction.UploadNew) || a.HasFlag(SyncAction.CreateLocal) || a.HasFlag(SyncAction.Converge) || a.HasFlag(SyncAction.RestoreLocal))) return 0;
            if (a.HasFlag(SyncAction.MoveRemote)) return 1;
            if (a.HasFlag(SyncAction.MoveLocal)) return 2;
            if (a.HasFlag(SyncAction.DeleteRemote) || a.HasFlag(SyncAction.DeleteLocal) || a == SyncAction.ForgetBase) return folder ? 5 : 4;
            return 3;
        }
        return plan.OrderBy(Phase).ThenBy(s => Phase(s) == 5 ? -s.Depth : s.Depth);
    }

    // ----------------------------------------------------------------- execution

    private async Task<bool> ExecuteAsync(Ctx c, Step s, CancellationToken ct)
    {
        var a = s.Decision.Actions;
        var b = s.Base;
        if (a.HasFlag(SyncAction.Quarantine)) return await QuarantineAsync(c, s, ct);
        if (a.HasFlag(SyncAction.Conflict)) return await ConflictAsync(c, s, ct);
        if (a == SyncAction.ForgetBase || (a.HasFlag(SyncAction.ForgetBase) && !a.HasFlag(SyncAction.DeleteLocal) && !a.HasFlag(SyncAction.DeleteRemote)))
        {
            Forget(c, b!);
            return true;
        }
        if (a.HasFlag(SyncAction.DeleteRemote)) return await DeleteRemoteAsync(c, s, ct);
        if (a.HasFlag(SyncAction.DeleteLocal)) return DeleteLocal(c, s);
        var moves = a & (SyncAction.MoveRemote | SyncAction.MoveLocal);
        var content = a & (SyncAction.UploadVersion | SyncAction.Download);
        if (a.HasFlag(SyncAction.Converge))
        {
            if (content != SyncAction.None)
            {
                // Both sides moved to the same place: record the location only, the content step below still runs.
                if (b is null || s.Remote is null || s.LocalEntry is null) return false;
                b.ParentRemoteId = s.Remote.ParentId;
                b.RemoteName = s.Remote.Name;
                b.Name = NameMapper.NameOf(s.LocalEntry.Path);
                state.SaveItem(b);
            }
            else
            {
                // Same content on both sides: record it; a pending rename / move on one side still runs below.
                var converged = Converge(c, s, location: moves == SyncAction.None);
                if (moves == SyncAction.None) return converged;
            }
        }
        if (a.HasFlag(SyncAction.UploadNew)) return await UploadNewAsync(c, s.LocalEntry!, ct);
        if (a.HasFlag(SyncAction.CreateLocal)) return await CreateLocalAsync(c, s.Remote!, null, ct);
        if (a.HasFlag(SyncAction.RestoreLocal)) return await RestoreAsync(c, s, ct);
        if (a.HasFlag(SyncAction.ReuploadAsNew)) return await ReuploadAsync(c, s, ct);

        var done = false;
        if (a.HasFlag(SyncAction.MoveRemote)) done |= await MoveRemoteAsync(c, s, ct);
        if (a.HasFlag(SyncAction.MoveLocal)) done |= MoveLocal(c, s);
        if (done && (a & (SyncAction.UploadVersion | SyncAction.Download)) != 0) return true; // content next round, from the new location
        if (a.HasFlag(SyncAction.UploadVersion)) done |= await UploadVersionAsync(c, s, ct);
        if (a.HasFlag(SyncAction.Download)) done |= await DownloadOverAsync(c, s, ct);
        return done;
    }

    /// <summary>
    /// Records a synced state. <paramref name="location"/> false for content-only steps: the base keeps its parent / names so a
    /// rename on either side that is still pending is not forgotten.
    /// </summary>
    private void Record(BaseItem b, RemoteItem r, string localName, LocalEntry? l, bool location = true)
    {
        b.RemoteId = r.Id;
        if (location)
        {
            b.ParentRemoteId = r.ParentId;
            b.RemoteName = r.Name;
            b.Name = localName;
        }
        b.IsFolder = r.IsFolder;
        b.RemoteRevision = r.Revision;
        b.Hash = r.Hash;
        b.Size = r.Size;
        if (l is not null)
        {
            b.LocalFileId = l.FileId;
            b.LocalSize = l.Size;
            b.LocalMtime = l.MTime;
        }
        b.SyncState = "in_sync";
        b.LastSyncedAt = clock.UtcNow;
        state.SaveItem(b);
    }

    private void Log(string action, string path, string? detail = null)
    {
        state.Log(action, path, detail);
        Activity?.Invoke(action, path);
    }

    private void Forget(Ctx c, BaseItem b)
    {
        foreach (var x in c.Base.Where(x => x.RemoteId == b.RemoteId || IsBaseDescendant(c, x, b.RemoteId)).ToList())
        {
            state.DeleteItem(x.LocalId);
            c.Base.Remove(x);
            c.BaseByRemote.Remove(x.RemoteId);
        }
    }

    private static bool IsBaseDescendant(Ctx c, BaseItem x, string ancestor)
    {
        var cur = x.ParentRemoteId;
        for (var guard = 0; cur is not null && guard < 256; guard++)
        {
            if (cur == ancestor) return true;
            cur = c.BaseByRemote.TryGetValue(cur, out var p) ? p.ParentRemoteId : null;
        }
        return false;
    }

    private string? ParentRemoteIdForLocalPath(Ctx c, string path, out bool ok)
    {
        var parent = NameMapper.ParentOf(path);
        ok = true;
        if (parent is null) return null;
        var folders = c.Base.Where(b => b.IsFolder && string.Equals(BasePath(c, b), parent, StringComparison.OrdinalIgnoreCase)).ToList();
        ok = folders.Count > 0;
        if (folders.Count < 2) return folders.FirstOrDefault()?.RemoteId;
        // Two folders were last synced under this path (one was renamed here, another took its name): the one that really is there.
        var id = fs.Stat(Abs(c, parent))?.FileId;
        return (folders.FirstOrDefault(b => !string.IsNullOrEmpty(id) && b.LocalFileId == id) ?? folders[0]).RemoteId;
    }

    private bool LocalUnchanged(Ctx c, BaseItem b, string path)
    {
        var now = fs.Stat(Abs(c, path));
        return now is not null && now.IsFolder == b.IsFolder && (b.IsFolder || (now.FileId == b.LocalFileId && now.Size == b.LocalSize && now.MTime == b.LocalMtime));
    }

    private bool SameAsScan(Ctx c, LocalEntry l)
    {
        var now = fs.Stat(Abs(c, l.Path));
        return now is not null && now.IsFolder == l.IsFolder && now.FileId == l.FileId && now.Size == l.Size && now.MTime == l.MTime;
    }

    private async Task<(Stream Data, string Hash)> ReadSnapshotAsync(Ctx c, string path, CancellationToken ct)
    {
        // Snapshot the content first: the user may keep editing while the upload runs. Large files go to a temporary file (deleted on
        // close) instead of memory; the SHA-256 is computed while copying.
        await using var s = fs.OpenRead(Abs(c, path));
        Stream copy = _o.SnapshotDirectory is { } dir && s.CanSeek && s.Length > _o.MemorySnapshotLimit
            ? NewSnapshotFile(dir)
            : new MemoryStream();
        try
        {
            using var sha = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            var buffer = new byte[1 << 20];
            int n;
            while ((n = await s.ReadAsync(buffer, ct)) > 0)
            {
                sha.AppendData(buffer, 0, n);
                await copy.WriteAsync(buffer.AsMemory(0, n), ct);
            }
            copy.Position = 0;
            return (copy, Convert.ToHexStringLower(sha.GetHashAndReset()));
        }
        catch
        {
            await copy.DisposeAsync();
            throw;
        }
    }

    private static FileStream NewSnapshotFile(string dir)
    {
        Directory.CreateDirectory(dir);
        return new FileStream(Path.Combine(dir, $"{Guid.NewGuid():N}.snapshot"), FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None, 1 << 16,
            FileOptions.DeleteOnClose | FileOptions.Asynchronous);
    }

    private async Task<bool> UploadNewAsync(Ctx c, LocalEntry l, CancellationToken ct)
    {
        if (!SameAsScan(c, l)) return false;
        if (!l.IsFolder && Policy.UploadRefusal(NameMapper.NameOf(l.Path), l.Size) is { } refused) throw new RemotePermanentException(refused, 413);
        var parentId = ParentRemoteIdForLocalPath(c, l.Path, out var ok);
        if (!ok) return false; // parent folder not on the server yet: next round
        var name = NameMapper.NameOf(l.Path);
        RemoteItem r;
        try
        {
            if (l.IsFolder) r = await remote.CreateFolderAsync(c.RootId, parentId, name, ct);
            else
            {
                var (data, hash) = await ReadSnapshotAsync(c, l.Path, ct);
                await using (data) r = await remote.UploadNewAsync(c.RootId, parentId, name, data, hash, ct);
            }
        }
        catch (RemoteNameConflictException)
        {
            // Same name on the server (created there meanwhile): keep ours under the next free name.
            var siblings = c.Local.Where(x => NameMapper.ParentOf(x.Path) == NameMapper.ParentOf(l.Path)).Select(x => NameMapper.NameOf(x.Path))
                .Concat(c.Tree.Values.Where(t => t.ParentId == parentId).Select(t => LocalName(c, t))).ToHashSet(StringComparer.OrdinalIgnoreCase);
            var free = NameMapper.NextFree(name, siblings.Contains);
            fs.Move(Abs(c, l.Path), Abs(c, NameMapper.Combine(NameMapper.ParentOf(l.Path), free)));
            Log(Tr("Đổi tên"), l.Path, Tr($"Trùng tên trên máy chủ, đổi thành \"{free}\""));
            return true;
        }
        state.UpsertRemote(c.RootId, r);
        c.Tree[r.Id] = r;
        c.RemoteLocalName[r.Id] = name;
        var b = new BaseItem { RootId = c.RootId };
        var after = fs.Stat(Abs(c, l.Path));
        Record(b, r, name, after is not null && after.FileId == l.FileId && after.Size == l.Size && after.MTime == l.MTime ? l : l with { MTime = DateTime.MinValue });
        c.Base.Add(b);
        c.BaseByRemote[r.Id] = b;
        Log(Tr("Đã tải lên"), l.Path);
        return true;
    }

    private async Task<bool> UploadVersionAsync(Ctx c, Step s, CancellationToken ct)
    {
        var b = s.Base!;
        var l = s.LocalEntry!;
        if (!SameAsScan(c, l)) return false;
        if (Policy.UploadRefusal(b.Name, l.Size) is { } refused) throw new RemotePermanentException(refused, 413);
        var (data, hash) = await ReadSnapshotAsync(c, l.Path, ct);
        RemoteItem r;
        await using (data) r = await remote.UploadVersionAsync(b.RemoteId, b.RemoteRevision, data, hash, ct);
        state.UpsertRemote(c.RootId, r);
        c.Tree[r.Id] = r;
        // If the file changed during the upload, keep the old stats: the next pass uploads again.
        Record(b, r, b.Name, SameAsScan(c, l) ? l : null, location: false);
        Log(Tr("Đã tải lên"), l.Path, Tr("Phiên bản mới"));
        return true;
    }

    /// <summary>Remote ids whose local deletion has been seen for at least <see cref="SyncEngineOptions.DeleteSettleTime"/> (all of them once confirmed).</summary>
    private HashSet<string> SettledDeletes(string rootId, List<Step> plan, bool confirmed)
    {
        var deletes = plan.Where(p => p.Decision.Has(SyncAction.DeleteRemote) && p.Base is not null).Select(p => p.Base!.RemoteId).ToHashSet();
        // Forget the ones of this root that are no longer deleted (restored meanwhile); other roots keep theirs.
        foreach (var key in _deleteSeen.Keys.Where(k => k.Root == rootId && !deletes.Contains(k.Id)).ToList()) _deleteSeen.Remove(key);
        if (_o.DeleteSettleTime <= TimeSpan.Zero || confirmed) return deletes;
        var now = clock.UtcNow;
        foreach (var id in deletes) _deleteSeen.TryAdd((rootId, id), now);
        return deletes.Where(id => now - _deleteSeen[(rootId, id)] >= _o.DeleteSettleTime).ToHashSet();
    }

    /// <summary>Downloads the files this round will write, <see cref="SyncEngineOptions.ParallelDownloads"/> at a time, into verified temporary files.</summary>
    private async Task PrefetchAsync(List<Step> plan, CancellationToken ct)
    {
        ClearPrefetch();
        if (_placeholders.OnDemand || _o.ParallelDownloads <= 1) return;
        long budget = _o.PrefetchBudget;
        var wanted = new List<RemoteItem>();
        foreach (var r in plan.Where(p => (p.Decision.Has(SyncAction.CreateLocal) || p.Decision.Has(SyncAction.Download)) && !p.Decision.Has(SyncAction.Conflict))
                     .Select(p => p.Remote).OfType<RemoteItem>().Where(r => !r.IsFolder && r.CanDownload && r.Size <= _o.PrefetchMaxFile).DistinctBy(r => r.Id))
        {
            if (r.Size > budget) break;
            budget -= r.Size;
            wanted.Add(r);
        }
        if (wanted.Count < 2) return;
        var dir = Path.Combine(_o.SnapshotDirectory ?? Path.GetTempPath(), "prefetch");
        Directory.CreateDirectory(dir);
        var done = new System.Collections.Concurrent.ConcurrentDictionary<string, (string, long)>();
        await Parallel.ForEachAsync(wanted, new ParallelOptions { MaxDegreeOfParallelism = _o.ParallelDownloads, CancellationToken = ct }, async (r, token) =>
        {
            var tmp = Path.Combine(dir, Guid.NewGuid().ToString("N"));
            try
            {
                await using (var file = File.Create(tmp))
                await using (var hashing = new HashingStream(file))
                {
                    await remote.DownloadAsync(r.Id, hashing, token);
                    if (r.Hash is not null && hashing.Hash() != r.Hash) throw new IOException("hash");
                }
                done[r.Id] = (tmp, r.Revision);
            }
            catch (Exception ex) when (ex is IOException or RemoteTransientException or RemotePermanentException or RemoteNotFoundException or UnauthorizedAccessException)
            {
                TryDelete(tmp); // the step downloads it again (and reports the error) when it runs
            }
        });
        foreach (var (id, v) in done) _prefetched[id] = v;
    }

    private void ClearPrefetch()
    {
        foreach (var (path, _) in _prefetched.Values) TryDelete(path);
        _prefetched.Clear();
    }

    private static void TryDelete(string path)
    {
        try { File.Delete(path); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }

    private async Task<bool> WriteRemoteAsync(Ctx c, RemoteItem r, string path, CancellationToken ct)
    {
        if (!_placeholders.OnDemand && _prefetched.Remove(r.Id, out var pre))
        {
            try
            {
                if (pre.Revision == r.Revision)
                {
                    await fs.WriteAtomicAsync(Abs(c, path), async dest =>
                    {
                        await using var src = File.OpenRead(pre.Path);
                        await src.CopyToAsync(dest, ct);
                    }, r.ModifiedAt, ct);
                    return true;
                }
            }
            finally { TryDelete(pre.Path); }
        }
        if (_placeholders.OnDemand)
        {
            await _placeholders.CreatePlaceholderAsync(Abs(c, path), r, ct);
            return true;
        }
        // Streamed straight into the temporary file of the atomic write; a wrong hash aborts the write (the old file stays).
        await fs.WriteAtomicAsync(Abs(c, path), async dest =>
        {
            await using var hashing = new HashingStream(dest);
            await remote.DownloadAsync(r.Id, hashing, ct);
            if (r.Hash is not null && hashing.Hash() != r.Hash) throw new RemoteTransientException(Tr("Nội dung tải xuống không khớp mã băm, sẽ thử lại."));
        }, r.ModifiedAt, ct);
        return true;
    }

    private async Task<bool> CreateLocalAsync(Ctx c, RemoteItem r, string? at, CancellationToken ct)
    {
        var path = at ?? RemotePath(c, r.Id);
        if (path is null) return false;
        var parent = NameMapper.ParentOf(path);
        if (parent is not null && !(fs.Exists(Abs(c, parent), out var parentIsFolder) && parentIsFolder)) return false; // parent first
        if (fs.Exists(Abs(c, path), out _))
        {
            // Something unrelated sits there (different kind): it is renamed, the server item takes the name.
            var existing = fs.Stat(Abs(c, path))!;
            var siblings = c.Local.Where(x => NameMapper.ParentOf(x.Path) == parent).Select(x => NameMapper.NameOf(x.Path)).ToHashSet(StringComparer.OrdinalIgnoreCase);
            var free = NameMapper.NextFree(NameMapper.NameOf(path), n => siblings.Contains(n) || fs.Stat(Abs(c, NameMapper.Combine(parent, n))) is not null);
            fs.Move(Abs(c, path), Abs(c, NameMapper.Combine(parent, free)));
            Log(Tr("Đổi tên"), path, Tr($"Nhường tên cho mục trên máy chủ, đổi thành \"{free}\" ({(existing.IsFolder ? Tr("thư mục") : Tr("tệp"))})"));
            return true;
        }
        if (r.IsFolder) fs.CreateDirectory(Abs(c, path));
        else await WriteRemoteAsync(c, r, path, ct);
        var b = c.BaseByRemote.GetValueOrDefault(r.Id) ?? new BaseItem { RootId = c.RootId };
        Record(b, r, NameMapper.NameOf(path), fs.Stat(Abs(c, path)));
        if (!c.BaseByRemote.ContainsKey(r.Id)) { c.Base.Add(b); c.BaseByRemote[r.Id] = b; }
        Log(r.IsFolder ? Tr("Đã tạo thư mục") : _placeholders.OnDemand ? Tr("Đã thêm (tải khi mở)") : Tr("Đã tải xuống"), path);
        return true;
    }

    /// <summary>
    /// A newer server copy is not written under a file a program holds open (Word keeps the document it shows in memory and would later save
    /// it over the new copy): the step waits until the file is closed. If the program saved meanwhile, the next pass sees both sides changed
    /// and keeps both (conflict copy).
    /// </summary>
    private void WaitWhileOpen(Ctx c, string path)
    {
        if (!fs.IsOpenForWriting(Abs(c, path))) return;
        _waitingForOpenFiles = true;
        throw new IOException(OpenFileWaits);
    }

    internal static string OpenFileWaits => Tr("Có phiên bản mới trên BlueDrive trong lúc tệp đang mở: sẽ cập nhật khi tệp được đóng (nếu bạn đã lưu, cả hai bản đều được giữ).");

    private async Task<bool> DownloadOverAsync(Ctx c, Step s, CancellationToken ct)
    {
        var b = s.Base!;
        var r = s.Remote!;
        var path = BasePath(c, b);
        if (path is null || !LocalUnchanged(c, b, path)) return false;
        WaitWhileOpen(c, path);
        if (_placeholders.OnDemand) await _placeholders.UpdatePlaceholderAsync(Abs(c, path), r, ct);
        else await WriteRemoteAsync(c, r, path, ct);
        Record(b, r, b.Name, fs.Stat(Abs(c, path)), location: false);
        Log(_placeholders.OnDemand ? Tr("Có phiên bản mới") : Tr("Đã tải xuống"), path, Tr("Phiên bản mới"));
        return true;
    }

    private async Task<bool> RestoreAsync(Ctx c, Step s, CancellationToken ct)
    {
        var b = s.Base!;
        if (s.Remote is null) { Forget(c, b); return true; }
        var path = RemotePath(c, s.Remote.Id);
        if (path is null || fs.Stat(Abs(c, path)) is not null) { Forget(c, b); return true; }
        Forget(c, b);
        Log(Tr("Khôi phục"), path, s.Decision.Reason);
        return await CreateLocalAsync(c, s.Remote, path, ct);
    }

    private async Task<bool> ReuploadAsync(Ctx c, Step s, CancellationToken ct)
    {
        Forget(c, s.Base!);
        Log(Tr("Tải lên lại"), s.Path, s.Decision.Reason);
        return await UploadNewAsync(c, s.LocalEntry!, ct) || true;
    }

    private bool Converge(Ctx c, Step s, bool location = true)
    {
        if (s.LocalEntry is null || !SameAsScan(c, s.LocalEntry)) return false; // changed since the scan: next round
        if (s.Base is { } b)
        {
            if (s.Remote is null) return false;
            Record(b, s.Remote, NameMapper.NameOf(s.LocalEntry.Path), s.LocalEntry, location);
            Log(Tr("Đã khớp"), s.LocalEntry.Path, Tr("Nội dung giống máy chủ"));
            return true;
        }
        // Linked by a case-insensitive path: take the server's spelling so both sides end up identical.
        var local = s.LocalEntry!;
        var serverName = LocalName(c, s.Remote!);
        if (NameMapper.NameOf(local.Path) != serverName)
        {
            var to = NameMapper.Combine(NameMapper.ParentOf(local.Path), serverName);
            fs.Move(Abs(c, local.Path), Abs(c, to));
            local = fs.Stat(Abs(c, to)) is { } moved ? moved with { Path = to } : local with { Path = to };
        }
        var nb = new BaseItem { RootId = c.RootId };
        Record(nb, s.Remote!, serverName, local);
        Log(Tr("Đã khớp"), local.Path, Tr("Có sẵn ở cả hai phía"));
        c.Base.Add(nb);
        c.BaseByRemote[nb.RemoteId] = nb;
        return true;
    }

    private async Task<bool> MoveRemoteAsync(Ctx c, Step s, CancellationToken ct)
    {
        var b = s.Base!;
        var l = s.LocalEntry!;
        if (fs.Stat(Abs(c, l.Path)) is null) return false;
        var parentId = ParentRemoteIdForLocalPath(c, l.Path, out var ok);
        if (!ok) return false;
        var localName = NameMapper.NameOf(l.Path);
        var remoteName = localName == NameMapper.ToLocal(b.RemoteName) ? b.RemoteName : localName;
        RemoteItem r;
        // The server copy may have new content (handled after the move): the location did not change there, so the move is
        // guarded by the current revision, not the base one.
        var revision = s.Remote?.Revision ?? b.RemoteRevision;
        try { r = await remote.MoveAsync(b.RemoteId, revision, c.RootId, parentId, remoteName, ct); }
        catch (RemoteNameConflictException)
        {
            // The name is taken on the server: keep ours under the next free name, pushed next round.
            var parent = NameMapper.ParentOf(l.Path);
            var free = NameMapper.NextFree(localName, n => fs.Stat(Abs(c, NameMapper.Combine(parent, n))) is not null
                || c.Tree.Values.Any(t => t.ParentId == parentId && t.Id != b.RemoteId && string.Equals(LocalName(c, t), n, StringComparison.OrdinalIgnoreCase)));
            fs.Move(Abs(c, l.Path), Abs(c, NameMapper.Combine(parent, free)));
            Log(Tr("Đổi tên"), l.Path, Tr($"Trùng tên trên máy chủ, đổi thành \"{free}\""));
            return true;
        }
        catch (RemotePermanentException ex)
        {
            // Refused for good (e.g. it would put a folder inside itself after a move on the server): the server wins, the
            // local move is undone and the server's layout is applied next round.
            if (s.Remote is null || RemotePath(c, s.Remote.Id) is not { } back || fs.Stat(Abs(c, back)) is not null) throw;
            var backParent = NameMapper.ParentOf(back);
            if (backParent is not null && fs.Stat(Abs(c, backParent)) is not { IsFolder: true }) throw;
            if (backParent is not null && NameMapper.IsUnder(Abs(c, backParent), Abs(c, l.Path))) throw;
            fs.Move(Abs(c, l.Path), Abs(c, back));
            Log(Tr("Hoàn tác"), l.Path, Tr($"Máy chủ từ chối ({ex.Message}), trả về {back}"));
            return true;
        }
        state.UpsertRemote(c.RootId, r);
        c.Tree[r.Id] = r;
        c.RemoteLocalName[r.Id] = localName;
        b.ParentRemoteId = r.ParentId;
        b.RemoteName = r.Name;
        b.Name = localName;
        // Keep the base revision when the content is still to be reconciled (download next round compares hashes).
        b.RemoteRevision = s.Remote is { } known && known.Hash != b.Hash ? b.RemoteRevision : r.Revision;
        b.LastSyncedAt = clock.UtcNow; // Windows clears "in sync" on a rename: marked again at the end of the pass
        state.SaveItem(b);
        Log(Tr("Đổi tên/di chuyển"), l.Path);
        return true;
    }

    private bool MoveLocal(Ctx c, Step s)
    {
        var b = s.Base!;
        var r = s.Remote!;
        var from = s.LocalEntry?.Path ?? BasePath(c, b);
        if (from is null || fs.Stat(Abs(c, from)) is null) return false;
        if (LocalMoveTarget(c, r) is not { } to) return false;
        var name = NameMapper.NameOf(to);
        if (string.Equals(from, to, StringComparison.Ordinal)) { }
        else if (fs.Stat(Abs(c, to)) is not null && !string.Equals(from, to, StringComparison.OrdinalIgnoreCase)) return false; // occupied: next round
        else fs.Move(Abs(c, from), Abs(c, to));
        b.ParentRemoteId = r.ParentId;
        b.RemoteName = r.Name;
        b.Name = name;
        b.RemoteRevision = r.Revision;
        b.LastSyncedAt = clock.UtcNow; // Windows clears "in sync" on a rename: marked again at the end of the pass
        state.SaveItem(b);
        Log(Tr("Đổi tên/di chuyển"), to, Tr($"Từ {from}"));
        return true;
    }

    /// <summary>Where a server move puts the item locally: under its parent's current local location (null while that folder is not there).</summary>
    private string? LocalMoveTarget(Ctx c, RemoteItem r)
    {
        string? parentPath = null;
        if (r.ParentId is { } pid)
        {
            if (!c.BaseByRemote.TryGetValue(pid, out var pb)) return null;
            parentPath = BasePath(c, pb);
            if (parentPath is null || fs.Stat(Abs(c, parentPath)) is not { IsFolder: true }) return null;
        }
        return NameMapper.Combine(parentPath, LocalName(c, r));
    }

    /// <summary>
    /// Server moves that block each other locally (e.g. folder "F1" renamed to "a.txt" while the file "a.txt" moved into a new
    /// sub-folder of it): the item sitting on a target, itself waiting for its own server move, is renamed aside to a free name.
    /// Its base follows the local rename, so the next round still sees (and applies) its server move. (An item the user had moved there keeps
    /// its base: it is moved on both sides, and the server's place wins.)
    /// </summary>
    private bool ParkBlockingOccupant(Ctx c, List<Step> plan)
    {
        var pendingMoves = plan.Where(p => p.Decision.Has(SyncAction.MoveLocal) && p.Base is not null && p.Remote is not null).ToList();
        foreach (var step in pendingMoves.OrderBy(x => x.Depth))
        {
            var from = step.LocalEntry?.Path ?? BasePath(c, step.Base!);
            if (LocalMoveTarget(c, step.Remote!) is not { } target || from is null || string.Equals(from, target, StringComparison.OrdinalIgnoreCase)) continue;
            if (fs.Stat(Abs(c, target)) is null) continue;
            var occupant = pendingMoves.FirstOrDefault(o => o != step && string.Equals(o.LocalEntry?.Path ?? BasePath(c, o.Base!), target, StringComparison.OrdinalIgnoreCase));
            if (occupant is null) continue;
            var parent = NameMapper.ParentOf(target);
            var free = NameMapper.NextFree(NameMapper.NameOf(target), n => fs.Stat(Abs(c, NameMapper.Combine(parent, n))) is not null);
            fs.Move(Abs(c, target), Abs(c, NameMapper.Combine(parent, free)));
            if (occupant.LocalEntry is null || string.Equals(occupant.LocalEntry.Path, BasePath(c, occupant.Base!), StringComparison.Ordinal))
            {
                occupant.Base!.Name = free;
                state.SaveItem(occupant.Base);
            }
            Log(Tr("Đổi tên"), target, Tr($"Tạm đổi thành \"{free}\" để nhường chỗ cho mục khác trên máy chủ, sẽ chuyển về vị trí mới ở vòng sau"));
            return true;
        }
        return false;
    }

    private async Task<bool> DeleteRemoteAsync(Ctx c, Step s, CancellationToken ct)
    {
        var b = s.Base!;
        var path = BasePath(c, b) ?? s.Path;
        if (fs.Stat(Abs(c, path)) is not null) return false; // came back meanwhile
        if (b.IsFolder && c.Base.Any(x => x.ParentRemoteId == b.RemoteId)) return false; // children first
        await remote.DeleteAsync(b.RemoteId, b.RemoteRevision, ct);
        RemoveSubtree(c.RootId, b.RemoteId);
        foreach (var id in Subtree(c.Tree, b.RemoteId).ToList()) c.Tree.Remove(id);
        Forget(c, b);
        Log(Tr("Đã xóa trên BlueDrive"), path);
        return true;
    }

    private bool DeleteLocal(Ctx c, Step s)
    {
        var b = s.Base!;
        var l = s.LocalEntry;
        if (l is null) { Forget(c, b); return true; }
        if (b.IsFolder)
        {
            // Only an empty folder (children already handled) is removed; unsynced content keeps it, uploaded again next round.
            var inside = fs.Scan(Abs(c, l.Path)).Select(e => Rel(c.Dir, e.Path)).Where(p => !IsExcludedPath(p)).ToList();
            if (inside.Count > 0)
            {
                Forget(c, b);
                return true;
            }
        }
        else if (!LocalUnchanged(c, b, l.Path)) return false; // edited meanwhile: next round re-uploads it
        fs.Delete(Abs(c, l.Path));
        Forget(c, b);
        Log(Tr("Đã xóa trên máy"), l.Path, s.Decision.Reason);
        return true;
    }

    private async Task<bool> ConflictAsync(Ctx c, Step s, CancellationToken ct)
    {
        var l = s.LocalEntry!;
        var r = s.Remote!;
        if (!SameAsScan(c, l)) return false;
        WaitWhileOpen(c, l.Path); // the program would go on saving its copy under the original name
        var parent = NameMapper.ParentOf(l.Path);
        var stamp = TimeZoneInfo.ConvertTimeFromUtc(clock.UtcNow, _o.TimeZone);
        var name = NameMapper.ConflictName(NameMapper.NameOf(l.Path), _o.UserDisplayName, _o.DeviceName, stamp);
        name = NameMapper.NextFree(name, n => fs.Stat(Abs(c, NameMapper.Combine(parent, n))) is not null);
        var conflictPath = NameMapper.Combine(parent, name);
        // Keep the local edit under the conflict name (uploaded as a new file next round), take the server copy under the original name.
        fs.Move(Abs(c, l.Path), Abs(c, conflictPath));
        state.AddConflict(c.RootId, l.Path, conflictPath, "content");
        Log(Tr("Xung đột"), l.Path, Tr($"Bản trên máy được lưu thành \"{name}\""));
        if (s.Base is { } b)
        {
            var path = RemotePath(c, r.Id) ?? l.Path;
            var parent2 = NameMapper.ParentOf(path);
            if (fs.Stat(Abs(c, path)) is not null || (parent2 is not null && fs.Stat(Abs(c, parent2)) is not { IsFolder: true }))
            {
                // The server copy cannot be written yet: detach the base from the renamed local file (it must not follow it),
                // the server copy is restored next round.
                b.LocalFileId = null;
                b.LocalSize = -1;
                state.SaveItem(b);
                return true;
            }
            await WriteRemoteAsync(c, r, path, ct);
            Record(b, r, NameMapper.NameOf(path), fs.Stat(Abs(c, path)));
            return true;
        }
        return await CreateLocalAsync(c, r, null, ct); // the server's spelling of the name
    }

    private void QuarantineNew(Ctx c, LocalEntry l, string reason)
    {
        var target = NameMapper.Combine(IgnoreRules.NotSyncedFolder, l.Path);
        var targetParent = NameMapper.ParentOf(target)!;
        fs.CreateDirectory(Abs(c, targetParent));
        var free = NameMapper.NextFree(NameMapper.NameOf(target), n => fs.Stat(Abs(c, NameMapper.Combine(targetParent, n))) is not null);
        target = NameMapper.Combine(targetParent, free);
        fs.Move(Abs(c, l.Path), Abs(c, target));
        state.AddConflict(c.RootId, l.Path, target, "not_allowed");
        Log(Tr("Không đồng bộ được"), l.Path, Tr($"{reason} Đã chuyển vào: {target}"));
    }

    private async Task<bool> QuarantineAsync(Ctx c, Step s, CancellationToken ct)
    {
        var l = s.LocalEntry;
        var b = s.Base!;
        if (l is null || l.IsFolder) { Forget(c, b); return true; }
        var target = NameMapper.Combine(IgnoreRules.NotSyncedFolder, l.Path);
        var targetParent = NameMapper.ParentOf(target)!;
        fs.CreateDirectory(Abs(c, targetParent));
        var free = NameMapper.NextFree(NameMapper.NameOf(target), n => fs.Stat(Abs(c, NameMapper.Combine(targetParent, n))) is not null);
        target = NameMapper.Combine(targetParent, free);
        state.AddConflict(c.RootId, l.Path, target, s.Remote is null ? "access_revoked" : "read_only");
        if (s.Decision.Has(SyncAction.Download) && s.Remote is { } r)
        {
            fs.Copy(Abs(c, l.Path), Abs(c, target));
            await WriteRemoteAsync(c, r, l.Path, ct);
            Record(b, r, b.Name, fs.Stat(Abs(c, l.Path)), location: false);
        }
        else
        {
            fs.Move(Abs(c, l.Path), Abs(c, target));
            Forget(c, b);
        }
        Log(Tr("Không đồng bộ được"), l.Path, Tr($"{s.Decision.Reason} Bản trên máy: {target}"));
        return true;
    }
}
