using BlueDrive.Application.Abstractions;
using BlueDrive.Application.Common;
using BlueDrive.Application.Features.Access;
using BlueDrive.Application.Localization;
using BlueDrive.Application.Reporting;
using BlueDrive.Application.Security;
using BlueDrive.Application.Settings;
using BlueDrive.Domain.Entities;
using BlueDrive.Domain.Enums;
using BlueDrive.Domain.Permissions;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace BlueDrive.Application.Features.Sites;

// Spec 7 (SharePoint admin center): active sites (list, filters, export, owners, quota, sharing), lifecycle policies (ownerless, inactive),
// governance reports and site access reviews. Every action is audited (IAuditLogger) and shows in the audit log filtered by the site's Space.

public sealed record AdminSiteRow(Guid Id, string Title, string Alias, SiteType Type, Guid? HubId, string? HubTitle, bool IsHub, bool IsHomeSite, long UsedBytes, long QuotaBytes,
    DateTime LastActivityAt, IReadOnlyList<string> Owners, string? SuggestedOwner, [property: Localized] string? LabelName, ExternalSharing ExternalSharing, SiteLockState LockState,
    DateTime CreatedAt, DateTime? DeletedAt, Guid SpaceId, IReadOnlyList<SiteAccessGroup> AccessGroups, bool RestrictDiscovery,
    UnmanagedDeviceAccess UnmanagedDevices, Guid? GroupId = null);

public sealed record SiteAccessGroup(Guid Id, string Name);

/// <param name="Status">active (default), locked, restricted, deleted, ownerless, inactive, all.</param>
public sealed record AdminSitesQuery(string? Q = null, SiteType? Type = null, Guid? HubId = null, string Status = "active", string Sort = "title", int Page = 1, int PageSize = 50)
    : IRequest<PagedResult<AdminSiteRow>>;

public sealed record ExportAdminSitesQuery(AdminSitesQuery Filter, string Format, string ExportedBy) : IRequest<ExportedFile>;

public sealed record SetSiteOwnersCommand(Guid SiteId, Guid PrimaryOwnerId, IReadOnlyList<Guid> OwnerIds) : IRequest<Unit>;

/// <summary>An administrator renames a site without being one of its owners (BlueAdmin P-DRIVE-12; the owners' path is <c>UpdateSiteInfoCommand</c>).</summary>
public sealed record RenameSiteCommand(Guid SiteId, string Title) : IRequest<Unit>;

public sealed record SetSiteQuotaCommand(Guid SiteId, double QuotaGb) : IRequest<Unit>;

/// <summary>SP-310: only members of these groups enter the site (empty = whoever has permission); its content may stay out of organisation-wide search.</summary>
public sealed record SetSiteRestrictionCommand(Guid SiteId, IReadOnlyList<Guid> GroupIds, bool RestrictDiscovery) : IRequest<Unit>;

/// <summary>SP-296: what devices that are not the organisation's may do in this site; the organisation's own rule stays the least.</summary>
public sealed record SetSiteDevicesCommand(Guid SiteId, UnmanagedDeviceAccess Access) : IRequest<Unit>;

/// <summary>Null = as the organisation allows; a value can only be as strict or stricter (multi-level sharing policy).</summary>
public sealed record SetSiteSharingCommand(Guid SiteId, ExternalSharing? External) : IRequest<Unit>;

public sealed record GovernanceRow(Guid SiteId, string SiteTitle, string SiteAlias, string? ItemName, Guid? ItemId, string? Detail, long Count, DateTime? Date);

/// <param name="Kind">external (sites shared outside the most), anyone_links (open "Anyone" links), unique_permissions, labels (sensitive content).</param>
public sealed record GovernanceReportQuery(string Kind, int Take = 100) : IRequest<IReadOnlyList<GovernanceRow>>;

public sealed record SiteAccessEntry(Guid PrincipalId, PrincipalKind Kind, [property: Localized] string Name, bool IsGuest, [property: Localized] string Level, DateTime? ExpiresAt, [property: Localized] string Source);

public sealed record SiteAccessListDto(Guid SiteId, string SiteTitle, IReadOnlyList<SiteAccessEntry> Entries, int ItemsWithUniquePermissions, int OpenAnyoneLinks, int GuestCount);

public sealed record GetSiteAccessListQuery(Guid SiteId) : IRequest<SiteAccessListDto>;

public sealed record AccessReviewDto(Guid Id, Guid SiteId, string SiteTitle, string SiteAlias, AccessReviewStatus Status, DateTime CreatedAt, DateTime DueAt, string? RequestedBy,
    string? DecidedBy, DateTime? DecidedAt, string? Note, int Entries);

public sealed record StartAccessReviewsCommand(IReadOnlyList<Guid> SiteIds, int DueDays = 14) : IRequest<int>;

public sealed record ListAccessReviewsQuery(Guid? SiteId = null, bool MineOnly = false) : IRequest<IReadOnlyList<AccessReviewDto>>;

public sealed record CompleteAccessReviewCommand(Guid ReviewId, string? Note) : IRequest<Unit>;

public static class SiteOwners
{
    public static readonly WorkspaceMemberRole[] Roles = [WorkspaceMemberRole.Owner, WorkspaceMemberRole.Manager];
}

public sealed class SiteGovernanceHandlers(IAppDbContext db, ICurrentUser me, SiteAccess sites, ISettingsService settings, ITableExporter exporter, IAuditLogger audit,
    IUserNotifier notifier, TimeProvider clock)
    : IRequestHandler<AdminSitesQuery, PagedResult<AdminSiteRow>>, IRequestHandler<ExportAdminSitesQuery, ExportedFile>, IRequestHandler<SetSiteOwnersCommand, Unit>,
      IRequestHandler<SetSiteQuotaCommand, Unit>, IRequestHandler<RenameSiteCommand, Unit>, IRequestHandler<SetSiteSharingCommand, Unit>, IRequestHandler<SetSiteRestrictionCommand, Unit>, IRequestHandler<SetSiteDevicesCommand, Unit>, IRequestHandler<GovernanceReportQuery, IReadOnlyList<GovernanceRow>>,
      IRequestHandler<GetSiteAccessListQuery, SiteAccessListDto>, IRequestHandler<StartAccessReviewsCommand, int>,
      IRequestHandler<ListAccessReviewsQuery, IReadOnlyList<AccessReviewDto>>, IRequestHandler<CompleteAccessReviewCommand, Unit>
{
    private DateTime Now => clock.GetUtcNow().UtcDateTime;

    private async Task<IQueryable<Site>> FilterAsync(AdminSitesQuery q, CancellationToken ct)
    {
        await sites.DemandAdminAsync(ct);
        var rows = db.Sites.AsNoTracking().Where(s => s.PersonalOwnerId == null);
        rows = q.Status switch
        {
            "deleted" => rows.Where(s => s.DeletedAt != null),
            "all" => rows,
            "locked" => rows.Where(s => s.DeletedAt == null && s.LockState != SiteLockState.None),
            "restricted" => rows.Where(s => s.DeletedAt == null && (s.AccessGroupIds.Count > 0 || s.RestrictDiscovery)),
            "ownerless" => rows.Where(s => s.DeletedAt == null && !db.WorkspaceMembers.Any(m => m.WorkspaceId == s.SpaceId && SiteOwners.Roles.Contains(m.MemberRole) && m.User!.IsActive)),
            "inactive" => await InactiveAsync(rows.Where(s => s.DeletedAt == null), ct),
            _ => rows.Where(s => s.DeletedAt == null),
        };
        if (q.Type is { } type) rows = rows.Where(s => s.Type == type);
        if (q.HubId is { } hub) rows = rows.Where(s => s.HubId == hub || s.Id == hub);
        if (!string.IsNullOrWhiteSpace(q.Q))
        {
            var term = TextUtil.Unaccent(q.Q.Trim()).ToLowerInvariant();
            rows = rows.Where(s => s.UrlAlias.Contains(term) || db.Workspaces.Any(w => w.Id == s.SpaceId && DbFn.Unaccent(w.Name.ToLower()).Contains(term)));
        }
        return rows;
    }

    private async Task<IQueryable<Site>> InactiveAsync(IQueryable<Site> rows, CancellationToken ct)
    {
        var months = await settings.GetAsync(SettingKeys.SitesInactiveMonths, 6, ct);
        var before = Now.AddMonths(-Math.Max(1, months));
        return rows.Where(s => (s.LastActivityAt ?? s.CreatedAt) < before);
    }

    private async Task<List<AdminSiteRow>> RowsAsync(IQueryable<Site> query, string sort, int skip, int take, CancellationToken ct)
    {
        var joined = query.Join(db.Workspaces, s => s.SpaceId, w => w.Id, (s, w) => new { s, w });
        joined = sort switch
        {
            "storage" => joined.OrderByDescending(x => x.w.UsedBytes).ThenBy(x => x.s.Id),
            "activity" => joined.OrderByDescending(x => x.s.LastActivityAt ?? x.s.CreatedAt).ThenBy(x => x.s.Id),
            "created" => joined.OrderByDescending(x => x.s.CreatedAt).ThenBy(x => x.s.Id),
            _ => joined.OrderBy(x => x.w.Name).ThenBy(x => x.s.Id),
        };
        var page = await joined.Skip(skip).Take(take).ToListAsync(ct);
        var spaceIds = page.Select(x => x.s.SpaceId).ToList();
        var owners = await db.WorkspaceMembers.AsNoTracking().Where(m => spaceIds.Contains(m.WorkspaceId) && SiteOwners.Roles.Contains(m.MemberRole) && m.User!.IsActive)
            .OrderBy(m => m.MemberRole).Select(m => new { m.WorkspaceId, m.User!.FullName }).ToListAsync(ct);
        var hubIds = page.Where(x => x.s.HubId != null).Select(x => x.s.HubId!.Value).Distinct().ToList();
        var hubs = await db.Sites.AsNoTracking().Where(h => hubIds.Contains(h.Id)).Join(db.Workspaces, h => h.SpaceId, w => w.Id, (h, w) => new { h.Id, w.Name })
            .ToDictionaryAsync(h => h.Id, h => h.Name, ct);
        var labelIds = page.Where(x => x.s.ClassificationLabelId != null).Select(x => x.s.ClassificationLabelId!.Value).Distinct().ToList();
        var labels = await db.SensitivityLabels.AsNoTracking().Where(l => labelIds.Contains(l.Id)).ToDictionaryAsync(l => l.Id, l => l.Name, ct);
        var groupIds = page.SelectMany(x => x.s.AccessGroupIds).Distinct().ToList();
        var groups = await db.UserGroups.AsNoTracking().Where(g => groupIds.Contains(g.Id)).ToDictionaryAsync(g => g.Id, g => g.Name, ct);
        var org = SharingPolicy.Parse(await settings.GetAsync(SettingKeys.ShareExternal, "anyone", ct));
        var result = new List<AdminSiteRow>();
        foreach (var x in page)
        {
            var names = owners.Where(o => o.WorkspaceId == x.s.SpaceId).Select(o => o.FullName).Distinct().ToList();
            var suggested = names.Count == 0 ? await SuggestOwnerAsync(x.s.SpaceId, ct) : null;
            var sharing = x.w.ExternalSharing is { } own && own < org ? own : org;
            result.Add(new AdminSiteRow(x.s.Id, x.w.Name, x.s.UrlAlias, x.s.Type, x.s.HubId, x.s.HubId is { } h ? hubs.GetValueOrDefault(h) : null, x.s.IsHub, x.s.IsHomeSite,
                x.w.UsedBytes, x.w.QuotaBytes, x.s.LastActivityAt ?? x.s.CreatedAt, names, suggested,
                x.s.ClassificationLabelId is { } l ? labels.GetValueOrDefault(l) : null, sharing, x.s.LockState, x.s.CreatedAt, x.s.DeletedAt, x.s.SpaceId,
                x.s.AccessGroupIds.Select(g => new SiteAccessGroup(g, groups.GetValueOrDefault(g, ""))).ToList(), x.s.RestrictDiscovery, x.s.UnmanagedDevices, x.s.GroupId));
        }
        return result;
    }

    /// <summary>For an ownerless site: the active editor who did the most in the Space over the last 90 days (spec 7.2 "gợi ý người thay").</summary>
    private async Task<string?> SuggestOwnerAsync(Guid spaceId, CancellationToken ct)
    {
        var since = Now.AddDays(-90);
        var editors = db.WorkspaceMembers.Where(m => m.WorkspaceId == spaceId && m.User!.IsActive && !m.User.IsGuest).Select(m => m.UserId);
        var best = await db.AuditLogs.AsNoTracking().Where(a => a.WorkspaceId == spaceId && a.OccurredAt >= since && a.UserId != null && editors.Contains(a.UserId!.Value))
            .GroupBy(a => a.UserId).OrderByDescending(g => g.Count()).Select(g => g.Key).FirstOrDefaultAsync(ct);
        best ??= await editors.FirstOrDefaultAsync(ct) is { } any && any != Guid.Empty ? any : null;
        return best is { } id ? await db.Users.Where(u => u.Id == id).Select(u => u.FullName).FirstOrDefaultAsync(ct) : null;
    }

    public async Task<PagedResult<AdminSiteRow>> Handle(AdminSitesQuery q, CancellationToken ct)
    {
        var size = Math.Clamp(q.PageSize, 1, 200);
        var page = Math.Max(1, q.Page);
        var query = await FilterAsync(q, ct);
        var total = await query.CountAsync(ct);
        return new PagedResult<AdminSiteRow>(await RowsAsync(query, q.Sort, (page - 1) * size, size, ct), total, page, size);
    }

    public async Task<ExportedFile> Handle(ExportAdminSitesQuery q, CancellationToken ct)
    {
        var rows = await RowsAsync(await FilterAsync(q.Filter, ct), q.Filter.Sort, 0, 10_000, ct);
        var file = await exporter.ExportAsync(new TableExport("Danh sách site",
            [new("Site", 2), new("Địa chỉ", 1.4f), new("Loại", 1), new("Hub", 1.4f), new("Chủ sở hữu", 2), new("Dung lượng (đã dùng/cấp)", 1.6f),
             new("Hoạt động gần nhất", 1.3f), new("Nhãn", 1, Labels: true), new("Chia sẻ ngoài", 1.2f), new("Trạng thái", 1, Labels: true)],
            rows.Select(r => (IReadOnlyList<string?>)[r.Title, "/sites/" + r.Alias, r.Type.ToString(), r.IsHub ? "(hub)" : r.HubTitle, string.Join(", ", r.Owners),
                $"{TextUtil.FormatBytes(r.UsedBytes)} / {TextUtil.FormatBytes(r.QuotaBytes)}", r.LastActivityAt.AddHours(7).ToString("dd/MM/yyyy"), r.LabelName,
                r.ExternalSharing.ToString(), r.DeletedAt is not null ? "Đã xoá" : r.LockState.ToString()]).ToList(),
            null, q.ExportedBy), q.Format, ct);
        await audit.LogAsync(new AuditEntry(AuditAction.Export, ResourceName: file.FileName, Detail: new { report = "sites", rows = rows.Count }), ct);
        return file;
    }

    private async Task<(Site Site, Workspace Space)> AdminSiteAsync(Guid siteId, CancellationToken ct)
    {
        await sites.DemandAdminAsync(ct);
        var site = await db.Sites.FirstOrDefaultAsync(s => s.Id == siteId, ct) ?? throw new NotFoundException("Không tìm thấy site.");
        var space = await db.Workspaces.Include(w => w.Members).FirstAsync(w => w.Id == site.SpaceId, ct);
        return (site, space);
    }

    public async Task<Unit> Handle(SetSiteOwnersCommand cmd, CancellationToken ct)
    {
        var (site, space) = await AdminSiteAsync(cmd.SiteId, ct);
        await GroupSites.DemandNotManagedAsync(db, space.Id, ct);
        var ids = cmd.OwnerIds.Append(cmd.PrimaryOwnerId).Distinct().ToList();
        if (ids.Count > 50) throw new AppException("Tối đa 50 chủ sở hữu.");
        var valid = await db.Users.Where(u => ids.Contains(u.Id) && u.IsActive && !u.IsGuest).Select(u => u.Id).ToListAsync(ct);
        if (!valid.Contains(cmd.PrimaryOwnerId)) throw new AppException("Chủ sở hữu chính phải là người dùng nội bộ đang hoạt động.");
        var now = Now;
        // Former owners stay in the site as editors: changing owners never removes access silently.
        foreach (var m in space.Members.Where(m => SiteOwners.Roles.Contains(m.MemberRole) && !valid.Contains(m.UserId))) m.MemberRole = WorkspaceMemberRole.Editor;
        foreach (var id in valid)
        {
            var role = id == cmd.PrimaryOwnerId ? WorkspaceMemberRole.Owner : WorkspaceMemberRole.Manager;
            var m = space.Members.FirstOrDefault(x => x.UserId == id);
            if (m is null) space.Members.Add(new WorkspaceMember { WorkspaceId = space.Id, UserId = id, MemberRole = role, AddedAt = now });
            else m.MemberRole = role;
        }
        space.OwnerId = cmd.PrimaryOwnerId;
        site.PersonalOwnerId = null; // handed over: an ordinary site from now on
        site.OwnerlessNotifiedAt = null;
        await db.SaveChangesAsync(ct);
        await audit.LogAsync(new AuditEntry(AuditAction.PermissionChange, ResourceType.Site, site.Id, space.Name, site.SpaceId, new { action = "set_owners", primary = cmd.PrimaryOwnerId, owners = valid }), ct);
        return Unit.Value;
    }

    public async Task<Unit> Handle(RenameSiteCommand cmd, CancellationToken ct)
    {
        var title = cmd.Title.Trim();
        if (title.Length is 0 or > 255) throw new AppException("Tên site từ 1 đến 255 ký tự.");
        var (site, space) = await AdminSiteAsync(cmd.SiteId, ct);
        if (space.Name == title) return Unit.Value;
        var before = space.Name;
        space.Name = title;
        await db.SaveChangesAsync(ct);
        await audit.LogAsync(new AuditEntry(AuditAction.Edit, ResourceType.Site, site.Id, title, site.SpaceId, new { renamedFrom = before }), ct);
        return Unit.Value;
    }

    public async Task<Unit> Handle(SetSiteQuotaCommand cmd, CancellationToken ct)
    {
        if (cmd.QuotaGb is < 0.1 or > 100_000) throw new AppException("Hạn mức từ 0,1 GB đến 100.000 GB.");
        var (site, space) = await AdminSiteAsync(cmd.SiteId, ct);
        var before = space.QuotaBytes;
        space.QuotaBytes = (long)(cmd.QuotaGb * 1024 * 1024 * 1024);
        await db.SaveChangesAsync(ct);
        await audit.LogAsync(new AuditEntry(AuditAction.ConfigChange, ResourceType.Site, site.Id, space.Name, site.SpaceId, new { quotaFrom = before, quotaTo = space.QuotaBytes }), ct);
        return Unit.Value;
    }

    public async Task<Unit> Handle(SetSiteSharingCommand cmd, CancellationToken ct)
    {
        var (site, space) = await AdminSiteAsync(cmd.SiteId, ct);
        var org = SharingPolicy.Parse(await settings.GetAsync(SettingKeys.ShareExternal, "anyone", ct));
        if (cmd.External is { } level && level > org) throw new AppException("Site chỉ được đặt chia sẻ ngoài chặt hơn hoặc bằng mức của tổ chức.");
        if (cmd.External != ExternalSharing.Off) await GroupSites.DemandGuestsAsync(db, space.Id, ct);
        var before = space.ExternalSharing;
        space.ExternalSharing = cmd.External;
        await db.SaveChangesAsync(ct);
        await audit.LogAsync(new AuditEntry(AuditAction.ConfigChange, ResourceType.Site, site.Id, space.Name, site.SpaceId, new { externalFrom = before, externalTo = cmd.External }), ct);
        return Unit.Value;
    }

    public async Task<Unit> Handle(SetSiteRestrictionCommand cmd, CancellationToken ct)
    {
        var (site, space) = await AdminSiteAsync(cmd.SiteId, ct);
        var ids = cmd.GroupIds.Distinct().ToList();
        if (ids.Count > 10) throw new AppException("Tối đa 10 nhóm.");
        if (ids.Count > 0 && site.IsHomeSite) throw new AppException("Không giới hạn truy cập được site trang chủ của tổ chức.");
        // A group deleted since then stays in the list (it lets nobody in); a new one must exist.
        var added = ids.Except(site.AccessGroupIds).ToList();
        if (await db.UserGroups.CountAsync(g => added.Contains(g.Id), ct) != added.Count) throw new AppException("Nhóm không tồn tại.");
        var changed = !ids.ToHashSet().SetEquals(site.AccessGroupIds);
        site.AccessGroupIds = ids;
        site.RestrictDiscovery = cmd.RestrictDiscovery;
        if (changed) await TellSyncClientsAsync(site.SpaceId, ct);
        await db.SaveChangesAsync(ct);
        await audit.LogAsync(new AuditEntry(AuditAction.ConfigChange, ResourceType.Site, site.Id, space.Name, site.SpaceId, new { accessGroups = ids, restrictDiscovery = cmd.RestrictDiscovery }), ct);
        return Unit.Value;
    }

    public async Task<Unit> Handle(SetSiteDevicesCommand cmd, CancellationToken ct)
    {
        var (site, space) = await AdminSiteAsync(cmd.SiteId, ct);
        if (site.UnmanagedDevices == cmd.Access) return Unit.Value;
        if (cmd.Access > site.UnmanagedDevices && DevicePolicy.Refusal(me, cmd.Access) is { } refusal) throw new AppException(refusal);
        var before = site.UnmanagedDevices;
        site.UnmanagedDevices = cmd.Access;
        await db.SaveChangesAsync(ct);
        await audit.LogAsync(new AuditEntry(AuditAction.ConfigChange, ResourceType.Site, site.Id, space.Name, site.SpaceId, new { unmanagedDevicesFrom = before, unmanagedDevicesTo = cmd.Access }), ct);
        return Unit.Value;
    }

    /// <summary>Synced copies follow: the whole root is checked again, and what was shared from inside with each person or group.</summary>
    private async Task TellSyncClientsAsync(Guid spaceId, CancellationToken ct)
    {
        var shared = await db.Securables.AsNoTracking()
            .Where(n => n.SpaceId == spaceId && n.HasUniqueAcl && !n.IsDeleted && (n.Kind == SecurableKind.Folder || n.Kind == SecurableKind.File))
            .Join(db.AclEntries.Where(e => e.Source == AclSource.Direct), n => n.Id, e => e.ScopeId, (n, e) => new { n.Id, n.Kind, e.PrincipalId }).Distinct().ToListAsync(ct);
        ChangeJournalEntry Row(Guid id, ChangeItemType type, Guid? principal) => new()
        {
            WorkspaceId = spaceId, ItemId = id, ItemType = type, Op = ChangeOp.PermissionChanged, ModifiedAt = Now, OccurredAt = Now, ModifiedBy = me.UserId, PrincipalId = principal,
        };
        db.ChangeJournal.Add(Row(spaceId, ChangeItemType.Workspace, null));
        db.ChangeJournal.AddRange(shared.Select(s => Row(s.Id, s.Kind == SecurableKind.File ? ChangeItemType.File : ChangeItemType.Folder, s.PrincipalId)));
    }

    public async Task<IReadOnlyList<GovernanceRow>> Handle(GovernanceReportQuery q, CancellationToken ct)
    {
        await sites.DemandAdminAsync(ct);
        var take = Math.Clamp(q.Take, 1, 1000);
        var now = Now;
        var live = db.Sites.AsNoTracking().Where(s => s.DeletedAt == null && s.PersonalOwnerId == null).Join(db.Workspaces, s => s.SpaceId, w => w.Id, (s, w) => new { s.Id, Title = w.Name, s.UrlAlias, s.SpaceId });
        var activeLinks = db.ShareLinks.AsNoTracking().Where(l => !l.IsRevoked && (l.ExpiresAt == null || l.ExpiresAt > now));
        switch (q.Kind)
        {
            case "external":
            {
                // Links for people outside (specific people / anyone) plus guests granted access, per site.
                var links = activeLinks.Where(l => l.Scope == ShareLinkScope.Anyone || l.Scope == ShareLinkScope.Specific || l.Scope == ShareLinkScope.Invited)
                    .Join(db.Securables, l => l.ResourceId, s => s.Id, (l, s) => s.SpaceId);
                var guests = db.AclEntries.Where(e => e.PrincipalKind == PrincipalKind.Guest || db.Users.Any(u => u.Id == e.PrincipalId && u.IsGuest))
                    .Join(db.Securables, e => e.ScopeId, s => s.Id, (e, s) => s.SpaceId);
                var counts = await links.Concat(guests).Where(x => x != null).GroupBy(x => x).Select(g => new { Space = g.Key!.Value, Count = g.LongCount() }).ToListAsync(ct);
                var bySpace = counts.ToDictionary(c => c.Space, c => c.Count);
                var spaces = bySpace.Keys.ToList();
                var rows = await live.Where(s => spaces.Contains(s.SpaceId)).ToListAsync(ct);
                return rows.Select(s => new GovernanceRow(s.Id, s.Title, s.UrlAlias, null, null, null, bySpace[s.SpaceId], null)).OrderByDescending(r => r.Count).Take(take).ToList();
            }
            case "anyone_links":
            {
                var rows = await activeLinks.Where(l => l.Scope == ShareLinkScope.Anyone)
                    .Join(db.Securables, l => l.ResourceId, s => s.Id, (l, s) => new { l, s })
                    .Join(live, x => x.s.SpaceId, st => st.SpaceId, (x, st) => new { x.l, x.s, st })
                    .OrderBy(x => x.l.ExpiresAt == null ? 0 : 1).ThenBy(x => x.l.ExpiresAt).Take(take)
                    .Select(x => new { x.st.Id, x.st.Title, x.st.UrlAlias, Item = x.s.Name, ItemId = x.s.Id, x.l.ExpiresAt, x.l.AccessCount, x.l.CreatedAt, x.l.AllowEdit }).ToListAsync(ct);
                return rows.Select(r => new GovernanceRow(r.Id, r.Title, r.UrlAlias, r.Item, r.ItemId, r.AllowEdit ? "edit" : "view", r.AccessCount, r.ExpiresAt)).ToList();
            }
            case "unique_permissions":
            {
                var counts = await db.Securables.AsNoTracking().Where(s => s.HasUniqueAcl && !s.IsDeleted && s.SpaceId != null && s.Id != s.SpaceId)
                    .GroupBy(s => s.SpaceId).Select(g => new { Space = g.Key!.Value, Count = g.LongCount() }).OrderByDescending(g => g.Count).Take(take * 2).ToListAsync(ct);
                var spaces = counts.Select(c => c.Space).ToList();
                var rows = await live.Where(s => spaces.Contains(s.SpaceId)).ToListAsync(ct);
                return rows.Select(s => new GovernanceRow(s.Id, s.Title, s.UrlAlias, null, null, null, counts.First(c => c.Space == s.SpaceId).Count, null))
                    .OrderByDescending(r => r.Count).Take(take).ToList();
            }
            case "labels":
            {
                var counts = await db.Securables.AsNoTracking().Where(s => s.LabelId != null && !s.IsDeleted && s.SpaceId != null && s.Kind == SecurableKind.File)
                    .GroupBy(s => new { s.SpaceId, s.LabelId }).Select(g => new { Space = g.Key.SpaceId!.Value, Label = g.Key.LabelId!.Value, Count = g.LongCount() }).ToListAsync(ct);
                var spaces = counts.Select(c => c.Space).Distinct().ToList();
                var rows = await live.Where(s => spaces.Contains(s.SpaceId)).ToListAsync(ct);
                var labels = await db.SensitivityLabels.AsNoTracking().ToDictionaryAsync(l => l.Id, l => (l.Name, l.Priority), ct);
                return (from c in counts
                        join s in rows on c.Space equals s.SpaceId
                        let l = labels.GetValueOrDefault(c.Label)
                        orderby l.Priority descending, c.Count descending
                        select new GovernanceRow(s.Id, s.Title, s.UrlAlias, l.Name, c.Label, null, c.Count, null)).Take(take).ToList();
            }
            default:
                throw new AppException("Loại báo cáo không hợp lệ.");
        }
    }

    /// <summary>Admins, or the site's owners (who manage its permissions).</summary>
    private async Task<(Site Site, string Title)> ReviewableAsync(Guid siteId, CancellationToken ct)
    {
        var (site, space) = await sites.LoadAsync(siteId, ct);
        if (await sites.IsSiteAdminAsync(ct)) return (site, space.Name);
        var (rights, _) = await sites.RightsAsync(site, ct);
        if (!rights.Has(AccessRight.ManagePermissions)) throw new ForbiddenException("Chỉ chủ sở hữu site hoặc quản trị viên xem được danh sách quyền.");
        return (site, space.Name);
    }

    private async Task<SiteAccessListDto> AccessListAsync(Site site, string title, CancellationToken ct)
    {
        var now = Now;
        var entries = await db.AclEntries.AsNoTracking().Where(e => e.ScopeId == site.SpaceId && (e.ExpiresAt == null || e.ExpiresAt > now))
            .Join(db.PermissionLevels, e => e.PermissionLevelId, l => l.Id, (e, l) => new { e, Level = l.Name })
            .ToListAsync(ct);
        var ids = entries.Select(x => x.e.PrincipalId).Distinct().ToList();
        var principals = await db.Principals.AsNoTracking().Where(p => ids.Contains(p.Id)).ToDictionaryAsync(p => p.Id, p => p.DisplayName, ct);
        var guests = await db.Users.AsNoTracking().Where(u => ids.Contains(u.Id) && u.IsGuest).Select(u => u.Id).ToListAsync(ct);
        var users = await db.Users.AsNoTracking().Where(u => ids.Contains(u.Id)).ToDictionaryAsync(u => u.Id, u => u.FullName, ct);
        var list = entries.Select(x => new SiteAccessEntry(x.e.PrincipalId, x.e.PrincipalKind,
                principals.GetValueOrDefault(x.e.PrincipalId) ?? users.GetValueOrDefault(x.e.PrincipalId) ?? "(không xác định)",
                x.e.PrincipalKind == PrincipalKind.Guest || guests.Contains(x.e.PrincipalId), x.Level, x.e.ExpiresAt, x.e.Source.ToString()))
            .OrderBy(e => e.Kind).ThenBy(e => e.Name).ToList();
        var unique = await db.Securables.CountAsync(s => s.SpaceId == site.SpaceId && s.HasUniqueAcl && !s.IsDeleted && s.Id != site.SpaceId, ct);
        var anyone = await db.ShareLinks.Where(l => l.Scope == ShareLinkScope.Anyone && !l.IsRevoked && (l.ExpiresAt == null || l.ExpiresAt > now))
            .Join(db.Securables.Where(s => s.SpaceId == site.SpaceId), l => l.ResourceId, s => s.Id, (l, s) => l.Id).CountAsync(ct);
        return new SiteAccessListDto(site.Id, title, list, unique, anyone, list.Count(e => e.IsGuest));
    }

    public async Task<SiteAccessListDto> Handle(GetSiteAccessListQuery q, CancellationToken ct)
    {
        var (site, title) = await ReviewableAsync(q.SiteId, ct);
        return await AccessListAsync(site, title, ct);
    }

    public async Task<int> Handle(StartAccessReviewsCommand cmd, CancellationToken ct)
    {
        await sites.DemandAdminAsync(ct);
        if (cmd.SiteIds.Count is 0 or > 500) throw new AppException("Chọn từ 1 đến 500 site.");
        var days = Math.Clamp(cmd.DueDays, 1, 90);
        var uid = me.RequireUserId();
        var now = Now;
        var targets = await db.Sites.Where(s => cmd.SiteIds.Contains(s.Id) && s.DeletedAt == null).ToListAsync(ct);
        var titles = await SpaceNames.OfAsync(db, targets.Select(t => t.SpaceId), ct);
        var open = await db.SiteAccessReviews.Where(r => cmd.SiteIds.Contains(r.SiteId) && r.Status == AccessReviewStatus.Pending).Select(r => r.SiteId).ToListAsync(ct);
        var count = 0;
        foreach (var site in targets.Where(s => !open.Contains(s.Id)))
        {
            var title = titles.GetValueOrDefault(site.SpaceId, site.UrlAlias);
            var list = await AccessListAsync(site, title, ct);
            var review = new SiteAccessReview
            {
                SiteId = site.Id, RequestedBy = uid, DueAt = now.AddDays(days), Status = AccessReviewStatus.Pending,
                Snapshot = System.Text.Json.JsonSerializer.Serialize(list.Entries, SiteJson.Options), Entries = list.Entries.Count,
            };
            db.SiteAccessReviews.Add(review);
            await db.SaveChangesAsync(ct);
            var owners = await db.WorkspaceMembers.Where(m => m.WorkspaceId == site.SpaceId && SiteOwners.Roles.Contains(m.MemberRole) && m.User!.IsActive).Select(m => m.UserId).ToListAsync(ct);
            foreach (var o in owners)
                await notifier.NotifyUserAsync(o, "site_access_review", $"Rà soát quyền truy cập site \"{title}\"",
                    $"{list.Entries.Count} mục quyền, {list.GuestCount} khách, {list.ItemsWithUniquePermissions} mục có quyền riêng, {list.OpenAnyoneLinks} liên kết \"Bất kỳ ai\". Hạn {review.DueAt.AddHours(7):dd/MM/yyyy}.",
                    $"/sites/{site.UrlAlias}/settings?tab=access-review", ct);
            await audit.LogAsync(new AuditEntry(AuditAction.ConfigChange, ResourceType.Site, site.Id, title, site.SpaceId, new { action = "access_review_started", review = review.Id, days }), ct);
            count++;
        }
        return count;
    }

    public async Task<IReadOnlyList<AccessReviewDto>> Handle(ListAccessReviewsQuery q, CancellationToken ct)
    {
        var uid = me.RequireUserId();
        var reviews = db.SiteAccessReviews.AsNoTracking();
        if (q.SiteId is { } siteId)
        {
            await ReviewableAsync(siteId, ct);
            reviews = reviews.Where(r => r.SiteId == siteId);
        }
        else if (q.MineOnly)
        {
            var mine = db.WorkspaceMembers.Where(m => m.UserId == uid && SiteOwners.Roles.Contains(m.MemberRole)).Select(m => m.WorkspaceId);
            reviews = reviews.Where(r => db.Sites.Any(s => s.Id == r.SiteId && mine.Contains(s.SpaceId)));
        }
        else await sites.DemandAdminAsync(ct);
        var rows = await reviews.OrderByDescending(r => r.CreatedAt).Take(500)
            .Join(db.Sites, r => r.SiteId, s => s.Id, (r, s) => new { r, s.SpaceId, s.UrlAlias })
            .Join(db.Workspaces, x => x.SpaceId, w => w.Id, (x, w) => new { x.r, Title = w.Name, x.UrlAlias }).ToListAsync(ct);
        var people = rows.SelectMany(x => new[] { x.r.RequestedBy, x.r.DecidedBy }).Where(x => x.HasValue).Select(x => x!.Value).Distinct().ToList();
        var names = await db.Users.AsNoTracking().Where(u => people.Contains(u.Id)).ToDictionaryAsync(u => u.Id, u => u.FullName, ct);
        return rows.Select(x => new AccessReviewDto(x.r.Id, x.r.SiteId, x.Title, x.UrlAlias, x.r.Status, x.r.CreatedAt, x.r.DueAt,
            x.r.RequestedBy is { } a ? names.GetValueOrDefault(a) : null, x.r.DecidedBy is { } d ? names.GetValueOrDefault(d) : null, x.r.DecidedAt, x.r.Note, x.r.Entries)).ToList();
    }

    public async Task<Unit> Handle(CompleteAccessReviewCommand cmd, CancellationToken ct)
    {
        var review = await db.SiteAccessReviews.FirstOrDefaultAsync(r => r.Id == cmd.ReviewId, ct) ?? throw new NotFoundException("Không tìm thấy đợt rà soát.");
        var (site, title) = await ReviewableAsync(review.SiteId, ct);
        if (review.Status != AccessReviewStatus.Pending) throw new ConflictException("Đợt rà soát đã kết thúc.");
        review.Status = AccessReviewStatus.Confirmed;
        review.DecidedBy = me.RequireUserId();
        review.DecidedAt = Now;
        review.Note = string.IsNullOrWhiteSpace(cmd.Note) ? null : cmd.Note.Trim()[..Math.Min(1000, cmd.Note.Trim().Length)];
        await db.SaveChangesAsync(ct);
        await audit.LogAsync(new AuditEntry(AuditAction.ConfigChange, ResourceType.Site, site.Id, title, site.SpaceId, new { action = "access_review_confirmed", review = review.Id }), ct);
        return Unit.Value;
    }
}

/// <summary>
/// Lifecycle policies (spec 7.2), run daily by the Worker after last-activity dates are refreshed: ownerless sites are reported to the site
/// administrators (with a suggested replacement), inactive sites to their owners, then made read-only when the policy says so; overdue access
/// reviews expire and are reported.
/// </summary>
public sealed class SiteLifecycle(IAppDbContext db, ISettingsService settings, IUserNotifier notifier, IAuditLogger audit, TimeProvider clock)
{
    public sealed record Result(int Ownerless, int InactiveNotified, int MadeReadOnly, int ReviewsExpired);

    public async Task<Result> RunAsync(CancellationToken ct)
    {
        var now = clock.GetUtcNow().UtcDateTime;
        var renotify = now.AddDays(-30);
        var ownerless = await db.Sites.Where(s => s.DeletedAt == null && s.PersonalOwnerId == null && (s.OwnerlessNotifiedAt == null || s.OwnerlessNotifiedAt < renotify)
                && !db.WorkspaceMembers.Any(m => m.WorkspaceId == s.SpaceId && SiteOwners.Roles.Contains(m.MemberRole) && m.User!.IsActive))
            .OrderBy(s => s.Id).Take(500).ToListAsync(ct);
        var names = await SpaceNames.OfAsync(db, ownerless.Select(s => s.SpaceId), ct);
        foreach (var s in ownerless)
        {
            await notifier.NotifyPermissionAsync(Perm.SiteAdmin, "site_ownerless", $"Site \"{names.GetValueOrDefault(s.SpaceId, s.UrlAlias)}\" không còn chủ sở hữu",
                "Chủ sở hữu đã nghỉ hoặc bị gỡ. Mở trung tâm quản trị site để chọn người thay.", "/sites/admin/sites?status=ownerless", ct);
            s.OwnerlessNotifiedAt = now;
        }
        var months = await settings.GetAsync(SettingKeys.SitesInactiveMonths, 6, ct);
        var action = await settings.GetAsync(SettingKeys.SitesInactiveAction, "notify", ct);
        int notified = 0, readOnly = 0;
        if (months > 0)
        {
            var before = now.AddMonths(-months);
            // Only those with something to do: sites already told about would otherwise take every place in the list.
            var archives = action == "read_only";
            var inactive = await db.Sites.Where(s => s.DeletedAt == null && s.PersonalOwnerId == null && !s.IsHomeSite && s.LockState == SiteLockState.None && (s.LastActivityAt ?? s.CreatedAt) < before
                    && (s.InactiveNotifiedAt == null || s.InactiveNotifiedAt < (s.LastActivityAt ?? s.CreatedAt) || (archives && s.InactiveNotifiedAt < renotify)))
                .OrderBy(s => s.LastActivityAt ?? s.CreatedAt).ThenBy(s => s.Id).Take(500).ToListAsync(ct);
            var inactiveNames = await SpaceNames.OfAsync(db, inactive.Select(s => s.SpaceId), ct);
            foreach (var s in inactive)
            {
                var title = inactiveNames.GetValueOrDefault(s.SpaceId, s.UrlAlias);
                if (s.InactiveNotifiedAt is { } at && at >= (s.LastActivityAt ?? s.CreatedAt))
                {
                    // Already told and still nothing for 30 days: read-only when the policy archives.
                    if (action == "read_only" && at < renotify)
                    {
                        s.LockState = SiteLockState.ReadOnly;
                        readOnly++;
                        await audit.LogAsync(new AuditEntry(AuditAction.ConfigChange, ResourceType.Site, s.Id, title, s.SpaceId, new { action = "inactive_read_only", months }), ct);
                    }
                    continue;
                }
                var owners = await db.WorkspaceMembers.Where(m => m.WorkspaceId == s.SpaceId && SiteOwners.Roles.Contains(m.MemberRole) && m.User!.IsActive).Select(m => m.UserId).ToListAsync(ct);
                foreach (var o in owners)
                    await notifier.NotifyUserAsync(o, "site_inactive", $"Site \"{title}\" không hoạt động {months} tháng",
                        action == "read_only" ? "Nếu vẫn không có hoạt động trong 30 ngày, site sẽ chuyển sang chỉ đọc. Mở site để giữ hoạt động." : "Hãy xem site còn cần không; có thể xoá hoặc lưu trữ.",
                        $"/sites/{s.UrlAlias}", ct);
                s.InactiveNotifiedAt = now;
                notified++;
            }
        }
        var overdue = await db.SiteAccessReviews.Where(r => r.Status == AccessReviewStatus.Pending && r.DueAt < now).OrderBy(r => r.DueAt).Take(500).ToListAsync(ct);
        foreach (var r in overdue) r.Status = AccessReviewStatus.Expired;
        if (overdue.Count > 0)
            await notifier.NotifyPermissionAsync(Perm.SiteAdmin, "site_access_review_expired", $"{overdue.Count} đợt rà soát quyền site quá hạn chưa xác nhận", null, "/sites/admin/sites?tab=reviews", ct);
        await db.SaveChangesAsync(ct);
        return new Result(ownerless.Count, notified, readOnly, overdue.Count);
    }
}

/// <summary>A site's title is its Space's name.</summary>
public static class SpaceNames
{
    public static async Task<Dictionary<Guid, string>> OfAsync(IAppDbContext db, IEnumerable<Guid> spaceIds, CancellationToken ct)
    {
        var ids = spaceIds.Distinct().ToList();
        return await db.Workspaces.AsNoTracking().Where(w => ids.Contains(w.Id)).ToDictionaryAsync(w => w.Id, w => w.Name, ct);
    }
}

