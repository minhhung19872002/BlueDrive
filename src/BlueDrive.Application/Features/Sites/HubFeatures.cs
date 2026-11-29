using BlueDrive.Application.Abstractions;
using BlueDrive.Application.Common;
using BlueDrive.Application.Features.Access;
using BlueDrive.Domain.Entities;
using BlueDrive.Domain.Enums;
using BlueDrive.Domain.Permissions;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace BlueDrive.Application.Features.Sites;

// Spec 6.7: hubs (register, who may associate, association incl. hub-to-hub, shared navigation and theme), the organisation's home site and
// its global navigation.

public sealed record HubInfoDto(Guid Id, string Alias, string Title, Guid? ParentHubId, IReadOnlyList<NavigationNodeDto> Navigation);

public sealed record HubCardDto(Guid Id, string Alias, string Title, Guid? ParentHubId, int SiteCount, bool CanAssociate);

public sealed record RegisterHubCommand(Guid SiteId, bool On) : IRequest<Unit>;

public sealed record ListHubsQuery : IRequest<IReadOnlyList<HubCardDto>>;

public sealed record GetHubPermissionsQuery(Guid HubId) : IRequest<IReadOnlyList<Guid>>;

/// <summary>Who may associate sites with the hub; empty = anyone who can read the hub (SharePoint's default).</summary>
public sealed record SetHubPermissionsCommand(Guid HubId, IReadOnlyList<Guid> PrincipalIds) : IRequest<Unit>;

/// <summary>Associates a site with a hub (or none). A hub associated with another hub is a nested hub (at most 3 levels, like SharePoint).</summary>
public sealed record AssociateHubCommand(Guid SiteId, Guid? HubId) : IRequest<Unit>;

public sealed record SetHomeSiteCommand(Guid SiteId, bool On) : IRequest<Unit>;

public sealed record GlobalNavigationDto(Guid? HomeSiteId, string? HomeSiteAlias, string? HomeSiteTitle, IReadOnlyList<NavigationNodeDto> Nodes);

public sealed record GetGlobalNavigationQuery(bool Edit = false) : IRequest<GlobalNavigationDto>;

public sealed record SaveGlobalNavigationCommand(IReadOnlyList<NavigationNodeInput> Nodes) : IRequest<int>;

public sealed class HubHandlers(IAppDbContext db, SiteAccess access, AccessFilter filter, IItemPermissionService engine, IAuditLogger audit)
    : IRequestHandler<RegisterHubCommand, Unit>, IRequestHandler<ListHubsQuery, IReadOnlyList<HubCardDto>>, IRequestHandler<GetHubPermissionsQuery, IReadOnlyList<Guid>>,
      IRequestHandler<SetHubPermissionsCommand, Unit>, IRequestHandler<AssociateHubCommand, Unit>, IRequestHandler<SetHomeSiteCommand, Unit>,
      IRequestHandler<GetGlobalNavigationQuery, GlobalNavigationDto>, IRequestHandler<SaveGlobalNavigationCommand, int>
{
    public const int MaxHubDepth = 3, MaxHubs = 2000;

    /// <summary>The hub of a site and its shared navigation (audience-trimmed for the viewer), or null.</summary>
    public static async Task<HubInfoDto?> HubOfAsync(IAppDbContext db, Site site, IReadOnlyCollection<Guid> principals, CancellationToken ct)
    {
        var hubId = site.IsHub ? site.Id : site.HubId;
        if (hubId is null) return null;
        var hub = await db.Sites.AsNoTracking().FirstOrDefaultAsync(s => s.Id == hubId && s.IsHub && s.DeletedAt == null, ct);
        if (hub is null) return null;
        var title = await db.Workspaces.AsNoTracking().Where(w => w.Id == hub.SpaceId).Select(w => w.Name).FirstAsync(ct);
        return new HubInfoDto(hub.Id, hub.UrlAlias, title, hub.IsHub ? hub.HubId : null, await SiteNavigation.ReadAsync(db, hub.Id, NavigationArea.Hub, principals, ct));
    }

    /// <summary>Sites of a hub: the hub, its sites, and nested hubs with their sites (for news and events "from the hub").</summary>
    public static async Task<List<Guid>> HubSitesAsync(IAppDbContext db, Guid hubId, CancellationToken ct)
    {
        var result = new List<Guid> { hubId };
        var frontier = new List<Guid> { hubId };
        for (var depth = 0; depth < MaxHubDepth && frontier.Count > 0; depth++)
        {
            var children = await db.Sites.AsNoTracking().Where(s => s.HubId != null && frontier.Contains(s.HubId.Value) && s.DeletedAt == null).Select(s => new { s.Id, s.IsHub }).ToListAsync(ct);
            result.AddRange(children.Select(c => c.Id).Where(id => !result.Contains(id)));
            frontier = children.Where(c => c.IsHub).Select(c => c.Id).ToList();
        }
        return result;
    }

    public async Task<Unit> Handle(RegisterHubCommand cmd, CancellationToken ct)
    {
        await access.DemandAdminAsync(ct);
        var (site, _) = await access.LoadAsync(cmd.SiteId, ct);
        if (site.IsHub == cmd.On) return Unit.Value;
        if (cmd.On)
        {
            if (await db.Sites.CountAsync(s => s.IsHub && s.DeletedAt == null, ct) >= MaxHubs) throw new AppException($"Tổ chức có tối đa {MaxHubs:N0} hub.");
            site.IsHub = true;
            // A site associated with a hub becomes a nested hub of it.
            if (site.HubId is { } parent && await DepthAsync(parent, ct) >= MaxHubDepth) site.HubId = null;
        }
        else
        {
            // Unregistering detaches its sites and nested hubs (SharePoint does the same).
            await db.Sites.Where(s => s.HubId == site.Id).ExecuteUpdateAsync(u => u.SetProperty(s => s.HubId, (Guid?)null), ct);
            await db.NavigationNodes.Where(n => n.SiteId == site.Id && n.Area == NavigationArea.Hub).ExecuteDeleteAsync(ct);
            await db.HubPermissions.Where(p => p.HubSiteId == site.Id).ExecuteDeleteAsync(ct);
            site.IsHub = false;
        }
        await db.SaveChangesAsync(ct);
        await audit.LogAsync(new AuditEntry(AuditAction.ConfigChange, ResourceType.Site, site.Id, site.UrlAlias, site.SpaceId, new { hub = cmd.On }), ct);
        return Unit.Value;
    }

    /// <summary>Levels from this hub up to the top (1 = a top hub).</summary>
    private async Task<int> DepthAsync(Guid hubId, CancellationToken ct)
    {
        var depth = 0;
        Guid? cur = hubId;
        var seen = new HashSet<Guid>();
        while (cur is { } c && seen.Add(c) && depth < 10)
        {
            depth++;
            cur = await db.Sites.AsNoTracking().Where(s => s.Id == c && s.IsHub).Select(s => s.HubId).FirstOrDefaultAsync(ct);
        }
        return depth;
    }

    private async Task<bool> MayAssociateAsync(Site hub, CancellationToken ct)
    {
        if (await access.IsSiteAdminAsync(ct)) return true;
        var (rights, _) = await access.RightsAsync(hub, ct);
        if (!rights.Has(AccessRight.ViewItems)) return false;
        if (rights.Has(AccessRight.ManageHub)) return true;
        var allowed = await db.HubPermissions.AsNoTracking().Where(p => p.HubSiteId == hub.Id).Select(p => p.PrincipalId).ToListAsync(ct);
        if (allowed.Count == 0) return true;
        var viewer = await filter.ForAsync(access.UserId, ct);
        return allowed.Any(viewer.Principals.Contains);
    }

    public async Task<IReadOnlyList<HubCardDto>> Handle(ListHubsQuery q, CancellationToken ct)
    {
        var viewer = await filter.ForAsync(access.UserId, ct);
        var roots = filter.Roots(viewer);
        var hubs = await db.Sites.AsNoTracking().Where(s => s.IsHub && s.DeletedAt == null && s.LockState != SiteLockState.NoAccess && roots.Contains(s.SpaceId))
            .Join(db.Workspaces, s => s.SpaceId, w => w.Id, (s, w) => new { s, w.Name }).OrderBy(x => x.Name).ToListAsync(ct);
        var ids = hubs.Select(h => h.s.Id).ToList();
        var counts = await db.Sites.AsNoTracking().Where(s => s.HubId != null && ids.Contains(s.HubId.Value) && s.DeletedAt == null).GroupBy(s => s.HubId!.Value)
            .Select(g => new { g.Key, N = g.Count() }).ToDictionaryAsync(x => x.Key, x => x.N, ct);
        var result = new List<HubCardDto>();
        foreach (var h in hubs)
            result.Add(new HubCardDto(h.s.Id, h.s.UrlAlias, h.Name, h.s.HubId, counts.GetValueOrDefault(h.s.Id), await MayAssociateAsync(h.s, ct)));
        return result;
    }

    private async Task<Site> HubAsync(Guid id, CancellationToken ct)
    {
        var (hub, _) = await access.LoadAsync(id, ct);
        if (!hub.IsHub) throw new AppException("Site này không phải hub.");
        return hub;
    }

    public async Task<IReadOnlyList<Guid>> Handle(GetHubPermissionsQuery q, CancellationToken ct)
    {
        var hub = await HubAsync(q.HubId, ct);
        await access.DemandReadAsync(hub, ct);
        return await db.HubPermissions.AsNoTracking().Where(p => p.HubSiteId == hub.Id).Select(p => p.PrincipalId).ToListAsync(ct);
    }

    public async Task<Unit> Handle(SetHubPermissionsCommand cmd, CancellationToken ct)
    {
        var hub = await HubAsync(cmd.HubId, ct);
        if (!await access.IsSiteAdminAsync(ct)) await access.DemandWriteAsync(hub, AccessRight.ManageHub, "Bạn không có quyền quản lý hub.", ct);
        var ids = cmd.PrincipalIds.Distinct().Take(200).ToList();
        if (await db.Principals.CountAsync(p => ids.Contains(p.Id), ct) != ids.Count) throw new AppException("Có người hoặc nhóm không tồn tại.");
        await db.HubPermissions.Where(p => p.HubSiteId == hub.Id).ExecuteDeleteAsync(ct);
        db.HubPermissions.AddRange(ids.Select(p => new HubPermission { HubSiteId = hub.Id, PrincipalId = p }));
        await db.SaveChangesAsync(ct);
        await audit.LogAsync(new AuditEntry(AuditAction.PermissionChange, ResourceType.Site, hub.Id, hub.UrlAlias, hub.SpaceId, new { hubPermissions = ids.Count }), ct);
        return Unit.Value;
    }

    public async Task<Unit> Handle(AssociateHubCommand cmd, CancellationToken ct)
    {
        var (site, _) = await access.LoadAsync(cmd.SiteId, ct);
        if (!await access.IsSiteAdminAsync(ct)) await access.DemandWriteAsync(site, AccessRight.ManageSpace, "Chỉ chủ sở hữu site gắn được site vào hub.", ct);
        if (cmd.HubId is { } hubId)
        {
            var hub = await HubAsync(hubId, ct);
            if (hub.Id == site.Id) throw new AppException("Hub không gắn vào chính nó.");
            if (!await MayAssociateAsync(hub, ct)) throw new ForbiddenException("Bạn không có quyền gắn site vào hub này.");
            if (site.IsHub)
            {
                // A nested hub: no cycle, at most 3 levels counting the sub-hubs below this one.
                var up = await DepthAsync(hub.Id, ct);
                var below = await SubDepthAsync(site.Id, ct);
                var chain = hub.Id;
                for (Guid? cur = hub.Id; cur is { } c;)
                {
                    if (c == site.Id) throw new AppException("Gắn hub này tạo thành vòng.");
                    cur = await db.Sites.AsNoTracking().Where(s => s.Id == c).Select(s => s.HubId).FirstOrDefaultAsync(ct);
                }
                _ = chain;
                if (up + below > MaxHubDepth) throw new AppException($"Hub lồng nhau tối đa {MaxHubDepth} cấp.");
            }
        }
        site.HubId = cmd.HubId;
        await db.SaveChangesAsync(ct);
        await audit.LogAsync(new AuditEntry(AuditAction.ConfigChange, ResourceType.Site, site.Id, site.UrlAlias, site.SpaceId, new { hubId = cmd.HubId }), ct);
        return Unit.Value;
    }

    /// <summary>Levels of hubs at and below this hub (1 = no sub-hub).</summary>
    private async Task<int> SubDepthAsync(Guid hubId, CancellationToken ct)
    {
        var depth = 1;
        var frontier = new List<Guid> { hubId };
        while (depth <= MaxHubDepth)
        {
            frontier = await db.Sites.AsNoTracking().Where(s => s.IsHub && s.HubId != null && frontier.Contains(s.HubId.Value) && s.DeletedAt == null).Select(s => s.Id).ToListAsync(ct);
            if (frontier.Count == 0) break;
            depth++;
        }
        return depth;
    }

    public async Task<Unit> Handle(SetHomeSiteCommand cmd, CancellationToken ct)
    {
        await access.DemandAdminAsync(ct);
        var (site, _) = await access.LoadAsync(cmd.SiteId, ct);
        if (cmd.On)
        {
            if (site.Type != SiteType.Communication) throw new AppException("Site trang chủ tổ chức phải là site truyền thông.");
            // One home site per organisation (unique index too): the previous one stops being it.
            await db.Sites.Where(s => s.IsHomeSite && s.Id != site.Id).ExecuteUpdateAsync(u => u.SetProperty(s => s.IsHomeSite, false), ct);
            site.IsHomeSite = true;
            site.IsOrgNewsSite = true; // as in SharePoint, the home site is an organisation news site
        }
        else site.IsHomeSite = false;
        await db.SaveChangesAsync(ct);
        await audit.LogAsync(new AuditEntry(AuditAction.ConfigChange, ResourceType.Site, site.Id, site.UrlAlias, site.SpaceId, new { homeSite = cmd.On }), ct);
        return Unit.Value;
    }

    public async Task<GlobalNavigationDto> Handle(GetGlobalNavigationQuery q, CancellationToken ct)
    {
        var home = await db.Sites.AsNoTracking().FirstOrDefaultAsync(s => s.IsHomeSite && s.DeletedAt == null && s.LockState != SiteLockState.NoAccess, ct);
        if (home is null) return new GlobalNavigationDto(null, null, null, []);
        if (q.Edit) await access.DemandAdminAsync(ct);
        var viewer = await filter.ForAsync(access.UserId, ct);
        var title = await db.Workspaces.AsNoTracking().Where(w => w.Id == home.SpaceId).Select(w => w.Name).FirstAsync(ct);
        // The home site's own address is shown only to who can open it.
        var canOpen = await engine.HasAsync(access.UserId, home.SpaceId, AccessRight.ViewItems, ct);
        return new GlobalNavigationDto(canOpen ? home.Id : null, canOpen ? home.UrlAlias : null, canOpen ? title : null,
            await SiteNavigation.ReadAsync(db, home.Id, NavigationArea.Global, q.Edit ? null : viewer.Principals, ct));
    }

    public async Task<int> Handle(SaveGlobalNavigationCommand cmd, CancellationToken ct)
    {
        await access.DemandAdminAsync(ct);
        var home = await db.Sites.FirstOrDefaultAsync(s => s.IsHomeSite && s.DeletedAt == null, ct) ?? throw new AppException("Chưa có site trang chủ tổ chức.");
        var count = await SiteNavigation.SaveAsync(db, home, NavigationArea.Global, cmd.Nodes, ct);
        await audit.LogAsync(new AuditEntry(AuditAction.ConfigChange, ResourceType.Site, home.Id, home.UrlAlias, home.SpaceId, new { globalNavigation = count }), ct);
        return count;
    }
}
