using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using BlueDrive.Sync.Core;

namespace BlueDrive.Sync.Agent.FileProvider;

/// <summary>A top-level folder of the account in the File Provider domain (a workspace / root of the sync API).</summary>
public sealed record FileProviderRoot(string RootId, string Name, bool CanUpload);

/// <summary>
/// The .NET side of the macOS File Provider (Sync-Phase 10, files on demand like OneDrive on macOS): the Swift extension
/// (<c>desktop/macos/FileProvider</c>, an <c>NSFileProviderReplicatedExtension</c>) owns the files on the disk; it asks this bridge, over a
/// Unix socket in the app group's container, for the remote tree (items, children, changes since an anchor) and for the transfers
/// (download a file to a path it gives, upload a new file or version, create a folder, rename / move, delete). The bridge keeps the account's
/// remote tree in memory from the sync API's snapshot and change feed (the same <see cref="IRemoteStore"/> as the full sync engine), and
/// calls <see cref="Signal"/> when the tree changed so the system asks the extension for the changes (<c>signalEnumerator</c>, done by the
/// Swift helper). Protocol: one JSON object per line each way, <c>{"id":n,"op":"…",…}</c> → <c>{"id":n,"ok":true,"result":…}</c> or
/// <c>{"id":n,"ok":false,"error":{"code":"…","message":"…"}}</c>. docs: desktop/docs/sync-architecture.md section 15.
/// </summary>
public sealed class FileProviderBridge : IAsyncDisposable
{
    public const string RootContainer = "root";
    private const string RootPrefix = "r:";
    private const int ChangeLogLimit = 50_000;
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    private readonly IRemoteStore _remote;
    private readonly Func<CancellationToken, Task<IReadOnlyList<FileProviderRoot>>> _roots;
    private readonly string _socketPath;
    private readonly object _gate = new();
    private readonly Dictionary<string, (RemoteItem Item, string RootId)> _items = [];
    private readonly Dictionary<string, FileProviderRoot> _rootFolders = [];
    // Changes applied since the tree was loaded: what "changes since anchor" answers. An older anchor (or another generation) is expired.
    private readonly List<(long Seq, string Id, bool Deleted)> _log = [];
    private long _logSeq;
    private long _cursor;
    private int _generation = 1;
    private Socket? _listener;
    private readonly CancellationTokenSource _stop = new();
    private Task? _accept;
    private Task? _poll;
    private readonly SemaphoreSlim _wake = new(0);

    /// <summary>Raised when the tree changed (the host runs the Swift helper's "signal" so the system enumerates the changes).</summary>
    public event Action? Signal;
    /// <summary>A problem worth showing (the remote is unreachable, an item could not be uploaded).</summary>
    public event Action<string>? Problem;

    /// <summary>How often the change feed is read when nothing asks for it (pushes from the server call <see cref="RequestChanges"/>).</summary>
    public TimeSpan PollInterval { get; init; } = TimeSpan.FromSeconds(30);

    public FileProviderBridge(IRemoteStore remote, Func<CancellationToken, Task<IReadOnlyList<FileProviderRoot>>> roots, string socketPath)
    {
        _remote = remote;
        _roots = roots;
        _socketPath = socketPath;
    }

    /// <summary>The socket of an account's domain: short (macOS limits a socket path to 104 bytes), the same name the extension derives.</summary>
    public static string SocketPathFor(string groupContainer, Guid accountId) => Path.Combine(groupContainer, $"fp-{accountId:N}"[..11] + ".sock");

    public async Task StartAsync(CancellationToken ct = default)
    {
        await LoadAsync(ct);
        Directory.CreateDirectory(Path.GetDirectoryName(_socketPath)!);
        if (File.Exists(_socketPath)) File.Delete(_socketPath);
        _listener = new Socket(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified);
        _listener.Bind(new UnixDomainSocketEndPoint(_socketPath));
        _listener.Listen(16);
        if (!OperatingSystem.IsWindows()) File.SetUnixFileMode(_socketPath, UnixFileMode.UserRead | UnixFileMode.UserWrite);
        _accept = Task.Run(() => AcceptLoopAsync(_stop.Token));
        _poll = Task.Run(() => PollLoopAsync(_stop.Token));
    }

    /// <summary>The server announced changes (SignalR) or the user asked to sync now.</summary>
    public void RequestChanges() => _wake.Release();

    // ------------------------------------------------------------------------------------------------ remote tree

    private async Task LoadAsync(CancellationToken ct)
    {
        var roots = await _roots(ct);
        var items = new Dictionary<string, (RemoteItem, string)>();
        long cursor = long.MaxValue;
        foreach (var root in roots)
        {
            string? token = null;
            do
            {
                var page = await _remote.SnapshotAsync(root.RootId, token, null, ct);
                if (token is null) cursor = Math.Min(cursor, page.Cursor);
                foreach (var i in page.Items) items[i.Id] = (i, root.RootId);
                token = page.NextPageToken;
            } while (token is not null);
        }
        lock (_gate)
        {
            _items.Clear();
            foreach (var kv in items) _items[kv.Key] = kv.Value;
            _rootFolders.Clear();
            foreach (var r in roots) _rootFolders[r.RootId] = r;
            _cursor = cursor == long.MaxValue ? 0 : cursor;
            _log.Clear();
            _generation++;
        }
    }

    private async Task PollLoopAsync(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            try { await _wake.WaitAsync(PollInterval, ct); }
            catch (OperationCanceledException) { return; }
            try
            {
                if (await PullChangesAsync(ct)) Signal?.Invoke();
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { return; }
            catch (Exception ex) when (ex is RemoteTransientException or HttpRequestException or IOException) { Problem?.Invoke(Tr("Không kết nối được máy chủ BlueDrive.")); }
        }
    }

    /// <summary>Reads the change feed into the tree; true when something changed. A cursor too old (410) reloads everything (new generation).</summary>
    public async Task<bool> PullChangesAsync(CancellationToken ct)
    {
        long cursor;
        lock (_gate) cursor = _cursor;
        var changed = false;
        try
        {
            while (true)
            {
                var page = await _remote.ChangesAsync(cursor, ct);
                lock (_gate)
                {
                    foreach (var c in page.Changes)
                    {
                        if (c.Kind == RemoteChangeKind.Upsert && c.Item is { } item)
                        {
                            var root = c.RootId ?? (_items.TryGetValue(item.Id, out var known) ? known.RootId : null);
                            if (root is null || !_rootFolders.ContainsKey(root)) continue;
                            Put(item, root);
                        }
                        else if (c.Kind is RemoteChangeKind.Delete or RemoteChangeKind.AccessRevoked) RemoveSubtree(c.ItemId);
                        else if (c.Kind == RemoteChangeKind.PermissionChanged) _reloadWanted = true;
                        changed = true;
                    }
                    _cursor = page.NextCursor;
                }
                cursor = page.NextCursor;
                if (!page.HasMore) break;
            }
            if (changed && NeedsReload()) await LoadAsync(ct);
        }
        catch (RemoteCursorExpiredException)
        {
            await LoadAsync(ct);
            return true;
        }
        return changed;
    }

    // A permission change can make whole folders appear: the feed carries only the item, so list everything again (rare).
    private bool _reloadWanted;
    private bool NeedsReload()
    {
        lock (_gate)
        {
            var r = _reloadWanted;
            _reloadWanted = false;
            return r;
        }
    }

    private void Put(RemoteItem item, string rootId)
    {
        _items[item.Id] = (item, rootId);
        Log(item.Id, false);
    }

    private void RemoveSubtree(string id)
    {
        if (!_items.Remove(id)) return;
        Log(id, true);
        foreach (var child in _items.Values.Where(v => v.Item.ParentId == id).Select(v => v.Item.Id).ToList()) RemoveSubtree(child);
    }

    private void Log(string id, bool deleted)
    {
        _log.Add((++_logSeq, id, deleted));
        if (_log.Count > ChangeLogLimit) _log.RemoveRange(0, _log.Count - ChangeLogLimit);
    }

    private string Anchor => $"{_generation}:{_logSeq}";

    private JsonObject ItemJson(RemoteItem i, string rootId) => new()
    {
        ["id"] = i.Id,
        ["parent"] = i.ParentId ?? RootPrefix + rootId,
        ["name"] = i.Name,
        ["folder"] = i.IsFolder,
        ["revision"] = i.Revision,
        ["size"] = i.Size,
        ["modified"] = new DateTimeOffset(DateTime.SpecifyKind(i.ModifiedAt, DateTimeKind.Utc)).ToUnixTimeMilliseconds(),
        ["hash"] = i.Hash,
        ["canEdit"] = i.CanEdit,
        ["canDownload"] = i.CanDownload,
    };

    private static JsonObject RootJson(FileProviderRoot r) => new()
    {
        ["id"] = RootPrefix + r.RootId, ["parent"] = RootContainer, ["name"] = r.Name, ["folder"] = true, ["revision"] = 1, ["size"] = 0,
        ["modified"] = 0, ["hash"] = null, ["canEdit"] = r.CanUpload, ["canDownload"] = true,
    };

    private JsonObject? Find(string id)
    {
        if (id.StartsWith(RootPrefix, StringComparison.Ordinal))
            return _rootFolders.TryGetValue(id[RootPrefix.Length..], out var r) ? RootJson(r) : null;
        return _items.TryGetValue(id, out var v) ? ItemJson(v.Item, v.RootId) : null;
    }

    /// <summary>(root, parent id on the server) of a container the extension names: a root folder or a folder of the tree.</summary>
    private (string RootId, string? ParentId) Place(string container)
    {
        if (container.StartsWith(RootPrefix, StringComparison.Ordinal) && _rootFolders.TryGetValue(container[RootPrefix.Length..], out var r))
        {
            if (!r.CanUpload) throw new BridgeException("not_allowed", Tr("Bạn không có quyền thêm tệp vào đây."));
            return (r.RootId, null);
        }
        if (_items.TryGetValue(container, out var v) && v.Item.IsFolder) return (v.RootId, v.Item.Id);
        throw new BridgeException("no_such_item", Tr("Không tìm thấy thư mục."));
    }

    // ------------------------------------------------------------------------------------------------ protocol

    private async Task AcceptLoopAsync(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            Socket client;
            try { client = await _listener!.AcceptAsync(ct); }
            catch (Exception) when (ct.IsCancellationRequested) { return; }
            catch (SocketException) { continue; }
            _ = Task.Run(() => ServeAsync(client, ct), ct);
        }
    }

    private async Task ServeAsync(Socket client, CancellationToken ct)
    {
        await using var stream = new NetworkStream(client, ownsSocket: true);
        using var reader = new StreamReader(stream, new UTF8Encoding(false));
        await using var writer = new StreamWriter(stream, new UTF8Encoding(false)) { AutoFlush = true, NewLine = "\n" };
        while (!ct.IsCancellationRequested)
        {
            string? line;
            try { line = await reader.ReadLineAsync(ct); }
            catch (Exception) { return; }
            if (line is null) return;
            await writer.WriteLineAsync(await HandleAsync(line, ct));
        }
    }

    /// <summary>One request line → one response line (public for the tests: the socket only carries these lines).</summary>
    public async Task<string> HandleAsync(string line, CancellationToken ct)
    {
        JsonNode? id = null;
        try
        {
            var req = JsonNode.Parse(line)?.AsObject() ?? throw new BridgeException("bad_request", Tr("Yêu cầu không hợp lệ."));
            id = req["id"]?.DeepClone();
            var result = await DispatchAsync(req, ct);
            return new JsonObject { ["id"] = id, ["ok"] = true, ["result"] = result }.ToJsonString(Json);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            var (code, message) = ex switch
            {
                BridgeException b => (b.Code, b.Message),
                RemoteNotFoundException => ("no_such_item", Tr("Mục không còn trên máy chủ.")),
                RemoteNameConflictException => ("name_conflict", Tr("Đã có mục cùng tên.")),
                RemotePreconditionFailedException => ("version_conflict", Tr("Mục đã đổi trên máy chủ.")),
                RemoteCursorExpiredException => ("anchor_expired", Tr("Cần liệt kê lại.")),
                RemoteTransientException or HttpRequestException or IOException => ("server_unreachable", Tr("Không kết nối được máy chủ BlueDrive.")),
                RemotePermanentException p => ("not_allowed", p.Message),
                JsonException => ("bad_request", Tr("Yêu cầu không hợp lệ.")),
                _ => ("failed", ex.Message),
            };
            return new JsonObject { ["id"] = id, ["ok"] = false, ["error"] = new JsonObject { ["code"] = code, ["message"] = message } }.ToJsonString(Json);
        }
    }

    private static string Str(JsonObject req, string key) => req[key]?.GetValue<string>() ?? throw new BridgeException("bad_request", Tr($"Thiếu {key}."));

    private async Task<JsonNode?> DispatchAsync(JsonObject req, CancellationToken ct)
    {
        switch (Str(req, "op"))
        {
            case "item":
                lock (_gate)
                {
                    var id = Str(req, "item");
                    if (id == RootContainer) return new JsonObject { ["id"] = RootContainer, ["parent"] = RootContainer, ["name"] = "BlueDrive", ["folder"] = true, ["canEdit"] = false };
                    return Find(id) ?? throw new BridgeException("no_such_item", Tr("Không tìm thấy mục."));
                }
            case "list":
                lock (_gate)
                {
                    var parent = Str(req, "parent");
                    if (parent == RootContainer) return new JsonArray(_rootFolders.Values.OrderBy(r => r.Name).Select(r => (JsonNode)RootJson(r)).ToArray());
                    if (Find(parent) is null) throw new BridgeException("no_such_item", Tr("Không tìm thấy thư mục."));
                    return new JsonArray(_items.Values.Where(v => (v.Item.ParentId ?? RootPrefix + v.RootId) == parent)
                        .Select(v => (JsonNode)ItemJson(v.Item, v.RootId)).ToArray());
                }
            case "all":
                // The working set: every item (the system keeps the metadata, contents come on demand).
                lock (_gate)
                    return new JsonObject
                    {
                        ["anchor"] = Anchor,
                        ["items"] = new JsonArray(_rootFolders.Values.Select(r => (JsonNode)RootJson(r))
                            .Concat(_items.Values.Select(v => (JsonNode)ItemJson(v.Item, v.RootId))).ToArray()),
                    };
            case "anchor":
                lock (_gate) return Anchor;
            case "changes":
                return Changes(Str(req, "since"));
            case "fetch":
                return await FetchAsync(Str(req, "item"), Str(req, "path"), ct);
            case "create":
                return await CreateAsync(Str(req, "parent"), Str(req, "name"), req["folder"]?.GetValue<bool>() == true, req["path"]?.GetValue<string>(), ct);
            case "modify":
                return await ModifyAsync(Str(req, "item"), req["revision"]?.GetValue<long>() ?? 0, req["path"]?.GetValue<string>(),
                    req["name"]?.GetValue<string>(), req["parent"]?.GetValue<string>(), ct);
            case "delete":
                await DeleteAsync(Str(req, "item"), req["revision"]?.GetValue<long>() ?? 0, ct);
                return null;
            default:
                throw new BridgeException("bad_request", Tr("Thao tác không hỗ trợ."));
        }
    }

    private JsonObject Changes(string since)
    {
        lock (_gate)
        {
            var parts = since.Split(':');
            if (parts.Length != 2 || !int.TryParse(parts[0], out var gen) || !long.TryParse(parts[1], out var seq) || gen != _generation
                || (seq < _logSeq && (_log.Count == 0 || _log[0].Seq > seq + 1)))
                throw new BridgeException("anchor_expired", Tr("Cần liệt kê lại."));
            var touched = _log.Where(l => l.Seq > seq).GroupBy(l => l.Id).Select(g => g.Last()).ToList();
            var updated = new JsonArray();
            var deleted = new JsonArray();
            foreach (var t in touched)
            {
                if (!t.Deleted && Find(t.Id) is { } item) updated.Add(item);
                else if (t.Deleted) deleted.Add(t.Id);
            }
            return new JsonObject { ["anchor"] = Anchor, ["updated"] = updated, ["deleted"] = deleted };
        }
    }

    private async Task<JsonNode?> FetchAsync(string id, string path, CancellationToken ct)
    {
        RemoteItem item;
        lock (_gate)
        {
            if (!_items.TryGetValue(id, out var v) || v.Item.IsFolder) throw new BridgeException("no_such_item", Tr("Không tìm thấy tệp."));
            item = v.Item;
        }
        if (!item.CanDownload) throw new BridgeException("not_allowed", Tr("Tệp chỉ xem: mở trên web."));
        var tmp = path + ".bluedrive-part";
        await using (var f = new FileStream(tmp, FileMode.Create, FileAccess.Write, FileShare.None))
            await _remote.DownloadAsync(id, f, ct);
        File.Move(tmp, path, overwrite: true);
        lock (_gate) return Find(id);
    }

    private static async Task<(Stream Data, string Hash)> ReadAsync(string path, CancellationToken ct)
    {
        var data = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 1 << 16, FileOptions.Asynchronous);
        var hash = Convert.ToHexStringLower(await SHA256.HashDataAsync(data, ct));
        data.Position = 0;
        return (data, hash);
    }

    private async Task<JsonNode?> CreateAsync(string parent, string name, bool folder, string? path, CancellationToken ct)
    {
        (string RootId, string? ParentId) place;
        lock (_gate) place = Place(parent);
        RemoteItem item;
        if (folder) item = await _remote.CreateFolderAsync(place.RootId, place.ParentId, name, ct);
        else
        {
            if (path is null) throw new BridgeException("bad_request", Tr("Thiếu nội dung tệp."));
            var (data, hash) = await ReadAsync(path, ct);
            await using (data) item = await _remote.UploadNewAsync(place.RootId, place.ParentId, name, data, hash, ct);
        }
        lock (_gate)
        {
            Put(item, place.RootId);
            return Find(item.Id);
        }
    }

    private async Task<JsonNode?> ModifyAsync(string id, long revision, string? path, string? name, string? parent, CancellationToken ct)
    {
        (RemoteItem Item, string RootId) current;
        lock (_gate)
        {
            if (!_items.TryGetValue(id, out current)) throw new BridgeException("no_such_item", Tr("Không tìm thấy mục."));
        }
        if (!current.Item.CanEdit) throw new BridgeException("not_allowed", Tr("Bạn chỉ có quyền xem mục này."));
        var item = current.Item;
        var rev = revision > 0 ? revision : item.Revision;
        if (path is not null && !item.IsFolder)
        {
            var (data, hash) = await ReadAsync(path, ct);
            await using (data) item = await _remote.UploadVersionAsync(id, rev, data, hash, ct);
            rev = item.Revision;
        }
        var newName = name ?? item.Name;
        var root = current.RootId;
        var newParent = item.ParentId;
        if (parent is not null && parent != (item.ParentId ?? RootPrefix + current.RootId))
        {
            (string RootId, string? ParentId) place;
            lock (_gate) place = Place(parent);
            root = place.RootId;
            newParent = place.ParentId;
        }
        if (newName != item.Name || newParent != item.ParentId || root != current.RootId)
            item = await _remote.MoveAsync(id, rev, root, newParent, newName, ct);
        lock (_gate)
        {
            Put(item, root);
            return Find(id);
        }
    }

    private async Task DeleteAsync(string id, long revision, CancellationToken ct)
    {
        RemoteItem item;
        lock (_gate)
        {
            if (!_items.TryGetValue(id, out var v)) return; // already gone: deleting is done
            item = v.Item;
        }
        try { await _remote.DeleteAsync(id, revision > 0 ? revision : item.Revision, ct); }
        catch (RemoteNotFoundException) { }
        lock (_gate) RemoveSubtree(id);
    }

    public async ValueTask DisposeAsync()
    {
        await _stop.CancelAsync();
        _listener?.Dispose();
        foreach (var t in new[] { _accept, _poll })
            if (t is not null)
            {
                try { await t; }
                catch (OperationCanceledException) { }
            }
        if (File.Exists(_socketPath))
        {
            try { File.Delete(_socketPath); }
            catch (IOException) { }
        }
        _stop.Dispose();
        _wake.Dispose();
    }
}

public sealed class BridgeException(string code, string message) : Exception(message)
{
    public string Code { get; } = code;
}
