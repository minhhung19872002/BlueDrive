using BlueDrive.Application.Abstractions;
using BlueDrive.Application.Settings;
using Microsoft.EntityFrameworkCore;

namespace BlueDrive.Application.Features.Sites;

/// <summary>
/// Licences from system settings: BlueSite is on for the organisation (<see cref="SettingKeys.SitesEnabled"/>) and, when licensed groups are
/// listed (<see cref="SettingKeys.SitesLicensedGroups"/>), the person belongs to one of them (nested groups included). Guests never hold it.
/// Answers are kept for the request.
/// </summary>
public sealed class SettingsProductEntitlements(IAppDbContext db, ISettingsService settings) : IProductEntitlements
{
    private readonly Dictionary<(string, Guid), bool> _known = [];

    public async Task<bool> HasAsync(string product, Guid userId, CancellationToken ct = default)
    {
        if (_known.TryGetValue((product, userId), out var known)) return known;
        return _known[(product, userId)] = product == Products.Sites && await SitesAsync(userId, ct);
    }

    private async Task<bool> SitesAsync(Guid userId, CancellationToken ct)
    {
        if (!await settings.GetAsync(SettingKeys.SitesEnabled, false, ct)) return false;
        var user = await db.Users.AsNoTracking().Where(u => u.Id == userId).Select(u => new { u.IsActive, u.IsGuest }).FirstOrDefaultAsync(ct);
        if (user is null || !user.IsActive || user.IsGuest) return false;
        var groups = await settings.GetAsync(SettingKeys.SitesLicensedGroups, Array.Empty<string>(), ct);
        if (groups.Length == 0) return true;
        var names = groups.Select(g => g.Trim()).Where(g => g.Length > 0).ToList();
        var groupIds = db.UserGroups.Where(g => !g.Collaboration && names.Contains(g.Name)).Select(g => g.Id);
        // principal_memberships holds the flattened groups (nested ones included).
        return await db.PrincipalMemberships.AnyAsync(m => m.UserId == userId && groupIds.Contains(m.PrincipalId), ct);
    }
}
