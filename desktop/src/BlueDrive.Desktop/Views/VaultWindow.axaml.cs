using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Platform.Storage;
using Avalonia.VisualTree;
using BlueDrive.Desktop.ViewModels;

namespace BlueDrive.Desktop.Views;

public partial class VaultWindow : Window
{
    public VaultWindow() => InitializeComponent();

    public VaultWindow(VaultViewModel vm)
    {
        DataContext = vm;
        InitializeComponent();
        vm.PickFiles = async () =>
            [.. (await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions { Title = Tr("Thêm vào Kho cá nhân"), AllowMultiple = true })).Select(f => f.TryGetLocalPath()).OfType<string>()];
        vm.SaveAs = async name => (await StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions { Title = Tr("Lưu bản sao"), SuggestedFileName = name }))?.TryGetLocalPath();
        vm.AskFolderName = () => Dialogs.AskAsync(this, Tr("Thư mục mới"), Tr("Tên thư mục"), Tr("Tạo"));
        vm.ConfirmDelete = name => Dialogs.ConfirmAsync(this, Tr("Xóa khỏi Kho cá nhân"), Tr($"Chuyển \"{name}\" vào thùng rác? Mục này chỉ thấy được trong thùng rác khi kho đang mở."), Tr("Xóa"));
        AddHandler(DragDrop.DropEvent, (_, e) =>
            _ = vm.AddFilesAsync([.. (e.DataTransfer.TryGetFiles() ?? []).Select(f => f.TryGetLocalPath()).OfType<string>().Where(File.Exists)]));
        List.DoubleTapped += (_, e) =>
        {
            if ((e.Source as Visual)?.FindAncestorOfType<Button>(includeSelf: true) is null) vm.OpenCommand.Execute(List.SelectedItem as VaultViewModel.Row);
        };
        List.KeyDown += (_, e) =>
        {
            if (e.Key == Key.Enter && e.Source is not Button) vm.OpenCommand.Execute(List.SelectedItem as VaultViewModel.Row);
        };
        // The vault itself stays open: a document opened from it may still be being edited.
        Closed += (_, _) => vm.Detach();
    }
}
