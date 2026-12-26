using Microsoft.Win32;

namespace BlueDrive.Desktop.Services;

/// <summary>
/// "Sync" on the web (OD-106): bluedrive-desktop://sync/&lt;workspace&gt;[/&lt;folder&gt;] opens that library or folder in the BlueDrive folder of
/// this computer. Any web page can start such a link, so it only carries ids: never a server, a path or a command. Registered per user
/// (HKCU\Software\Classes) for the Velopack install; the MSIX manifest, the macOS bundle and the .deb declare it themselves.
/// </summary>
public static class SyncLink
{
    public const string Scheme = "bluedrive-desktop";
    private const string Key = @"Software\Classes\" + Scheme;

    public sealed record Target(Guid WorkspaceId, Guid? FolderId);

    /// <summary>The first argument that is a well-formed link, or null.</summary>
    public static Target? Parse(IEnumerable<string> args) => args.Select(Parse).FirstOrDefault(t => t is not null);

    public static Target? Parse(string? link)
    {
        if (link is not { Length: < 200 } || !Uri.TryCreate(link, UriKind.Absolute, out var u) || u.Scheme != Scheme || u.Host != "sync"
            || u.Query.Length > 0 || u.Fragment.Length > 0 || u.UserInfo.Length > 0) return null;
        var parts = u.AbsolutePath.Trim('/').Split('/');
        if (parts.Length > 2 || !Guid.TryParseExact(parts[0], "D", out var workspace)) return null;
        if (parts.Length == 1) return new(workspace, null);
        return Guid.TryParseExact(parts[1], "D", out var folder) ? new(workspace, folder) : null;
    }

    /// <summary>
    /// A link started by a web page is the only argument. Anything beside it was smuggled in through a quote in the link (the shell puts the
    /// link into a command line) and must not reach the options of the app.
    /// </summary>
    public static bool IsSafe(IReadOnlyList<string> args) =>
        !args.Any(a => a.StartsWith(Scheme + ":", StringComparison.OrdinalIgnoreCase)) || (args.Count == 1 && Parse(args[0]) is not null);

    public static void Register(string exe)
    {
        if (!OperatingSystem.IsWindows()) return;
        using var root = Registry.CurrentUser.CreateSubKey(Key);
        root.SetValue("", "URL:BlueDrive");
        root.SetValue("URL Protocol", "");
        using var icon = root.CreateSubKey("DefaultIcon");
        icon.SetValue("", $"\"{exe}\",0");
        using var cmd = root.CreateSubKey(@"shell\open\command");
        cmd.SetValue("", $"\"{exe}\" \"%1\"");
    }

    public static void Unregister()
    {
        if (OperatingSystem.IsWindows()) Registry.CurrentUser.DeleteSubKeyTree(Key, throwOnMissingSubKey: false);
    }
}
