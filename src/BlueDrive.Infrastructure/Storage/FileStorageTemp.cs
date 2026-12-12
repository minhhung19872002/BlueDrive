using BlueDrive.Application.Features.Office;
using Microsoft.Extensions.Options;

namespace BlueDrive.Infrastructure.Storage;

public sealed class FileStorageTemp(IOptions<StorageOptions> options) : IFileStorageTemp
{
    public string NewTempPath()
    {
        Directory.CreateDirectory(options.Value.TempDirectory);
        return Path.Combine(options.Value.TempDirectory, "t-" + Guid.NewGuid().ToString("N"));
    }

    public async Task<string> WriteTempAsync(byte[] content, CancellationToken ct)
    {
        var path = NewTempPath();
        await File.WriteAllBytesAsync(path, content, ct);
        return path;
    }
}

/// <summary>
/// Review B7: temporary copies (decrypted inputs of ffmpeg / ClamAV, ONLYOFFICE and WOPI saves, multipart uploads) are removed in
/// <c>finally</c>, which never runs when the process is killed (out of memory, restart). Left over, they hold plaintext of encrypted
/// files and fill the disk: whatever is older than <paramref name="age"/> is deleted. A copy still open elsewhere is skipped.
/// </summary>
public static class TempSweeper
{
    public static readonly TimeSpan DefaultAge = TimeSpan.FromHours(24);

    public static int Sweep(string directory, TimeSpan age, DateTime utcNow)
    {
        if (!Directory.Exists(directory)) return 0;
        var removed = 0;
        foreach (var path in Directory.EnumerateFiles(directory, "*", SearchOption.AllDirectories))
        {
            try
            {
                if (utcNow - File.GetLastWriteTimeUtc(path) < age) continue;
                File.Delete(path);
                removed++;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { /* in use: next round */ }
        }
        foreach (var dir in Directory.EnumerateDirectories(directory, "*", SearchOption.AllDirectories).OrderByDescending(d => d.Length))
        {
            try
            {
                if (!Directory.EnumerateFileSystemEntries(dir).Any() && utcNow - Directory.GetLastWriteTimeUtc(dir) >= age) Directory.Delete(dir);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { /* in use: next round */ }
        }
        return removed;
    }
}
