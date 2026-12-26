using BlueDrive.Sync.Agent;
using BlueDrive.Sync.Client;
using BlueDrive.Sync.Core;

namespace BlueDrive.Desktop.Services;

/// <summary>Current transfer shown in the flyout ("Đang tải lên báo cáo.docx — 45%").</summary>
public sealed record TransferInfo(string Name, bool Upload, long Done, long Total)
{
    public int Percent => Total > 0 ? (int)Math.Clamp(Done * 100 / Total, 0, 100) : 0;
}

/// <summary>One signed-in account while the app runs: its config, agent, and a read-only view of its state for the UI.</summary>
public sealed class AccountSession : IAsyncDisposable, IBackupAccount
{
    private readonly AccountStore _store;
    private readonly object _readGate = new();
    private SyncStateDb? _reader;

    public AccountConfig Config { get; private set; }
    /// <summary>"Kho cá nhân": its own sign-in, apart from the sync engine.</summary>
    public PersonalVault Vault { get; }
    public SyncAgent Agent { get; }
    public IOnDemandPlatform? Platform { get; private set; }
    /// <summary>macOS files on demand (File Provider domain) when the account uses it.</summary>
    public MacFileProvider? FileProvider { get; private set; }
    private bool MacOnDemand => Config.OnDemand && MacFileProvider.Available;
    public TransferInfo? Transfer { get; private set; }

    /// <summary>Raised (on a background thread) whenever status, activity or transfer progress changed.</summary>
    public event Action<AccountSession>? Changed;
    /// <summary>(title, text) worth a Windows notification: new conflict, error needing action, sign-in needed, almost out of space.</summary>
    public event Action<string, string>? Notify;

    public AccountSession(AccountStore store, AccountConfig config, AppSettings settings, BandwidthLimiter up, BandwidthLimiter down, string appVersion)
    {
        _store = store;
        Config = config;
        var transfer = new RemoteStoreOptions
        {
            UploadLimit = up, DownloadLimit = down,
            Progress = (name, upload, done, total) =>
            {
                Transfer = done >= total && total > 0 ? null : new TransferInfo(name, upload, done, total);
                Changed?.Invoke(this);
            },
        };
        Agent = new SyncAgent(new AgentOptions
        {
            Server = new Uri(config.ServerUrl), SyncFolder = config.SyncFolder, StateDbPath = store.StateDbPath(config.Id), Tokens = store.Tokens(config.Id),
            UserDisplayName = config.DisplayName, Organization = config.Organization, AppVersion = appVersion, AccountId = config.Id, Transfer = transfer,
            ParallelTransfers = settings.ParallelTransfers,
            LanSync = settings.LanSync,
            OnDemand = config.OnDemand && CloudFiles.Supported(config.SyncFolder) && !MacFileProvider.Available ? ctx => Platform = NewPlatform(ctx, appVersion) : null,
            RemoteOnly = config.OnDemand && MacFileProvider.Available,
        });
        Vault = new PersonalVault(config.ServerUrl, store.Tokens(config.Id), Path.Combine(store.AccountDir(config.Id), "vault-open"),
            new RemoteStoreOptions { UploadLimit = up, DownloadLimit = down });
        Agent.StatusChanged += s =>
        {
            if (s.State is AgentState.Revoked or AgentState.Wiped) _ = Vault.WipeAsync();
        };
        if (MacOnDemand)
        {
            FileProvider = new MacFileProvider(config.Id, Agent.Remote);
            Agent.RemoteChanged += FileProvider.RequestChanges;
            // Revoked or wiped: the domain and its local copies go (spec 3.4), as the sync folder would in full sync mode.
            Agent.StatusChanged += s =>
            {
                if (s.State is AgentState.Revoked or AgentState.Wiped) _ = MacFileProvider.RemoveAsync(Config.Id);
            };
        }
        var lastConflicts = -1;
        var lastState = AgentState.Starting;
        var quotaWarned = false;
        Agent.StatusChanged += s =>
        {
            if (s.State != AgentState.Syncing) Transfer = null;
            var conflicts = Conflicts().Count;
            if (lastConflicts >= 0 && conflicts > lastConflicts)
                Notify?.Invoke(Tr("Có xung đột mới"), Tr("Một tệp đã bị sửa ở cả máy này và nơi khác. BlueDrive đã giữ cả hai bản — mở BlueDrive để chọn bản giữ lại."));
            lastConflicts = conflicts;
            if (s.State != lastState && s.State is AgentState.NeedsSignIn or AgentState.Revoked or AgentState.UpdateRequired or AgentState.Error)
                Notify?.Invoke(StateTitle(s.State), s.Message);
            // Out of space (413): the changes stay on this computer and go up once space is freed (spec 6.5).
            var full = s.Problems.FirstOrDefault(p => OutOfSpace.Any(t => p.Contains(t, StringComparison.Ordinal)));
            if (full is not null && !quotaWarned)
                Notify?.Invoke(Tr("Hết dung lượng BlueDrive"), Tr("Một số tệp chưa tải lên được vì hết dung lượng. Thay đổi vẫn được giữ trên máy và sẽ tự tải lên khi có chỗ trống."));
            quotaWarned = full is not null;
            if (s.State == AgentState.Idle && QuotaPercent >= 95 && lastState == AgentState.Syncing)
                Notify?.Invoke(Tr("Sắp hết dung lượng"), Tr($"Bạn đã dùng {QuotaPercent}% dung lượng BlueDrive."));
            lastState = s.State;
            Changed?.Invoke(this);
        };
        Agent.Activity += (_, _) => Changed?.Invoke(this);
        Agent.StatusChanged += s =>
        {
            if (s.State == AgentState.Idle)
            {
                _ = CheckSharesAsync();
                _ = RefreshEditingAsync();
            }
        };
        _editingTimer = new Timer(_ => _ = RefreshEditingAsync(), null, TimeSpan.FromSeconds(20), TimeSpan.FromSeconds(30));
        WatchOfficeLocks();
        if (config.Paused) Agent.Pause(true);
    }

    private IOnDemandPlatform NewPlatform(OnDemandContext ctx, string version) =>
        CloudFiles.NewPlatform(ctx, version, (path, message) => Notify?.Invoke("BlueDrive", $"{path}: {message}"));

    public async Task StartAsync()
    {
        await Agent.StartAsync();
        if (FileProvider is not null) await FileProvider.StartAsync(string.IsNullOrWhiteSpace(Config.Organization) ? Config.DisplayName : Config.Organization);
        if (Config.Organization is null) _ = LearnOrganizationAsync();
    }

    /// <summary>Accounts added before the folder was named after the organisation learn it (Explorer shows it from the next start).</summary>
    private async Task LearnOrganizationAsync()
    {
        try
        {
            var me = await Agent.Remote.MeAsync(CancellationToken.None);
            if (string.IsNullOrWhiteSpace(me.OrganizationName)) return;
            Config = Config with { Organization = me.OrganizationName.Trim() };
            _store.Save(Config);
        }
        catch (Exception ex) when (ex is Sync.Core.RemoteTransientException or Sync.Core.RemotePermanentException or HttpRequestException or IOException) { }
    }

    // ---------------------------------------------------------------- co-editing (spec 13A)

    private readonly Timer _editingTimer;
    private FileSystemWatcher? _locks;
    private int _refreshingEditing;

    /// <summary>Documents of this account being co-edited online now (remote id → name, editors).</summary>
    public IReadOnlyDictionary<string, BlueDriveApi.EditingFile> Editing { get; private set; } = new Dictionary<string, BlueDriveApi.EditingFile>();

    /// <summary>A document being co-edited online was opened from this computer in Word / Excel / PowerPoint: (local path, editors).</summary>
    public event Action<string, IReadOnlyList<string>>? CoEditWarning;

    private async Task RefreshEditingAsync()
    {
        if (Interlocked.Exchange(ref _refreshingEditing, 1) == 1) return;
        try
        {
            var list = await Agent.Api.EditingAsync();
            var next = list.ToDictionary(e => e.FileId.ToString(), e => e);
            if (!next.Keys.ToHashSet().SetEquals(Editing.Keys) || next.Any(e => !Editing.TryGetValue(e.Key, out var old) || !old.Editors.SequenceEqual(e.Value.Editors)))
            {
                Editing = next;
                Changed?.Invoke(this);
            }
            await ApplyExplorerStatesAsync();
        }
        catch (Exception ex) when (ex is RemoteTransientException or RemotePermanentException or RemoteNotFoundException or SignInRequiredException) { }
        finally { Interlocked.Exchange(ref _refreshingEditing, 0); }
    }

    private Dictionary<string, string> _explorerStates = new(StringComparer.OrdinalIgnoreCase);
    /// <summary>How the server's refusals for lack of space start (ServerText.en.json), in both of its languages.</summary>
    private static readonly string[] OutOfSpace = ["Not enough storage", "Không đủ dung lượng"];
    private static string ErrorPrefix => Tr("Lỗi đồng bộ — ");
    private static string ConflictText => Tr("Có xung đột — mở BlueDrive để chọn bản giữ lại");

    /// <summary>
    /// Explorer shows BlueDrive's own state next to the sync status (spec 7.2): "Đang được … chỉnh sửa trực tuyến" for documents being
    /// co-edited, "Có xung đột" on conflict copies. Files On-Demand accounts (registered sync root) only; only the changes are written.
    /// </summary>
    private async Task ApplyExplorerStatesAsync()
    {
        if (Platform is null) return;
        var wanted = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var (id, e) in Editing)
            if (Read(db => LocalIndex.AbsPathOf(db, Config.SyncFolder, id), null) is { } path)
                wanted[path] = Tr($"Đang được {string.Join(", ", e.Editors.Take(3))} chỉnh sửa trực tuyến");
        foreach (var c in Conflicts()) wanted[Agent.LocalPathOf(c.RootId, c.ConflictPath)] = ConflictText;
        // Refused by the server (format not allowed, out of space, no right…): the file says why instead of looking like it is still syncing.
        foreach (var p in Agent.Status.Problems)
            if (ProblemPath(p) is { } rel)
                wanted.TryAdd(Locate("", rel), ErrorPrefix + p[(rel.Length + 2)..]);
        foreach (var (path, text) in wanted.Where(w => !_explorerStates.TryGetValue(w.Key, out var old) || old != w.Value)
                     .Concat(_explorerStates.Where(o => !wanted.ContainsKey(o.Key)).Select(o => new KeyValuePair<string, string>(o.Key, null!))))
        {
            var kind = text is null ? CloudFiles.StatusKind.Info
                : text.StartsWith(ErrorPrefix, StringComparison.Ordinal) ? CloudFiles.StatusKind.Error
                : text.StartsWith(ConflictText, StringComparison.Ordinal) ? CloudFiles.StatusKind.Warning
                : CloudFiles.StatusKind.Info;
            try { await CloudFiles.SetStatusAsync(path, text, kind); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Runtime.InteropServices.COMException or ArgumentException
                                           or FileNotFoundException) { }
        }
        _explorerStates = wanted;
    }

    /// <summary>
    /// Soft lock: Office creates its owner file "~$…" next to a document when it opens it. If that document is being co-edited online, the
    /// local edits would end as a conflict copy: warn and offer the co-editing mode.
    /// </summary>
    private void WatchOfficeLocks()
    {
        if (!Directory.Exists(Config.SyncFolder)) return;
        try
        {
            _locks = new FileSystemWatcher(Config.SyncFolder, "~$*") { IncludeSubdirectories = true, NotifyFilter = NotifyFilters.FileName };
            _locks.Created += (_, e) => _ = OnOfficeLockAsync(e.FullPath);
            _locks.EnableRaisingEvents = true;
        }
        catch (Exception ex) when (ex is IOException or ArgumentException or UnauthorizedAccessException) { }
    }

    /// <summary>The document an Office owner file belongs to: Word drops the first two characters of long names ("~$o cáo.docx"), Excel keeps them.</summary>
    public static string? DocumentForLock(string lockPath)
    {
        var dir = Path.GetDirectoryName(lockPath);
        var tail = Path.GetFileName(lockPath)[2..];
        if (dir is null || tail.Length == 0 || !Directory.Exists(dir)) return null;
        var exact = Path.Combine(dir, tail);
        if (File.Exists(exact)) return exact;
        return Directory.EnumerateFiles(dir).FirstOrDefault(f => !Path.GetFileName(f).StartsWith("~$", StringComparison.Ordinal)
                                                               && Path.GetFileName(f).EndsWith(tail, StringComparison.OrdinalIgnoreCase)
                                                               && Path.GetFileName(f).Length == tail.Length + 2);
    }

    private async Task OnOfficeLockAsync(string lockPath)
    {
        if (DocumentForLock(lockPath) is not { } doc || FindItem(doc) is not { } hit) return;
        await RefreshEditingAsync();
        if (Editing.TryGetValue(hit.Item.RemoteId, out var e) && e.Editors.Count > 0) CoEditWarning?.Invoke(doc, e.Editors);
    }

    // Only what arrives while the app runs; at most once a minute.
    private DateTime _sharesSince = DateTime.UtcNow;
    private DateTime _sharesChecked = DateTime.MinValue;
    private int _checkingShares;

    /// <summary>"Chia sẻ mới cho bạn" (spec 8.2): new share notifications of the server become system notifications.</summary>
    private async Task CheckSharesAsync()
    {
        if (DateTime.UtcNow - _sharesChecked < TimeSpan.FromMinutes(1) || Interlocked.Exchange(ref _checkingShares, 1) == 1) return;
        try
        {
            _sharesChecked = DateTime.UtcNow;
            var fresh = (await Agent.Api.UnreadNotificationsAsync())
                .Where(n => n.Type == "share" && DateTime.SpecifyKind(n.CreatedAt, DateTimeKind.Utc) > _sharesSince).OrderBy(n => n.CreatedAt).ToList();
            if (fresh.Count == 0) return;
            _sharesSince = DateTime.SpecifyKind(fresh[^1].CreatedAt, DateTimeKind.Utc);
            foreach (var n in fresh.TakeLast(3)) Notify?.Invoke(Tr("Chia sẻ mới cho bạn"), n.Title);
        }
        catch (Exception ex) when (ex is RemoteTransientException or RemotePermanentException or RemoteNotFoundException or SignInRequiredException) { }
        finally { Interlocked.Exchange(ref _checkingShares, 0); }
    }

    public static string StateTitle(AgentState s) => s switch
    {
        AgentState.NeedsSignIn or AgentState.Revoked => Tr("Cần đăng nhập lại"),
        AgentState.UpdateRequired => Tr("Cần cập nhật BlueDrive"),
        AgentState.Error => Tr("BlueDrive gặp lỗi"),
        _ => "BlueDrive",
    };

    /// <summary>The personal root's quota (Tài liệu của tôi): "Đã dùng 1,2 GB / 10 GB".</summary>
    public HttpRemoteStore.RootDto? Personal => Agent.Roots.FirstOrDefault(r => r.Kind == "personal");

    private (DateTime At, long Bytes)? _progressStart;

    /// <summary>What the running pass still has to transfer and the speed seen so far in it (for the time estimate).</summary>
    public (int Files, long Bytes, double? BytesPerSecond) SyncProgress()
    {
        var (files, bytes) = Agent.Engine.Remaining;
        if (files == 0)
        {
            _progressStart = null;
            return (0, 0, null);
        }
        var now = DateTime.UtcNow;
        if (_progressStart is not { } start || bytes > start.Bytes)
        {
            _progressStart = (now, bytes);
            return (files, bytes, null);
        }
        var seconds = (now - start.At).TotalSeconds;
        return (files, bytes, seconds >= 2 && start.Bytes > bytes ? (start.Bytes - bytes) / seconds : null);
    }

    public int QuotaPercent => Personal is { QuotaBytes: > 0 } p ? (int)Math.Min(100, p.UsedBytes * 100 / p.QuotaBytes) : 0;

    // ---------------------------------------------------------------- read-only state for the UI (own connection: the engine runs elsewhere)

    private T Read<T>(Func<SyncStateDb, T> read, T fallback)
    {
        var path = _store.StateDbPath(Config.Id);
        if (!File.Exists(path)) return fallback;
        lock (_readGate)
        {
            try
            {
                _reader ??= new SyncStateDb(path);
                return read(_reader);
            }
            catch (Microsoft.Data.Sqlite.SqliteException) { return fallback; }
        }
    }

    /// <summary>The BlueDrive item at a path of this account's folder (context menu commands), or null when not synced (yet).</summary>
    public LocalIndex.Hit? FindItem(string absPath) => Read(db => LocalIndex.Find(db, Config.SyncFolder, absPath), null);

    // ---------------------------------------------------------------- folder backup (OD-107)

    Guid IBackupAccount.Id => Config.Id;
    string IBackupAccount.SyncFolder => Config.SyncFolder;
    string? IBackupAccount.PersonalFolder => Personal is { } p && RootStates().FirstOrDefault(r => r.RootId == p.RootId && r.Enabled) is { LocalPath.Length: > 0 } r
        ? Path.Combine(Path.GetFullPath(Config.SyncFolder), r.LocalPath.Replace('/', Path.DirectorySeparatorChar))
        : null;
    long? IBackupAccount.FreeBytes => Personal is { QuotaBytes: > 0 } p ? p.QuotaBytes - p.UsedBytes : null;
    bool IBackupAccount.IsExcluded(string name) => Personal is { } p && ExcludedFoldersOf(p.RootId) is { Count: > 0 } excluded
        && FoldersOf(p.RootId).Any(f => excluded.Contains(f.Id) && string.Equals(f.Name, name, StringComparison.OrdinalIgnoreCase));
    string? IBackupAccount.RemoteIdOf(string path) => FindItem(path)?.Item.RemoteId;
    string? IBackupAccount.PathOf(string remoteId) => Read(db => LocalIndex.AbsPathOf(db, Config.SyncFolder, remoteId), null);

    /// <summary>
    /// "Sync" on the web (OD-106): makes sure the library (or the folder in it) is synced on this computer and returns where it is, waiting
    /// for it to appear when it was left out; null when it is not there in time. <paramref name="root"/> is one of this account's roots.
    /// </summary>
    public async Task<string?> ShowOnThisComputerAsync(HttpRemoteStore.RootDto root, Guid? folderId, TimeSpan timeout, CancellationToken ct = default)
    {
        if (Agent.ExcludedRoots.Contains(root.RootId)) await Agent.SetRootIncludedAsync(root.RootId, include: true, ct);
        for (var until = DateTime.UtcNow + timeout; ;)
        {
            var path = folderId is { } id
                ? ((IBackupAccount)this).PathOf(id.ToString())
                : RootStates().FirstOrDefault(r => r.RootId == root.RootId && r.Enabled) is { } r ? Agent.LocalPathOf(r.RootId, "") : null;
            if (path is not null && Directory.Exists(path)) return path;
            if (DateTime.UtcNow >= until) return null;
            // Each time: the folders of a library that was left out are only known once it has been listed again.
            if (folderId is { } f) await Agent.ShowFolderAsync(root.RootId, f.ToString(), ct);
            await Task.Delay(500, ct);
        }
    }

    public bool Owns(string absPath)
    {
        var rel = Path.GetRelativePath(Path.GetFullPath(Config.SyncFolder), Path.GetFullPath(absPath));
        return !rel.StartsWith("..", StringComparison.Ordinal) && !Path.IsPathRooted(rel);
    }

    public IReadOnlyList<ActivityEntry> Activity(int take = 30) => Read(db => db.Activity(take), []);

    public IReadOnlyList<ConflictEntry> Conflicts() => Read(db => db.Conflicts(), []);

    public IReadOnlyList<RootState> RootStates() => Read(db => db.Roots(), []);

    /// <summary>Folders of a root (selective sync tree) and the ones left out of this computer.</summary>
    public IReadOnlyList<RemoteItem> FoldersOf(string rootId) => Read(db => db.RemoteTree(rootId).Values.Where(i => i.IsFolder).ToList(), []);

    public IReadOnlySet<string> ExcludedFoldersOf(string rootId) => Read(db =>
        db.GetAccount(SyncEngine.ExcludedFoldersKey(rootId)) is { } json
            ? System.Text.Json.JsonSerializer.Deserialize<HashSet<string>>(json) ?? []
            : new HashSet<string>(), (IReadOnlySet<string>)new HashSet<string>());

    /// <summary>Absolute path of an activity / conflict path (stored relative to its root, or to the sync folder).</summary>
    /// <summary>"path: message" problems of the agent → the path (null for problems not about one item).</summary>
    internal static string? ProblemPath(string problem)
    {
        var sep = problem.IndexOf(": ", StringComparison.Ordinal);
        return sep > 0 ? problem[..sep] : null;
    }

    public string Locate(string rootIdOrEmpty, string path)
    {
        if (rootIdOrEmpty.Length > 0) return Agent.LocalPathOf(rootIdOrEmpty, path);
        var direct = Path.Combine(Agent.SyncFolder, path.Replace('/', '\\'));
        if (File.Exists(direct) || Directory.Exists(direct)) return direct;
        foreach (var r in RootStates())
        {
            var p = Agent.LocalPathOf(r.RootId, path);
            if (File.Exists(p) || Directory.Exists(p)) return p;
        }
        return direct;
    }

    public void SetPaused(TimeSpan? duration)
    {
        Agent.PauseFor(duration);
        Config = Config with { Paused = duration == Timeout.InfiniteTimeSpan };
        _store.Save(Config);
        Changed?.Invoke(this);
    }

    public async ValueTask DisposeAsync()
    {
        _locks?.Dispose();
        await _editingTimer.DisposeAsync();
        await Vault.DisposeAsync();
        await Agent.DisposeAsync();
        if (FileProvider is not null) await FileProvider.DisposeAsync();
        lock (_readGate) _reader?.Dispose();
    }
}

/// <summary>Files On-Demand needs Windows 10 1809+ and an NTFS volume (FAT32 / exFAT / network drives: full sync, spec 7.3).</summary>
/// <summary>Kept for callers: Files On-Demand availability (see <see cref="CloudFiles.Supported"/>).</summary>
public static class OnDemandSupport
{
    public static bool IsSupported(string folder) => CloudFiles.Supported(folder);
}

