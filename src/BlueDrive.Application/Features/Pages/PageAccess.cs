using BlueDrive.Application.Abstractions;
using BlueDrive.Application.Common;
using BlueDrive.Application.Features.Access;
using BlueDrive.Application.Features.Sites;
using BlueDrive.Domain.Entities;
using BlueDrive.Domain.Enums;
using BlueDrive.Domain.Permissions;
using Microsoft.EntityFrameworkCore;

namespace BlueDrive.Application.Features.Pages;

public sealed record PageRights(bool Edit, bool Approve, bool Delete, bool Design, bool ViewAnalytics, bool ManagePermissions, bool Unlock, bool Comment);

/// <summary>Loads a page (and its site) and checks rights on the page node through the permission engine (a draft is hidden like a draft file).</summary>
public sealed class PageAccess(IAppDbContext db, ICurrentUser me, IItemPermissionService engine, SiteAccess sites)
{
    public Guid UserId => me.RequireUserId();

    public async Task<(Page Page, Site Site)> LoadAsync(Guid pageId, CancellationToken ct, bool includeDeleted = false)
    {
        var page = await db.Pages.FirstOrDefaultAsync(p => p.Id == pageId && (includeDeleted || p.DeletedAt == null), ct) ?? throw new NotFoundException("Không tìm thấy trang.");
        var (site, _) = await sites.LoadAsync(page.SiteId, ct);
        if (site.LockState == SiteLockState.NoAccess) throw new NotFoundException("Không tìm thấy trang.");
        return (page, site);
    }

    /// <summary>Rights on a page (404 when not visible): its own node, or — for a deleted page — the pages library.</summary>
    public async Task<(AccessRight Rights, bool Locked)> RightsAsync(Page page, CancellationToken ct)
    {
        var node = page.DeletedAt is null ? page.Id : page.LibraryId;
        var (rights, locked) = await engine.GetWithLockAsync(UserId, node, ct);
        if (!rights.Has(AccessRight.ViewItems)) throw new NotFoundException("Không tìm thấy trang.");
        return (rights, locked);
    }

    public async Task<PageRights> PageRightsAsync(Page page, CancellationToken ct)
    {
        var (r, locked) = await RightsAsync(page, ct);
        var admin = await sites.IsSiteAdminAsync(ct);
        bool W(AccessRight x) => !locked && r.Has(x);
        return new PageRights(W(AccessRight.AddAndCustomizePages), W(AccessRight.ApprovePages), !locked && (r.Has(AccessRight.ManageSpace) || admin),
            W(AccessRight.ManageSiteDesign), r.Has(AccessRight.ViewPageAnalytics), W(AccessRight.ManagePermissions),
            W(AccessRight.ManageSiteDesign) || W(AccessRight.CheckOutOverride), !locked);
    }

    /// <summary>A write on the page: 403 without the right, 423 when the site is read only.</summary>
    public async Task DemandAsync(Page page, AccessRight right, string forbidden, CancellationToken ct)
    {
        var (r, locked) = await RightsAsync(page, ct);
        if (!r.Has(right)) throw new ForbiddenException(forbidden);
        if (locked) throw new AppException("Site đang ở chế độ chỉ đọc.", 423);
    }

    public Task DemandEditAsync(Page page, CancellationToken ct) => DemandAsync(page, AccessRight.AddAndCustomizePages, "Bạn không có quyền sửa trang.", ct);
}
