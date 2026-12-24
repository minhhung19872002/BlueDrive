using System.Runtime.CompilerServices;
using BlueDrive.Sync.Core;

/// <summary>The texts these tests check are the Vietnamese ones of the code, whatever the language of the computer (DesktopTextTests checks the English).</summary>
internal static class TestLanguage
{
    [ModuleInitializer]
    internal static void Vietnamese() => DesktopText.Use("vi");
}
