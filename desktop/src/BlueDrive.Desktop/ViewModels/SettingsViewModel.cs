using System.Collections.ObjectModel;
using BlueDrive.Desktop.Services;
using BlueDrive.Sync.Agent;
using BlueDrive.Sync.Client;
using BlueDrive.Sync.Core;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace BlueDrive.Desktop.ViewModels;

public sealed record AccountRow(AccountSession Session, string Name, string Server, string Folder, string Quota, string Mode);

public partial class RootToggle(SettingsViewModel owner, string id, string name, bool included, string? rootId = null) : ObservableObject
{
    public string Id { get; } = id;
    public string Name { get; } = name;
    /// <summary>Null for a root; the root of a folder.</summary>
    public string? RootId { get; } = rootId;
    public ObservableCollection<RootToggle> Children { get; } = [];
    private bool _loading = true;
    [ObservableProperty] private bool _included = included;

    public void Loaded() => _loading = false;

    /// <summary>Puts the checkbox back without acting on it (refused or cancelled).</summary>
    public void Reset(bool value)
    {
        _loading = true;
        Included = value;
        _loading = false;
    }

    partial void OnIncludedChanged(bool value)
    {
        if (!_loading) _ = RootId is null ? owner.ToggleRootAsync(this, value) : owner.ToggleFolderAsync(this, value);
    }
}

/// <summary>A row of "Sao lưu" (OD-107): one special folder of Windows.</summary>
public partial class BackupRow(SettingsViewModel owner, BackupFolder folder) : ObservableObject
{
    public BackupFolder Folder { get; } = folder;
    public string Name { get; } = FolderBackup.Name(folder);
    private bool _loading;
    [ObservableProperty] private bool _on;
    [ObservableProperty] private string _detail = "";

    public void Show(bool on, string detail)
    {
        _loading = true;
        On = on;
        Detail = detail;
        _loading = false;
    }

    partial void OnOnChanged(bool value)
    {
        if (!_loading) _ = owner.ToggleBackupAsync(this, value);
    }
}

/// <summary>A row of "Vấn đề": a conflict or an item that could not be synced.</summary>
public sealed record ProblemItem(AccountSession Session, string Title, string Detail, string Path, ConflictEntry? Conflict, string? Raw = null)
{
    public bool IsConflict => Conflict is not null;
    public bool IsError => Conflict is null;
}

/// <summary>Settings (spec 8.3): Tài khoản, Đồng bộ, Mạng, Chung, Vấn đề, Giới thiệu.</summary>
public partial class SettingsViewModel : ObservableObject
{
    private readonly AppHost _host;
    private readonly App? _app;

    /// <summary>View services: confirmation dialog and "save as" picker.</summary>
    public Func<string, string, string, Task<bool>>? Confirm { get; set; }
    public Func<string, Task<string?>>? SaveFile { get; set; }
    /// <summary>Folder picker (title → chosen folder or null).</summary>
    public Func<string, Task<string?>>? PickFolder { get; set; }

    public SettingsViewModel(AppHost host, App? app)
    {
        _host = host;
        _app = app;
        var s = host.Settings;
        _uploadLimit = s.UploadLimitKBps;
        _parallelTransfers = s.ParallelTransfers;
        _downloadLimit = s.DownloadLimitKBps;
        _proxyIndex = (int)s.Proxy;
        _proxyAddress = s.ProxyAddress ?? "";
        _startWithWindows = s.StartWithWindows;
        _pauseOnMetered = s.PauseOnMetered;
        _pauseOnLowBattery = s.PauseOnLowBattery;
        _notifications = s.Notifications;
        _themeIndex = (int)s.Theme;
        _languageIndex = Math.Max(0, Array.IndexOf(Languages, s.Language));
        _betaChannel = s.UpdateChannel == "beta";
        _freeUpIndex = Array.IndexOf(FreeUpDays, s.FreeUpAfterDays) is var i and >= 0 ? i : 0;
        _doubleClickIndex = s.CoEditOnDoubleClick ? 1 : 0;
        _lanSync = s.LanSync;
        Version = $"BlueDrive Desktop {host.AppVersion}";
        Backups = Enum.GetValues<BackupFolder>().Select(f => new BackupRow(this, f)).ToList();
        Refresh();
        RefreshOnlyOffice();
        RefreshUpdate();
    }

    public ObservableCollection<AccountRow> Accounts { get; } = [];
    public ObservableCollection<RootToggle> RootToggles { get; } = [];
    public ObservableCollection<ProblemItem> Problems { get; } = [];
    public string Version { get; }
    public string IgnoreList { get; } = Tr("~$*, *.tmp, ~*.tmp, .~lock.*#, Thumbs.db, desktop.ini, .DS_Store, *.partial, *.crdownload, *.part, $RECYCLE.BIN, "
                                        + "System Volume Information, liên kết tượng trưng / junction, tệp vừa ẩn vừa hệ thống");

    public static readonly int[] FreeUpDays = [0, 1, 7, 14, 30, 60];
    public string[] FreeUpLabels { get; } = [Tr("Không bao giờ"), Tr("Sau 1 ngày"), Tr("Sau 7 ngày"), Tr("Sau 14 ngày"), Tr("Sau 30 ngày"), Tr("Sau 60 ngày")];
    public string[] ThemeLabels { get; } = [Tr("Theo hệ thống"), Tr("Sáng"), Tr("Tối")];
    public string[] LanguageLabels { get; } = [Tr("Theo hệ thống"), "English", "Tiếng Việt"];
    public string[] ProxyLabels { get; } = [Tr("Theo cài đặt của Windows"), Tr("Không dùng proxy"), Tr("Tự nhập")];

    [ObservableProperty] private AccountRow? _selectedAccount;
    [ObservableProperty] private bool _onDemand;
    [ObservableProperty] private bool _onDemandAvailable;
    [ObservableProperty] private string? _syncMessage;
    [ObservableProperty] private string _folder = "";
    [ObservableProperty] private int _uploadLimit;
    [ObservableProperty] private int _parallelTransfers;
    [ObservableProperty] private int _downloadLimit;
    [ObservableProperty] private int _proxyIndex;
    [ObservableProperty] private string _proxyAddress = "";
    [ObservableProperty] private bool _startWithWindows;
    [ObservableProperty] private bool _pauseOnMetered;
    [ObservableProperty] private bool _pauseOnLowBattery;
    [ObservableProperty] private bool _notifications;
    [ObservableProperty] private int _themeIndex;
    /// <summary>0 = the language of the computer, then <see cref="Languages"/>.</summary>
    [ObservableProperty] private int _languageIndex;
    private static readonly string?[] Languages = [null, "en", "vi"];
    [ObservableProperty] private int _freeUpIndex;
    /// <summary>"Khi nhấp đúp file Office trong BlueDrive" (spec 13A): 0 = ứng dụng mặc định, 1 = luôn mở chế độ cùng soạn khi có mạng.</summary>
    [ObservableProperty] private int _doubleClickIndex;
    [ObservableProperty] private bool _lanSync;
    /// <summary>Set by the organisation's policy: shown but not changeable.</summary>
    public bool LanSyncLocked { get; } = Deployment.Current([]).LanSync is not null;
    public bool LanSyncEditable => !LanSyncLocked;
    public string[] DoubleClickLabels { get; } = [Tr("Mở bằng ứng dụng mặc định"), Tr("Luôn mở chế độ cùng soạn (khi có mạng)")];
    public bool DoubleClickAvailable => OperatingSystem.IsWindows();
    [ObservableProperty] private string? _aboutMessage;
    /// <summary>Under the Save button of the General tab.</summary>
    [ObservableProperty] private string? _saveMessage;
    [ObservableProperty] private bool _busy;

    public bool ManualProxy => ProxyIndex == (int)ProxyChoice.Manual;

    partial void OnProxyIndexChanged(int value) => OnPropertyChanged(nameof(ManualProxy));

    public void Refresh()
    {
        var selectedId = SelectedAccount?.Session.Config.Id;
        Accounts.Clear();
        foreach (var s in _host.Sessions)
        {
            var quota = s.Personal is { QuotaBytes: > 0 } p ? $"{Formatting.Bytes(p.UsedBytes)} / {Formatting.Bytes(p.QuotaBytes)}" : "";
            Accounts.Add(new AccountRow(s, $"{s.Config.DisplayName} ({s.Config.Username})", s.Config.ServerUrl, s.Config.SyncFolder, quota,
                s.Config.OnDemand ? Tr("Tệp theo yêu cầu") : Tr("Đồng bộ đầy đủ")));
        }
        SelectedAccount = Accounts.FirstOrDefault(a => a.Session.Config.Id == selectedId) ?? Accounts.FirstOrDefault();
        LoadProblems();
        ShowBackups();
    }

    partial void OnSelectedAccountChanged(AccountRow? value)
    {
        RootToggles.Clear();
        if (value is null) return;
        var s = value.Session;
        Folder = s.Config.SyncFolder;
        OnDemandAvailable = OnDemandSupport.IsSupported(s.Config.SyncFolder);
        _suppressMode = true;
        OnDemand = s.Config.OnDemand;
        _suppressMode = false;
        var excluded = s.Agent.ExcludedRoots;
        foreach (var r in s.Agent.Roots)
        {
            var t = new RootToggle(this, r.RootId, r.Kind == "personal" ? Tr("Tài liệu của tôi") : r.Name, !excluded.Contains(r.RootId));
            if (!excluded.Contains(r.RootId)) AddFolders(s, r.RootId, null, t.Children, s.ExcludedFoldersOf(r.RootId), s.FoldersOf(r.RootId).ToLookup(f => f.ParentId));
            t.Loaded();
            RootToggles.Add(t);
        }
    }

    // ---------------------------------------------------------------- folder backup (OD-107)

    public IReadOnlyList<BackupRow> Backups { get; }
    public bool BackupAvailable => _host.Backup.Available;
    public bool BackupBlocked { get; } = Deployment.Current([]).FolderBackupBlocked;
    [ObservableProperty] private string? _backupMessage;

    private void ShowBackups()
    {
        foreach (var row in Backups)
        {
            var b = _host.Backup.Of(row.Folder);
            var account = b is null ? null : Accounts.FirstOrDefault(a => a.Session.Config.Id == b.AccountId);
            row.Show(b is not null, b is null ? _host.Backup.Where(row.Folder) ?? "" : $"{b.Target}{(account is null ? "" : $" — {account.Name}")}");
        }
    }

    public async Task ToggleBackupAsync(BackupRow row, bool on)
    {
        BackupMessage = null;
        try
        {
            if (on) await StartBackupAsync(row);
            else if (Confirm is null || await Confirm(Tr("Dừng sao lưu"), Tr($"Từ giờ \"{row.Name}\" trở về thư mục cũ trên máy này. Các tệp đã sao lưu vẫn ở trong BlueDrive, "
                         + $"không tự chuyển về; trong thư mục cũ có một lối tắt tới chúng."), Tr("Dừng sao lưu")))
            {
                Busy = true;
                await Task.Run(() => _host.Backup.Stop(row.Folder));
                BackupMessage = Tr($"Đã dừng sao lưu \"{row.Name}\".");
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { BackupMessage = ex.Message; }
        finally
        {
            Busy = false;
            ShowBackups();
        }
    }

    private async Task StartBackupAsync(BackupRow row)
    {
        if (BackupBlocked)
        {
            BackupMessage = Tr("Đơn vị không cho phép sao lưu thư mục máy tính (chính sách).");
            return;
        }
        if (SelectedAccount?.Session is not { } session)
        {
            BackupMessage = Tr("Chưa có tài khoản BlueDrive nào trên máy này.");
            return;
        }
        Busy = true;
        if (await Task.Run(() => _host.Backup.Problem(row.Folder, session)) is { } problem)
        {
            BackupMessage = problem;
            return;
        }
        if (Confirm is not null && !await Confirm(Tr($"Sao lưu \"{row.Name}\""), Tr($"Các tệp trong:\n{_host.Backup.Where(row.Folder)}\n\nđược chuyển vào \"Tài liệu của tôi\\{row.Folder}\" "
                + $"của BlueDrive và đồng bộ lên máy chủ. Windows và các ứng dụng dùng thư mục mới này; bạn vẫn mở như trước."), Tr("Sao lưu"))) return;
        BackupMessage = Tr($"Đang chuyển tệp của \"{row.Name}\"…");
        var r = await Task.Run(() => _host.Backup.Start(row.Folder, session));
        session.Agent.SyncNow();
        BackupMessage = Tr($"Đang sao lưu \"{row.Name}\".")
                        + (r.Left == 0 ? "" : Tr($" {r.Left} mục đang mở nên còn ở thư mục cũ, sẽ được chuyển sau."))
                        + (r.Outlook == 0 ? "" : Tr($" {r.Outlook} tệp dữ liệu Outlook (.pst) được giữ ở thư mục cũ để hộp thư vẫn mở được."));
    }

    /// <summary>A folder Windows uses as its Desktop, Documents or Pictures cannot leave this computer.</summary>
    private bool HoldsBackup(RootToggle t)
    {
        if (SelectedAccount?.Session is not { } s || _host.Backup.For(s.Config.Id) is not { Count: > 0 } backups) return false;
        var blocking = t.RootId is null
            ? backups.FirstOrDefault(_ => s.Personal?.RootId == t.Id)
            : backups.FirstOrDefault(b => ((IBackupAccount)s).PathOf(t.Id) is { } path
                                          && (b.Target + Path.DirectorySeparatorChar).StartsWith(path + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase));
        if (blocking is null) return false;
        SyncMessage = Tr($"\"{t.Name}\" chứa thư mục \"{FolderBackup.Name(blocking.Folder)}\" đang được sao lưu. Hãy dừng sao lưu trước khi bỏ đồng bộ.");
        t.Reset(true);
        return true;
    }

    private bool _suppressMode;

    partial void OnOnDemandChanged(bool value)
    {
        if (_suppressMode || SelectedAccount is null) return;
        _ = ChangeModeAsync(SelectedAccount.Session, value);
    }

    private async Task ChangeModeAsync(AccountSession s, bool onDemand)
    {
        Busy = true;
        try
        {
            SyncMessage = onDemand ? Tr("Đang bật tệp theo yêu cầu…") : Tr("Đang tải mọi tệp về máy trước khi tắt tệp theo yêu cầu…");
            await _host.SetOnDemandAsync(s, onDemand, new Progress<string>(m => SyncMessage = m));
            SyncMessage = onDemand ? Tr("Đã bật tệp theo yêu cầu.") : Tr("Đã chuyển sang đồng bộ đầy đủ.");
            Refresh();
        }
        catch (IOException ex) { SyncMessage = Tr($"Không đổi được chế độ: {ex.Message}"); }
        finally { Busy = false; }
    }

    private void AddFolders(AccountSession s, string rootId, string? parentId, ObservableCollection<RootToggle> into, IReadOnlySet<string> excluded,
        ILookup<string?, Sync.Core.RemoteItem> byParent)
    {
        foreach (var f in byParent[parentId].OrderBy(f => f.Name, StringComparer.CurrentCultureIgnoreCase))
        {
            var t = new RootToggle(this, f.Id, f.Name, !excluded.Contains(f.Id), rootId);
            if (!excluded.Contains(f.Id)) AddFolders(s, rootId, f.Id, t.Children, excluded, byParent);
            t.Loaded();
            into.Add(t);
        }
    }

    public async Task ToggleFolderAsync(RootToggle t, bool include)
    {
        if (SelectedAccount is null || t.RootId is null) return;
        if (!include && HoldsBackup(t)) return;
        if (!include && Confirm is not null && !await Confirm(Tr("Bỏ đồng bộ thư mục"),
                Tr($"Thư mục \"{t.Name}\" và mọi thứ bên trong sẽ được gỡ khỏi máy này (vào Thùng rác) sau khi các thay đổi đã lên BlueDrive. Tư liệu trên BlueDrive không bị ảnh hưởng."), Tr("Bỏ đồng bộ")))
        {
            t.Reset(true);
            return;
        }
        Busy = true;
        try
        {
            var ok = await SelectedAccount.Session.Agent.SetFolderIncludedAsync(t.RootId, t.Id, include);
            SyncMessage = ok
                ? include ? Tr($"Thư mục \"{t.Name}\" sẽ được tải về máy.") : Tr($"Đã bỏ thư mục \"{t.Name}\" khỏi máy này.")
                : Tr($"\"{t.Name}\" còn thay đổi chưa lên BlueDrive, chưa thể bỏ đồng bộ. Hãy thử lại sau.");
            if (!ok) t.Reset(true);
            else if (!include) t.Children.Clear();
        }
        finally { Busy = false; }
    }

    public async Task ToggleRootAsync(RootToggle t, bool include)
    {
        if (SelectedAccount is null) return;
        if (!include && HoldsBackup(t)) return;
        if (!include && Confirm is not null && !await Confirm(Tr("Bỏ đồng bộ thư mục"),
                Tr($"\"{t.Name}\" sẽ được gỡ khỏi máy này (vào Thùng rác) sau khi mọi thay đổi đã lên BlueDrive. Tư liệu trên BlueDrive không bị ảnh hưởng."), Tr("Bỏ đồng bộ")))
        {
            t.Reset(true);
            return;
        }
        Busy = true;
        try
        {
            var ok = await SelectedAccount.Session.Agent.SetRootIncludedAsync(t.Id, include);
            SyncMessage = ok
                ? include ? Tr($"Đã thêm \"{t.Name}\" vào đồng bộ.") : Tr($"Đã bỏ \"{t.Name}\" khỏi máy này.")
                : Tr($"\"{t.Name}\" còn thay đổi chưa lên BlueDrive, chưa thể bỏ đồng bộ. Hãy thử lại sau.");
            if (!ok) t.Reset(true);
        }
        finally { Busy = false; }
    }

    private void LoadProblems()
    {
        Problems.Clear();
        foreach (var s in _host.Sessions)
        {
            foreach (var c in s.Conflicts())
                Problems.Add(new ProblemItem(s, NameMapper.NameOf(c.Path), c.Kind switch
                {
                    "content" => Tr($"Đã sửa ở cả hai nơi — bản trên máy được lưu thành \"{NameMapper.NameOf(c.ConflictPath)}\""),
                    "read_only" => Tr($"Bạn chỉ có quyền xem: bản sửa được chuyển vào \"{IgnoreRules.NotSyncedFolder}\""),
                    _ => Tr($"Không còn quyền truy cập: thay đổi được chuyển vào \"{IgnoreRules.NotSyncedFolder}\""),
                }, s.Agent.LocalPathOf(c.RootId, c.Path), c));
            foreach (var p in s.Agent.Status.Problems)
            {
                var sep = p.IndexOf(": ", StringComparison.Ordinal);
                var path = sep > 0 ? p[..sep] : "";
                Problems.Add(new ProblemItem(s, sep > 0 ? NameMapper.NameOf(path) : p, sep > 0 ? p[(sep + 2)..] : "", s.Locate("", path), null, p));
            }
        }
    }

    // ---------------------------------------------------------------- commands

    [RelayCommand]
    private void AddAccount() => _app?.ShowWizard();

    [RelayCommand]
    private async Task UnlinkAsync(AccountRow? row)
    {
        if (row is null) return;
        if (Confirm is not null && !await Confirm(Tr("Hủy liên kết máy này"),
                Tr($"Ngừng đồng bộ {row.Name} trên máy này. Tệp đã tải về máy được giữ nguyên; tệp chỉ có trên mạng (chưa tải) được gỡ khỏi máy và vẫn còn trên BlueDrive."), Tr("Hủy liên kết")))
            return;
        await _host.RemoveAccountAsync(row.Session, deleteFiles: false);
        Refresh();
    }

    [RelayCommand]
    private void OpenFolder() => FlyoutViewModel.OpenPath(Folder);

    /// <summary>"Đổi vị trí…" (spec 8.3): moves the BlueDrive folder of the selected account.</summary>
    [RelayCommand]
    private async Task MoveFolderAsync()
    {
        if (SelectedAccount is not { } row || PickFolder is null) return;
        var parent = await PickFolder(Tr("Chọn nơi đặt thư mục BlueDrive"));
        if (parent is null) return;
        var target = Path.Combine(parent, Path.GetFileName(row.Session.Config.SyncFolder.TrimEnd(Path.DirectorySeparatorChar)));
        if (_host.MoveProblem(row.Session, target) is { } problem)
        {
            SyncMessage = problem;
            return;
        }
        if (Confirm is not null && !await Confirm(Tr("Đổi vị trí thư mục BlueDrive"),
                Tr($"Chuyển thư mục BlueDrive sang:\n{target}\n\nĐồng bộ tạm dừng trong lúc chuyển. Tệp chỉ có trên mạng không cần chép (vẫn còn trên BlueDrive)."),
                Tr("Chuyển"))) return;
        Busy = true;
        try
        {
            await _host.MoveSyncFolderAsync(row.Session, target, new Progress<string>(m => SyncMessage = m));
            SyncMessage = Tr($"Đã chuyển thư mục BlueDrive sang {target}.");
            Refresh();
        }
        catch (IOException ex) { SyncMessage = ex.Message; }
        finally { Busy = false; }
    }

    [RelayCommand]
    private void ResolveProblem(ProblemItem? p)
    {
        if (p?.Conflict is { } c) _app?.ShowConflict(p.Session, c);
    }

    [RelayCommand]
    private void Retry(ProblemItem? p) => p?.Session.Agent.SyncNow();

    [RelayCommand]
    private void OpenLocation(ProblemItem? p)
    {
        if (p is null) return;
        if (File.Exists(p.Path)) System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("explorer.exe", $"/select,\"{p.Path}\"") { UseShellExecute = true });
        else FlyoutViewModel.OpenPath(Path.GetDirectoryName(p.Path));
    }

    [RelayCommand]
    private async Task IgnoreAsync(ProblemItem? p)
    {
        if (p?.Conflict is { } c) await p.Session.Agent.ResolveConflictAsync(c, SyncAgent.ConflictChoice.KeepBoth);
        else if (p?.Raw is { } raw) await p.Session.Agent.IgnoreProblemAsync(raw);
        LoadProblems();
    }

    [RelayCommand]
    private void RefreshProblems() => LoadProblems();

    [RelayCommand]
    private void Save()
    {
        var s = _host.Settings;
        s.UploadLimitKBps = Math.Max(0, UploadLimit);
        s.ParallelTransfers = Math.Clamp(ParallelTransfers, 1, 8);
        s.DownloadLimitKBps = Math.Max(0, DownloadLimit);
        s.Proxy = (ProxyChoice)ProxyIndex;
        s.ProxyAddress = ProxyAddress.Trim();
        s.StartWithWindows = StartWithWindows;
        s.PauseOnMetered = PauseOnMetered;
        s.PauseOnLowBattery = PauseOnLowBattery;
        s.Notifications = Notifications;
        s.Theme = (ThemeChoice)ThemeIndex;
        s.UpdateChannel = BetaChannel ? "beta" : "stable";
        s.FreeUpAfterDays = FreeUpDays[Math.Clamp(FreeUpIndex, 0, FreeUpDays.Length - 1)];
        s.CoEditOnDoubleClick = DoubleClickAvailable && DoubleClickIndex == 1;
        if (!LanSyncLocked) s.LanSync = LanSync;
        var language = Languages[Math.Clamp(LanguageIndex, 0, Languages.Length - 1)];
        var restart = language != s.Language;
        s.Language = language;
        _host.SaveSettings(s);
        App.ApplyTheme(s.Theme);
        SyncMessage = AboutMessage = SaveMessage = restart
            ? Tr("Đã lưu cài đặt. Thoát rồi mở lại BlueDrive để dùng ngôn ngữ mới.")
            : Tr("Đã lưu cài đặt.");
    }

    [RelayCommand]
    private async Task ExportDiagnosticsAsync()
    {
        var target = SaveFile is null ? null : await SaveFile($"BlueDrive-diagnostics-{DateTime.Now:yyyyMMdd-HHmm}.zip");
        if (target is null) return;
        Busy = true;
        try
        {
            await Task.Run(() => Diagnostics.Export(_host.Store, _host.LogsDir, target, _host.AppVersion));
            AboutMessage = Tr($"Đã xuất gói chẩn đoán: {target}");
        }
        catch (IOException ex) { AboutMessage = Tr($"Không xuất được: {ex.Message}"); }
        finally { Busy = false; }
    }

    [ObservableProperty] private string _onlyOfficeStatus = "";
    [ObservableProperty] private bool _canInstallProvider;

    public void RefreshOnlyOffice()
    {
        var exe = OnlyOfficeService.FindEditors();
        var server = _host.Sessions.FirstOrDefault()?.Config.ServerUrl;
        var state = server is null ? ProviderState.NotInstalled : OnlyOfficeService.State(exe, server);
        OnlyOfficeStatus = exe is null
            ? Tr("Chưa cài ONLYOFFICE Desktop Editors — \"Cùng soạn thảo\" sẽ mở trên trình duyệt. Bộ cài BlueDrive Desktop có tùy chọn cài kèm.")
            : state switch
            {
                ProviderState.Ready => Tr("ONLYOFFICE Desktop Editors đã kết nối với BlueDrive: chuột phải tệp Office → \"Cùng soạn thảo bằng ONLYOFFICE\"."),
                _ => Tr("Đã có ONLYOFFICE Desktop Editors nhưng chưa cài BlueDrive vào đó (hoặc bị gỡ khi ONLYOFFICE cập nhật)."),
            };
        CanInstallProvider = exe is not null && server is not null && state != ProviderState.Ready;
        CanInstallOnlyOffice = OperatingSystem.IsWindows() && server is not null && (exe is null || OnlyOfficeSetup.IsOutdated(exe));
        if (exe is not null && OnlyOfficeSetup.IsOutdated(exe))
            OnlyOfficeStatus += Tr($" Phiên bản {OnlyOfficeSetup.VersionOf(exe)} đã cũ (cần từ {OnlyOfficeSetup.MinimumVersion}), nên cập nhật.");
    }

    [ObservableProperty] private bool _canInstallOnlyOffice;

    /// <summary>"Cài ONLYOFFICE Desktop Editors" / "Cập nhật ONLYOFFICE": official installer, signature checked, silent, with the provider.</summary>
    [RelayCommand]
    private async Task InstallOnlyOfficeAsync()
    {
        var server = _host.Sessions.FirstOrDefault()?.Config.ServerUrl;
        if (server is null) return;
        Busy = true;
        try
        {
            var progress = new Progress<string>(m => AboutMessage = m);
            var wasInstalled = OnlyOfficeService.FindEditors() is not null;
            await OnlyOfficeSetup.InstallAsync(server, progress);
            var s = _host.Settings;
            if (!wasInstalled) s.OnlyOfficeInstalledByBlueDrive = true;
            s.OnlyOfficeSetupDone = true;
            _host.SaveSettings(s);
            AboutMessage = Tr("Đã cài ONLYOFFICE Desktop Editors và kết nối với BlueDrive.");
        }
        catch (Exception ex) when (ex is InvalidOperationException or HttpRequestException or IOException or TaskCanceledException)
        {
            AboutMessage = ex is InvalidOperationException ? ex.Message : Tr($"Không tải được bộ cài ONLYOFFICE: {ex.Message}");
        }
        finally
        {
            Busy = false;
            RefreshOnlyOffice();
        }
    }

    // ---------------------------------------------------------------- updates

    [ObservableProperty] private bool _betaChannel;
    [ObservableProperty] private string _updateStatus = "";
    [ObservableProperty] private bool _canRestartToUpdate;
    public bool UpdatesAvailable => Updater.IsInstalled;

    public void RefreshUpdate()
    {
        var u = _app?.Updater;
        CanRestartToUpdate = u?.PendingVersion is not null;
        UpdateStatus = !Updater.IsInstalled
            ? Tr("Bản đang chạy không được cài bằng bộ cài BlueDrive nên không tự cập nhật.")
            : u?.PendingVersion is { } v ? Tr($"Đã tải phiên bản {v}. Khởi động lại BlueDrive để cập nhật (hoặc bản mới tự cài khi thoát).")
            : u?.LastError ?? (u?.LastCheck is { } t ? Tr($"Đang dùng phiên bản mới nhất (kiểm tra lúc {t:HH:mm dd/MM/yyyy}).") : Tr("BlueDrive tự kiểm tra bản cập nhật khi khởi động và mỗi 6 giờ."));
    }

    [RelayCommand]
    private async Task CheckUpdateAsync()
    {
        if (_app is null) return;
        Busy = true;
        UpdateStatus = Tr("Đang kiểm tra bản cập nhật…");
        try
        {
            var s = _host.Settings;
            var channel = BetaChannel ? "beta" : "stable";
            if (s.UpdateChannel != channel)
            {
                s.UpdateChannel = channel;
                _host.SaveSettings(s);
            }
            await _app.Updater.CheckAsync();
        }
        finally
        {
            Busy = false;
            RefreshUpdate();
        }
    }

    [RelayCommand]
    private async Task RestartToUpdateAsync()
    {
        if (_app is not null) await _app.RestartToUpdateAsync();
    }

    [RelayCommand]
    private async Task InstallProviderAsync()
    {
        var exe = OnlyOfficeService.FindEditors();
        var server = _host.Sessions.FirstOrDefault()?.Config.ServerUrl;
        if (exe is null || server is null) return;
        Busy = true;
        try
        {
            var ok = await Task.Run(() => OnlyOfficeService.InstallProvider(exe, server));
            AboutMessage = ok ? Tr("Đã cài BlueDrive vào ONLYOFFICE Desktop Editors. Mở lại ONLYOFFICE để thấy BlueDrive trong \"Đám mây\".") : Tr("Chưa cài được (cần quyền quản trị).");
        }
        catch (IOException ex) { AboutMessage = ex.Message; }
        finally
        {
            Busy = false;
            RefreshOnlyOffice();
        }
    }

    [ObservableProperty] private string _supportTitle = "";
    [ObservableProperty] private string _supportContent = "";
    [ObservableProperty] private bool _supportUrgent;
    [ObservableProperty] private string? _supportMessage;

    /// <summary>"Gửi yêu cầu hỗ trợ" (#76): creates the ticket from the app; the version, computer and current problems are added to it.</summary>
    [RelayCommand]
    private async Task SendSupportAsync()
    {
        if (string.IsNullOrWhiteSpace(SupportTitle) || string.IsNullOrWhiteSpace(SupportContent))
        {
            SupportMessage = Tr("Vui lòng nhập tiêu đề và mô tả vấn đề.");
            return;
        }
        var session = SelectedAccount?.Session ?? _host.Sessions.FirstOrDefault();
        if (session is null)
        {
            SupportMessage = Tr("Chưa có tài khoản BlueDrive nào trên máy này.");
            return;
        }
        var problems = session.Agent.Status.Problems;
        var content = Tr($"{SupportContent.Trim()}\n\n---\nBlueDrive Desktop {_host.AppVersion} trên máy {Environment.MachineName} ({Environment.OSVersion.VersionString}).")
                      + (problems.Count == 0 ? "" : Tr($"\nVấn đề đang có ({problems.Count}):\n") + string.Join("\n", problems.Take(20)));
        Busy = true;
        try
        {
            var ticket = await session.Agent.Api.CreateTicketAsync(SupportTitle.Trim(), content, SupportUrgent);
            SupportMessage = Tr($"Đã gửi yêu cầu hỗ trợ {ticket.Code}. Bạn theo dõi kết quả xử lý trên web (Hỗ trợ).");
            SupportTitle = "";
            SupportContent = "";
            SupportUrgent = false;
        }
        catch (Exception ex) when (ex is RemotePermanentException or RemoteTransientException or SignInRequiredException or HttpRequestException)
        {
            SupportMessage = Tr($"Chưa gửi được: {ex.Message} Bạn có thể gửi trên web bằng nút \"Mở trang hỗ trợ trên web\".");
        }
        finally { Busy = false; }
    }

    [RelayCommand]
    private void Support()
    {
        var server = _host.Sessions.FirstOrDefault()?.Config.ServerUrl;
        if (server is not null) FlyoutViewModel.OpenPath(new Uri(new Uri(server), "support").ToString());
    }
}
