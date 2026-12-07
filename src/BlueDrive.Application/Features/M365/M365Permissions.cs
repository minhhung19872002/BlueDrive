using System.Text.Json;
using BlueDrive.Application.Abstractions;
using BlueDrive.Application.Features.Access;
using BlueDrive.Domain.Enums;
using BlueDrive.Domain.Permissions;
using Microsoft.EntityFrameworkCore;

namespace BlueDrive.Application.Features.M365;

/// <summary>
/// Unique permissions of files and folders (spec 4.5, option <see cref="M365MigrationOptions.Permissions"/>). On SharePoint Graph does not
/// say whether a permission is inherited (<c>inheritedFrom</c> is not returned), so an item whose set of permissions differs from its
/// parent's has its own: inheritance is broken in BlueDrive (keeping the people who manage it) and each person or group is granted the
/// level of its role. Sharing links are not moved (spec 6) but counted. Reading permissions needs the <c>fullcontrol</c> role on the site
/// (decision Q2): without it the run goes on and says so once.
/// </summary>
public sealed class M365Permissions(IAppDbContext db, IM365Graph graph, ISensitiveDataProtector protector, AclEditor acl)
{
    private readonly Dictionary<string, string> _signatures = [];
    private readonly Dictionary<string, Guid?> _people = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, Guid?> _groups = new(StringComparer.OrdinalIgnoreCase);
    private bool _refused;

    public sealed record Grant(PrincipalKind Kind, string Key, string Name, string Email, Guid Level);

    /// <summary>The permissions of an item: its grants and the number of sharing links; null when they cannot be read.</summary>
    private async Task<(List<Grant> Grants, int Links)?> ReadAsync(M365RunContext run, string driveId, string itemId, CancellationToken ct)
    {
        if (_refused) return null;
        var grants = new List<Grant>();
        var links = 0;
        try
        {
            await foreach (var page in graph.PagesAsync(run.Session, $"/drives/{Uri.EscapeDataString(driveId)}/items/{Uri.EscapeDataString(itemId)}/permissions", ct))
                foreach (var p in page.TryGetProperty("value", out var v) && v.ValueKind == JsonValueKind.Array ? v.EnumerateArray() : [])
                {
                    if (p.TryGetProperty("link", out _))
                    {
                        links++;
                        continue;
                    }
                    var level = LevelOf(p);
                    if (level is null || !p.TryGetProperty("grantedToV2", out var to) || to.ValueKind != JsonValueKind.Object) continue;
                    foreach (var (property, kind) in new[] { ("user", PrincipalKind.User), ("siteUser", PrincipalKind.User), ("group", PrincipalKind.Group), ("siteGroup", PrincipalKind.SpaceGroup) })
                        if (to.TryGetProperty(property, out var who) && who.ValueKind == JsonValueKind.Object)
                        {
                            var email = Str(who, "email");
                            var name = Str(who, "displayName");
                            var key = kind == PrincipalKind.User && email.Length > 0 ? email.ToLowerInvariant() : $"{property}:{Str(who, "id")}:{name}";
                            grants.Add(new Grant(kind, key, name, email, level.Value));
                            break;
                        }
                }
        }
        catch (M365GraphException e) when (e.IsForbidden)
        {
            _refused = true;
            return null;
        }
        return (grants, links);
    }

    /// <summary>SharePoint roles → BlueDrive levels: read → Viewer, write → Editor, owner / full control → Owner; others (limited access) ignored.</summary>
    private static Guid? LevelOf(JsonElement permission)
    {
        if (!permission.TryGetProperty("roles", out var roles) || roles.ValueKind != JsonValueKind.Array) return null;
        var rank = roles.EnumerateArray().Select(x => (x.GetString() ?? "").ToLowerInvariant() switch
        {
            "owner" or "sp.full control" or "fullcontrol" => 3,
            "write" or "sp.edit" or "sp.contribute" => 2,
            "read" or "sp.read" => 1,
            _ => 0,
        }).DefaultIfEmpty(0).Max();
        return rank switch { 3 => SystemLevels.Owner, 2 => SystemLevels.Editor, 1 => SystemLevels.Viewer, _ => null };
    }

    private static string Signature((List<Grant> Grants, int Links) p) => string.Join("|", p.Grants.Select(g => $"{g.Kind}:{g.Key}:{g.Level}").Distinct().Order());

    private async Task<string?> SignatureAsync(M365RunContext run, string driveId, string itemId, CancellationToken ct)
    {
        if (_signatures.TryGetValue($"{driveId}/{itemId}", out var known)) return known;
        var read = await ReadAsync(run, driveId, itemId, ct);
        if (read is null) return null;
        return _signatures[$"{driveId}/{itemId}"] = Signature(read.Value);
    }

    /// <summary>
    /// Applies the item's permissions to its BlueDrive node when they differ from its parent's. Returns what to report (nothing when the item
    /// inherits).
    /// </summary>
    public async Task<List<string>> ApplyAsync(M365RunContext run, string driveId, string itemId, string parentId, Guid nodeId, Guid workspaceId, string path, CancellationToken ct)
    {
        var notes = new List<string>();
        if (_refused) return notes;
        var read = await ReadAsync(run, driveId, itemId, ct);
        if (read is null)
        {
            notes.Add("Không đọc được quyền (ứng dụng cần vai trò fullcontrol trên site) — quyền riêng không được chuyển.");
            return notes;
        }
        var signature = Signature(read.Value);
        _signatures[$"{driveId}/{itemId}"] = signature;
        if (read.Value.Links > 0) notes.Add($"{path}: {read.Value.Links} liên kết chia sẻ không được chuyển.");
        var parent = await SignatureAsync(run, driveId, parentId, ct);
        if (parent is null || parent == signature) return notes;

        var granted = new List<string>();
        var missing = new List<string>();
        var entries = new List<(PrincipalKind Kind, Guid Id, Guid Level)>();
        foreach (var g in read.Value.Grants)
        {
            var target = await PrincipalAsync(g, workspaceId, ct);
            if (target is null)
            {
                missing.Add(g.Name.Length > 0 ? g.Name : g.Email);
                continue;
            }
            entries.Add((target.Value.Kind, target.Value.Id, g.Level));
            granted.Add(g.Name.Length > 0 ? g.Name : g.Email);
        }
        if (run.Dry)
        {
            notes.Add($"{path}: sẽ có quyền riêng ({string.Join(", ", granted.Distinct())}).");
        }
        else
        {
            // Only the people who manage the item stay, then SharePoint's own set (SharePoint: "Stop inheriting" + its grants).
            await acl.BreakInheritanceAsync(nodeId, copy: false, run.Actor, ct);
            var present = await db.AclEntries.Where(e => e.ScopeId == nodeId).Select(e => new { e.PrincipalId, e.PermissionLevelId }).ToListAsync(ct);
            foreach (var (kind, id, level) in entries.Distinct())
                if (!present.Any(p => p.PrincipalId == id && p.PermissionLevelId == level))
                    await acl.GrantAsync(nodeId, kind, id, level, null, run.Actor, ct, "Chuyển từ Microsoft 365");
            notes.Add($"{path}: quyền riêng ({string.Join(", ", granted.Distinct())}).");
        }
        if (missing.Count > 0) notes.Add($"{path}: không ghép được {string.Join(", ", missing.Distinct())} — không cấp quyền.");
        return notes;
    }

    /// <summary>
    /// The BlueDrive principal of a SharePoint one: a person by email, an Entra group by name among BlueID groups, the site's Owners /
    /// Members / Visitors groups to the space's groups. Other SharePoint groups are not matched (Graph cannot read their members).
    /// </summary>
    private async Task<(PrincipalKind Kind, Guid Id)?> PrincipalAsync(Grant g, Guid workspaceId, CancellationToken ct)
    {
        switch (g.Kind)
        {
            case PrincipalKind.User:
            {
                if (g.Email.Length == 0) return null;
                var lower = g.Email.ToLowerInvariant();
                if (!_people.TryGetValue(lower, out var id))
                {
                    var hash = protector.Hash(lower);
                    id = await db.Users.AsNoTracking().Where(u => (u.Username.ToLower() == lower || u.EmailHash == hash) && !u.IsApp).Select(u => (Guid?)u.Id).FirstOrDefaultAsync(ct);
                    _people[lower] = id;
                }
                return id is { } u ? (PrincipalKind.User, u) : null;
            }
            case PrincipalKind.Group:
            {
                var name = g.Name.Trim();
                if (!_groups.TryGetValue(name, out var id))
                {
                    var lower = name.ToLowerInvariant();
                    id = await db.UserGroups.AsNoTracking().Where(x => x.Name.ToLower() == lower).Select(x => (Guid?)x.Id).FirstOrDefaultAsync(ct);
                    _groups[name] = id;
                }
                return id is { } gid ? (PrincipalKind.Group, gid) : null;
            }
            case PrincipalKind.SpaceGroup:
            {
                var name = g.Name.Trim();
                SpaceGroupKind? kind = name.EndsWith("Owners", StringComparison.OrdinalIgnoreCase) || name.EndsWith("Chủ sở hữu", StringComparison.OrdinalIgnoreCase) ? SpaceGroupKind.Owners
                    : name.EndsWith("Members", StringComparison.OrdinalIgnoreCase) || name.EndsWith("Thành viên", StringComparison.OrdinalIgnoreCase) ? SpaceGroupKind.Members
                    : name.EndsWith("Visitors", StringComparison.OrdinalIgnoreCase) || name.EndsWith("Khách", StringComparison.OrdinalIgnoreCase) ? SpaceGroupKind.Visitors
                    : null;
                if (kind is null || workspaceId == Guid.Empty) return null;
                var id = PermissionProjection.GroupOf(workspaceId, kind.Value);
                return await db.SpaceGroups.AsNoTracking().AnyAsync(x => x.Id == id, ct) ? (PrincipalKind.SpaceGroup, id) : null;
            }
            default:
                return null;
        }
    }

    private static string Str(JsonElement e, string property) =>
        e.ValueKind == JsonValueKind.Object && e.TryGetProperty(property, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() ?? "" : "";
}
