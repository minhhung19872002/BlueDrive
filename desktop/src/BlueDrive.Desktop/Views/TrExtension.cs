namespace BlueDrive.Desktop.Views;

/// <summary><c>{v:Tr 'Vietnamese text'}</c>: a text of a window in the language of the app (<see cref="BlueDrive.Sync.Core.DesktopText"/>).</summary>
public sealed class TrExtension(string text)
{
    public string ProvideValue(IServiceProvider services) => Tr(text);
}
