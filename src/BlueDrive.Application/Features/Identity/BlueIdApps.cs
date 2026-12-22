using BlueDrive.Application.Abstractions;
using BlueDrive.Application.Features.Access;
using BlueDrive.Application.Features.Extensibility;
using BlueDrive.Application.Security;
using BlueDrive.Domain.Entities;
using BlueDrive.Domain.Enums;
using BlueDrive.Domain.Permissions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;

namespace BlueDrive.Application.Features.Identity;

/// <summary>What a BlueID application token says (contract 5.3: <c>idtyp = app</c>, <c>sub</c> = its service principal, <c>roles</c>).</summary>
public sealed record BlueIdApp(Guid Id, string TenantId, string ClientId, IReadOnlyList<string> Roles)
{
    /// <summary>App roles of the BlueDrive + BlueSite resource for tenant applications (contract 1.19 section 3.1, R6).</summary>
    public const string SiteReadAll = "Site.Read.All", SiteReadWriteAll = "Site.ReadWrite.All", ListsReadWriteAll = "Lists.ReadWrite.All";

    public bool Reads => Roles.Any(r => r is SiteReadAll or SiteReadWriteAll or ListsReadWriteAll);
    public bool Writes => Roles.Any(r => r is SiteReadWriteAll or ListsReadWriteAll);

    /// <summary>The public API scopes (<see cref="AppScopes"/>) the roles open.</summary>
    public IReadOnlyList<string> Scopes
    {
        get
        {
            var s = new HashSet<string>(StringComparer.Ordinal);
            if (Reads) s.UnionWith([AppScopes.SitesRead, AppScopes.ListsRead]);
            if (Roles.Contains(SiteReadAll) || Roles.Contains(SiteReadWriteAll)) s.Add(AppScopes.PagesRead);
            if (Writes) s.Add(AppScopes.ListsWrite);
            if (Roles.Contains(SiteReadWriteAll)) s.Add(AppScopes.ListsManage);
            return s.Order(StringComparer.Ordinal).ToList();
        }
    }
}

/// <summary>
/// Applications of the tenant on the BlueSite public API (step B6, decision of 2026-12-01: "cấp qua ACL hệ thống"). An application is an
/// application principal in the local copy (<see cref="User.IsApp"/>, id = its BlueID service principal) holding the role "Ứng dụng — đọc"
/// and/or "Ứng dụng — ghi"; those two roles have a system ACL entry (Chỉ xem / Chỉnh sửa) on the root of every site, so the permission
/// engine is unchanged and administrators see the access in the site's permissions. Sites created later get the entries on the next
/// application call (two small queries per application call; application calls are few).
/// </summary>
public sealed class BlueIdApps(IAppDbContext db, IPermissionService perms, AclEditor acl, IMemoryCache cache)
{
    public const string GrantMessage = "Ứng dụng BlueID (Site.Read.All / Site.ReadWrite.All / Lists.ReadWrite.All)";

    /// <summary>The application principal and its roles, as the token says (no write when nothing changed in the last minute).</summary>
    public async Task SyncAsync(BlueIdApp app, CancellationToken ct)
    {
        var key = ("blueid-app", app.Id, string.Join(',', app.Roles.Order(StringComparer.Ordinal)), app.ClientId);
        if (cache.TryGetValue(key, out _)) return;
        var user = await db.Users.Include(u => u.UserRoles).FirstOrDefaultAsync(u => u.Id == app.Id, ct);
        if (user is null)
        {
            user = new User { Id = app.Id, IsApp = true, IsActive = true };
            db.Users.Add(user);
        }
        user.IsApp = true;
        user.IsActive = true;
        user.Username = Clip("app:" + app.ClientId, 100);
        user.FullName = Clip("Ứng dụng " + app.ClientId, 200);
        var roles = await db.Roles.AsNoTracking().Where(r => r.Code == Perm.Roles.AppReader || r.Code == Perm.Roles.AppWriter)
            .ToDictionaryAsync(r => r.Code, r => r.Id, ct);
        var wanted = new HashSet<Guid>();
        if (app.Reads && roles.TryGetValue(Perm.Roles.AppReader, out var reader)) wanted.Add(reader);
        if (app.Writes && roles.TryGetValue(Perm.Roles.AppWriter, out var writer)) wanted.Add(writer);
        var changed = user.UserRoles.RemoveAll(r => !wanted.Contains(r.RoleId)) > 0;
        foreach (var id in wanted.Where(id => user.UserRoles.All(r => r.RoleId != id)))
        {
            user.UserRoles.Add(new UserRole { UserId = user.Id, RoleId = id });
            changed = true;
        }
        await db.SaveChangesAsync(ct);
        if (changed) perms.Invalidate();
        cache.Set(key, true, TimeSpan.FromMinutes(1));
    }

    /// <summary>Every site root carries the system entries of the two application roles (idempotent).</summary>
    public async Task EnsureSiteAccessAsync(CancellationToken ct)
    {
        var roles = await db.Roles.AsNoTracking().Where(r => r.Code == Perm.Roles.AppReader || r.Code == Perm.Roles.AppWriter)
            .ToDictionaryAsync(r => r.Code, r => r.Id, ct);
        var wanted = new List<(Guid Role, Guid Level)>();
        if (roles.TryGetValue(Perm.Roles.AppReader, out var reader)) wanted.Add((reader, SystemLevels.Viewer));
        if (roles.TryGetValue(Perm.Roles.AppWriter, out var writer)) wanted.Add((writer, SystemLevels.Editor));
        var roleIds = wanted.Select(w => w.Role).ToList();
        var roots = await db.Sites.AsNoTracking().Where(s => s.PersonalOwnerId == null).Select(s => s.SpaceId).Distinct().ToListAsync(ct);
        var have = (await db.AclEntries.AsNoTracking()
                .Where(e => roots.Contains(e.ScopeId) && e.PrincipalKind == PrincipalKind.Role && roleIds.Contains(e.PrincipalId))
                .Select(e => new { e.ScopeId, e.PrincipalId }).ToListAsync(ct))
            .Select(e => (e.ScopeId, e.PrincipalId)).ToHashSet();
        var existing = (await db.Securables.AsNoTracking().Where(n => roots.Contains(n.Id)).Select(n => n.Id).ToListAsync(ct)).ToHashSet();
        foreach (var root in roots.Where(existing.Contains))
            foreach (var (role, level) in wanted.Where(w => !have.Contains((root, w.Role))))
                await acl.GrantAsync(root, PrincipalKind.Role, role, level, null, null, ct, GrantMessage);
    }

    private static string Clip(string s, int max) => s.Length > max ? s[..max] : s;
}
