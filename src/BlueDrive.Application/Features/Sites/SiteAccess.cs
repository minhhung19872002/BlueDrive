using BlueDrive.Application.Abstractions;
using BlueDrive.Application.Common;
using BlueDrive.Application.Features.Access;
using BlueDrive.Application.Security;
using BlueDrive.Domain.Entities;
using BlueDrive.Domain.Enums;
using BlueDrive.Domain.Permissions;
using Microsoft.EntityFrameworkCore;

namespace BlueDrive.Application.Features.Sites;

/// <summary>
/// Loads a site and checks the caller's rights on it through the one permission engine (rights on the site = rights on its Space root).
/// Hidden sites answer 404; a missing right 403; a write on a locked (read-only) site 423.
/// </summary>
public sealed class SiteAccess(IAppDbContext db, ICurrentUser me, IItemPermissionService engine, IPermissionService rbac)
{
    public Guid UserId => me.RequireUserId();

    public Task<bool> IsSiteAdminAsync(CancellationToken ct) => rbac.HasAsync(me.RequireUserId(), Perm.SiteAdmin, ct);

    /// <summary>The site row (not purged); deleted sites only for site administrators (the admin centre).</summary>
    public async Task<(Site Site, Workspace Space)> LoadAsync(Guid siteId, CancellationToken ct, bool includeDeleted = false)
    {
        var site = await db.Sites.FirstOrDefaultAsync(s => s.Id == siteId, ct) ?? throw new NotFoundException("Không tìm thấy site.");
        var ws = await db.Workspaces.FirstAsync(w => w.Id == site.SpaceId, ct);
        if (!includeDeleted && (site.DeletedAt is not null || ws.Status == SpaceStatus.Deleted)) throw new NotFoundException("Không tìm thấy site.");
        return (site, ws);
    }

    /// <summary>Rights on the site (before the lock) and whether it is read only.</summary>
    public Task<(AccessRight Rights, bool Locked)> RightsAsync(Site site, CancellationToken ct) => engine.GetWithLockAsync(me.RequireUserId(), site.SpaceId, ct);

    public async Task<AccessRight> DemandReadAsync(Site site, CancellationToken ct) => await engine.DemandAsync(me.RequireUserId(), site.SpaceId, AccessRight.ViewItems, ct);

    /// <summary>A write right on the site: 404 if not visible, 403 without the right, 423 when read only.</summary>
    public async Task DemandWriteAsync(Site site, AccessRight right, string forbidden, CancellationToken ct)
    {
        var (rights, locked) = await RightsAsync(site, ct);
        if (!rights.Has(AccessRight.ViewItems)) throw new NotFoundException("Không tìm thấy site.");
        if (!rights.Has(right)) throw new ForbiddenException(forbidden);
        if (locked) throw new AppException("Site đang ở chế độ chỉ đọc.", 423);
    }

    public async Task<SiteRights> SiteRightsAsync(Site site, CancellationToken ct)
    {
        var (rights, locked) = await RightsAsync(site, ct);
        var admin = await IsSiteAdminAsync(ct);
        bool W(AccessRight r) => !locked && rights.Has(r);
        return new SiteRights(W(AccessRight.ManageSpace), W(AccessRight.ManageSiteDesign), W(AccessRight.AddAndCustomizePages), W(AccessRight.ManageLists),
            rights.Has(AccessRight.ViewPageAnalytics), W(AccessRight.ManagePermissions), admin);
    }

    public async Task DemandAdminAsync(CancellationToken ct)
    {
        if (!await IsSiteAdminAsync(ct)) throw new ForbiddenException("Chỉ quản trị viên site thực hiện được thao tác này.");
    }
}
