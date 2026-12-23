using BlueDrive.Application.Abstractions;
using BlueDrive.Application.Features.Access;
using BlueDrive.Domain.Entities;
using BlueDrive.Domain.Enums;
using BlueDrive.Domain.Permissions;
using Microsoft.EntityFrameworkCore;

namespace BlueDrive.Application.Features.CloudImport;

/// <summary>
/// Gives people and groups in BlueDrive the access they had at the source, for one source of a run. Only what an item has beyond its parent is
/// granted; an item that does not take over its parent's access stops inheriting. Each item once: what is changed in BlueDrive afterwards
/// stays, and a later run only adds the people who were missing before. Access never gets wider: links, and access for a whole company, are
/// counted and not moved.
/// </summary>
internal sealed class CloudSharingMover(IAppDbContext db, AclEditor acl, ICloudReader reader, Func<string, CancellationToken, Task<User?>> person, IReadOnlyDictionary<string, string> moved,
    Guid actor, string provider, bool dry, DateTime now)
{
    /// <summary>Who has what on a folder, for the items below it.</summary>
    public sealed class Access : Dictionary<(PrincipalKind Kind, Guid Id), CloudRole>
    {
        public Access() { }
        public Access(Access from) : base(from) { }
    }

    private readonly Dictionary<string, (PrincipalKind Kind, Guid Id)?> _principals = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, int> _missing = new(StringComparer.OrdinalIgnoreCase);
    private int _links;
    private string? _refused;

    /// <summary>What the administrator should know once the source is done.</summary>
    public IEnumerable<string> Problems()
    {
        if (_refused is not null) yield return $"Không đọc được quyền chia sẻ: {_refused}";
        foreach (var (who, items) in _missing.OrderByDescending(m => m.Value).ThenBy(m => m.Key)) yield return $"Không có {who} trong BlueDrive: {items} mục chưa chia sẻ được với họ.";
        if (_links > 0) yield return $"{_links} mục có liên kết chia sẻ hoặc mở cho cả công ty: phần đó không được chuyển.";
    }

    /// <param name="node">The folder or file in BlueDrive; null in a dry run.</param>
    /// <param name="owner">Whose Drive it is in; null for a Space.</param>
    /// <param name="above">Access of the parent folder.</param>
    /// <returns>Access of this item, for what is below it.</returns>
    public async Task<Access> ApplyAsync(CloudDrive drive, CloudEntry e, Guid? node, Guid? owner, Access above, CloudMigrationItem? row, CloudRunStats stats, CancellationToken ct)
    {
        if (e.Sharing is null && !e.AskSharing) return above;
        if (_refused is not null) return await UnreadAsync();
        var before = row?.Unshared;
        if (before == "" && !e.IsFolder) return above;
        CloudSharing sharing;
        try
        {
            sharing = e.AskSharing ? await reader.SharingAsync(drive, e, ct) : e.Sharing!;
        }
        catch (CloudStorageException x) when (x.Status is 401 or 403)
        {
            // The application may not read sharing: the files still move, and the next run tries again.
            _refused = x.Message;
            return await UnreadAsync();
        }

        // A folder known to keep others out does so here too, even when it cannot be read who may come in.
        async Task<Access> UnreadAsync()
        {
            if (e.Sharing is not { Alone: true }) return above;
            if (!dry && node is { } closed) await acl.BreakInheritanceAsync(closed, copy: false, actor, ct);
            return new Access();
        }

        var grants = new Dictionary<(PrincipalKind Kind, Guid Id), (CloudGrant Grant, string Who)>();
        var missing = new List<string>();
        foreach (var g in sharing.Grants)
        {
            if (g.Expires <= now) continue;
            var who = g.Email.Length > 0 && !g.Group ? g.Email : g.Name.Length > 0 ? g.Name : g.Email;
            if (await PrincipalAsync(g, ct) is not { } principal)
            {
                missing.Add(who);
                continue;
            }
            if (principal.Id == owner) continue;
            if (!sharing.Alone && above.TryGetValue(principal, out var has) && has >= g.Role) continue;
            if (!grants.TryGetValue(principal, out var other) || other.Grant.Role < g.Role) grants[principal] = (g, who);
        }
        var access = sharing.Alone ? new Access() : new Access(above);
        // What expires is granted item by item, so that nothing below counts on it.
        foreach (var (principal, (g, _)) in grants)
            if (g.Expires is null) access[principal] = g.Role;
        if (before == "") return access;

        missing = [.. missing.Distinct(StringComparer.OrdinalIgnoreCase)];
        foreach (var who in missing) _missing[who] = _missing.GetValueOrDefault(who) + 1;
        if (sharing.Links) _links++;
        var retry = before?.Split('\n').ToHashSet(StringComparer.OrdinalIgnoreCase);
        var give = grants.Where(g => retry is null || retry.Contains(g.Value.Who)).ToList();
        if (give.Count > 0 || sharing.Alone && retry is null) stats.Shared++;
        if (dry || node is not { } id || row is null) return access;
        if (sharing.Alone && retry is null) await acl.BreakInheritanceAsync(id, copy: false, actor, ct);
        foreach (var (principal, (g, _)) in give)
            await acl.GrantAsync(id, principal.Kind, principal.Id, LevelOf(g.Role), g.Expires, actor, ct, $"Chuyển từ {provider}");
        row.Unshared = string.Join('\n', missing);
        db.CloudMigrationItems.Update(row);
        await db.SaveChangesAsync(ct);
        return access;
    }

    private static Guid LevelOf(CloudRole role) => role switch
    {
        CloudRole.Edit => SystemLevels.Editor, CloudRole.Comment => SystemLevels.Commenter, CloudRole.View => SystemLevels.Viewer, _ => SystemLevels.ViewOnly,
    };

    /// <summary>A person by address (the new one when the migration maps it), a group by its name.</summary>
    private async Task<(PrincipalKind Kind, Guid Id)?> PrincipalAsync(CloudGrant g, CancellationToken ct)
    {
        var name = (g.Group ? g.Name : g.Email).Trim().ToLowerInvariant();
        if (name.Length == 0) return null;
        var key = $"{(g.Group ? "g" : "u")}:{name}";
        if (_principals.TryGetValue(key, out var known)) return known;
        (PrincipalKind, Guid)? found = null;
        if (g.Group)
        {
            var ids = await db.UserGroups.AsNoTracking().Where(x => x.Name.ToLower() == name).Select(x => x.Id).Take(2).ToListAsync(ct);
            // Two groups of that name: neither, rather than the wrong one.
            if (ids.Count == 1) found = (PrincipalKind.Group, ids[0]);
        }
        else if (await person(moved.GetValueOrDefault(name, name), ct) is { } user) found = (PrincipalKind.User, user.Id);
        return _principals[key] = found;
    }
}
