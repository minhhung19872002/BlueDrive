using BlueDrive.Application.Abstractions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;

namespace BlueDrive.Infrastructure.Security;

/// <summary>
/// Resolves functional (RBAC) permissions of a user from their roles and the roles of the groups they count in (principal_memberships:
/// nested groups included), cached for 5 minutes.
/// </summary>
public sealed class PermissionService(IAppDbContext db, IMemoryCache cache) : IPermissionService
{
    private const string VersionKey = "perm:version";

    public async Task<IReadOnlySet<string>> GetPermissionsAsync(Guid userId, CancellationToken ct = default)
    {
        var version = cache.GetOrCreate(VersionKey, _ => Guid.NewGuid());
        var key = $"perm:{version}:{userId}";
        if (cache.TryGetValue(key, out IReadOnlySet<string>? cached) && cached is not null) return cached;

        var roleIds = db.UserRoles.Where(ur => ur.UserId == userId).Select(ur => ur.RoleId)
            .Union(from m in db.PrincipalMemberships
                   join gr in db.GroupRoles on m.PrincipalId equals gr.GroupId
                   where m.UserId == userId
                   select gr.RoleId);
        var codes = await db.RolePermissions.Where(rp => roleIds.Contains(rp.RoleId)).Select(rp => rp.PermissionCode).Distinct().ToListAsync(ct);
        IReadOnlySet<string> set = codes.ToHashSet(StringComparer.Ordinal);
        // 4–5 minutes, spread: sets cached at the same sign-in wave do not all reload in the same second.
        cache.Set(key, set, TimeSpan.FromMinutes(5) - TimeSpan.FromSeconds(Random.Shared.Next(60)));
        return set;
    }

    public async Task<bool> HasAsync(Guid userId, string permission, CancellationToken ct = default)
        => (await GetPermissionsAsync(userId, ct)).Contains(permission);

    /// <summary>Any role/permission change invalidates every cached set (cheap: bumps a version).</summary>
    public void Invalidate(Guid? userId = null) => cache.Set(VersionKey, Guid.NewGuid());
}
