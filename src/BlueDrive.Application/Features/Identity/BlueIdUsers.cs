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
    Guid Sub, string TenantId, string? Name, string? Upn, string? Email, bool Guest, IReadOnlyList<string> Roles, IReadOnlyList<string> Licenses,
    DateTimeOffset? IssuedAt = null, IReadOnlyList<string>? AdminRoles = null)
{
    /// <summary>BlueID app roles of the BlueDrive / BlueSite resource (contract 3.1).</summary>
    public const string DriveAdminRole = "Drive.Admin", SiteAdminRole = "Site.Admin";
    public const string DriveLicense = "drive.standard", SiteLicense = "site.standard";
    /// <summary>The tenant-wide BlueID administrator role in <c>bid_admin_roles</c> (contract 1.22 section 5.3).</summary>
    public const string GlobalAdminRole = "GLOBAL_ADMIN";
    /// <summary>BlueID's own administrator role for this product, also in <c>bid_admin_roles</c> (contract 1.27 section 3.1): same as <see cref="DriveAdminRole"/>.</summary>
    public const string ProductAdminRole = "DRIVE_ADMIN";

    public bool MayUseProduct => Licenses.Contains(DriveLicense, StringComparer.Ordinal) || Licenses.Contains(SiteLicense, StringComparer.Ordinal);

    /// <summary>A global administrator of the tenant administers every Blue product (BlueAdmin contract 2.3), BlueDrive and BlueSite included.</summary>
    public bool IsGlobalAdmin => AdminRoles?.Contains(GlobalAdminRole, StringComparer.Ordinal) == true;
    public bool IsDriveAdmin => IsGlobalAdmin || Roles.Contains(DriveAdminRole, StringComparer.Ordinal)
        || AdminRoles?.Contains(ProductAdminRole, StringComparer.Ordinal) == true;
    public bool IsSiteAdmin => IsGlobalAdmin || Roles.Contains(SiteAdminRole, StringComparer.Ordinal);
}

/// <summary>A person of the BlueID directory (contract 8.3), as the directory sync needs them.</summary>
public sealed record DirectoryPerson(Guid Sub, string? Upn, string? Name, string? Mail, bool Guest, bool Active, Guid? OrgUnitId, IReadOnlyList<string>? Licenses);

/// <summary>
/// The local copy of BlueID people (docs/chuyen-sang-blueid.md 3.5): a <see cref="User"/> keyed by the BlueID <c>sub</c>, refreshed from
/// the person's tokens (later also from events and the directory delta). BlueDrive's own model (roles and permissions, the permission
/// tree, personal drives) keeps working on these rows unchanged.
/// <list type="bullet">
/// <item>A new person gets the base role (members: "Chỉnh sửa"; guests, <c>acct = guest</c>: "Khách bên ngoài"); roles given in BlueDrive later stay.</item>
/// <item>The BlueID app roles decide the administrator roles: <c>Drive.Admin</c> (or BlueID's <c>DRIVE_ADMIN</c>) → "Quản trị hệ thống", <c>Site.Admin</c> → "Quản trị site" (added and taken away).</item>
/// <item>A person licensed for BlueDrive (<c>drive.standard</c>) has a personal drive.</item>
/// </list>
/// </summary>
public sealed class BlueIdUsers(IAppDbContext db, ISettingsService settings, ISensitiveDataProtector pii, IPermissionService perms, IMemoryCache cache,
    IUserNotifier notifier, TimeProvider clock)
{
    public async Task SyncAsync(BlueIdIdentity who, CancellationToken ct)
    {
        // The same token content seen a minute ago changes nothing: no write on every request (only a marker is cached, never the row).
        var key = ("blueid-user", who.Sub, Fingerprint(who));
        if (cache.TryGetValue(key, out _)) return;
        try
        {
            await SyncOnceAsync(who, key, ct);
        }
        catch (DbUpdateException) when (db.ChangeTracker.Entries().Any(e => e.State == EntityState.Added && e.Entity is User u && u.Id == who.Sub))
        {
            // A person met for the first time is also written by the directory round that meeting their tenant starts (and by a parallel
            // first request): the other insert won. Forget this one and read the row it made (a 500 on /auth/me in CI, 2026-12-07).
            // Everything before this sync is saved already; the rows it added (the person, their drive) hang together, so all go.
            db.ChangeTracker.Clear();
            await SyncOnceAsync(who, key, ct);
        }
    }

    private async Task SyncOnceAsync(BlueIdIdentity who, object key, CancellationToken ct)
    {

        var user = await db.Users.Include(u => u.UserRoles).FirstOrDefaultAsync(u => u.Id == who.Sub, ct);
        var isNew = user is null;
        if (user is null)
        {
            user = new User { Id = who.Sub, IsActive = true, IsGuest = who.Guest, FromBlueId = true };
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
        user.FromBlueId = true;
        // Last seen with a BlueID token (the "active people" of the administrators' dashboard): written at most every 5 minutes.
        var now = clock.GetUtcNow().UtcDateTime;
        if (user.LastLoginAt is not { } seen || seen < now.AddMinutes(-5)) user.LastLoginAt = now;
        // A BlueID event changed licences or roles after this token was issued: the token tells an older story for those.
        if (!isNew && user.BlueIdChangedAt is { } changed && (who.IssuedAt is not { } iat || iat.UtcDateTime <= changed))
        {
            await db.SaveChangesAsync(ct);
            cache.Set(key, true, TimeSpan.FromMinutes(1));
            return;
        }
        // BlueID issued a token after the last event: the person may use BlueDrive (an enable event may still be on its way). Deleted for
        // good stays deleted.
        if (!isNew && user.BlueIdDeletedAt is null) user.IsActive = true;
        var licenses = who.Licenses.Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToList();
        if (!user.Licenses.SequenceEqual(licenses)) user.Licenses = licenses;

        var roles = await db.Roles.AsNoTracking().Where(r => r.IsSystem).ToDictionaryAsync(r => r.Code, r => r.Id, ct);
        var changedRoles = false;
        if (isNew && roles.TryGetValue(who.Guest ? Perm.Roles.Guest : Perm.Roles.Editor, out var baseRole))
            changedRoles |= Grant(user, baseRole, true);
        if (roles.TryGetValue(Perm.Roles.Admin, out var admin)) changedRoles |= Grant(user, admin, who.IsDriveAdmin);
        if (roles.TryGetValue(Perm.Roles.SiteAdmin, out var siteAdmin)) changedRoles |= Grant(user, siteAdmin, who.IsSiteAdmin);

        if (licenses.Contains(BlueIdIdentity.DriveLicense, StringComparer.Ordinal))
        {
            var ws = await WorkspaceProvisioning.EnsurePersonalWorkspaceAsync(db, settings, user, ct);
            ws.Name = $"Tài liệu của {user.FullName}";
        }
        await db.SaveChangesAsync(ct);
        if (changedRoles) perms.Invalidate(user.Id);
        cache.Set(key, true, TimeSpan.FromMinutes(1));
    }

    /// <summary>
    /// People from the directory delta (step B3): created before they ever sign in (so groups, units and sharing can name them), name, mail,
    /// unit, guest and active state, and this product's licences when the directory gives them. Roles stay with tokens and events.
    /// A full round (<paramref name="fullSync"/>) lists everyone: a BlueID person not in it is no longer at BlueID.
    /// Returns who may no longer use BlueDrive because of it, with the reason (contract 7.6): their sign-ins have to end, as after an event.
    /// </summary>
    public async Task<IReadOnlyList<(Guid Sub, string Reason)>> ApplyDirectoryAsync(IReadOnlyCollection<DirectoryPerson> people, IReadOnlyCollection<(Guid Sub, bool Hard)> removed, bool fullSync,
        DateTimeOffset at, CancellationToken ct)
    {
        var ids = people.Select(p => p.Sub).ToList();
        var existing = await db.Users.Include(u => u.UserRoles).Where(u => ids.Contains(u.Id)).ToDictionaryAsync(u => u.Id, ct);
        var units = (await db.Organizations.Where(o => o.FromBlueId).Select(o => o.Id).ToListAsync(ct)).ToHashSet();
        var roles = await db.Roles.AsNoTracking().Where(r => r.IsSystem).ToDictionaryAsync(r => r.Code, r => r.Id, ct);
        var taken = new HashSet<string>(StringComparer.Ordinal);
        var refused = new List<(Guid Sub, string Reason)>();
        foreach (var p in people)
        {
            var isNew = !existing.TryGetValue(p.Sub, out var user);
            if (user is null)
            {
                user = new User { Id = p.Sub, FromBlueId = true, IsGuest = p.Guest };
                db.Users.Add(user);
                if (roles.TryGetValue(p.Guest ? Perm.Roles.Guest : Perm.Roles.Editor, out var baseRole)) Grant(user, baseRole, true);
            }
            var (wasActive, wasLicensed) = (!isNew && user.IsActive, !isNew && Licensed(user.Licenses));
            var upn = (p.Upn ?? p.Mail ?? p.Sub.ToString()).Trim().ToLowerInvariant();
            if (user.Username != upn && !taken.Contains(upn) && !await db.Users.AnyAsync(u => u.Username == upn && u.Id != p.Sub, ct)) user.Username = upn;
            if (string.IsNullOrEmpty(user.Username)) user.Username = p.Sub.ToString();
            taken.Add(user.Username);
            user.FullName = string.IsNullOrWhiteSpace(p.Name) ? user.Username : p.Name.Trim();
            var emailHash = pii.Hash(p.Mail);
            if (user.EmailHash != emailHash)
            {
                user.Email = pii.Protect(p.Mail);
                user.EmailHash = emailHash;
            }
            user.IsGuest = p.Guest;
            user.FromBlueId = true;
            user.OrganizationId = p.OrgUnitId is { } unit && units.Contains(unit) ? unit : null;
            if (user.BlueIdDeletedAt is null) user.IsActive = p.Active;
            if (p.Licenses is { } all)
            {
                var mine = all.Where(l => l.StartsWith("drive.", StringComparison.Ordinal) || l.StartsWith("site.", StringComparison.Ordinal))
                    .Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToList();
                if (!user.Licenses.SequenceEqual(mine)) user.Licenses = mine;
            }
            if (user.IsActive && user.Licenses.Contains(BlueIdIdentity.DriveLicense, StringComparer.Ordinal))
            {
                var ws = await WorkspaceProvisioning.EnsurePersonalWorkspaceAsync(db, settings, user, ct);
                ws.Name = $"Tài liệu của {user.FullName}";
            }
            if (wasActive && !user.IsActive) refused.Add((p.Sub, "user_disabled"));
            else if (wasActive && wasLicensed && !p.Guest && !Licensed(user.Licenses)) refused.Add((p.Sub, "policy"));
            if (isNew) existing[p.Sub] = user;
        }
        var gone = removed.ToDictionary(r => r.Sub, r => r.Hard);
        var listed = ids.ToHashSet();
        var leaving = await db.Users.Where(u => u.FromBlueId && u.IsActive && (gone.Keys.Contains(u.Id) || (fullSync && !listed.Contains(u.Id)))).ToListAsync(ct);
        foreach (var u in leaving)
        {
            u.IsActive = false;
            refused.Add((u.Id, "user_deleted"));
        }
        await db.SaveChangesAsync(ct);
        perms.Invalidate();
        foreach (var (sub, hard) in gone.Where(g => g.Value)) await MarkDeletedAsync(sub, at, ct);
        return refused;
    }

    private static bool Licensed(IEnumerable<string> licences) => licences.Any(x => x is BlueIdIdentity.DriveLicense or BlueIdIdentity.SiteLicense);

    // ---- BlueID events (docs/chuyen-sang-blueid.md 3.4). Idempotent: BlueID delivers at least once. People never seen here are skipped:
    // their first token creates them with the then current picture.

    /// <summary>user.disabled / user.enabled / user.restored / user.deleted (soft): the person can or cannot use BlueDrive.</summary>
    public async Task<bool> SetActiveAsync(Guid sub, bool active, DateTimeOffset toe, CancellationToken ct)
    {
        var user = await db.Users.FirstOrDefaultAsync(u => u.Id == sub, ct);
        if (user is null) return false;
        user.IsActive = active && user.BlueIdDeletedAt is null;
        Touch(user, toe);
        await db.SaveChangesAsync(ct);
        perms.Invalidate(sub);
        return true;
    }

    /// <summary>
    /// user.deleted with permanent = true: the person is gone at BlueID. What they own stays until an administrator hands it over (the
    /// offboarding screen, spec 8.3); the administrators are told.
    /// </summary>
    public async Task MarkDeletedAsync(Guid sub, DateTimeOffset toe, CancellationToken ct)
    {
        var user = await db.Users.FirstOrDefaultAsync(u => u.Id == sub, ct);
        if (user is null || user.BlueIdDeletedAt is not null) return;
        user.IsActive = false;
        user.BlueIdDeletedAt = toe.UtcDateTime;
        Touch(user, toe);
        await db.SaveChangesAsync(ct);
        perms.Invalidate(sub);
        await notifier.NotifyPermissionAsync(Perm.UserAdmin, "offboarding", $"{user.FullName} đã bị xoá khỏi BlueID",
            "Dữ liệu của người này đang chờ bàn giao (xử lý nghỉ việc).", "/admin/offboarding", ct);
    }

    /// <summary>user.license_changed: the SKUs of this resource added and removed. True when the person had BlueDrive or BlueSite and now has neither.</summary>
    public async Task<bool> ApplyLicencesAsync(Guid sub, IReadOnlyCollection<string> added, IReadOnlyCollection<string> removed, DateTimeOffset toe, CancellationToken ct)
    {
        var user = await db.Users.FirstOrDefaultAsync(u => u.Id == sub, ct);
        if (user is null) return false;
        var before = user.Licenses.ToList();
        var after = before.Except(removed, StringComparer.Ordinal).Union(added, StringComparer.Ordinal).Order(StringComparer.Ordinal).ToList();
        if (!before.SequenceEqual(after)) user.Licenses = after;
        if (after.Contains(BlueIdIdentity.DriveLicense, StringComparer.Ordinal) && user.IsActive)
            await WorkspaceProvisioning.EnsurePersonalWorkspaceAsync(db, settings, user, ct);
        Touch(user, toe);
        await db.SaveChangesAsync(ct);
        perms.Invalidate(sub);
        return Licensed(before) && !Licensed(after);
    }

    /// <summary>role.assignment_changed for a person: <c>Drive.Admin</c> / <c>Site.Admin</c> given or taken away.</summary>
    public async Task ApplyRolesAsync(Guid sub, IReadOnlyCollection<string> added, IReadOnlyCollection<string> removed, DateTimeOffset toe, CancellationToken ct)
    {
        var user = await db.Users.Include(u => u.UserRoles).FirstOrDefaultAsync(u => u.Id == sub, ct);
        if (user is null) return;
        var roles = await db.Roles.AsNoTracking().Where(r => r.IsSystem).ToDictionaryAsync(r => r.Code, r => r.Id, ct);
        foreach (var (blueIdRole, code) in new[] { (BlueIdIdentity.DriveAdminRole, Perm.Roles.Admin), (BlueIdIdentity.SiteAdminRole, Perm.Roles.SiteAdmin) })
        {
            if (!roles.TryGetValue(code, out var roleId)) continue;
            if (removed.Contains(blueIdRole, StringComparer.Ordinal)) Grant(user, roleId, false);
            if (added.Contains(blueIdRole, StringComparer.Ordinal)) Grant(user, roleId, true);
        }
        Touch(user, toe);
        await db.SaveChangesAsync(ct);
        perms.Invalidate(sub);
    }

    private static void Touch(User user, DateTimeOffset toe)
    {
        var at = toe.UtcDateTime;
        if (user.BlueIdChangedAt is not { } old || at > old) user.BlueIdChangedAt = at;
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
        string.Join('\u001f', w.TenantId, w.Name, w.Upn, w.Email, w.Guest, string.Join(',', w.Roles.Order(StringComparer.Ordinal)), string.Join(',', w.Licenses.Order(StringComparer.Ordinal)), w.IsGlobalAdmin);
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
