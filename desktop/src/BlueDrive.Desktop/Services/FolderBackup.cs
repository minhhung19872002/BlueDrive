using BlueDrive.Desktop.ViewModels;
using BlueDrive.Sync.Core;
using Serilog;

namespace BlueDrive.Desktop.Services;

/// <summary>A special folder of Windows kept in BlueDrive (settings.json).</summary>
public sealed class FolderBackupState
{
    public BackupFolder Folder { get; set; }
    public Guid AccountId { get; set; }
    /// <summary>Where Windows had it before; the backup stops by going back there.</summary>
    public string Original { get; set; } = "";
    /// <summary>Where it is now, inside "Tài liệu của tôi" of the account.</summary>
    public string Target { get; set; } = "";
    /// <summary>The BlueDrive folder behind <see cref="Target"/>, to follow it when someone renames or moves it.</summary>
    public string? RemoteId { get; set; }
    /// <summary>Some files were open and stayed in <see cref="Original"/>: moved at a later start.</summary>
    public bool Leftovers { get; set; }
}

/// <summary>What a backup needs to know about its account.</summary>
public interface IBackupAccount
{
    Guid Id { get; }
    string SyncFolder { get; }
    /// <summary>Folder of "Tài liệu của tôi" on this computer; null when it is not synced here (yet).</summary>
    string? PersonalFolder { get; }
    /// <summary>Bytes left in the quota; null = no limit known.</summary>
    long? FreeBytes { get; }
    /// <summary>A folder of this name at the top of "Tài liệu của tôi" the user keeps off this computer.</summary>
    bool IsExcluded(string name);
    string? RemoteIdOf(string path);
    string? PathOf(string remoteId);
}

/// <summary>
/// "Sao lưu thư mục máy tính" (OD-107): Desktop, Documents and Pictures live in the account's BlueDrive folder. Windows is pointed there
/// first and the files follow one by one, so nothing is ever in neither place: a file that cannot be moved stays where it was. Stopping
/// points Windows back and leaves the files in BlueDrive (as OneDrive does): moving them out would delete them for every other device.
/// </summary>
public sealed class FolderBackup(Func<AppSettings> settings, Action save, IKnownFolders shell, Func<IEnumerable<string>>? otherClouds = null)
{
    public sealed record Result(int Moved, int Left, int Outlook);

    /// <summary>One change at a time. Reading does not wait for it: the list is replaced, never changed (moving files takes minutes).</summary>
    private readonly object _gate = new();
    private readonly Func<IEnumerable<string>> _otherClouds = otherClouds ?? OneDriveFolders;

    /// <summary>Left in the old folder when a backup stops, so the files are found again.</summary>
    public static string PointerName => Tr("Tệp của bạn ở BlueDrive.url");
    private static readonly IReadOnlyList<string> PointerNames = DesktopText.Both("Tệp của bạn ở BlueDrive.url");

    public bool Available => shell.Available;

    public static string Name(BackupFolder f) => f switch
    {
        BackupFolder.Desktop => Tr("Màn hình nền"),
        BackupFolder.Documents => Tr("Tài liệu"),
        _ => Tr("Ảnh"),
    };

    public FolderBackupState? Of(BackupFolder folder) => settings().FolderBackups.FirstOrDefault(b => b.Folder == folder);

    /// <summary>Folders of this account the user must not take off this computer while Windows uses them.</summary>
    public IReadOnlyList<FolderBackupState> For(Guid accountId) => settings().FolderBackups.Where(b => b.AccountId == accountId).ToList();

    public string? Where(BackupFolder folder) => shell.Get(folder);

    /// <summary>Why the folder cannot be backed up now, or null.</summary>
    public string? Problem(BackupFolder folder, IBackupAccount account)
    {
        if (!shell.Available) return Tr("Chỉ dùng được trên Windows.");
        if (Of(folder) is not null) return Tr("Thư mục này đã được sao lưu.");
        if (shell.Get(folder) is not { Length: > 0 } source) return Tr("Windows không cho biết vị trí thư mục này.");
        if (source.StartsWith(@"\\", StringComparison.Ordinal)) return Tr($"Thư mục này nằm trên máy chủ của đơn vị ({source}).");
        if (_otherClouds().Any(c => Same(source, c) || Inside(source, c)))
            return Tr("OneDrive đang sao lưu thư mục này. Hãy dừng sao lưu trong OneDrive trước.");
        if (Same(source, account.SyncFolder) || Inside(source, account.SyncFolder)) return Tr("Thư mục này đã nằm trong BlueDrive.");
        if (Inside(account.SyncFolder, source)) return Tr("Thư mục BlueDrive đang nằm trong thư mục này. Hãy đổi vị trí thư mục BlueDrive trước.");
        if (account.PersonalFolder is not { } personal || !Directory.Exists(personal)) return Tr("\"Tài liệu của tôi\" chưa được đồng bộ về máy này.");
        if (account.IsExcluded(folder.ToString())) return Tr($"Thư mục \"{folder}\" trên BlueDrive đang bỏ đồng bộ ở máy này. Hãy chọn lại nó trong mục Đồng bộ trước.");
        if (account.FreeBytes is { } free && SizeOf(source) is var size && size > free)
            return Tr($"Không đủ dung lượng BlueDrive: thư mục này {Formatting.Bytes(size)}, còn trống {Formatting.Bytes(Math.Max(0, free))}.");
        return null;
    }

    public Result Start(BackupFolder folder, IBackupAccount account)
    {
        if (Problem(folder, account) is { } problem) throw new IOException(problem);
        lock (_gate)
        {
            var state = new FolderBackupState
            {
                Folder = folder, AccountId = account.Id, Original = Path.GetFullPath(shell.Get(folder)!), Target = Path.Combine(account.PersonalFolder!, folder.ToString()), Leftovers = true,
            };
            Directory.CreateDirectory(state.Target);
            // Written before Windows changes: a crash in between is put right by Verify.
            settings().FolderBackups = [.. settings().FolderBackups, state];
            save();
            try { shell.Set(folder, state.Target); }
            catch (IOException)
            {
                Forget(state);
                throw;
            }
            Log.Information("Sao lưu {Folder}: {From} → {To}", folder, state.Original, state.Target);
            return Sweep(state);
        }
    }

    /// <summary>Points Windows back to the old folder. The files stay in BlueDrive; a link to them is left in the old folder.</summary>
    public void Stop(BackupFolder folder, bool pointer = true)
    {
        lock (_gate)
        {
            if (Of(folder) is not { } state) return;
            // Someone else (another sync program, the user in Properties → Location) has moved it since: theirs stays.
            if (shell.Get(folder) is { } now && Same(now, state.Target))
            {
                Directory.CreateDirectory(state.Original);
                shell.Set(folder, state.Original);
                if (pointer && Directory.Exists(state.Target) && Directory.EnumerateFileSystemEntries(state.Target).Any()) WritePointer(state);
            }
            Forget(state);
            Log.Information("Dừng sao lưu {Folder}, về {Path}", folder, state.Original);
        }
    }

    /// <summary>The account leaves this computer (unlinked, wiped, uninstalled): Windows gets its own folders back.</summary>
    public void StopAll(Guid accountId, bool pointer = true)
    {
        foreach (var b in For(accountId))
        {
            try { Stop(b.Folder, pointer); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { Log.Warning(ex, "Chưa trả được thư mục {Folder} về {Path}", b.Folder, b.Original); }
        }
    }

    /// <summary>
    /// The BlueDrive folder is about to move: Windows (Explorer keeps the Desktop open) lets go of it, <see cref="Resume"/> points at the new place.
    /// </summary>
    public void Suspend(Guid accountId)
    {
        foreach (var b in For(accountId).Where(b => shell.Get(b.Folder) is { } now && Same(now, b.Target)))
            Try(() =>
            {
                Directory.CreateDirectory(b.Original);
                shell.Set(b.Folder, b.Original);
            });
    }

    public void Resume(Guid accountId, string oldSyncFolder, string newSyncFolder)
    {
        lock (_gate)
        {
            foreach (var b in For(accountId))
            {
                b.Target = Path.Combine(newSyncFolder, Path.GetRelativePath(oldSyncFolder, b.Target));
                b.Leftovers = true; // whatever was saved in the old place meanwhile
                Try(() => // tried again by Verify
                {
                    Directory.CreateDirectory(b.Target);
                    shell.Set(b.Folder, b.Target);
                });
            }
            save();
        }
    }

    /// <summary>
    /// After a sync round: Windows must never point at a folder that is gone. A folder renamed or moved on BlueDrive is followed; a deleted
    /// one is made again, empty (its files are in BlueDrive's recycle bin). Files left behind because they were open are moved.
    /// </summary>
    public void Verify(IBackupAccount account)
    {
        if (!shell.Available || !Directory.Exists(account.SyncFolder)) return; // e.g. an unplugged drive
        lock (_gate)
        {
            foreach (var b in For(account.Id))
            {
                var now = shell.Get(b.Folder);
                if (now is not null && !Same(now, b.Target))
                {
                    if (!Same(now, b.Original))
                    {
                        Forget(b); // moved by something else since
                        continue;
                    }
                    // Stopped between writing the settings and changing Windows, or during a move of the BlueDrive folder.
                    Directory.CreateDirectory(b.Target);
                    shell.Set(b.Folder, b.Target);
                }
                if (!Directory.Exists(b.Target))
                {
                    if (b.RemoteId is { } id && account.PathOf(id) is { } moved && Directory.Exists(moved)) b.Target = moved;
                    else
                    {
                        Directory.CreateDirectory(b.Target);
                        b.RemoteId = null;
                    }
                    shell.Set(b.Folder, b.Target);
                    save();
                    Log.Information("Thư mục sao lưu {Folder} nay ở {Path}", b.Folder, b.Target);
                }
                if (b.RemoteId is null && account.RemoteIdOf(b.Target) is { } remote)
                {
                    b.RemoteId = remote;
                    save();
                }
                if (b.Leftovers) Sweep(b);
            }
        }
    }

    private void Forget(FolderBackupState state)
    {
        settings().FolderBackups = settings().FolderBackups.Where(b => b != state).ToList();
        save();
    }

    // ---------------------------------------------------------------- moving the files

    private Result Sweep(FolderBackupState state)
    {
        int moved = 0, left = 0, outlook = 0;
        if (Directory.Exists(state.Original)) MoveInto(state.Original, state.Target);
        if (state.Leftovers != left > 0)
        {
            state.Leftovers = left > 0;
            save();
        }
        return new(moved, left, outlook);

        void MoveInto(string from, string to)
        {
            Directory.CreateDirectory(to);
            foreach (var entry in new DirectoryInfo(from).EnumerateFileSystemInfos().ToList())
            {
                // The folder's own icon and name belong to the place; the "My Music" links in Documents are Windows' own.
                if (entry.Name.Equals("desktop.ini", StringComparison.OrdinalIgnoreCase)) continue;
                var link = entry.Attributes.HasFlag(FileAttributes.ReparsePoint);
                if (link && entry is DirectoryInfo && entry.Attributes.HasFlag(FileAttributes.System)) continue;
                if (from == state.Original && PointerNames.Contains(entry.Name))
                {
                    Try(entry.Delete);
                    continue;
                }
                // Outlook keeps the full path of its data files: moved, the mailbox would not open.
                if (entry.Extension.Equals(".pst", StringComparison.OrdinalIgnoreCase))
                {
                    outlook++;
                    continue;
                }
                var target = Path.Combine(to, entry.Name);
                if (entry is DirectoryInfo dir)
                {
                    if (!Path.Exists(target) && !HoldsOutlook(dir) && Try(() => dir.MoveTo(target)))
                    {
                        moved++;
                        continue;
                    }
                    if (link) left++;
                    else if (File.Exists(target)) MoveDirectory(dir, Path.Combine(to, Free(to, entry.Name)));
                    // A folder of that name is there already, a file inside is open, or it is another drive: file by file.
                    else MoveDirectory(dir, target);
                }
                else if (Try(() => ((FileInfo)entry).MoveTo(Path.Combine(to, Free(to, entry.Name))))) moved++;
                else left++;
            }
        }

        void MoveDirectory(DirectoryInfo dir, string target)
        {
            if (!Try(() => MoveInto(dir.FullName, target)))
            {
                left++;
                return;
            }
            if (!dir.EnumerateFileSystemInfos().Any()) Try(() => dir.Delete());
        }
    }

    private static bool HoldsOutlook(DirectoryInfo dir) =>
        dir.EnumerateFiles("*.pst", new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true }).Any();

    private static string Free(string folder, string name) => NameMapper.NextFree(name, n => Path.Exists(Path.Combine(folder, n)));

    private static bool Try(Action action)
    {
        try
        {
            action();
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Log.Warning("Sao lưu thư mục: {Message}", ex.Message);
            return false;
        }
    }

    private static void WritePointer(FolderBackupState state) =>
        Try(() => File.WriteAllText(Path.Combine(state.Original, PointerName), $"[InternetShortcut]\r\nURL={new Uri(state.Target).AbsoluteUri}\r\n"));

    private static long SizeOf(string folder) => !Directory.Exists(folder)
        ? 0
        : new DirectoryInfo(folder).EnumerateFiles("*", new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true, AttributesToSkip = FileAttributes.ReparsePoint })
            .Sum(f => f.Length);

    private static IEnumerable<string> OneDriveFolders() =>
        new[] { "OneDrive", "OneDriveConsumer", "OneDriveCommercial" }.Select(Environment.GetEnvironmentVariable).OfType<string>().Where(p => p.Length > 0);

    private static string Full(string path) => Path.GetFullPath(path).TrimEnd(Path.DirectorySeparatorChar);

    private static bool Same(string a, string b) => string.Equals(Full(a), Full(b), StringComparison.OrdinalIgnoreCase);

    private static bool Inside(string path, string folder) =>
        Full(path).StartsWith(Full(folder) + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);
}
