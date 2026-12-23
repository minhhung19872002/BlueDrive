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
/// <param name="Vault">Someone's Personal Vault (OD-013): closed to everybody but its owner in a session that opened it (<see cref="IVaultGate"/>).</param>
/// <param name="AccessGroupIds">A site with restricted access (SP-310): who is in none of these groups has no right at all. Empty = not restricted.</param>
public sealed record SpaceState(bool Locked, bool Deleted, bool NoDownload, bool ActivityManagersOnly, IReadOnlyList<Guid> AccessGroupIds, bool Vault = false)
{
    public static readonly SpaceState None = new(false, false, false, false, []);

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
                       w.IsLocked, w.Status, w.AllowDownload, w.ActivityForMembers, w.Type,
                       Site = db.Sites.Where(s => s.SpaceId == w.Id).Select(s => new { s.LockState, s.AccessGroupIds }).FirstOrDefault(),
                   })
                   .FirstOrDefaultAsync(ct) is { } x
            ? new SpaceState(x.IsLocked || x.Status == SpaceStatus.Archived || x.Site?.LockState == SiteLockState.ReadOnly,
                x.Status == SpaceStatus.Deleted || x.Site?.LockState == SiteLockState.NoAccess, !x.AllowDownload, !x.ActivityForMembers, x.Site?.AccessGroupIds ?? [], x.Type == WorkspaceType.Vault)
            : None;
    }

    /// <summary>The same two site rules (no access, restricted access) for filters in SQL: the Spaces closed to these principals (few, read first).</summary>
    public static async Task<List<Guid>> ClosedSitesAsync(IAppDbContext db, IReadOnlyCollection<Guid> principals, CancellationToken ct)
    {
        var sites = await db.Sites.AsNoTracking().Where(s => s.LockState == SiteLockState.NoAccess || s.AccessGroupIds.Count > 0)
            .Select(s => new { s.SpaceId, s.LockState, s.AccessGroupIds }).ToListAsync(ct);
        return sites.Where(s => s.LockState == SiteLockState.NoAccess || !s.AccessGroupIds.Any(principals.Contains)).Select(s => s.SpaceId).ToList();
    }

    /// <summary>Restricted access keeps this person out.</summary>
    public bool ShutsOut(IReadOnlyCollection<Guid> principals) => AccessGroupIds.Count > 0 && !AccessGroupIds.Any(principals.Contains);

    /// <summary>Applied after <see cref="Restrictions.Apply"/> (write removal for "locked" stays with the caller, which reports it apart).</summary>
    public AccessRight Apply(AccessRight rights, IReadOnlyCollection<Guid> principals)
    {
        if (Deleted || ShutsOut(principals)) return AccessRight.None;
        if (rights.Has(AccessRight.ManageSpace)) return rights;
        if (NoDownload) rights &= ~(AccessRight.Download | AccessRight.Print | AccessRight.CopyContent);
        if (ActivityManagersOnly) rights &= ~AccessRight.ViewActivity;
        return rights;
    }
}
