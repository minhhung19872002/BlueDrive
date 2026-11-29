using BlueDrive.Application.Abstractions;
using BlueDrive.Application.Common;
using BlueDrive.Application.Features.Access;
using BlueDrive.Application.Features.Sites;
using BlueDrive.Domain.Entities;
using BlueDrive.Domain.Enums;
using BlueDrive.Domain.Permissions;
using Microsoft.EntityFrameworkCore;

namespace BlueDrive.Application.Features.Lists;

/// <summary>Loads lists and items and checks rights on their nodes through the one permission engine (404 hidden, 403 missing right, 423 read only).</summary>
public sealed class ListAccess(IAppDbContext db, ICurrentUser me, IItemPermissionService engine, SiteAccess sites, AccessFilter filter, TimeProvider clock)
{
    public Guid UserId => me.RequireUserId();

    public async Task<(SiteList List, Site Site)> LoadAsync(Guid listId, CancellationToken ct, bool includeDeleted = false)
    {
        var list = await db.Lists.FirstOrDefaultAsync(l => l.Id == listId && (includeDeleted || l.DeletedAt == null), ct) ?? throw new NotFoundException("Không tìm thấy danh sách.");
        var (site, _) = await sites.LoadAsync(list.SiteId, ct);
        if (site.LockState == SiteLockState.NoAccess) throw new NotFoundException("Không tìm thấy danh sách.");
        return (list, site);
    }

    /// <summary>Rights on the list node (a deleted list: on the site), 404 when not visible.</summary>
    public async Task<(AccessRight Rights, bool Locked)> RightsAsync(SiteList list, CancellationToken ct)
    {
        var node = list.DeletedAt is null ? list.Id : (await db.Sites.AsNoTracking().FirstAsync(s => s.Id == list.SiteId, ct)).SpaceId;
        var (rights, locked) = await engine.GetWithLockAsync(UserId, node, ct);
        if (!rights.Has(AccessRight.ViewItems)) throw new NotFoundException("Không tìm thấy danh sách.");
        return (rights, locked);
    }

    /// <summary>Rights on a list without throwing (listings skip what is hidden).</summary>
    public Task<(AccessRight Rights, bool Locked)> RightsOrNoneAsync(SiteList list, CancellationToken ct) => engine.GetWithLockAsync(UserId, list.Id, ct);

    public static ListRights ToRights(AccessRight r, bool locked)
    {
        bool W(AccessRight x) => !locked && r.Has(x);
        return new ListRights(r.Has(AccessRight.ViewItems), W(AccessRight.AddItems), W(AccessRight.EditItems), W(AccessRight.DeleteItems), W(AccessRight.ManageLists),
            W(AccessRight.ApproveItems), W(AccessRight.ManagePermissions), r.Has(AccessRight.ViewDrafts) || r.Has(AccessRight.EditItems) || r.Has(AccessRight.ApproveItems));
    }

    public async Task<AccessRight> DemandListAsync(SiteList list, AccessRight right, string forbidden, CancellationToken ct)
    {
        var (rights, locked) = await RightsAsync(list, ct);
        if (!rights.Has(right)) throw new ForbiddenException(forbidden);
        if (locked && (right & AccessRights.Writes) != 0) throw new AppException("Site đang ở chế độ chỉ đọc.", 423);
        return rights;
    }

    public Task<AccessRight> DemandManageAsync(SiteList list, CancellationToken ct) =>
        DemandListAsync(list, AccessRight.ManageLists, "Bạn không có quyền thay đổi cài đặt danh sách.", ct);

    public async Task<(ListItem Item, SiteList List, Site Site)> LoadItemAsync(Guid itemId, CancellationToken ct, bool includeDeleted = false)
    {
        var item = await db.ListItems.FirstOrDefaultAsync(i => i.Id == itemId && (includeDeleted || i.DeletedAt == null), ct) ?? throw new NotFoundException("Không tìm thấy mục.");
        var (list, site) = await LoadAsync(item.ListId, ct);
        return (item, list, site);
    }

    /// <summary>Rights on an item (a deleted item: on its list), 404 when not visible.</summary>
    public async Task<(AccessRight Rights, bool Locked)> ItemRightsAsync(ListItem item, CancellationToken ct)
    {
        var (rights, locked) = await engine.GetWithLockAsync(UserId, item.DeletedAt is null ? item.Id : item.ListId, ct);
        if (!rights.Has(AccessRight.ViewItems)) throw new NotFoundException("Không tìm thấy mục.");
        return (rights, locked);
    }

    public async Task<AccessRight> DemandItemAsync(ListItem item, AccessRight right, string forbidden, CancellationToken ct)
    {
        var (rights, locked) = await ItemRightsAsync(item, ct);
        if (!rights.Has(right)) throw new ForbiddenException(forbidden);
        if (locked) throw new AppException("Site đang ở chế độ chỉ đọc.", 423);
        return rights;
    }

    /// <summary>The reader of a view: trimming only when some item of the list has its own permissions.</summary>
    public async Task<ListQuery.Reader> ReaderAsync(SiteList list, AccessRight listRights, CancellationToken ct)
    {
        var viewer = await filter.ForAsync(UserId, ct);
        var settings = ListSettings.Parse(list.Settings);
        var unique = await db.Securables.AnyAsync(s => s.ParentId == list.Id && s.HasUniqueAcl, ct);
        var manage = listRights.Has(AccessRight.ManageLists);
        var drafts = listRights.Has(AccessRight.ViewDrafts) || listRights.Has(AccessRight.EditItems) || listRights.Has(AccessRight.ApproveItems);
        // Without item-level ACLs every item inherits the list's: seeing the list is seeing its items (no join on securables).
        var inherited = false;
        if (unique)
        {
            var node = await db.Securables.AsNoTracking().Where(s => s.Id == list.Id).Select(s => new { s.AclScopeId, s.OwnerUserId }).FirstAsync(ct);
            var principals = viewer.Principals;
            inherited = node.OwnerUserId == UserId
                        || await db.ScopeGrants.AnyAsync(g => g.ScopeId == node.AclScopeId && principals.Contains(g.PrincipalId) && (g.Permissions & AccessRight.ViewItems) != 0, ct);
        }
        return new ListQuery.Reader(UserId, viewer.Principals, unique, settings.ItemRead == "own" && !manage, !settings.ContentApproval || drafts, inherited);
    }

    public async Task<ListValues.Clock> ClockAsync(Site site, CancellationToken ct)
    {
        await Task.CompletedTask;
        var regional = SiteJson.Read<SiteRegional>(site.Regional);
        return new ListValues.Clock(clock.GetUtcNow().UtcDateTime, ListValues.Clock.ZoneOf(regional.TimeZone));
    }

    public Task<List<LibraryColumn>> ColumnsAsync(Guid listId, CancellationToken ct) =>
        db.LibraryColumns.AsNoTracking().Where(c => c.LibraryId == listId && c.OwnerKind == ColumnOwnerKind.List).OrderBy(c => c.SortOrder).ThenBy(c => c.Name).ToListAsync(ct);
}
