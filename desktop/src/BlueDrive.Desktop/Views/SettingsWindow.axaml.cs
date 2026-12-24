using Avalonia.Controls;
using Avalonia.Platform.Storage;
using BlueDrive.Desktop.ViewModels;

namespace BlueDrive.Desktop.Views;

public partial class SettingsWindow : Window
{
    public SettingsViewModel ViewModel { get; }

    public SettingsWindow() : this(new SettingsViewModel(new Services.AppHost(Path.Combine(Path.GetTempPath(), "bluedrive-designer")), null)) { }

    public SettingsWindow(SettingsViewModel vm)
    {
        ViewModel = vm;
        DataContext = vm;
        InitializeComponent();
        vm.Confirm = (title, text, ok) => Dialogs.ConfirmAsync(this, title, text, ok);
        vm.SaveFile = async name =>
        {
            var file = await StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
            {
                Title = Tr("Lưu gói chẩn đoán"), SuggestedFileName = name, DefaultExtension = "zip",
                FileTypeChoices = [new FilePickerFileType(Tr("Tệp nén ZIP")) { Patterns = ["*.zip"] }],
            });
            return file?.TryGetLocalPath();
        };
        vm.PickFolder = async title =>
        {
            var folders = await StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions { Title = title, AllowMultiple = false });
            return folders.Count > 0 ? folders[0].TryGetLocalPath() : null;
        };
        Activated += (_, _) => vm.Refresh();
    }
}
