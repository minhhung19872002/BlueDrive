using System.Diagnostics;
using System.Text.RegularExpressions;
using BlueDrive.Sync.Agent.FileProvider;
using BlueDrive.Sync.Client;
using Serilog;

namespace BlueDrive.Desktop.Services;

/// <summary>
/// Files on demand on macOS (Sync-Phase 10): the account becomes a File Provider domain (Finder → Vị trí → BlueDrive). The system keeps the
/// files; the Swift extension inside the app bundle (Contents/PlugIns/BlueDriveFileProvider.appex) asks this app's
/// <see cref="FileProviderBridge"/> for the tree and the transfers; the bluedrive-fp tool (Contents/MacOS) adds / removes the domain and
/// signals changes. Only in an app bundle built with the extension (desktop/packaging/macos/build-macos.sh, BLUEDRIVE_MAC_FILE_PROVIDER=1);
/// otherwise the account stays in full sync mode.
/// </summary>
public sealed partial class MacFileProvider : IAsyncDisposable
{
    private readonly Guid _account;
    private readonly FileProviderBridge _bridge;
    private int _signalling;

    private static string Tool => Path.Combine(AppContext.BaseDirectory, "bluedrive-fp");
    private static string Contents => Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, ".."));

    /// <summary>This app was built with the extension (and runs on macOS).</summary>
    public static bool Available =>
        OperatingSystem.IsMacOS() && File.Exists(Tool) && Directory.Exists(Path.Combine(Contents, "PlugIns", "BlueDriveFileProvider.appex"));

    /// <summary>The app group of the build (Info.plist BlueDriveAppGroup): the bridge's socket lives in its container.</summary>
    private static string AppGroup
    {
        get
        {
            var plist = Path.Combine(Contents, "Info.plist");
            var m = File.Exists(plist) ? GroupKey().Match(File.ReadAllText(plist)) : Match.Empty;
            return m.Success ? m.Groups[1].Value : "group.vn.bluestar.bluedrive";
        }
    }

    [GeneratedRegex(@"<key>BlueDriveAppGroup</key>\s*<string>([^<]+)</string>")]
    private static partial Regex GroupKey();

    private static string GroupContainer =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Library", "Group Containers", AppGroup);

    /// <summary>The domain identifier: the account id (the extension derives the socket name from it).</summary>
    private static string DomainOf(Guid account) => account.ToString("N");

    public MacFileProvider(Guid account, HttpRemoteStore remote)
    {
        _account = account;
        _bridge = new FileProviderBridge(remote, async ct =>
            (await remote.RootsAsync(ct)).Select(r => new FileProviderRoot(r.RootId, r.Name, r.CanUpload)).ToList(),
            FileProviderBridge.SocketPathFor(GroupContainer, account));
        _bridge.Signal += Signal;
        _bridge.Problem += m => Log.Warning("File Provider: {Message}", m);
    }

    public async Task StartAsync(string displayName)
    {
        await _bridge.StartAsync();
        await RunAsync("add", DomainOf(_account), displayName);
    }

    /// <summary>The server announced changes: read them, then let the system enumerate.</summary>
    public void RequestChanges() => _bridge.RequestChanges();

    private void Signal()
    {
        // One signal at a time: a burst of changes needs one enumeration, not one per change.
        if (Interlocked.Exchange(ref _signalling, 1) == 1) return;
        _ = RunAsync("signal", DomainOf(_account)).ContinueWith(_ => Interlocked.Exchange(ref _signalling, 0), TaskScheduler.Default);
    }

    /// <summary>Sign out, files on demand off, revocation or remote wipe: the domain goes from Finder with its local copies.</summary>
    public static Task RemoveAsync(Guid account) => Available ? RunAsync("remove", DomainOf(account)) : Task.CompletedTask;

    private static async Task RunAsync(params string[] args)
    {
        try
        {
            var psi = new ProcessStartInfo(Tool) { RedirectStandardError = true, UseShellExecute = false };
            foreach (var a in args) psi.ArgumentList.Add(a);
            using var p = Process.Start(psi)!;
            var error = await p.StandardError.ReadToEndAsync();
            await p.WaitForExitAsync();
            if (p.ExitCode != 0) Log.Warning("bluedrive-fp {Command}: {Error}", args[0], error.Trim());
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or IOException or InvalidOperationException)
        {
            Log.Warning(ex, "bluedrive-fp {Command} không chạy được", args[0]);
        }
    }

    public ValueTask DisposeAsync() => _bridge.DisposeAsync();
}
