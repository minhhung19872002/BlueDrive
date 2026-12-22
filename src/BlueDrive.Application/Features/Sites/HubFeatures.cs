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

public sealed record HubCardDto(Guid Id, string Alias, string Title, Guid? ParentHubId, int SiteCount, bool CanAssociate, bool RequiresApproval);

public sealed record RegisterHubCommand(Guid SiteId, bool On) : IRequest<Unit>;

public sealed record ListHubsQuery : IRequest<IReadOnlyList<HubCardDto>>;

public sealed record GetHubPermissionsQuery(Guid HubId) : IRequest<IReadOnlyList<Guid>>;

/// <summary>Who may associate sites with the hub; empty = anyone who can read the hub (SharePoint's default).</summary>
public sealed record SetHubPermissionsCommand(Guid HubId, IReadOnlyList<Guid> PrincipalIds) : IRequest<Unit>;

/// <summary>
/// Associates a site with a hub (or none). A hub associated with another hub is a nested hub (at most 3 levels, like SharePoint).
/// True when the hub wants an approval: the site joins once a hub owner approves (SP-047).
/// </summary>
public sealed record AssociateHubCommand(Guid SiteId, Guid? HubId) : IRequest<bool>;

/// <summary>Whether sites joining the hub wait for its owners.</summary>
public sealed record SetHubApprovalCommand(Guid HubId, bool On) : IRequest<Unit>;

public sealed record HubJoinRequestDto(Guid Id, Guid SiteId, string SiteTitle, string SiteAlias, Guid HubId, string HubTitle, string RequesterName, DateTime CreatedAt);

/// <summary>Sites waiting to join the hub, for who manages it.</summary>
public sealed record ListHubJoinRequestsQuery(Guid HubId) : IRequest<IReadOnlyList<HubJoinRequestDto>>;

public sealed record DecideHubJoinCommand(Guid HubId, Guid RequestId, bool Approve, string? Note) : IRequest<Unit>;

/// <summary>The site's own request still waiting (at most one), for who manages the site.</summary>
public sealed record GetSiteHubRequestQuery(Guid SiteId) : IRequest<IReadOnlyList<HubJoinRequestDto>>;

public sealed record CancelSiteHubRequestCommand(Guid SiteId) : IRequest<Unit>;

public sealed record HubVisitorDto(Guid Id, PrincipalKind Kind, string Name);

/// <param name="On">The hub shares its visitors with its sites.</param>
/// <param name="Accepted">This site lets them in (always true for the hub itself while <paramref name="On"/>).</param>
public sealed record HubVisitorsDto(bool On, bool Accepted, IReadOnlyList<HubVisitorDto> Visitors);

/// <summary>The visitors of a hub, seen from the hub or from a joined site, for who manages that site (SP-049).</summary>
public sealed record GetHubVisitorsQuery(Guid SiteId) : IRequest<HubVisitorsDto>;

/// <summary>Up to 10 people, groups or units who read the hub and its sites that accept them (SharePoint's "Sync hub permissions").</summary>
public sealed record SetHubVisitorsCommand(Guid HubId, bool On, IReadOnlyList<Guid> PrincipalIds) : IRequest<Unit>;

public sealed record AcceptHubVisitorsCommand(Guid SiteId, bool On) : IRequest<Unit>;

public sealed record SetHomeSiteCommand(Guid SiteId, bool On) : IRequest<Unit>;

public sealed record GlobalNavigationDto(Guid? HomeSiteId, string? HomeSiteAlias, string? HomeSiteTitle, IReadOnlyList<NavigationNodeDto> Nodes);

public sealed record GetGlobalNavigationQuery(bool Edit = false) : IRequest<GlobalNavigationDto>;

public sealed record SaveGlobalNavigationCommand(IReadOnlyList<NavigationNodeInput> Nodes) : IRequest<int>;

/// <summary>Requests of sites to join a hub (SP-047): one waits per site; the hub's owners are told.</summary>
public sealed class HubJoinRequests(IAppDbContext db, IUserNotifier notifier, IAuditLogger audit)
{
    public Task<int> CancelAsync(Guid siteId, CancellationToken ct) =>
        db.HubJoinRequests.Where(r => r.SiteId == siteId && r.Status == SiteRequestStatus.Pending).ExecuteUpdateAsync(u => u.SetProperty(r => r.Status, SiteRequestStatus.Cancelled), ct);

    public async Task CreateAsync(Site site, Site hub, Guid requester, CancellationToken ct)
    {
        // Asking the same hub again changes nothing; asking another replaces the first.
        if (await db.HubJoinRequests.AnyAsync(r => r.SiteId == site.Id && r.HubSiteId == hub.Id && r.Status == SiteRequestStatus.Pending, ct)) return;
        await CancelAsync(site.Id, ct);
        db.HubJoinRequests.Add(new HubJoinRequest { TenantId = site.TenantId, SiteId = site.Id, HubSiteId = hub.Id, RequesterId = requester });
        await db.SaveChangesAsync(ct);
        var titles = await SpaceNames.OfAsync(db, [site.SpaceId, hub.SpaceId], ct);
        var title = titles.GetValueOrDefault(site.SpaceId, site.UrlAlias);
        await audit.LogAsync(new AuditEntry(AuditAction.ConfigChange, ResourceType.Site, site.Id, site.UrlAlias, site.SpaceId, new { hubJoinRequested = hub.Id }), ct);
        var owners = await db.WorkspaceMembers.Where(m => m.WorkspaceId == hub.SpaceId && SiteOwners.Roles.Contains(m.MemberRole) && m.User!.IsActive).Select(m => m.UserId).ToListAsync(ct);
        foreach (var o in owners)
            await notifier.NotifyUserAsync(o, "hub_join", $"Site \"{title}\" xin gắn vào hub \"{titles.GetValueOrDefault(hub.SpaceId, hub.UrlAlias)}\"", null,
                $"/sites/{hub.UrlAlias}/settings?tab=hub", ct);
    }
}

public sealed class HubHandlers(IAppDbContext db, SiteAccess access, AccessFilter filter, IItemPermissionService engine, IAuditLogger audit, HubJoinRequests joins,
    IUserNotifier notifier, TimeProvider clock, PermissionProjection projection)
    : IRequestHandler<RegisterHubCommand, Unit>, IRequestHandler<ListHubsQuery, IReadOnlyList<HubCardDto>>, IRequestHandler<GetHubPermissionsQuery, IReadOnlyList<Guid>>,
      IRequestHandler<SetHubPermissionsCommand, Unit>, IRequestHandler<AssociateHubCommand, bool>, IRequestHandler<SetHomeSiteCommand, Unit>,
      IRequestHandler<SetHubApprovalCommand, Unit>, IRequestHandler<ListHubJoinRequestsQuery, IReadOnlyList<HubJoinRequestDto>>, IRequestHandler<DecideHubJoinCommand, Unit>,
      IRequestHandler<GetSiteHubRequestQuery, IReadOnlyList<HubJoinRequestDto>>, IRequestHandler<CancelSiteHubRequestCommand, Unit>,
      IRequestHandler<GetHubVisitorsQuery, HubVisitorsDto>, IRequestHandler<SetHubVisitorsCommand, Unit>, IRequestHandler<AcceptHubVisitorsCommand, Unit>,
      IRequestHandler<GetGlobalNavigationQuery, GlobalNavigationDto>, IRequestHandler<SaveGlobalNavigationCommand, int>
{
    public const int MaxHubDepth = 3, MaxHubs = 2000, MaxHubVisitors = 10;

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
        var visited = cmd.On ? [] : await VisitedSpacesAsync(site, ct);
        if (cmd.On)
        {
            if (await db.Sites.CountAsync(s => s.IsHub && s.DeletedAt == null, ct) >= MaxHubs) throw new AppException($"Tổ chức có tối đa {MaxHubs:N0} hub.");
            site.IsHub = true;
            // A site associated with a hub becomes a nested hub of it.
            if (site.HubId is { } parent && await DepthAsync(parent, ct) >= MaxHubDepth) await MoveToHubAsync(site, null, ct);
        }
        else
        {
            // Unregistering detaches its sites and nested hubs (SharePoint does the same).
            await db.Sites.Where(s => s.HubId == site.Id).ExecuteUpdateAsync(u => u.SetProperty(s => s.HubId, (Guid?)null).SetProperty(s => s.AcceptsHubVisitors, false), ct);
            await db.HubVisitors.Where(p => p.HubSiteId == site.Id).ExecuteDeleteAsync(ct);
            await db.NavigationNodes.Where(n => n.SiteId == site.Id && n.Area == NavigationArea.Hub).ExecuteDeleteAsync(ct);
            await db.HubPermissions.Where(p => p.HubSiteId == site.Id).ExecuteDeleteAsync(ct);
            await db.HubJoinRequests.Where(r => r.HubSiteId == site.Id && r.Status == SiteRequestStatus.Pending)
                .ExecuteUpdateAsync(u => u.SetProperty(r => r.Status, SiteRequestStatus.Cancelled), ct);
            site.IsHub = false;
            site.HubRequiresApproval = false;
            site.SyncsHubVisitors = false;
        }
        await db.SaveChangesAsync(ct);
        await projection.SyncHubVisitorsAsync(visited, ct);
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
            result.Add(new HubCardDto(h.s.Id, h.s.UrlAlias, h.Name, h.s.HubId, counts.GetValueOrDefault(h.s.Id), await MayAssociateAsync(h.s, ct), h.s.HubRequiresApproval));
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
        await DemandHubManagerAsync(hub, ct);
        var ids = cmd.PrincipalIds.Distinct().Take(200).ToList();
        if (await db.Principals.CountAsync(p => ids.Contains(p.Id), ct) != ids.Count) throw new AppException("Có người hoặc nhóm không tồn tại.");
        await db.HubPermissions.Where(p => p.HubSiteId == hub.Id).ExecuteDeleteAsync(ct);
        db.HubPermissions.AddRange(ids.Select(p => new HubPermission { HubSiteId = hub.Id, PrincipalId = p }));
        await db.SaveChangesAsync(ct);
        await audit.LogAsync(new AuditEntry(AuditAction.PermissionChange, ResourceType.Site, hub.Id, hub.UrlAlias, hub.SpaceId, new { hubPermissions = ids.Count }), ct);
        return Unit.Value;
    }

    /// <summary>The Spaces the hub's visitors read: the hub's own and those of the sites that accept them.</summary>
    private Task<List<Guid>> VisitedSpacesAsync(Site hub, CancellationToken ct) =>
        db.Sites.AsNoTracking().Where(s => s.Id == hub.Id || (s.HubId == hub.Id && s.AcceptsHubVisitors)).Select(s => s.SpaceId).ToListAsync(ct);

    /// <summary>Another hub (or none): the visitors of the previous one leave, and the owners decide anew about the next one's.</summary>
    private async Task MoveToHubAsync(Site site, Guid? hubId, CancellationToken ct)
    {
        var accepted = site.AcceptsHubVisitors && site.HubId != hubId;
        if (accepted) site.AcceptsHubVisitors = false;
        site.HubId = hubId;
        await db.SaveChangesAsync(ct);
        if (accepted) await projection.SyncHubVisitorsAsync([site.SpaceId], ct);
    }

    public async Task<HubVisitorsDto> Handle(GetHubVisitorsQuery q, CancellationToken ct)
    {
        var (site, _) = await access.LoadAsync(q.SiteId, ct);
        if (site.IsHub) await DemandHubManagerAsync(site, ct);
        else await DemandSiteManagerAsync(site, ct);
        var hub = site.IsHub ? site : await db.Sites.AsNoTracking().FirstOrDefaultAsync(s => s.Id == site.HubId && s.IsHub && s.DeletedAt == null, ct);
        // A site sees whom it would let in only while the hub shares its visitors.
        if (hub is null || (!site.IsHub && !hub.SyncsHubVisitors)) return new HubVisitorsDto(false, false, []);
        var rows = await db.HubVisitors.AsNoTracking().Where(v => v.HubSiteId == hub.Id)
            .Join(db.Principals, v => v.PrincipalId, p => p.Id, (v, p) => new { p.Id, p.Kind, p.DisplayName }).OrderBy(p => p.DisplayName).ToListAsync(ct);
        return new HubVisitorsDto(hub.SyncsHubVisitors, site.IsHub ? hub.SyncsHubVisitors : site.AcceptsHubVisitors, rows.Select(p => new HubVisitorDto(p.Id, p.Kind, p.DisplayName)).ToList());
    }

    public async Task<Unit> Handle(SetHubVisitorsCommand cmd, CancellationToken ct)
    {
        var hub = await HubAsync(cmd.HubId, ct);
        await DemandHubManagerAsync(hub, ct);
        var ids = cmd.PrincipalIds.Distinct().ToList();
        if (ids.Count > MaxHubVisitors) throw new AppException($"Khách xem của hub tối đa {MaxHubVisitors} người, nhóm hoặc đơn vị.");
        var kinds = await db.Principals.AsNoTracking().Where(p => ids.Contains(p.Id)).ToDictionaryAsync(p => p.Id, p => p.Kind, ct);
        if (kinds.Count != ids.Count) throw new AppException("Có người hoặc nhóm không tồn tại.");
        // Guests only see what is shared with them directly.
        if (kinds.Values.Any(k => k is not (PrincipalKind.User or PrincipalKind.Group or PrincipalKind.OrgUnit or PrincipalKind.OrgUnitTree)))
            throw new AppException("Khách xem của hub là người dùng, nhóm hoặc đơn vị trong tổ chức.");
        // A unit stands for its sub-units too, as wherever a unit is given access.
        ids = ids.Select(id => kinds[id] == PrincipalKind.OrgUnit ? PermissionProjection.UnitTreeOf(id) : id).Distinct().ToList();
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        await db.HubVisitors.Where(v => v.HubSiteId == hub.Id).ExecuteDeleteAsync(ct);
        db.HubVisitors.AddRange(ids.Select(id => new HubVisitor { HubSiteId = hub.Id, PrincipalId = id }));
        hub.SyncsHubVisitors = cmd.On;
        await db.SaveChangesAsync(ct);
        await projection.SyncHubVisitorsAsync(await VisitedSpacesAsync(hub, ct), ct);
        await audit.LogAsync(new AuditEntry(AuditAction.PermissionChange, ResourceType.Site, hub.Id, hub.UrlAlias, hub.SpaceId, new { hubVisitors = ids, on = cmd.On }), ct);
        await tx.CommitAsync(ct);
        return Unit.Value;
    }

    public async Task<Unit> Handle(AcceptHubVisitorsCommand cmd, CancellationToken ct)
    {
        var (site, _) = await access.LoadAsync(cmd.SiteId, ct);
        await DemandSiteManagerAsync(site, ct);
        if (cmd.On && !await db.Sites.AnyAsync(h => h.Id == site.HubId && h.IsHub && h.SyncsHubVisitors && h.DeletedAt == null, ct))
            throw new AppException("Hub của site chưa bật đồng bộ khách xem.");
        if (site.AcceptsHubVisitors == cmd.On) return Unit.Value;
        site.AcceptsHubVisitors = cmd.On;
        await db.SaveChangesAsync(ct);
        await projection.SyncHubVisitorsAsync([site.SpaceId], ct);
        await audit.LogAsync(new AuditEntry(AuditAction.PermissionChange, ResourceType.Site, site.Id, site.UrlAlias, site.SpaceId, new { acceptsHubVisitors = cmd.On, site.HubId }), ct);
        return Unit.Value;
    }

    private async Task DemandHubManagerAsync(Site hub, CancellationToken ct)
    {
        if (!await access.IsSiteAdminAsync(ct)) await access.DemandWriteAsync(hub, AccessRight.ManageHub, "Bạn không có quyền quản lý hub.", ct);
    }

    private async Task DemandSiteManagerAsync(Site site, CancellationToken ct)
    {
        if (!await access.IsSiteAdminAsync(ct)) await access.DemandWriteAsync(site, AccessRight.ManageSpace, "Chỉ chủ sở hữu site gắn được site vào hub.", ct);
    }

    public async Task<Unit> Handle(SetHubApprovalCommand cmd, CancellationToken ct)
    {
        var hub = await HubAsync(cmd.HubId, ct);
        await DemandHubManagerAsync(hub, ct);
        if (hub.HubRequiresApproval == cmd.On) return Unit.Value;
        // Turned off: those already waiting still get their answer.
        hub.HubRequiresApproval = cmd.On;
        await db.SaveChangesAsync(ct);
        await audit.LogAsync(new AuditEntry(AuditAction.ConfigChange, ResourceType.Site, hub.Id, hub.UrlAlias, hub.SpaceId, new { hubRequiresApproval = cmd.On }), ct);
        return Unit.Value;
    }

    private async Task<List<HubJoinRequestDto>> RequestsAsync(IQueryable<HubJoinRequest> rows, CancellationToken ct)
    {
        var list = await rows.AsNoTracking().Where(r => r.Status == SiteRequestStatus.Pending).OrderBy(r => r.CreatedAt).Take(200)
            .Join(db.Sites.Where(s => s.DeletedAt == null), r => r.SiteId, s => s.Id, (r, s) => new { r, s.UrlAlias, s.SpaceId })
            .Join(db.Sites, x => x.r.HubSiteId, h => h.Id, (x, h) => new { x.r, x.UrlAlias, x.SpaceId, HubSpaceId = h.SpaceId }).ToListAsync(ct);
        var titles = await SpaceNames.OfAsync(db, list.SelectMany(x => new[] { x.SpaceId, x.HubSpaceId }), ct);
        var people = list.Select(x => x.r.RequesterId).Distinct().ToList();
        var names = await db.Users.AsNoTracking().Where(u => people.Contains(u.Id)).ToDictionaryAsync(u => u.Id, u => u.FullName, ct);
        return list.OrderBy(x => x.r.CreatedAt).Select(x => new HubJoinRequestDto(x.r.Id, x.r.SiteId, titles.GetValueOrDefault(x.SpaceId, x.UrlAlias), x.UrlAlias, x.r.HubSiteId,
            titles.GetValueOrDefault(x.HubSpaceId, ""), names.GetValueOrDefault(x.r.RequesterId, ""), x.r.CreatedAt)).ToList();
    }

    public async Task<IReadOnlyList<HubJoinRequestDto>> Handle(ListHubJoinRequestsQuery q, CancellationToken ct)
    {
        var hub = await HubAsync(q.HubId, ct);
        await DemandHubManagerAsync(hub, ct);
        return await RequestsAsync(db.HubJoinRequests.Where(r => r.HubSiteId == hub.Id), ct);
    }

    public async Task<IReadOnlyList<HubJoinRequestDto>> Handle(GetSiteHubRequestQuery q, CancellationToken ct)
    {
        var (site, _) = await access.LoadAsync(q.SiteId, ct);
        await DemandSiteManagerAsync(site, ct);
        return await RequestsAsync(db.HubJoinRequests.Where(r => r.SiteId == site.Id), ct);
    }

    public async Task<Unit> Handle(CancelSiteHubRequestCommand cmd, CancellationToken ct)
    {
        var (site, _) = await access.LoadAsync(cmd.SiteId, ct);
        await DemandSiteManagerAsync(site, ct);
        if (await joins.CancelAsync(site.Id, ct) == 0) throw new NotFoundException("Không tìm thấy yêu cầu đang chờ.");
        return Unit.Value;
    }

    public async Task<Unit> Handle(DecideHubJoinCommand cmd, CancellationToken ct)
    {
        var hub = await HubAsync(cmd.HubId, ct);
        await DemandHubManagerAsync(hub, ct);
        var note = string.IsNullOrWhiteSpace(cmd.Note) ? null : cmd.Note.Trim();
        if (note is { Length: > 2000 }) throw new AppException("Ghi chú tối đa 2.000 ký tự.");
        var request = await db.HubJoinRequests.AsNoTracking().FirstOrDefaultAsync(r => r.Id == cmd.RequestId && r.HubSiteId == hub.Id, ct)
                      ?? throw new NotFoundException("Không tìm thấy yêu cầu đang chờ.");
        var (site, space) = await access.LoadAsync(request.SiteId, ct);
        // Checked again: hubs may have been nested differently since it was asked.
        if (cmd.Approve) await DemandFitsAsync(site, hub, ct);
        // One decision per request, even when two owners click at the same time (conditional update).
        var (uid, now) = (access.UserId, clock.GetUtcNow().UtcDateTime);
        var status = cmd.Approve ? SiteRequestStatus.Approved : SiteRequestStatus.Rejected;
        var taken = await db.HubJoinRequests.Where(r => r.Id == request.Id && r.Status == SiteRequestStatus.Pending)
            .ExecuteUpdateAsync(u => u.SetProperty(r => r.Status, status).SetProperty(r => r.DecidedBy, uid).SetProperty(r => r.DecidedAt, now).SetProperty(r => r.DecisionNote, note), ct);
        if (taken == 0) throw new ConflictException("Yêu cầu không còn chờ duyệt.");
        if (cmd.Approve) await MoveToHubAsync(site, hub.Id, ct);
        await audit.LogAsync(new AuditEntry(cmd.Approve ? AuditAction.Approve : AuditAction.Reject, ResourceType.Site, site.Id, site.UrlAlias, site.SpaceId, new { hubId = hub.Id, requestId = request.Id, note }), ct);
        var hubTitle = await db.Workspaces.AsNoTracking().Where(w => w.Id == hub.SpaceId).Select(w => w.Name).FirstAsync(ct);
        await notifier.NotifyUserAsync(request.RequesterId, "hub_join", cmd.Approve
            ? $"Site \"{space.Name}\" đã được gắn vào hub \"{hubTitle}\""
            : $"Yêu cầu gắn site \"{space.Name}\" vào hub \"{hubTitle}\" bị từ chối", note, $"/sites/{site.UrlAlias}", ct);
        return Unit.Value;
    }

    /// <summary>A hub under another hub: no cycle, at most 3 levels counting the sub-hubs below this one.</summary>
    private async Task DemandFitsAsync(Site site, Site hub, CancellationToken ct)
    {
        if (hub.Id == site.Id) throw new AppException("Hub không gắn vào chính nó.");
        if (!site.IsHub) return;
        var up = await DepthAsync(hub.Id, ct);
        var below = await SubDepthAsync(site.Id, ct);
        for (Guid? cur = hub.Id; cur is { } c;)
        {
            if (c == site.Id) throw new AppException("Gắn hub này tạo thành vòng.");
            cur = await db.Sites.AsNoTracking().Where(s => s.Id == c).Select(s => s.HubId).FirstOrDefaultAsync(ct);
        }
        if (up + below > MaxHubDepth) throw new AppException($"Hub lồng nhau tối đa {MaxHubDepth} cấp.");
    }

    public async Task<bool> Handle(AssociateHubCommand cmd, CancellationToken ct)
    {
        var (site, _) = await access.LoadAsync(cmd.SiteId, ct);
        await DemandSiteManagerAsync(site, ct);
        if (cmd.HubId is { } hubId)
        {
            var hub = await HubAsync(hubId, ct);
            if (hub.Id == site.Id) throw new AppException("Hub không gắn vào chính nó.");
            if (!await MayAssociateAsync(hub, ct)) throw new ForbiddenException("Bạn không có quyền gắn site vào hub này.");
            await DemandFitsAsync(site, hub, ct);
            if (hub.HubRequiresApproval && site.HubId != hub.Id && !await access.IsSiteAdminAsync(ct) && !(await access.RightsAsync(hub, ct)).Rights.Has(AccessRight.ManageHub))
            {
                // The site keeps its present hub (if any) until a hub owner approves.
                await joins.CreateAsync(site, hub, access.UserId, ct);
                return true;
            }
        }
        await joins.CancelAsync(site.Id, ct);
        await MoveToHubAsync(site, cmd.HubId, ct);
        await audit.LogAsync(new AuditEntry(AuditAction.ConfigChange, ResourceType.Site, site.Id, site.UrlAlias, site.SpaceId, new { hubId = cmd.HubId }), ct);
        return false;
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
