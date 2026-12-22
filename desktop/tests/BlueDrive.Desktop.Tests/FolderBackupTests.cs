using BlueDrive.Desktop.Services;
using BlueDrive.Sync.Agent;
using FluentAssertions;

namespace BlueDrive.Desktop.Tests;

/// <summary>OD-107: Desktop, Documents and Pictures kept in BlueDrive. Temporary folders stand in for the ones of Windows.</summary>
public sealed class FolderBackupTests : IDisposable
{
    private sealed class FakeShell : IKnownFolders
    {
        public Dictionary<BackupFolder, string> Paths { get; } = [];
        public bool Refuses { get; set; }
        public bool Available => true;
        public string? Get(BackupFolder folder) => Paths.GetValueOrDefault(folder);

        public void Set(BackupFolder folder, string path)
        {
            if (Refuses) throw new IOException("refused");
            Directory.Exists(path).Should().BeTrue("Windows only takes an existing folder");
            Paths[folder] = path;
        }
    }

    private sealed class FakeAccount(string sync) : IBackupAccount
    {
        public Guid Id { get; } = Guid.NewGuid();
        public string SyncFolder { get; set; } = sync;
        public string? PersonalFolder { get; set; } = Path.Combine(sync, "Tài liệu của tôi");
        public long? FreeBytes { get; set; }
        public HashSet<string> Excluded { get; } = [];
        public Dictionary<string, string> Remote { get; } = [];
        public bool IsExcluded(string name) => Excluded.Contains(name);
        public string? RemoteIdOf(string path) => Remote.FirstOrDefault(r => r.Value == path).Key;
        public string? PathOf(string remoteId) => Remote.GetValueOrDefault(remoteId);
    }

    private readonly string _dir = Path.Combine(Path.GetTempPath(), "bd-backup-" + Guid.NewGuid().ToString("N")[..8]);
    private readonly FakeShell _shell = new();
    private readonly FakeAccount _account;
    private readonly string _desktop;
    private string Target => Path.Combine(_account.PersonalFolder!, "Desktop");
    private AppSettings _settings = new();
    private readonly List<string> _clouds = [];

    public FolderBackupTests()
    {
        _account = new FakeAccount(Path.Combine(_dir, "BlueDrive"));
        _desktop = Path.Combine(_dir, "User", "Desktop");
        Directory.CreateDirectory(_account.PersonalFolder!);
        Directory.CreateDirectory(_desktop);
        _shell.Paths[BackupFolder.Desktop] = _desktop;
    }

    public void Dispose()
    {
        try { Uninstaller.DeleteTree(_dir); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }

    private FolderBackup Backup() => new(() => _settings, () => _settings.Save(_dir), _shell, () => _clouds);

    private static void Write(string path, string text)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, text);
    }

    private static string[] Tree(string dir) =>
        Directory.EnumerateFiles(dir, "*", SearchOption.AllDirectories).Select(f => Path.GetRelativePath(dir, f).Replace('\\', '/')).Order(StringComparer.Ordinal).ToArray();

    [Fact]
    public void Starting_moves_the_files_and_points_windows_at_bluedrive_and_survives_a_restart()
    {
        Write(Path.Combine(_desktop, "ghi chú.txt"), "a");
        Write(Path.Combine(_desktop, "Dự án", "kế hoạch.docx"), "b");
        Write(Path.Combine(_desktop, "desktop.ini"), "icon");

        Backup().Start(BackupFolder.Desktop, _account).Should().Be(new FolderBackup.Result(2, 0, 0));

        _shell.Get(BackupFolder.Desktop).Should().Be(Target);
        Tree(Target).Should().Equal("Dự án/kế hoạch.docx", "ghi chú.txt");
        Tree(_desktop).Should().Equal("desktop.ini");
        _settings = AppSettings.Load(_dir);
        Backup().Of(BackupFolder.Desktop)!.Original.Should().Be(_desktop);
        Backup().Problem(BackupFolder.Desktop, _account).Should().Contain("đã được sao lưu");
    }

    [Fact]
    public void Files_of_another_computer_in_the_same_folder_are_kept_next_to_these()
    {
        Write(Path.Combine(Target, "ghi chú.txt"), "máy khác");
        Write(Path.Combine(Target, "Dự án", "a.docx"), "máy khác");
        Write(Path.Combine(_desktop, "ghi chú.txt"), "máy này");
        Write(Path.Combine(_desktop, "Dự án", "a.docx"), "máy này");
        Write(Path.Combine(_desktop, "Dự án", "b.docx"), "máy này");

        Backup().Start(BackupFolder.Desktop, _account).Left.Should().Be(0);

        Tree(Target).Should().Equal("Dự án/a (1).docx", "Dự án/a.docx", "Dự án/b.docx", "ghi chú (1).txt", "ghi chú.txt");
        File.ReadAllText(Path.Combine(Target, "ghi chú.txt")).Should().Be("máy khác");
        File.ReadAllText(Path.Combine(Target, "ghi chú (1).txt")).Should().Be("máy này");
        Tree(_desktop).Should().BeEmpty();
    }

    [Fact]
    public void An_open_file_and_outlook_data_stay_and_the_open_one_follows_later()
    {
        if (!OperatingSystem.IsWindows()) return; // an open file can be moved elsewhere
        var open = Path.Combine(_desktop, "Dự án", "đang mở.xlsx");
        Write(open, "x");
        Write(Path.Combine(_desktop, "Dự án", "khác.txt"), "y");
        Write(Path.Combine(_desktop, "Thư", "hộp thư.pst"), "z");
        using (new FileStream(open, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        {
            var r = Backup().Start(BackupFolder.Desktop, _account);
            (r.Left, r.Outlook).Should().Be((1, 1));
            Tree(Target).Should().Equal("Dự án/khác.txt");
            Tree(_desktop).Should().Equal("Dự án/đang mở.xlsx", "Thư/hộp thư.pst");
        }

        Backup().Verify(_account);
        Tree(Target).Should().Equal("Dự án/khác.txt", "Dự án/đang mở.xlsx");
        Tree(_desktop).Should().Equal("Thư/hộp thư.pst");
        Backup().Of(BackupFolder.Desktop)!.Leftovers.Should().BeFalse();
    }

    [Fact]
    public void Stopping_gives_windows_its_folder_back_and_leaves_the_files_in_bluedrive()
    {
        Write(Path.Combine(_desktop, "a.txt"), "a");
        var backup = Backup();
        backup.Start(BackupFolder.Desktop, _account);
        backup.Stop(BackupFolder.Desktop);

        _shell.Get(BackupFolder.Desktop).Should().Be(_desktop);
        Tree(Target).Should().Equal("a.txt");
        Tree(_desktop).Should().Equal(FolderBackup.PointerName);
        File.ReadAllText(Path.Combine(_desktop, FolderBackup.PointerName)).Should().Contain("URL=file:///");
        backup.Of(BackupFolder.Desktop).Should().BeNull();

        // On again: the link does not go to BlueDrive.
        backup.Start(BackupFolder.Desktop, _account);
        Tree(Target).Should().Equal("a.txt");
        Tree(_desktop).Should().BeEmpty();
    }

    [Fact]
    public void Refused_when_it_cannot_work()
    {
        var backup = Backup();
        Write(Path.Combine(_desktop, "a.bin"), new string('x', 2000));
        _account.FreeBytes = 1000;
        backup.Problem(BackupFolder.Desktop, _account).Should().Contain("Không đủ dung lượng");
        _account.FreeBytes = 3000;
        backup.Problem(BackupFolder.Desktop, _account).Should().BeNull();
        _account.Excluded.Add("Desktop");
        backup.Problem(BackupFolder.Desktop, _account).Should().Contain("bỏ đồng bộ");
        _account.Excluded.Clear();
        _clouds.Add(Path.Combine(_dir, "User"));
        backup.Problem(BackupFolder.Desktop, _account).Should().Contain("OneDrive");
        _clouds.Clear();
        _shell.Paths[BackupFolder.Documents] = _dir;
        backup.Problem(BackupFolder.Documents, _account).Should().Contain("đổi vị trí thư mục BlueDrive");
        _account.PersonalFolder = null;
        backup.Problem(BackupFolder.Desktop, _account).Should().Contain("chưa được đồng bộ");
    }

    [Fact]
    public void Nothing_moves_when_windows_refuses()
    {
        Write(Path.Combine(_desktop, "a.txt"), "a");
        _shell.Refuses = true;
        var start = () => Backup().Start(BackupFolder.Desktop, _account);
        start.Should().Throw<IOException>();
        Tree(_desktop).Should().Equal("a.txt");
        AppSettings.Load(_dir).FolderBackups.Should().BeEmpty();
    }

    [Fact]
    public void A_folder_renamed_on_bluedrive_is_followed_and_a_deleted_one_is_made_again()
    {
        var backup = Backup();
        backup.Start(BackupFolder.Desktop, _account);
        _account.Remote["r1"] = Target;
        backup.Verify(_account);
        backup.Of(BackupFolder.Desktop)!.RemoteId.Should().Be("r1");

        var renamed = Path.Combine(_account.PersonalFolder!, "Bàn làm việc");
        Directory.Move(Target, renamed);
        _account.Remote["r1"] = renamed;
        backup.Verify(_account);
        _shell.Get(BackupFolder.Desktop).Should().Be(renamed);

        Directory.Delete(renamed, true);
        _account.Remote.Clear();
        backup.Verify(_account);
        Directory.Exists(renamed).Should().BeTrue();
        _shell.Get(BackupFolder.Desktop).Should().Be(renamed);
    }

    [Fact]
    public void A_place_chosen_by_someone_else_since_is_left_alone()
    {
        var elsewhere = Path.Combine(_dir, "Khác");
        Directory.CreateDirectory(elsewhere);
        var backup = Backup();
        backup.Start(BackupFolder.Desktop, _account);
        _shell.Paths[BackupFolder.Desktop] = elsewhere;
        backup.Verify(_account);
        backup.Of(BackupFolder.Desktop).Should().BeNull();
        _shell.Get(BackupFolder.Desktop).Should().Be(elsewhere);
    }

    [Fact]
    public void Moving_the_bluedrive_folder_takes_the_backup_along()
    {
        Write(Path.Combine(_desktop, "a.txt"), "a");
        var backup = Backup();
        backup.Start(BackupFolder.Desktop, _account);
        var from = _account.SyncFolder;
        var to = Path.Combine(_dir, "Ổ khác", "BlueDrive");
        backup.Suspend(_account.Id);
        _shell.Get(BackupFolder.Desktop).Should().Be(_desktop, "Explorer lets go of the folder first");
        Write(Path.Combine(_desktop, "lưu giữa chừng.txt"), "b");
        Directory.CreateDirectory(Path.GetDirectoryName(to)!);
        Directory.Move(from, to);
        backup.Resume(_account.Id, from, to);
        _account.SyncFolder = to;
        backup.Verify(_account);

        var target = Path.Combine(to, "Tài liệu của tôi", "Desktop");
        _shell.Get(BackupFolder.Desktop).Should().Be(target);
        Tree(target).Should().Equal("a.txt", "lưu giữa chừng.txt");
    }

    [Fact]
    public void Uninstalling_gives_windows_its_folder_back_and_says_what_is_in_bluedrive()
    {
        var home = Path.Combine(_dir, "home");
        var id = Guid.NewGuid();
        new AccountStore(home).Save(new AccountConfig(id, "https://drive.example.gov.vn", _account.SyncFolder, "an", "An", Guid.NewGuid()));
        Directory.CreateDirectory(Target);
        Write(Path.Combine(Target, "a.txt"), "a");
        _shell.Paths[BackupFolder.Desktop] = Target;
        new AppSettings { FolderBackups = [new() { Folder = BackupFolder.Desktop, AccountId = id, Original = _desktop, Target = Target }] }.Save(home);
        var question = "";
        Uninstaller.Run(home, (q, _) =>
        {
            question = q;
            return false;
        }, registry: false, knownFolders: _shell);
        question.Should().Contain("Màn hình nền của máy này đang được sao lưu");
        _shell.Get(BackupFolder.Desktop).Should().Be(_desktop);
        Tree(_desktop).Should().BeEmpty("the files were deleted from this computer: no link to nothing");
    }

    [Fact]
    public void Windows_says_where_the_real_folders_are()
    {
        // Read only: changing them would move this computer's Desktop.
        if (!OperatingSystem.IsWindows()) return;
        foreach (var f in Enum.GetValues<BackupFolder>()) Path.IsPathFullyQualified(new WindowsKnownFolders().Get(f)!).Should().BeTrue();
    }
}
