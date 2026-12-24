using System.Collections.Concurrent;
using System.Text;
using System.Text.Json;
using BlueDrive.Sync.Client;
using BlueDrive.Sync.Core;
using Serilog;

namespace BlueDrive.Desktop.Services;

/// <summary>
/// OD-013: the Personal Vault on this computer. It has a sign-in of its own (two steps, kept in memory only), so the sync engine never sees
/// it: nothing of the vault is synced. Files that were opened are copies in <c>vault-open</c>; what is saved in them goes up as a new version,
/// and they are deleted when the vault closes. A copy whose changes could not be sent is never deleted: it goes up the next time it opens.
/// </summary>
public sealed class PersonalVault : IAsyncDisposable
{
    public static readonly TimeSpan CheckEvery = TimeSpan.FromSeconds(15);
    /// <summary>A file written this recently may still be being saved.</summary>
    public TimeSpan Settle { get; init; } = TimeSpan.FromSeconds(2);

    private readonly Uri _server;
    private readonly ITokenStore _account;
    private readonly string _dir;
    private readonly RemoteStoreOptions _transfer;
    private readonly HttpMessageHandler? _handler;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private readonly Timer _timer;
    private readonly ConcurrentDictionary<string, (DateTime Written, long Size)> _seen = new();
    private HttpClient? _http;
    private BlueDriveApi? _api;
    private HttpRemoteStore? _store;
    private volatile bool _touched;

    public PersonalVault(string server, ITokenStore account, string dir, RemoteStoreOptions transfer, HttpMessageHandler? handler = null)
    {
        _server = BlueDriveHttp.Normalize(new Uri(server));
        _account = account;
        _dir = dir;
        _transfer = transfer;
        _handler = handler;
        // Copies left by a crash.
        Clean();
        _timer = new Timer(_ => _ = TickAsync(), null, CheckEvery, CheckEvery);
    }

    public Guid? WorkspaceId { get; private set; }
    public bool IsOpen => _api is not null;

    /// <summary>Opened, closed, or something to tell (background thread).</summary>
    public event Action? Changed;
    /// <summary>Why the last change of an opened file was not sent.</summary>
    public string? Problem { get; private set; }

    private (BlueDriveApi Api, HttpRemoteStore Store, Guid Vault) Need() =>
        _api is { } api && _store is { } store && WorkspaceId is { } id ? (api, store, id) : throw new RemotePermanentException(Tr("Kho cá nhân đang khoá."), 403);

    /// <summary>Signs in again with two steps in the browser, then opens the vault.</summary>
    public async Task UnlockAsync(Action<Uri>? openBrowser = null, CancellationToken ct = default)
    {
        if (IsOpen) return;
        var mine = _account.Load() ?? throw new SignInRequiredException(Tr("Chưa đăng nhập BlueDrive Desktop."));
        var auth = new DesktopAuthenticator(_server, _handler);
        var tokens = await auth.ConfirmAsync(Environment.MachineName, openBrowser, TimeSpan.FromMinutes(10), ct);
        if (Subject(tokens.AccessToken) is not { } who || who != Subject(mine.AccessToken))
            throw new RemotePermanentException(Tr("Bạn vừa đăng nhập bằng tài khoản khác. Hãy dùng đúng tài khoản của BlueDrive Desktop."), 403);
        var memory = new MemoryTokenStore();
        memory.Save(tokens with { DeviceId = mine.DeviceId });
        var http = BlueDriveHttp.Create(_server, memory, auth, _handler);
        try
        {
            var api = new BlueDriveApi(http);
            BlueDriveApi.Vault state;
            try { state = await api.OpenVaultAsync(ct); }
            catch (RemotePermanentException ex) when (ex.Code == "vault_sign_in")
            {
                throw new RemotePermanentException(Tr("Lần đăng nhập vừa rồi chưa có xác thực hai bước nên chưa mở được Kho cá nhân. Hãy bật xác thực hai bước ở BlueID rồi thử lại."), 403);
            }
            await _gate.WaitAsync(ct);
            try
            {
                (_http, _api, _store, WorkspaceId) = (http, api, new HttpRemoteStore(http, _transfer), state.WorkspaceId);
                Problem = null;
            }
            finally { _gate.Release(); }
        }
        catch
        {
            http.Dispose();
            throw;
        }
        Changed?.Invoke();
        // Changes that could not be sent the last time.
        await TickAsync();
    }

    private static string? Subject(string jwt)
    {
        var parts = jwt.Split('.');
        if (parts.Length != 3) return null;
        try
        {
            var body = parts[1].Replace('-', '+').Replace('_', '/');
            using var doc = JsonDocument.Parse(Convert.FromBase64String(body.PadRight((body.Length + 3) / 4 * 4, '=')));
            return doc.RootElement.TryGetProperty("sub", out var s) ? s.GetString() : null;
        }
        catch (Exception ex) when (ex is FormatException or JsonException) { return null; }
    }

    /// <summary>The person did something in the vault: its time starts again.</summary>
    public void Touch() => _touched = true;

    public Task<IReadOnlyList<BlueDriveApi.VaultItem>> ItemsAsync(Guid? folder, CancellationToken ct = default) => Use((api, _, id) => api.VaultItemsAsync(id, folder, ct));

    public Task CreateFolderAsync(Guid? parent, string name, CancellationToken ct = default) => Use(async (api, _, id) =>
    {
        await api.CreateFolderAsync(id, parent, name, ct);
        return true;
    });

    public Task DeleteAsync(BlueDriveApi.VaultItem item, CancellationToken ct = default) => Use(async (api, _, _) =>
    {
        await api.DeleteItemAsync(item.Type, item.Id, ct);
        return true;
    });

    public Task AddAsync(string path, Guid? folder, CancellationToken ct = default) => Use(async (_, store, id) =>
    {
        await using var content = File.OpenRead(path);
        await store.UploadFileAsync(id, folder, null, NameMapper.Nfc(Path.GetFileName(path)), content, ct);
        return true;
    });

    public Task SaveCopyAsync(BlueDriveApi.VaultItem item, string path, CancellationToken ct = default) => Use(async (api, _, _) =>
    {
        await using var to = File.Create(path);
        await api.DownloadFileAsync(item.Id, to, ct);
        return true;
    });

    private async Task<T> Use<T>(Func<BlueDriveApi, HttpRemoteStore, Guid, Task<T>> work)
    {
        var (api, store, id) = Need();
        Touch();
        try { return await work(api, store, id); }
        catch (Exception ex) when (ex is RemoteNotFoundException or SignInRequiredException)
        {
            // Closed from another device, or by itself: everything in it answers "not there".
            await TickAsync();
            if (!IsOpen) throw new RemotePermanentException(Tr("Kho cá nhân đã khoá. Hãy mở lại."), 403);
            throw;
        }
    }

    // ---------------------------------------------------------------- opened files

    private string CopyDir(Guid file) => Path.Combine(_dir, file.ToString("N"));
    private string OriginOf(string copyDir) => copyDir + ".origin";

    /// <summary>A copy to open with the usual program. Opened again while its changes wait: the same copy.</summary>
    public Task<string> OpenAsync(BlueDriveApi.VaultItem item, CancellationToken ct = default) => Use(async (api, _, _) =>
    {
        await _gate.WaitAsync(ct);
        try
        {
            var dir = CopyDir(item.Id);
            if (CopyIn(dir) is { } waiting && await ChangedAsync(dir, waiting, ct)) return waiting;
            Directory.CreateDirectory(dir);
            // Not for the system's search index.
            if (OperatingSystem.IsWindows()) new DirectoryInfo(_dir).Attributes |= FileAttributes.NotContentIndexed;
            if (OperatingSystem.IsWindows()) new DirectoryInfo(dir).Attributes |= FileAttributes.NotContentIndexed;
            var path = Path.Combine(dir, NameMapper.ToLocal(item.Name));
            try
            {
                await using (var to = File.Create(path)) await api.DownloadFileAsync(item.Id, to, ct);
            }
            catch (IOException) when (File.Exists(path) && File.Exists(OriginOf(dir))) { return path; } // open in a program already
            var info = new FileInfo(path);
            await RememberAsync(dir, path, await HashAsync(path, ct), (info.LastWriteTimeUtc, info.Length), ct);
            return path;
        }
        finally { _gate.Release(); }
    });

    private static string? CopyIn(string dir) => Directory.Exists(dir)
        ? Directory.EnumerateFiles(dir).FirstOrDefault(f => !Path.GetFileName(f).StartsWith("~$", StringComparison.Ordinal) && !IgnoreRules.IsIgnored(Path.GetFileName(f)))
        : null;

    private async Task RememberAsync(string dir, string path, string hash, (DateTime Written, long Size) seen, CancellationToken ct)
    {
        await File.WriteAllTextAsync(OriginOf(dir), hash, Encoding.ASCII, ct);
        _seen[path] = seen;
    }

    private static async Task<string> HashAsync(string path, CancellationToken ct)
    {
        await using var s = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        return await ContentHash.Sha256Async(s, ct);
    }

    /// <summary>Whether the copy differs from what the server has. Not knowing (no record, unreadable) counts as changed: nothing is lost.</summary>
    private async Task<bool> ChangedAsync(string dir, string path, CancellationToken ct)
    {
        try
        {
            var info = new FileInfo(path);
            if (_seen.TryGetValue(path, out var s) && s == (info.LastWriteTimeUtc, info.Length)) return false;
            if (!File.Exists(OriginOf(dir))) return true;
            if (await HashAsync(path, ct) != (await File.ReadAllTextAsync(OriginOf(dir), ct)).Trim()) return true;
            _seen[path] = (info.LastWriteTimeUtc, info.Length);
            return false;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return true; }
    }

    /// <summary>Sends what was saved in opened copies; true when something went up.</summary>
    private async Task<bool> SendChangesAsync(CancellationToken ct)
    {
        if (_api is not { } api || _store is not { } store || WorkspaceId is not { } vault || !Directory.Exists(_dir)) return false;
        var sent = false;
        string? problem = null;
        foreach (var dir in Directory.EnumerateDirectories(_dir))
        {
            if (!Guid.TryParseExact(Path.GetFileName(dir), "N", out var file) || CopyIn(dir) is not { } path || !await ChangedAsync(dir, path, ct)) continue;
            if (File.GetLastWriteTimeUtc(path) > DateTime.UtcNow - Settle) continue; // next time
            try
            {
                // Taken before sending: a save made while it goes up is seen the next time.
                var info = new FileInfo(path);
                var seen = (info.LastWriteTimeUtc, info.Length);
                string hash;
                await using (var content = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                {
                    hash = await ContentHash.Sha256Async(content, ct);
                    content.Position = 0;
                    // Deleted in the vault meanwhile: what was written comes back as a new file.
                    try { await store.UploadFileAsync(vault, null, file, Path.GetFileName(path), content, ct); }
                    catch (RemoteNotFoundException)
                    {
                        if (!(await api.VaultAsync(ct)).Open) throw;
                        content.Position = 0;
                        await store.UploadFileAsync(vault, null, null, $"{Path.GetFileNameWithoutExtension(path)} ({DateTime.Now:yyyy-MM-dd HHmmss}){Path.GetExtension(path)}", content, ct);
                    }
                }
                await RememberAsync(dir, path, hash, seen, ct);
                sent = true;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or RemoteTransientException or RemotePermanentException or RemoteNotFoundException
                                           or RemoteNameConflictException or RemotePreconditionFailedException)
            {
                problem = Tr($"Chưa lưu được \"{Path.GetFileName(path)}\" vào Kho cá nhân: {ex.Message} Bản đã sửa vẫn còn trên máy và sẽ được gửi lại.");
                Log.Warning("Kho cá nhân: chưa gửi được một tệp đã sửa ({Error})", ex.GetType().Name);
            }
        }
        Problem = problem;
        return sent;
    }

    /// <summary>Deletes the copies that hold nothing new. One still open in a program goes the next time.</summary>
    private void Clean()
    {
        if (!Directory.Exists(_dir)) return;
        foreach (var dir in Directory.EnumerateDirectories(_dir).ToList())
        {
            try
            {
                if (CopyIn(dir) is { } path && ChangedAsync(dir, path, CancellationToken.None).GetAwaiter().GetResult()) continue;
                Directory.Delete(dir, recursive: true);
                File.Delete(OriginOf(dir));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        }
        _seen.Clear();
    }

    // ---------------------------------------------------------------- closing

    /// <summary>Every few seconds: sends changes, keeps the vault open while it is used, and notices when it closed.</summary>
    public async Task TickAsync()
    {
        if (!await _gate.WaitAsync(0)) return;
        var changed = false;
        try
        {
            if (_api is not { } api)
            {
                Clean();
                return;
            }
            var before = Problem;
            var open = true;
            try
            {
                if (await SendChangesAsync(CancellationToken.None)) _touched = true;
                var used = _touched;
                _touched = false;
                open = (used ? await api.ExtendVaultAsync() : await api.VaultAsync()).Open;
            }
            catch (RemoteTransientException) { } // no network: the server closes it by itself
            catch (Exception ex) when (ex is SignInRequiredException or RemotePermanentException or RemoteNotFoundException) { open = false; }
            if (!open) CloseHere();
            changed = !open || before != Problem;
        }
        finally { _gate.Release(); }
        if (changed) Changed?.Invoke();
    }

    /// <summary>Closes the vault on this computer: saved changes go up first, then the copies are deleted.</summary>
    public async Task LockAsync()
    {
        await _gate.WaitAsync();
        try
        {
            if (_api is not { } api) return;
            try
            {
                await SendChangesAsync(CancellationToken.None);
                await api.LockVaultAsync();
            }
            catch (Exception ex) when (ex is RemoteTransientException or SignInRequiredException or RemotePermanentException or RemoteNotFoundException)
            {
                Log.Warning("Kho cá nhân: chưa báo khoá được cho máy chủ ({Error}); kho tự khoá sau tối đa 20 phút", ex.GetType().Name);
            }
            CloseHere();
        }
        finally { _gate.Release(); }
        Changed?.Invoke();
    }

    /// <summary>The device was revoked or wiped: every copy goes, changed or not.</summary>
    public async Task WipeAsync()
    {
        await _gate.WaitAsync();
        try
        {
            CloseHere();
            try { if (Directory.Exists(_dir)) Directory.Delete(_dir, recursive: true); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { Log.Warning("Kho cá nhân: chưa xoá hết bản tạm ({Error})", ex.GetType().Name); }
        }
        finally { _gate.Release(); }
        Changed?.Invoke();
    }

    private void CloseHere()
    {
        _http?.Dispose();
        (_http, _api, _store) = (null, null, null);
        Clean();
    }

    public async ValueTask DisposeAsync()
    {
        await _timer.DisposeAsync();
        await LockAsync();
    }
}
