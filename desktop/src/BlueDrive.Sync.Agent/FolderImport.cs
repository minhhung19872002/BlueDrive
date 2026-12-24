using System.Text;
using BlueDrive.Sync.Client;
using BlueDrive.Sync.Core;

namespace BlueDrive.Sync.Agent;

public enum ImportResult { Added, Updated, Unchanged, Skipped, Failed, Access }

/// <summary>One line of the report: a file or folder below the source ("Phòng Kế toán/2024/báo cáo.xlsx").</summary>
public sealed record ImportLine(string Path, long Size, ImportResult Result, string? Detail);

public sealed record ImportSummary(IReadOnlyList<ImportLine> Lines, bool Stopped)
{
    public int Count(ImportResult r) => Lines.Count(l => l.Result == r);
    public long Bytes(ImportResult r) => Lines.Where(l => l.Result == r).Sum(l => l.Size);
}

public sealed class ImportOptions
{
    /// <summary>Only says what would happen; nothing is written on the server.</summary>
    public bool ScanOnly { get; init; }
    public int Parallel { get; init; } = 4;
    public Action<ImportLine>? Progress { get; init; }
    /// <summary>Carries the permissions of the source over; null: everything has the access of the place it goes to.</summary>
    public FolderPermissions? Permissions { get; init; }
}

/// <summary>
/// SP-307: copies a folder of this computer or of a file server into BlueDrive once, with the dates of the files (no sync relation is left).
/// Running it again continues: what is there with the same size and date is not sent again, a file changed at the source since becomes a new
/// version, and a file changed on BlueDrive since is left alone. The source is only read. Permissions are set once, when a folder or file is made.
/// </summary>
public sealed class FolderImport(HttpRemoteStore remote, BlueDriveApi api, ImportOptions options)
{
    private readonly List<ImportLine> _lines = [];
    private readonly Dictionary<(string Parent, string Name), RemoteItem> _there = [];
    private BlueDriveApi.SyncPolicy _policy = null!;
    private int _lost;

    /// <param name="destination">"Drive của tôi/Lưu trữ" or "Tên Space/Thư mục": folders that are missing are made.</param>
    public async Task<ImportSummary> RunAsync(string source, string destination, CancellationToken ct)
    {
        var top = new DirectoryInfo(source);
        if (!top.Exists) throw new DirectoryNotFoundException(Tr($"Không tìm thấy thư mục nguồn {source}."));
        var parts = destination.Split(['/', '\\'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (!options.ScanOnly && options.Permissions is { } people) await people.ResolveAsync(ct);
        var root = await RootAsync(parts, ct);
        _policy = await api.PolicyAsync(ct);
        for (string? page = null; ;)
        {
            var p = await remote.SnapshotAsync(root.RootId, page, null, ct);
            foreach (var i in p.Items) _there[Key(i.ParentId, i.Name)] = i;
            if ((page = p.NextPageToken) is null) break;
        }

        using var stop = CancellationTokenSource.CreateLinkedTokenSource(ct);
        var files = new List<(FileInfo File, string Path, string? Parent, SourceAccess? Above)>();
        string? parent = null;
        try
        {
            var made = "";
            foreach (var name in parts.Skip(1))
            {
                made = made.Length == 0 ? name : $"{made}/{name}";
                parent = await FolderAsync(root.RootId, parent, name, made, stop.Token) ?? throw new RemotePermanentException(Tr($"Không tạo được thư mục đích \"{made}\"."), 0);
            }
            SourceAccess? above = null;
            if (options.Permissions is { } p)
            {
                above = p.Read(top);
                // Who may enter the place itself is its owner's decision.
                Add("", 0, ImportResult.Access, Tr($"Quyền của thư mục nguồn không được chuyển, hãy đặt ở nơi đến. {p.Describe(above, [])?.Replace(Tr("Thêm: "), Tr("Đang có: "))}"));
            }
            await WalkAsync(root.RootId, parent, top, "", above, files, stop.Token);
            await System.Threading.Tasks.Parallel.ForEachAsync(files, new ParallelOptions { MaxDegreeOfParallelism = Math.Clamp(options.Parallel, 1, 16), CancellationToken = stop.Token },
                async (f, t) =>
                {
                    await FileAsync(root.RootId, f.Parent, f.File, f.Path, f.Above, t);
                    // The server is gone (not one bad file): stop instead of failing a hundred thousand files one by one.
                    if (Volatile.Read(ref _lost) >= 10) await stop.CancelAsync();
                });
        }
        catch (OperationCanceledException) when (stop.IsCancellationRequested) { return Summary(true); }
        if (options.ScanOnly && root.QuotaBytes > 0 && _lines.Where(l => l.Result == ImportResult.Added).Sum(l => l.Size) is var need && need > root.QuotaBytes - root.UsedBytes)
            Add("", need, ImportResult.Failed, Tr($"Không đủ dung lượng: cần {Mb(need)}, \"{root.Name}\" còn {Mb(Math.Max(0, root.QuotaBytes - root.UsedBytes))}."));
        return Summary(false);
    }

    private async Task<HttpRemoteStore.RootDto> RootAsync(string[] parts, CancellationToken ct)
    {
        var roots = await remote.RootsAsync(ct);
        var names = string.Join(", ", roots.Where(r => r.CanUpload && r.WorkspaceId is not null).Select(r => $"\"{r.Name}\""));
        if (parts.Length == 0) throw new ArgumentException(Tr($"Hãy ghi nơi đến. Các nơi bạn thêm tệp được: {names}."));
        var found = roots.Where(r => r.WorkspaceId is not null && string.Equals(NameMapper.Nfc(r.Name), NameMapper.Nfc(parts[0]), StringComparison.OrdinalIgnoreCase)).ToList();
        if (found.Count == 0) throw new ArgumentException(Tr($"Không có nơi lưu nào tên \"{parts[0]}\". Các nơi bạn thêm tệp được: {names}."));
        if (found.Count > 1) throw new ArgumentException(Tr($"Có {found.Count} nơi lưu cùng tên \"{parts[0]}\". Hãy đổi tên một nơi rồi chạy lại."));
        if (found[0].Locked) throw new ArgumentException(Tr($"\"{found[0].Name}\" đang bị khóa, không thêm tệp được."));
        return found[0];
    }

    private async Task WalkAsync(string rootId, string? parent, DirectoryInfo dir, string path, SourceAccess? above, List<(FileInfo, string, string?, SourceAccess?)> files, CancellationToken ct)
    {
        FileSystemInfo[] entries;
        try { entries = [.. dir.EnumerateFileSystemInfos().OrderBy(e => e.Name, StringComparer.OrdinalIgnoreCase)]; }
        catch (Exception ex) when (ex is UnauthorizedAccessException or IOException)
        {
            Add(path, 0, ImportResult.Failed, Tr($"Không đọc được thư mục: {ex.Message}"));
            return;
        }
        foreach (var e in entries)
        {
            ct.ThrowIfCancellationRequested();
            var here = path.Length == 0 ? NameMapper.Nfc(e.Name) : $"{path}/{NameMapper.Nfc(e.Name)}";
            if (IgnoreRules.IsIgnored(e.Name)) { Add(here, 0, ImportResult.Skipped, Tr("Tệp tạm hoặc tệp hệ thống")); continue; }
            // A link can point anywhere, also back up into the same tree.
            if (e.LinkTarget is not null) { Add(here, 0, ImportResult.Skipped, Tr("Liên kết (symlink/junction)")); continue; }
            if (e is FileInfo f) { files.Add((f, here, parent, above)); continue; }
            // A folder with nothing in it yet may be one whose permissions an interrupted run did not get to.
            var fresh = !_there.TryGetValue(Key(parent, NameMapper.Nfc(e.Name)), out var known) || !_there.Keys.Any(k => k.Parent == known.Id);
            if (await FolderAsync(rootId, parent, NameMapper.Nfc(e.Name), here, ct) is not { } id) continue;
            var access = above;
            if (above is not null)
                try { access = await AccessAsync(e, id, here, above, fresh, ct); }
                catch (Exception ex) when (Refused(ex))
                {
                    // What is in it must not become readable to more people than before.
                    Add(here, 0, ImportResult.Failed, Tr($"Không đặt được quyền, nên chưa chép những gì ở trong: {ex.Message}"));
                    continue;
                }
            await WalkAsync(rootId, id, (DirectoryInfo)e, here, access, files, ct);
        }
    }

    private static bool Refused(Exception ex) =>
        ex is UnauthorizedAccessException or IOException or InvalidOperationException or RemotePermanentException or RemoteTransientException or RemoteNotFoundException;

    /// <summary>The access of an item at the source; given to its copy when that was just made.</summary>
    private async Task<SourceAccess> AccessAsync(FileSystemInfo item, string id, string path, SourceAccess above, bool fresh, CancellationToken ct)
    {
        var permissions = options.Permissions!;
        var access = permissions.Read(item);
        if (!fresh || permissions.Describe(access, above) is not { } what) return access;
        if (!options.ScanOnly) await permissions.ApplyAsync(id, access, above, ct);
        Add(path, 0, ImportResult.Access, what);
        return access;
    }

    /// <summary>The folder's id, made when missing; null when it can't be (reported, what is in it is left out).</summary>
    private async Task<string?> FolderAsync(string rootId, string? parent, string name, string path, CancellationToken ct)
    {
        if (_there.TryGetValue(Key(parent, name), out var known))
        {
            if (known.IsFolder) return known.Id;
            Add(path, 0, ImportResult.Failed, Tr("Trên BlueDrive đã có một tệp cùng tên với thư mục này"));
            return null;
        }
        if (options.ScanOnly) return "new:" + path;
        try
        {
            var made = await remote.CreateFolderAsync(rootId, parent, name, ct);
            _there[Key(parent, name)] = made;
            return made.Id;
        }
        catch (Exception ex) when (ex is RemotePermanentException or RemoteTransientException or RemoteNameConflictException or RemoteNotFoundException)
        {
            Add(path, 0, ImportResult.Failed, Tr($"Không tạo được thư mục: {ex.Message}"));
            return null;
        }
    }

    private async Task FileAsync(string rootId, string? parent, FileInfo f, string path, SourceAccess? above, CancellationToken ct)
    {
        long size = 0;
        try
        {
            size = f.Length;
            var modified = f.LastWriteTimeUtc;
            if (Refusal(f, size) is { } why) { Add(path, size, ImportResult.Failed, why); return; }
            var name = NameMapper.Nfc(f.Name);
            _there.TryGetValue(Key(parent, name), out var known);
            if (known?.IsFolder == true) { Add(path, size, ImportResult.Failed, Tr("Trên BlueDrive đã có một thư mục cùng tên với tệp này")); return; }
            // File systems and the database keep fractions of a second differently.
            if (known is not null && known.Size == size && (known.ModifiedAt - modified).Duration() < TimeSpan.FromSeconds(2)) { Add(path, size, ImportResult.Unchanged, null); return; }

            await using var stream = new FileStream(f.FullName, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 1 << 16, FileOptions.Asynchronous | FileOptions.SequentialScan);
            if (options.ScanOnly && known is null)
            {
                Add(path, size, ImportResult.Added, null);
                if (above is not null) await AccessAsync(f, "", path, above, true, ct);
                return;
            }
            var hash = await ContentHash.Sha256Async(stream, ct);
            if (known is not null && string.Equals(known.Hash, hash, StringComparison.OrdinalIgnoreCase)) { Add(path, size, ImportResult.Unchanged, null); return; }
            if (known is not null && modified <= known.ModifiedAt) { Add(path, size, ImportResult.Skipped, Tr("Bản trên BlueDrive khác và mới hơn: giữ nguyên bản trên BlueDrive")); return; }
            if (!options.ScanOnly)
            {
                stream.Position = 0;
                if (known is null)
                {
                    var made = await remote.UploadNewAsync(rootId, parent, name, stream, hash, modified, ct);
                    if (above is not null)
                        try { await AccessAsync(f, made.Id, path, above, true, ct); }
                        catch (Exception ex) when (Refused(ex))
                        {
                            Add(path, size, ImportResult.Failed, Tr($"Đã chép nhưng không đặt được quyền riêng, tệp đang theo quyền của thư mục: {ex.Message}"));
                            return;
                        }
                }
                else await remote.UploadVersionAsync(known.Id, known.Revision, stream, hash, modified, ct);
            }
            Volatile.Write(ref _lost, 0);
            Add(path, size, known is null ? ImportResult.Added : ImportResult.Updated, null);
        }
        catch (RemoteTransientException ex)
        {
            Interlocked.Increment(ref _lost);
            Add(path, size, ImportResult.Failed, ex.Message);
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or IOException) { Add(path, size, ImportResult.Failed, Tr($"Không đọc được tệp: {ex.Message}")); }
        catch (Exception ex) when (ex is RemotePermanentException or RemoteNameConflictException or RemoteNotFoundException or RemotePreconditionFailedException)
        {
            Add(path, size, ImportResult.Failed, ex.Message);
        }
    }

    /// <summary>What the server would refuse, known before anything is sent (and all that a scan can tell).</summary>
    private string? Refusal(FileInfo f, long size)
    {
        var ext = f.Extension.TrimStart('.');
        bool Has(IEnumerable<string>? list) => list?.Any(x => string.Equals(x.TrimStart('.'), ext, StringComparison.OrdinalIgnoreCase)) == true;
        if (Has(_policy.BlockedExtensions)) return Tr($"Loại tệp .{ext} bị chặn");
        if (_policy.UploadAllowedExtensions is { Count: > 0 } allowed && !Has(allowed)) return ext.Length == 0 ? Tr("Tệp không có phần mở rộng, chưa được phép tải lên") : Tr($"Loại tệp .{ext} chưa được phép tải lên");
        return _policy.UploadMaxSizeBytes > 0 && size > _policy.UploadMaxSizeBytes ? Tr($"Lớn hơn mức cho phép ({Mb(_policy.UploadMaxSizeBytes)})") : null;
    }

    private static (string, string) Key(string? parent, string name) => (parent ?? "", NameMapper.Nfc(name).ToLowerInvariant());

    private static string Mb(long bytes) => string.Create(DesktopText.Culture, $"{bytes / 1024d / 1024d:N1} MB");

    private void Add(string path, long size, ImportResult result, string? detail)
    {
        var line = new ImportLine(path, size, result, detail);
        lock (_lines)
        {
            _lines.Add(line);
            options.Progress?.Invoke(line);
        }
    }

    private ImportSummary Summary(bool stopped)
    {
        lock (_lines) return new ImportSummary([.. _lines.OrderBy(l => l.Path, StringComparer.OrdinalIgnoreCase)], stopped);
    }
}

/// <summary>The report of an import as CSV for Excel (UTF-8 with BOM).</summary>
public static class ImportReport
{
    public static string Label(ImportResult r, bool scan) => r switch
    {
        ImportResult.Added => scan ? Tr("Sẽ thêm") : Tr("Đã thêm"),
        ImportResult.Updated => scan ? Tr("Sẽ cập nhật") : Tr("Đã cập nhật bản mới"),
        ImportResult.Unchanged => Tr("Đã có sẵn"),
        ImportResult.Skipped => Tr("Đã bỏ qua"),
        ImportResult.Access => Tr("Quyền riêng"),
        _ => Tr("Lỗi"),
    };

    public static void Save(string file, ImportSummary summary, bool scan)
    {
        using var w = new StreamWriter(file, false, new UTF8Encoding(true));
        w.WriteLine(Tr("Đường dẫn,Kích thước (byte),Kết quả,Chi tiết"));
        foreach (var l in summary.Lines) w.WriteLine($"{Cell(l.Path)},{l.Size},{Cell(Label(l.Result, scan))},{Cell(l.Detail ?? "")}");
    }

    /// <summary>A file name starting with = + - @ would run as a formula in Excel: it gets an apostrophe.</summary>
    private static string Cell(string s) => $"\"{(s.Length > 0 && "=+-@\t\r".Contains(s[0]) ? "'" : "")}{s.Replace("\"", "\"\"")}\"";
}
