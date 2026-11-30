using BlueDrive.Application.Abstractions;
using BlueDrive.Application.Features.Workspaces;
using BlueDrive.Application.Security;
using BlueDrive.Application.Settings;
using BlueDrive.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;

namespace BlueDrive.Application.Features.Identity;

/// <summary>What a BlueID token says about its person (contract 1.18 section 5.3). Codes are opaque strings, compared whole.</summary>
public sealed record BlueIdIdentity(
    Guid Sub, string TenantId, string? Name, string? Upn, string? Email, bool Guest, IReadOnlyList<string> Roles, IReadOnlyList<string> Licenses)
{
    /// <summary>BlueID app roles of the BlueDrive / BlueSite resource (contract 3.1).</summary>
    public const string DriveAdminRole = "Drive.Admin", SiteAdminRole = "Site.Admin";
    public const string DriveLicense = "drive.standard", SiteLicense = "site.standard";

    public bool MayUseProduct => Licenses.Contains(DriveLicense, StringComparer.Ordinal) || Licenses.Contains(SiteLicense, StringComparer.Ordinal);
}

/// <summary>
/// The local copy of BlueID people (docs/chuyen-sang-blueid.md 3.5): a <see cref="User"/> keyed by the BlueID <c>sub</c>, refreshed from
/// the person's tokens (later also from events and the directory delta). BlueDrive's own model (roles and permissions, the permission
/// tree, personal drives) keeps working on these rows unchanged.
/// <list type="bullet">
/// <item>A new person gets the base role (members: "Chỉnh sửa"; guests, <c>acct = guest</c>: "Khách bên ngoài"); roles given in BlueDrive later stay.</item>
/// <item>The BlueID app roles decide the administrator roles: <c>Drive.Admin</c> → "Quản trị hệ thống", <c>Site.Admin</c> → "Quản trị site" (added and taken away).</item>
/// <item>A person licensed for BlueDrive (<c>drive.standard</c>) has a personal drive.</item>
/// </list>
/// </summary>
public sealed class BlueIdUsers(IAppDbContext db, ISettingsService settings, ISensitiveDataProtector pii, IPermissionService perms, IMemoryCache cache)
{
    public async Task SyncAsync(BlueIdIdentity who, CancellationToken ct)
    {
        // The same token content seen a minute ago changes nothing: no write on every request (only a marker is cached, never the row).
        var key = ("blueid-user", who.Sub, Fingerprint(who));
        if (cache.TryGetValue(key, out _)) return;

        var user = await db.Users.Include(u => u.UserRoles).FirstOrDefaultAsync(u => u.Id == who.Sub, ct);
        var isNew = user is null;
        if (user is null)
        {
            user = new User { Id = who.Sub, IsActive = true, IsGuest = who.Guest };
            db.Users.Add(user);
        }

        var upn = (who.Upn ?? who.Email ?? who.Sub.ToString()).Trim().ToLowerInvariant();
        if (user.Username != upn && !await db.Users.AnyAsync(u => u.Username == upn && u.Id != who.Sub, ct)) user.Username = upn;
        if (string.IsNullOrEmpty(user.Username)) user.Username = who.Sub.ToString();
        user.FullName = string.IsNullOrWhiteSpace(who.Name) ? upn : who.Name.Trim();
        var emailHash = pii.Hash(who.Email);
        if (user.EmailHash != emailHash)
        {
            user.Email = pii.Protect(who.Email);
            user.EmailHash = emailHash;
        }
        user.IsGuest = who.Guest;
        var licenses = who.Licenses.Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToList();
        if (!user.Licenses.SequenceEqual(licenses)) user.Licenses = licenses;

        var roles = await db.Roles.AsNoTracking().Where(r => r.IsSystem).ToDictionaryAsync(r => r.Code, r => r.Id, ct);
        var changedRoles = false;
        if (isNew && roles.TryGetValue(who.Guest ? Perm.Roles.Guest : Perm.Roles.Editor, out var baseRole))
            changedRoles |= Grant(user, baseRole, true);
        if (roles.TryGetValue(Perm.Roles.Admin, out var admin)) changedRoles |= Grant(user, admin, who.Roles.Contains(BlueIdIdentity.DriveAdminRole, StringComparer.Ordinal));
        if (roles.TryGetValue(Perm.Roles.SiteAdmin, out var siteAdmin)) changedRoles |= Grant(user, siteAdmin, who.Roles.Contains(BlueIdIdentity.SiteAdminRole, StringComparer.Ordinal));

        if (licenses.Contains(BlueIdIdentity.DriveLicense, StringComparer.Ordinal))
        {
            var ws = await WorkspaceProvisioning.EnsurePersonalWorkspaceAsync(db, settings, user, ct);
            ws.Name = $"Tài liệu của {user.FullName}";
        }
        await db.SaveChangesAsync(ct);
        if (changedRoles) perms.Invalidate(user.Id);
        cache.Set(key, true, TimeSpan.FromMinutes(1));
    }

    private static bool Grant(User user, Guid roleId, bool granted)
    {
        var has = user.UserRoles.FirstOrDefault(r => r.RoleId == roleId);
        if (granted && has is null)
        {
            user.UserRoles.Add(new UserRole { UserId = user.Id, RoleId = roleId });
            return true;
        }
        if (!granted && has is not null)
        {
            user.UserRoles.Remove(has);
            return true;
        }
        return false;
    }

    private static string Fingerprint(BlueIdIdentity w) =>
        string.Join('\u001f', w.TenantId, w.Name, w.Upn, w.Email, w.Guest, string.Join(',', w.Roles.Order(StringComparer.Ordinal)), string.Join(',', w.Licenses.Order(StringComparer.Ordinal)));
}

/// <summary>
/// Licences from BlueID (docs/chuyen-sang-blueid.md 3.1): a person is licensed for a product when their kept licences hold a SKU of it
/// (<c>site</c> → <c>site.standard</c>, <c>site.premium</c>…). Replaces <c>SettingsProductEntitlements</c> once BlueID signs people in.
/// </summary>
public sealed class LicenseEntitlements(IAppDbContext db) : IProductEntitlements
{
    public async Task<bool> HasAsync(string product, Guid userId, CancellationToken ct = default)
    {
        var licenses = await db.Users.AsNoTracking().Where(u => u.Id == userId && u.IsActive).Select(u => u.Licenses).FirstOrDefaultAsync(ct);
        return licenses is not null && licenses.Any(l => l.StartsWith(product + ".", StringComparison.Ordinal));
    }
}
