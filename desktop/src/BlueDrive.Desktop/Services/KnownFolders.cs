using System.Runtime.InteropServices;

namespace BlueDrive.Desktop.Services;

/// <summary>Folders of Windows BlueDrive can back up (OD-107, like OneDrive's "Back up important PC folders").</summary>
public enum BackupFolder { Desktop, Documents, Pictures }

/// <summary>Where Windows has the user's special folders. Tests use their own: the real one moves this computer's Desktop.</summary>
public interface IKnownFolders
{
    bool Available { get; }
    /// <summary>The current place, whether or not the folder exists; null when Windows does not say.</summary>
    string? Get(BackupFolder folder);
    /// <summary>Points Windows (Explorer, "Save as", applications) at an existing folder. No file is moved.</summary>
    void Set(BackupFolder folder, string path);
}

public sealed class WindowsKnownFolders : IKnownFolders
{
    private const uint DontVerify = 0x4000;

    public bool Available => OperatingSystem.IsWindows();

    private static Guid Id(BackupFolder folder) => folder switch
    {
        BackupFolder.Desktop => new("B4BFCC3A-DB2C-424C-B029-7FE99A87C641"),
        BackupFolder.Documents => new("FDD39AD0-238F-46AF-ADB4-6C85480369C7"),
        BackupFolder.Pictures => new("33E28130-4E1E-4676-835A-98395C3BC3BB"),
        _ => throw new ArgumentOutOfRangeException(nameof(folder)),
    };

    public string? Get(BackupFolder folder)
    {
        if (!Available) return null;
        var result = SHGetKnownFolderPath(Id(folder), DontVerify, IntPtr.Zero, out var p);
        try { return result == 0 ? Marshal.PtrToStringUni(p) : null; }
        finally { Marshal.FreeCoTaskMem(p); }
    }

    public void Set(BackupFolder folder, string path)
    {
        var result = SHSetKnownFolderPath(Id(folder), 0, IntPtr.Zero, path);
        if (result != 0) throw new IOException(Tr($"Windows không đổi được vị trí thư mục (0x{result:X8})."), Marshal.GetExceptionForHR(result));
    }

    [DllImport("shell32.dll")]
    private static extern int SHGetKnownFolderPath([MarshalAs(UnmanagedType.LPStruct)] Guid id, uint flags, IntPtr token, out IntPtr path);

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern int SHSetKnownFolderPath([MarshalAs(UnmanagedType.LPStruct)] Guid id, uint flags, IntPtr token, string path);
}
