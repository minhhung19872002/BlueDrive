using BlueDrive.Application.Abstractions;
using BlueDrive.Application.Features.Access;
using BlueDrive.Domain.Entities;
using BlueDrive.Domain.Enums;
using Microsoft.EntityFrameworkCore;

namespace BlueDrive.Application.Features.Identity;

/// <summary>An organisational unit of the BlueID directory (contract 8.4 <c>/orgUnits</c>, event <c>org_unit.*</c>).</summary>
public sealed record DirectoryUnit(Guid Id, Guid? ParentId, string Name);

/// <summary>A group of the BlueID directory (contract 8.3). Only security groups carry permissions in BlueDrive.</summary>
/// <param name="AllowGuests">Collaboration groups; null = not said (an event's payload may leave it out).</param>
/// <param name="Open">Collaboration groups: visibility PUBLIC; null = not said.</param>
/// <param name="GuestAccess">Collaboration groups: guests in it see its content (contract 1.89); null = not said.</param>
public sealed record DirectoryGroup(Guid Id, string Name, string? Description, bool Security, bool Collaboration = false, bool? AllowGuests = null, bool? Open = null, bool? GuestAccess = null)
{
    public bool Kept => Security || Collaboration;
}

/// <summary>A direct member of a group: a person or a nested group (contract 8.4 / <c>membersDelta</c>).</summary>
public sealed record DirectoryMember(bool IsGroup, Guid Id);

/// <summary>Direct members added and removed (a delta round's net result, or one <c>group.membership_changed</c> event).</summary>
public sealed record DirectoryMembers(IReadOnlyList<DirectoryMember> Added, IReadOnlyList<DirectoryMember> Removed);

/// <summary>
/// The BlueID directory kept in BlueDrive (docs/chuyen-sang-blueid.md 3.5, step B3): organisational units → <see cref="Organization"/>,
/// security groups → <see cref="UserGroup"/> with their direct members and nested groups (<see cref="GroupNesting"/>). The BlueID id is the
/// row id, as the <c>sub</c> is for people. The permission engine is unchanged: tracked changes go through the access model interceptor
/// (membership versions bumped), and what it does not see (nesting, moved units) is projected here.
/// Every method is idempotent: a delta round and the events that announced the same change may both arrive.
/// </summary>
public sealed class BlueIdDirectory(IAppDbContext db, PermissionProjection projection, AclEditor acl, IPermissionService perms, IAuditLogger audit, TimeProvider clock)
{
    public async Task ApplyUnitsAsync(IReadOnlyCollection<DirectoryUnit> upserts, IReadOnlyCollection<Guid> removed, bool fullSync, CancellationToken ct)
    {
        var all = await db.Organizations.ToDictionaryAsync(o => o.Id, ct);
        var before = all.Values.Where(o => o.FromBlueId).ToDictionary(o => o.Id, o => (o.Path, o.IsActive));
        foreach (var u in upserts)
        {
            if (!all.TryGetValue(u.Id, out var org))
            {
                org = new Organization { Id = u.Id, Code = CodeOf(u.Id), Type = OrganizationType.PhongBan };
                db.Organizations.Add(org);
                all[u.Id] = org;
            }
            org.FromBlueId = true;
            org.Name = string.IsNullOrWhiteSpace(u.Name) ? org.Name : u.Name.Trim();
            org.ParentId = u.ParentId is { } p && p != u.Id ? p : null;
            org.IsActive = true;
        }
        var live = upserts.Select(u => u.Id).ToHashSet();
        foreach (var org in all.Values.Where(o => o.FromBlueId && (removed.Contains(o.Id) || (fullSync && !live.Contains(o.Id)))))
            org.IsActive = false;

        // Paths from the parents (a parent BlueDrive has not heard of yet, or a loop, puts the unit at the root for now).
        foreach (var org in all.Values.Where(o => o.FromBlueId))
        {
            if (org.ParentId is { } pid && !all.ContainsKey(pid)) org.ParentId = null;
            org.Path = PathOf(org, all);
        }
        await db.SaveChangesAsync(ct);

        var moved = all.Values.Where(o => o.FromBlueId && (!before.TryGetValue(o.Id, out var b) || b.Path != o.Path || b.IsActive != o.IsActive))
            .Select(o => o.Id).ToHashSet();
        if (moved.Count == 0) return;
        // A unit moved: the people in it and below count for other parent units now (the interceptor only sees people whose unit changed).
        var prefixes = all.Values.Where(o => moved.Contains(o.Id)).Select(o => o.Path).ToList();
        var units = all.Values.Where(o => prefixes.Any(p => o.Path.StartsWith(p, StringComparison.Ordinal))).Select(o => o.Id).ToList();
        var people = await db.Users.Where(u => u.OrganizationId != null && units.Contains(u.OrganizationId.Value)).Select(u => u.Id).ToListAsync(ct);
        if (people.Count > 0) await projection.ProjectAsync([], people, ct);
    }

    /// <param name="restorable">Of <paramref name="removed"/>: groups BlueID can still restore. A collaboration group among them (or one missing from
    /// a full round) goes to sleep with its site in the trash instead of being forgotten.</param>
    public async Task ApplyGroupsAsync(IReadOnlyCollection<DirectoryGroup> upserts, IReadOnlyCollection<Guid> removed,
        IReadOnlyDictionary<Guid, DirectoryMembers> members, bool fullSync, CancellationToken ct, IReadOnlyCollection<Guid>? restorable = null)
    {
        var groups = await db.UserGroups.ToDictionaryAsync(g => g.Id, ct);
        var gone = new HashSet<Guid>();
        var changedSites = new HashSet<Guid>();
        var woken = new HashSet<Guid>();
        var guestsChanged = new HashSet<Guid>();
        foreach (var g in upserts.OrderBy(g => g.Collaboration))
        {
            // A distribution group (or a security group turned into one) carries no permissions here.
            if (!g.Kept)
            {
                gone.Add(g.Id);
                continue;
            }
            if (!groups.TryGetValue(g.Id, out var group))
            {
                group = new UserGroup { Id = g.Id, FromBlueId = true };
                db.UserGroups.Add(group);
                groups[g.Id] = group;
            }
            // Policies name security groups (licences, sharing outside): a collaboration group, which anyone may create, never holds such a name.
            if (!g.Collaboration)
                foreach (var other in groups.Values.Where(o => o.Collaboration && string.Equals(o.Name, g.Name.Trim(), StringComparison.OrdinalIgnoreCase)))
                    other.Name = WithId(other.Name, other.Id);
            group.Name = UniqueName(g.Name, g.Id, groups.Values);
            group.Description = g.Description;
            group.Collaboration = g.Collaboration;
            if (!g.Collaboration) continue;
            group.AllowGuests = g.AllowGuests ?? group.AllowGuests;
            group.OpenToOrganization = g.Open ?? group.OpenToOrganization;
            if (g.GuestAccess == group.GuestsBlocked)
            {
                group.GuestsBlocked = !group.GuestsBlocked;
                guestsChanged.Add(g.Id);
            }
            group.OwnersReadAt = null;
            changedSites.Add(g.Id);
            if (group.RemovedAt is null) continue;
            group.RemovedAt = null;
            woken.Add(g.Id);
        }
        var live = upserts.Where(g => g.Kept).Select(g => g.Id).ToHashSet();
        foreach (var id in removed) gone.Add(id);
        if (fullSync) gone.UnionWith(groups.Values.Where(g => g.FromBlueId && !live.Contains(g.Id)).Select(g => g.Id));
        gone.RemoveWhere(id => !groups.TryGetValue(id, out var g) || !g.FromBlueId || live.Contains(id) && !removed.Contains(id));

        var asleep = gone.Where(id => groups[id].Collaboration && (!removed.Contains(id) || restorable?.Contains(id) == true)).ToHashSet();
        gone.ExceptWith(asleep);
        asleep.RemoveWhere(id => groups[id].RemovedAt is not null);
        foreach (var id in asleep) groups[id].RemovedAt = clock.GetUtcNow().UtcDateTime;

        var nesting = await db.GroupNestings.ToListAsync(ct);
        var touchedGroups = new HashSet<Guid>(asleep.Concat(woken).Concat(guestsChanged));
        var peopleIds = await db.Users.Where(u => u.FromBlueId).Select(u => u.Id).ToListAsync(ct);
        var people = peopleIds.ToHashSet();
        var current = await db.UserGroupMembers.Where(m => members.Keys.Contains(m.GroupId)).ToListAsync(ct);
        foreach (var (groupId, change) in members)
        {
            if (!groups.ContainsKey(groupId) || gone.Contains(groupId)) continue;
            var mine = current.Where(m => m.GroupId == groupId).ToList();
            var addedPeople = change.Added.Where(m => !m.IsGroup && people.Contains(m.Id)).Select(m => m.Id).ToHashSet();
            var addedGroups = change.Added.Where(m => m.IsGroup && groups.ContainsKey(m.Id) && !gone.Contains(m.Id)).Select(m => m.Id).ToHashSet();
            // The first round (and a restarted one) lists every member: whoever is not listed is no longer one.
            var removedPeople = fullSync ? mine.Select(m => m.UserId).Where(u => !addedPeople.Contains(u)).ToHashSet()
                : change.Removed.Where(m => !m.IsGroup).Select(m => m.Id).ToHashSet();
            var removedGroups = fullSync ? nesting.Where(n => n.ParentGroupId == groupId).Select(n => n.ChildGroupId).Where(c => !addedGroups.Contains(c)).ToHashSet()
                : change.Removed.Where(m => m.IsGroup).Select(m => m.Id).ToHashSet();

            foreach (var m in mine.Where(m => removedPeople.Contains(m.UserId))) db.UserGroupMembers.Remove(m);
            foreach (var u in addedPeople.Where(u => mine.All(m => m.UserId != u)))
                db.UserGroupMembers.Add(new UserGroupMember { GroupId = groupId, UserId = u, AddedAt = DateTime.UtcNow });
            foreach (var n in nesting.Where(n => n.ParentGroupId == groupId && removedGroups.Contains(n.ChildGroupId)).ToList())
            {
                db.GroupNestings.Remove(n);
                nesting.Remove(n);
                touchedGroups.Add(n.ChildGroupId);
            }
            foreach (var child in addedGroups.Where(c => nesting.All(n => n.ParentGroupId != groupId || n.ChildGroupId != c)))
            {
                // No loops: a group never ends up inside itself.
                if (child == groupId || Descendants(child, nesting).Contains(groupId)) continue;
                var n = new GroupNesting { ParentGroupId = groupId, ChildGroupId = child };
                db.GroupNestings.Add(n);
                nesting.Add(n);
                touchedGroups.Add(child);
            }
        }

        // Gone groups: their grants and shares go with them (as when an administrator deletes a group).
        var goneMembers = new List<Guid>();
        foreach (var id in gone)
        {
            foreach (var n in nesting.Where(n => n.ParentGroupId == id || n.ChildGroupId == id).ToList())
            {
                db.GroupNestings.Remove(n);
                nesting.Remove(n);
                touchedGroups.Add(n.ChildGroupId);
            }
            foreach (var m in await db.UserGroupMembers.Where(m => m.GroupId == id).ToListAsync(ct))
            {
                db.UserGroupMembers.Remove(m);
                goneMembers.Add(m.UserId);
            }
            await db.ResourcePermissions.Where(p => p.PrincipalType == PrincipalType.Group && p.PrincipalId == id).ExecuteDeleteAsync(ct);
            await db.Shares.Where(s => s.SharedWithType == PrincipalType.Group && s.SharedWithId == id).ExecuteDeleteAsync(ct);
            await acl.ForgetPrincipalAsync(id, ct);
            db.WorkspaceGroupMembers.RemoveRange(await db.WorkspaceGroupMembers.Where(m => m.PrincipalId == id).ToListAsync(ct));
            db.UserGroups.Remove(groups[id]);
        }
        await SitesAsync(changedSites, asleep, woken, gone, groups, ct);
        await db.SaveChangesAsync(ct);
        // Functions given through group roles follow membership (the functions cache is per user, not per membership version).
        perms.Invalidate();

        if (touchedGroups.Count == 0) return;
        // Nesting is not watched by the interceptor: the members of the moved groups (and of groups inside them) are projected here.
        var affected = touchedGroups.SelectMany(g => Descendants(g, nesting).Append(g)).ToHashSet();
        var users = await db.UserGroupMembers.Where(m => affected.Contains(m.GroupId)).Select(m => m.UserId).Distinct().ToListAsync(ct);
        users.AddRange(goneMembers);
        if (users.Count > 0) await projection.ProjectAsync([], users.Distinct().ToList(), ct);
    }

    /// <summary>
    /// Whether guests see the content of the collaboration groups they are in (contract 1.89, 8.7): one switch of the organisation, which no
    /// delta round reports. Groups <paramref name="access"/> says nothing about (null) stay as they are.
    /// </summary>
    public async Task ApplyGuestAccessAsync(Func<Guid, bool?> access, CancellationToken ct)
    {
        var changed = (await db.UserGroups.Where(g => g.Collaboration).ToListAsync(ct)).Where(g => access(g.Id) == g.GuestsBlocked).ToList();
        if (changed.Count == 0) return;
        foreach (var g in changed) g.GuestsBlocked = !g.GuestsBlocked;
        await db.SaveChangesAsync(ct);
        perms.Invalidate();
        var ids = changed.Select(g => g.Id).ToList();
        var guests = await db.UserGroupMembers.Where(m => ids.Contains(m.GroupId) && m.User!.IsGuest).Select(m => m.UserId).Distinct().ToListAsync(ct);
        if (guests.Count > 0) await projection.ProjectAsync([], guests, ct);
    }

    /// <summary>
    /// The sites of collaboration groups follow them: name, privacy and guests when those changed at BlueID, into the trash when the group is
    /// deleted (kept as long as any deleted site, longer than BlueID keeps the group) and back out with it.
    /// </summary>
    private async Task SitesAsync(HashSet<Guid> changed, HashSet<Guid> asleep, HashSet<Guid> woken, HashSet<Guid> gone, Dictionary<Guid, UserGroup> groups, CancellationToken ct)
    {
        var ids = changed.Concat(asleep).Concat(gone).Select(id => (Guid?)id).ToList();
        if (ids.Count == 0) return;
        foreach (var site in await db.Sites.Where(s => ids.Contains(s.GroupId)).ToListAsync(ct))
        {
            var (id, space) = (site.GroupId!.Value, await db.Workspaces.FirstAsync(w => w.Id == site.SpaceId, ct));
            var group = groups[id];
            if (asleep.Contains(id) || gone.Contains(id))
            {
                // Gone for good at BlueID: an ordinary site from now on, which an administrator can restore from the trash or purge.
                if (gone.Contains(id)) site.GroupId = null;
                // The organisation's home site and hubs are never deleted from under everyone; the group's members no longer count there.
                if (site.DeletedAt is not null || site.IsHomeSite || site.IsHub) continue;
                var now = clock.GetUtcNow().UtcDateTime;
                (space.Status, space.StatusChangedAt, site.DeletedAt) = (SpaceStatus.Deleted, now, now);
                await audit.LogAsync(new AuditEntry(AuditAction.Delete, ResourceType.Site, site.Id, space.Name, space.Id, new { site.UrlAlias, groupId = id, reason = "group_deleted" }), ct);
                continue;
            }
            if (woken.Contains(id) && site.DeletedAt is not null)
            {
                (space.Status, space.StatusChangedAt, site.DeletedAt) = (SpaceStatus.Active, clock.GetUtcNow().UtcDateTime, null);
                await audit.LogAsync(new AuditEntry(AuditAction.Restore, ResourceType.Site, site.Id, space.Name, space.Id, new { groupId = id, reason = "group_restored" }), ct);
            }
            // Only what changed at BlueID: a stricter sharing level or another title given here stays otherwise.
            var was = db.UserGroups.Entry(group).OriginalValues;
            if (was.GetValue<string>(nameof(UserGroup.Name)) != group.Name) space.Name = TitleOf(group);
            if (was.GetValue<bool>(nameof(UserGroup.AllowGuests)) != group.AllowGuests) space.ExternalSharing = group.AllowGuests ? null : ExternalSharing.Off;
            var privacy = group.OpenToOrganization ? SitePrivacy.Public : SitePrivacy.Private;
            if (was.GetValue<bool>(nameof(UserGroup.OpenToOrganization)) == group.OpenToOrganization || site.Privacy == privacy) continue;
            site.Privacy = privacy;
            await Sites.SitePrivacyRules.ApplyAsync(db, acl, site, null, ct);
        }
    }

    /// <summary>Stable unique code of a BlueID unit (BlueDrive needs one; BlueID units have none).</summary>
    public static string CodeOf(Guid id) => "BID-" + id.ToString("N").ToUpperInvariant();

    private static string PathOf(Organization org, IReadOnlyDictionary<Guid, Organization> all)
    {
        var chain = new List<Guid> { org.Id };
        var seen = new HashSet<Guid> { org.Id };
        var at = org;
        while (at.ParentId is { } pid && all.TryGetValue(pid, out var parent) && seen.Add(pid))
        {
            chain.Add(pid);
            at = parent;
        }
        if (at.ParentId is { } loop && seen.Contains(loop)) org.ParentId = null; // a loop in the data: cut at this unit
        chain.Reverse();
        return "/" + string.Join('/', chain) + "/";
    }

    private static HashSet<Guid> Descendants(Guid group, List<GroupNesting> nesting)
    {
        var found = new HashSet<Guid>();
        var queue = new Queue<Guid>([group]);
        while (queue.TryDequeue(out var g))
            foreach (var c in nesting.Where(n => n.ParentGroupId == g).Select(n => n.ChildGroupId))
                if (found.Add(c)) queue.Enqueue(c);
        return found;
    }

    /// <summary>Group names are unique in BlueDrive, not in BlueID: a second group of the same name gets a short id after it.</summary>
    private static string UniqueName(string name, Guid id, IEnumerable<UserGroup> groups)
    {
        var clean = string.IsNullOrWhiteSpace(name) ? id.ToString() : name.Trim();
        if (clean.Length > 200) clean = clean[..200];
        return groups.Any(g => g.Id != id && string.Equals(g.Name, clean, StringComparison.OrdinalIgnoreCase)) ? WithId(clean, id) : clean;
    }

    private static string WithId(string name, Guid id) => $"{name} ({id.ToString("N")[..8]})";

    /// <summary>The name as BlueID has it: without the short id that keeps two groups of one name apart here.</summary>
    public static string TitleOf(UserGroup group) =>
        group.Name.EndsWith($" ({group.Id.ToString("N")[..8]})", StringComparison.Ordinal) ? group.Name[..^11] : group.Name;
}
