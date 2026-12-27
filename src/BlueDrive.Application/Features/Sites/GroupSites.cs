using BlueDrive.Application.Abstractions;
using BlueDrive.Application.Common;
using BlueDrive.Application.Settings;
using BlueDrive.Domain.Entities;
using BlueDrive.Domain.Enums;
using Microsoft.EntityFrameworkCore;

namespace BlueDrive.Application.Features.Sites;

/// <summary>
/// The site of a BlueID collaboration group (contract 1.84, 8.7 "Nhóm cộng tác"; like the site of a Microsoft 365 group). BlueID decides who
/// is in it, who owns it and whether it exists: here those three are read-only.
/// </summary>
public static class GroupSites
{
    /// <summary>
    /// The memberships that count: not those of a group deleted at BlueID and still restorable there, nor a guest's in a group whose content
    /// the organisation shows no guest. Those rows are kept, to count again later.
    /// </summary>
    public static IQueryable<UserGroupMember> CountingMembers(this IAppDbContext db) =>
        db.UserGroupMembers.Where(m => m.Group!.RemovedAt == null && (!m.Group.GuestsBlocked || !m.User!.IsGuest));

    public static Task<bool> IsManagedAsync(IAppDbContext db, Guid spaceId, CancellationToken ct) =>
        db.Sites.AnyAsync(s => s.SpaceId == spaceId && s.GroupId != null, ct);

    /// <summary>Refuses a change of owners, of the group's own membership, or a deletion: the group decides them.</summary>
    public static async Task DemandNotManagedAsync(IAppDbContext db, Guid spaceId, CancellationToken ct)
    {
        if (await IsManagedAsync(db, spaceId, ct))
            throw new ConflictException("Site này đi theo một nhóm cộng tác: chủ sở hữu, thành viên của nhóm và việc xoá được thay đổi ở nhóm trong BlueID.");
    }

    /// <summary>Spaces of groups that take no guests at BlueID: nobody from outside is invited to them.</summary>
    public static IQueryable<Guid> WithoutGuests(IAppDbContext db) =>
        db.Sites.Where(s => db.UserGroups.Any(g => g.Id == s.GroupId && !g.AllowGuests)).Select(s => s.SpaceId);

    public static async Task DemandGuestsAsync(IAppDbContext db, Guid spaceId, CancellationToken ct)
    {
        if (await WithoutGuests(db).ContainsAsync(spaceId, ct))
            throw new ConflictException("Nhóm cộng tác của site này không nhận khách. Hãy cho phép khách ở nhóm trong BlueID trước.");
    }

    /// <summary>A site in the trash because its group was deleted comes back with the group, not on its own.</summary>
    public static async Task DemandGroupLivesAsync(IAppDbContext db, Guid spaceId, CancellationToken ct)
    {
        if (await db.Sites.AnyAsync(s => s.SpaceId == spaceId && s.GroupId != null && db.UserGroups.Any(g => g.Id == s.GroupId && g.RemovedAt != null), ct))
            throw new ConflictException("Nhóm cộng tác của site này đã bị xoá: hãy khôi phục nhóm trong BlueID, site sẽ trở lại cùng nhóm.");
    }
}

/// <summary>Makes the site of a collaboration group, once, and keeps its owners the group's owners.</summary>
public sealed class GroupSiteKeeper(IAppDbContext db, SiteProvisioner provisioner, ISettingsService settings, IAuditLogger audit, TimeProvider clock)
{
    /// <summary>Groups without a site yet, or changed since their owners were last read.</summary>
    public Task<List<Guid>> DueAsync(CancellationToken ct) =>
        db.UserGroups.AsNoTracking().Where(g => g.Collaboration && g.RemovedAt == null && g.OwnersReadAt == null).OrderBy(g => g.CreatedAt).Select(g => g.Id).ToListAsync(ct);

    /// <param name="ownerIds">The group's owners at BlueID. A site needs one who is an active internal person here: until then it waits.</param>
    public async Task ApplyAsync(Guid groupId, IReadOnlyList<Guid> ownerIds, CancellationToken ct)
    {
        var group = await db.UserGroups.FirstOrDefaultAsync(g => g.Id == groupId, ct);
        if (group is not { Collaboration: true, RemovedAt: null }) return;
        var known = await db.Users.Where(u => ownerIds.Contains(u.Id) && u.IsActive && !u.IsGuest).Select(u => u.Id).ToListAsync(ct);
        var owners = ownerIds.Where(known.Contains).Distinct().ToList();
        var site = await db.Sites.FirstOrDefaultAsync(s => s.GroupId == groupId, ct);
        // A group left without owners keeps its last ones (somebody must manage the site); it is read again next time.
        if (owners.Count == 0) return;
        if (site is null) await CreateAsync(group, owners, ct);
        else await SetOwnersAsync(site, owners, ct);
        group.OwnersReadAt = clock.GetUtcNow().UtcDateTime;
        await db.SaveChangesAsync(ct);
    }

    private async Task CreateAsync(UserGroup group, List<Guid> owners, CancellationToken ct)
    {
        var title = Identity.BlueIdDirectory.TitleOf(group);
        var alias = await provisioner.FreeAliasAsync(SiteAliases.Suggest(title), ct);
        var zone = await settings.GetAsync(SettingKeys.SitesDefaultTimeZone, "UTC", ct);
        var language = await settings.GetAsync("bluesite.default_language", "vi", ct) is { } l && SiteLanguages.Supported.Contains(l) ? l : "vi";
        var site = await provisioner.CreateAsync(new SiteProvisioner.Input(SiteType.Team, title, alias, group.Description,
            group.OpenToOrganization ? SitePrivacy.Public : SitePrivacy.Private, null, language, zone, null, owners[0], owners, [], null), ct);
        site.GroupId = group.Id;
        var space = await db.Workspaces.FirstAsync(w => w.Id == site.SpaceId, ct);
        if (!group.AllowGuests) space.ExternalSharing = ExternalSharing.Off;
        db.WorkspaceGroupMembers.Add(new WorkspaceGroupMember
        {
            WorkspaceId = site.SpaceId, PrincipalKind = PrincipalKind.Group, PrincipalId = group.Id, MemberRole = WorkspaceMemberRole.Editor,
            AddedAt = clock.GetUtcNow().UtcDateTime,
        });
        await db.SaveChangesAsync(ct);
        await audit.LogAsync(new AuditEntry(AuditAction.Create, ResourceType.Site, site.Id, title, site.SpaceId, new { site.UrlAlias, groupId = group.Id, owners }), ct);
    }

    private async Task SetOwnersAsync(Site site, List<Guid> owners, CancellationToken ct)
    {
        var space = await db.Workspaces.Include(w => w.Members).FirstAsync(w => w.Id == site.SpaceId, ct);
        var primary = owners.Contains(space.OwnerId) ? space.OwnerId : owners[0];
        var before = space.Members.Where(m => SiteOwners.Roles.Contains(m.MemberRole)).Select(m => m.UserId).ToHashSet();
        if (before.SetEquals(owners) && space.OwnerId == primary) return;
        // A former owner still in the group keeps editing as one of its members.
        foreach (var m in space.Members.Where(m => SiteOwners.Roles.Contains(m.MemberRole) && !owners.Contains(m.UserId)).ToList()) db.WorkspaceMembers.Remove(m);
        foreach (var id in owners)
        {
            var role = id == primary ? WorkspaceMemberRole.Owner : WorkspaceMemberRole.Manager;
            if (space.Members.FirstOrDefault(m => m.UserId == id) is { } m) m.MemberRole = role;
            else space.Members.Add(new WorkspaceMember { WorkspaceId = space.Id, UserId = id, MemberRole = role, AddedAt = clock.GetUtcNow().UtcDateTime });
        }
        space.OwnerId = primary;
        site.OwnerlessNotifiedAt = null;
        await db.SaveChangesAsync(ct);
        await audit.LogAsync(new AuditEntry(AuditAction.PermissionChange, ResourceType.Site, site.Id, space.Name, site.SpaceId, new { action = "group_owners", primary, owners }), ct);
    }
}
