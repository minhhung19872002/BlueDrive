using BlueDrive.Application.Abstractions;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace BlueDrive.Api.BlueAdmin;

/// <summary>P-DRIVE-24 (contract 5.4): what BlueDrive keeps for a BlueID group — the site of a collaboration group.</summary>
public sealed class BlueAdminGroupsController(IAppDbContext db, BlueAdminLinks links) : BlueAdminControllerBase
{
    /// <param name="State">Collaboration groups: <c>PENDING</c> (no site yet: made at the next directory round, once the group has an owner here),
    /// <c>PROVISIONED</c>, or <c>CLOSED</c> (the group is deleted at BlueID and can be restored there). Null for other groups.</param>
    /// <param name="Url">The site's address; null while nobody can open it.</param>
    public sealed record GroupItem(string Id, bool Collaboration, string? State, string? Url, string? SiteId, long StorageUsed);

    [HttpGet("groups/{id:guid}")]
    public async Task<IActionResult> Get(Guid id, CancellationToken ct)
    {
        if (!Caller.IsApp && !Caller.SiteAdmin) Caller.DemandDriveAdmin();
        var group = await db.UserGroups.AsNoTracking().Where(g => g.Id == id && g.FromBlueId).Select(g => new { g.Collaboration, g.RemovedAt }).FirstOrDefaultAsync(ct)
            ?? throw BlueAdminException.NotFound("group_not_found");
        var site = await db.Sites.AsNoTracking().Where(s => s.GroupId == id)
            .Join(db.Workspaces.AsNoTracking(), s => s.SpaceId, w => w.Id, (s, w) => new { s.Id, s.UrlAlias, s.DeletedAt, w.UsedBytes }).FirstOrDefaultAsync(ct);
        var state = !group.Collaboration ? null : group.RemovedAt is not null ? "CLOSED" : site is null ? "PENDING" : "PROVISIONED";
        return Envelope(new GroupItem(id.ToString(), group.Collaboration, state, state == "PROVISIONED" ? links.Web("/sites/" + site!.UrlAlias) : null,
            site?.Id.ToString(), site?.UsedBytes ?? 0));
    }
}
