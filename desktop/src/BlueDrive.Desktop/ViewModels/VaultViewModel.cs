using System.Collections.ObjectModel;
using Avalonia.Threading;
using BlueDrive.Desktop.Services;
using BlueDrive.Sync.Client;
using BlueDrive.Sync.Core;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace BlueDrive.Desktop.ViewModels;

/// <summary>"Kho cá nhân": locked, it only offers to open; open, it lists the files of one folder at a time.</summary>
public partial class VaultViewModel : ObservableObject
{
    public sealed record Row(BlueDriveApi.VaultItem Item)
    {
        public bool IsFolder => Item.Type == "folder";
        public string Glyph => IsFolder ? "📁" : "📄";
        public string Name => Item.Name;
        public string Detail => (IsFolder ? Tr("Thư mục") : Formatting.Bytes(Item.SizeBytes)) + $" · {Formatting.When(Item.UpdatedAt ?? Item.CreatedAt)}";
    }

    private readonly PersonalVault _vault;
    private readonly List<(Guid Id, string Name)> _path = [];
    private CancellationTokenSource? _signIn;

    public VaultViewModel(PersonalVault vault)
    {
        _vault = vault;
        _vault.Changed += OnVaultChanged;
        IsOpen = vault.IsOpen;
        if (IsOpen) _ = LoadAsync();
    }

    public ObservableCollection<Row> Items { get; } = [];
    [ObservableProperty] private bool _isOpen;
    [ObservableProperty] private bool _busy;
    [ObservableProperty] private bool _signingIn;
    [ObservableProperty] private bool _isEmpty;
    [ObservableProperty] private bool _inFolder;
    [ObservableProperty] private string _location = Tr("Kho cá nhân");
    [ObservableProperty] private string? _message;

    /// <summary>Given by the window.</summary>
    public Func<Task<IReadOnlyList<string>>>? PickFiles { get; set; }
    public Func<string, Task<string?>>? SaveAs { get; set; }
    public Func<Task<string?>>? AskFolderName { get; set; }
    public Func<string, Task<bool>>? ConfirmDelete { get; set; }

    private Guid? Folder => _path.Count > 0 ? _path[^1].Id : null;

    private void OnVaultChanged() => Dispatcher.UIThread.Post(() =>
    {
        var opened = _vault.IsOpen && !IsOpen;
        IsOpen = _vault.IsOpen;
        if (_vault.Problem is { } p) Message = p;
        if (!IsOpen)
        {
            Items.Clear();
            _path.Clear();
            ShowLocation();
        }
        else if (opened) _ = LoadAsync();
    });

    public void Detach()
    {
        _vault.Changed -= OnVaultChanged;
        _signIn?.Cancel();
    }

    private void ShowLocation()
    {
        InFolder = _path.Count > 0;
        Location = string.Join(" › ", _path.Select(p => p.Name).Prepend(Tr("Kho cá nhân")));
    }

    private async Task RunAsync(Func<Task> work)
    {
        if (Busy) return;
        Busy = true;
        Message = null;
        try { await work(); }
        catch (RemoteNameConflictException) { Message = Tr("Đã có mục cùng tên ở đây. Hãy đổi tên rồi thử lại."); }
        catch (OperationCanceledException) { }
        catch (Exception ex) when (ex is RemoteTransientException or RemotePermanentException or RemoteNotFoundException or SignInRequiredException or IOException
                                       or UnauthorizedAccessException) { Message = ex.Message; }
        finally { Busy = false; }
    }

    private Task LoadAsync() => RunAsync(ReadAsync);

    private async Task ReadAsync()
    {
        var items = await _vault.ItemsAsync(Folder);
        Items.Clear();
        foreach (var i in items) Items.Add(new Row(i));
        IsEmpty = Items.Count == 0;
        ShowLocation();
    }

    [RelayCommand]
    private async Task UnlockAsync()
    {
        _signIn = new CancellationTokenSource();
        SigningIn = true;
        try { await RunAsync(() => _vault.UnlockAsync(ct: _signIn.Token)); }
        finally { SigningIn = false; }
    }

    [RelayCommand]
    private void CancelSignIn() => _signIn?.Cancel();

    [RelayCommand]
    private Task LockAsync() => RunAsync(_vault.LockAsync);

    [RelayCommand]
    private Task RefreshAsync() => LoadAsync();

    [RelayCommand]
    private async Task UpAsync()
    {
        if (_path.Count == 0 || Busy) return;
        _path.RemoveAt(_path.Count - 1);
        await LoadAsync();
    }

    [RelayCommand]
    private async Task OpenAsync(Row? row)
    {
        if (row is null || Busy) return;
        if (row.IsFolder)
        {
            _path.Add((row.Item.Id, row.Name));
            await LoadAsync();
        }
        else await RunAsync(async () => FlyoutViewModel.OpenPath(await _vault.OpenAsync(row.Item)));
    }

    [RelayCommand]
    private async Task AddAsync()
    {
        if (PickFiles is not null) await AddFilesAsync(await PickFiles());
    }

    public Task AddFilesAsync(IReadOnlyList<string> paths) => paths.Count == 0 || !IsOpen ? Task.CompletedTask : RunAsync(async () =>
    {
        try
        {
            foreach (var p in paths) await _vault.AddAsync(p, Folder);
        }
        finally { if (_vault.IsOpen) await ReadAsync(); }
        Message = Tr("Đã thêm vào Kho cá nhân. Bản gốc vẫn còn ở chỗ cũ: hãy tự xoá nếu không muốn giữ.");
    });

    [RelayCommand]
    private async Task NewFolderAsync()
    {
        if (AskFolderName is null || (await AskFolderName())?.Trim() is not { Length: > 0 } name) return;
        await RunAsync(async () =>
        {
            await _vault.CreateFolderAsync(Folder, name);
            await ReadAsync();
        });
    }

    [RelayCommand]
    private async Task SaveCopyAsync(Row? row)
    {
        if (row is null || row.IsFolder || SaveAs is null || await SaveAs(row.Name) is not { } path) return;
        await RunAsync(async () =>
        {
            await _vault.SaveCopyAsync(row.Item, path);
            Message = Tr("Đã lưu bản sao. Bản này nằm ngoài Kho cá nhân nên không được khoá.");
        });
    }

    [RelayCommand]
    private async Task DeleteAsync(Row? row)
    {
        if (row is null || ConfirmDelete is null || !await ConfirmDelete(row.Name)) return;
        await RunAsync(async () =>
        {
            await _vault.DeleteAsync(row.Item);
            await ReadAsync();
        });
    }
}
