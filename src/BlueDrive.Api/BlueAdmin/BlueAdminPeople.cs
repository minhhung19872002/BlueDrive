using BlueDrive.Api.Infrastructure;
using BlueDrive.Application.Abstractions;
using BlueDrive.Application.Features.Identity;
using BlueDrive.Domain.Entities;
using BlueDrive.Domain.Enums;
using BlueID.AspNetCore;
using Microsoft.EntityFrameworkCore;

namespace BlueDrive.Api.BlueAdmin;

/// <summary>
/// A person of the caller's tenant as contract section 5 speaks of them. <see cref="User"/> is null for someone BlueID has and BlueDrive has not
/// copied yet.
/// </summary>
public sealed record BlueAdminPerson(User? User, bool Guest, string State, DateTime? Since = null, string? DetailKey = null)
{
    /// <summary>The colleague whose drive, sites and links BlueAdmin manages; null for guests and people not copied yet (P-DRIVE-19).</summary>
    public User? Colleague => Guest ? null : User;
}

/// <summary>
/// Finds a person by BlueID <c>sub</c> (users.id is the sub): BlueDrive's copy, else BlueID's directory. Only a person BlueID does not have in
/// this tenant is <c>user_not_found</c> (sections 2.3, 5.1).
/// </summary>
public sealed class BlueAdminPeople(IAppDbContext db, IBlueIdTenants tenants, ILogger<BlueAdminPeople> log)
{
    /// <summary>BlueAdmin waits 3 seconds for a read (section 2.4).</summary>
    private static readonly TimeSpan DirectoryTimeout = TimeSpan.FromSeconds(2.5);

    public async Task<BlueAdminPerson> FindAsync(string sub, CancellationToken ct)
    {
        if (!BlueIdIds.TryParse(sub, out var id)) throw BlueAdminException.NotFound("user_not_found");
        if (await db.Users.AsNoTracking().FirstOrDefaultAsync(u => u.Id == id, ct) is { } user) return await OfAsync(user, ct);

        var found = await FromDirectoryAsync(id, ct) ?? throw BlueAdminException.NotFound("user_not_found");
        // Null: a room or shared mailbox (contract 8.6), which BlueDrive never copies.
        if (BlueIdDirectorySync.Person(found) is not { } person) return new BlueAdminPerson(null, false, "NOT_LICENSED");
        if (!person.Active) return new BlueAdminPerson(null, person.Guest, "DISABLED");
        return Licensed(person.Licenses ?? [])
            ? new BlueAdminPerson(null, person.Guest, "PENDING", null, "drive.prov.waitingForSignIn")
            : new BlueAdminPerson(null, person.Guest, "NOT_LICENSED");
    }

    private async Task<BlueAdminPerson> OfAsync(User user, CancellationToken ct)
    {
        if (user.BlueIdDeletedAt is { } deleted) return new(user, user.IsGuest, "DELETED", deleted);
        if (!user.IsActive) return new(user, user.IsGuest, "DISABLED", user.UpdatedAt);
        if (!Licensed(user.Licenses)) return new(user, user.IsGuest, "NOT_LICENSED");
        if (user.Licenses.Contains(BlueIdIdentity.DriveLicense)
            && !await db.Workspaces.AnyAsync(w => w.Type == WorkspaceType.Personal && w.OwnerId == user.Id, ct))
            // The personal drive is made the first time the person signs in or the directory round copies them.
            return new(user, user.IsGuest, "PENDING", user.UpdatedAt ?? user.CreatedAt, "drive.prov.waitingForSignIn");
        return new(user, user.IsGuest, "PROVISIONED", user.CreatedAt);
    }

    private static bool Licensed(IReadOnlyCollection<string> licenses) =>
        licenses.Contains(BlueIdIdentity.DriveLicense) || licenses.Contains(BlueIdIdentity.SiteLicense);

    private async Task<System.Text.Json.JsonElement?> FromDirectoryAsync(Guid id, CancellationToken ct)
    {
        using var limited = CancellationTokenSource.CreateLinkedTokenSource(ct);
        limited.CancelAfter(DirectoryTimeout);
        try
        {
            return await tenants.Directory(db.TenantId.ToString()).GetUserAsync(id.ToString(), limited.Token);
        }
        catch (Exception e) when (!ct.IsCancellationRequested && e is BlueIdException or HttpRequestException or OperationCanceledException)
        {
            // Not "not found": BlueAdmin shows "could not be read" for a 5xx and asks again.
            log.LogWarning(e, "BlueAdmin hỏi người {Sub}: không đọc được danh bạ BlueID", id);
            throw new BlueAdminException(503, "directory_unavailable", "error.directory_unavailable");
        }
    }
}
