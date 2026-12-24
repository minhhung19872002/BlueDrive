using BlueDrive.Application.Abstractions;
using Microsoft.EntityFrameworkCore;

namespace BlueDrive.Application.Features.Office;

/// <summary>
/// OD-130: the lock Word, Excel or PowerPoint on a computer holds while it edits a file over WebDAV. It is the file's one
/// <see cref="Domain.Entities.WopiLock"/> with a value of its own ("dav:{lock}:{person}"), so BlueOffice and the desktop programs exclude
/// each other, and the web editor opens the file read-only meanwhile.
/// </summary>
public static class DesktopLocks
{
    public const string Prefix = "dav:";

    public static string Value(Guid lockId, Guid userId) => $"{Prefix}{lockId}:{userId}";

    /// <summary>The lock and its person, or null for a lock of BlueOffice.</summary>
    public static (Guid Lock, Guid User)? Read(string? value) =>
        value?.StartsWith(Prefix, StringComparison.Ordinal) == true && value.Split(':') is [_, var id, var user]
        && Guid.TryParse(id, out var l) && Guid.TryParse(user, out var u) ? (l, u) : null;

    /// <summary>A desktop program or BlueOffice has the file open for editing now.</summary>
    public static Task<bool> AnyAsync(IAppDbContext db, Guid fileId, DateTime now, CancellationToken ct) =>
        db.WopiLocks.AsNoTracking().AnyAsync(l => l.FileId == fileId && l.ExpiresAt > now, ct);

    /// <summary>Who has the file open for editing in a desktop program now; null when nobody.</summary>
    public static async Task<Guid?> HolderAsync(IAppDbContext db, Guid fileId, DateTime now, CancellationToken ct) =>
        Read(await db.WopiLocks.AsNoTracking().Where(l => l.FileId == fileId && l.ExpiresAt > now && l.Lock.StartsWith(Prefix)).Select(l => l.Lock).FirstOrDefaultAsync(ct))?.User;
}
