using BlueDrive.Application.Abstractions;
using BlueDrive.Domain.Enums;
using BlueDrive.Domain.Permissions;
using Microsoft.EntityFrameworkCore;

namespace BlueDrive.Application.Features.Access;

/// <summary>
/// What a Space's status and settings take away from everyone's rights inside it (spec 6), the same for the engine and the reference evaluator:
/// locked or archived = read only; deleted (in the system trash) = nothing; downloads off = no download / print / copy, and the Activity tab off =
/// no activity, except for who manages the Space.
/// </summary>
public sealed record SpaceState(bool Locked, bool Deleted, bool NoDownload, bool ActivityManagersOnly)
{
    public static readonly SpaceState None = new(false, false, false, false);

    /// <summary>
    /// A site's administrator lock (BlueSite, spec 6.1.6) counts too: "read only" is a locked Space, "no access" leaves nobody any right
    /// (like a deleted one).
    /// </summary>
    public static async Task<SpaceState> LoadAsync(IAppDbContext db, Guid? root, CancellationToken ct)
    {
        if (root is not { } id) return None;
        // One round trip: the permission engine loads this for every decision it has not cached.
        return await db.Workspaces.AsNoTracking().Where(w => w.Id == id)
                   .Select(w => new
                   {
                       w.IsLocked, w.Status, w.AllowDownload, w.ActivityForMembers,
                       Lock = db.Sites.Where(s => s.SpaceId == w.Id).Select(s => (SiteLockState?)s.LockState).FirstOrDefault(),
                   })
                   .Select(x => new SpaceState(x.IsLocked || x.Status == SpaceStatus.Archived || x.Lock == SiteLockState.ReadOnly,
                       x.Status == SpaceStatus.Deleted || x.Lock == SiteLockState.NoAccess, !x.AllowDownload, !x.ActivityForMembers))
                   .FirstOrDefaultAsync(ct) ?? None;
    }

    /// <summary>Applied after <see cref="Restrictions.Apply"/> (write removal for "locked" stays with the caller, which reports it apart).</summary>
    public AccessRight Apply(AccessRight rights)
    {
        if (Deleted) return AccessRight.None;
        if (rights.Has(AccessRight.ManageSpace)) return rights;
        if (NoDownload) rights &= ~(AccessRight.Download | AccessRight.Print | AccessRight.CopyContent);
        if (ActivityManagersOnly) rights &= ~AccessRight.ViewActivity;
        return rights;
    }
}
