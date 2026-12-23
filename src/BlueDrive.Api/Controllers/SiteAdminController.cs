using BlueDrive.Api.Infrastructure;
using BlueDrive.Application.Abstractions;
using BlueDrive.Application.Features.Sites;
using BlueDrive.Domain.Enums;
using Microsoft.AspNetCore.Mvc;

namespace BlueDrive.Api.Controllers;

public sealed record SiteOwnersBody(Guid PrimaryOwnerId, IReadOnlyList<Guid>? OwnerIds);

public sealed record SiteQuotaBody(double QuotaGb);

public sealed record SiteSharingBody(ExternalSharing? External);

public sealed record SiteDevicesBody(UnmanagedDeviceAccess Access);

public sealed record SiteRestrictionBody(IReadOnlyList<Guid>? GroupIds, bool RestrictDiscovery = false);

public sealed record AccessReviewsBody(IReadOnlyList<Guid> SiteIds, int DueDays = 14);

public sealed record CompleteReviewBody(string? Note);

public sealed record OrgAssetLibraryBody(Guid SiteId, Guid LibraryId, OrgAssetKind Kind, string? Name);

/// <summary>BlueSite admin center (S-1001 … S-1007): active sites, owners, quota, sharing, governance reports, access reviews, asset libraries.</summary>
[Route("api/v1/sites/admin")]
[RequiresProduct(Products.Sites)]
public class SiteAdminController : ApiControllerBase
{
    [HttpGet("sites")]
    public Task<Application.Common.PagedResult<AdminSiteRow>> Sites([FromQuery] string? query = null, [FromQuery] SiteType? type = null, [FromQuery] Guid? hubId = null,
        [FromQuery] string status = "active", [FromQuery] string sort = "title", [FromQuery] int page = 1, [FromQuery] int pageSize = 50)
        => Mediator.Send(new AdminSitesQuery(query, type, hubId, status, sort, page, pageSize));

    [HttpGet("sites/export")]
    public async Task<IActionResult> Export([FromQuery] string? query = null, [FromQuery] SiteType? type = null, [FromQuery] Guid? hubId = null,
        [FromQuery] string status = "active", [FromQuery] string sort = "title", [FromQuery] string format = "xlsx")
        => FileResult(await Mediator.Send(new ExportAdminSitesQuery(new AdminSitesQuery(query, type, hubId, status, sort), format, ExportedBy)));

    [HttpPut("sites/{siteId:guid}/owners")]
    public async Task<IActionResult> Owners(Guid siteId, SiteOwnersBody body)
    {
        await Mediator.Send(new SetSiteOwnersCommand(siteId, body.PrimaryOwnerId, body.OwnerIds ?? []));
        return NoContent();
    }

    [HttpPut("sites/{siteId:guid}/quota")]
    public async Task<IActionResult> Quota(Guid siteId, SiteQuotaBody body)
    {
        await Mediator.Send(new SetSiteQuotaCommand(siteId, body.QuotaGb));
        return NoContent();
    }

    [HttpPut("sites/{siteId:guid}/sharing")]
    public async Task<IActionResult> Sharing(Guid siteId, SiteSharingBody body)
    {
        await Mediator.Send(new SetSiteSharingCommand(siteId, body.External));
        return NoContent();
    }

    /// <summary>Restricted access and discovery (SP-310).</summary>
    [HttpPut("sites/{siteId:guid}/restriction")]
    public async Task<IActionResult> Restriction(Guid siteId, SiteRestrictionBody body)
    {
        await Mediator.Send(new SetSiteRestrictionCommand(siteId, body.GroupIds ?? [], body.RestrictDiscovery));
        return NoContent();
    }

    /// <summary>Devices that are not the organisation's (SP-296).</summary>
    [HttpPut("sites/{siteId:guid}/unmanaged-devices")]
    public async Task<IActionResult> Devices(Guid siteId, SiteDevicesBody body)
    {
        await Mediator.Send(new SetSiteDevicesCommand(siteId, body.Access));
        return NoContent();
    }

    [HttpGet("reports/{kind}")]
    public Task<IReadOnlyList<GovernanceRow>> Report(string kind, [FromQuery] int take = 100) => Mediator.Send(new GovernanceReportQuery(kind, take));

    [HttpPost("access-reviews")]
    public async Task<IActionResult> StartReviews(AccessReviewsBody body) => Ok(new { started = await Mediator.Send(new StartAccessReviewsCommand(body.SiteIds, body.DueDays)) });

    [HttpGet("access-reviews")]
    public Task<IReadOnlyList<AccessReviewDto>> Reviews() => Mediator.Send(new ListAccessReviewsQuery());

    [HttpGet("asset-libraries")]
    public Task<IReadOnlyList<OrgAssetLibraryDto>> AssetLibraries() => Mediator.Send(new ListOrgAssetLibrariesQuery());

    [HttpPost("asset-libraries")]
    public async Task<IActionResult> AddAssetLibrary(OrgAssetLibraryBody body) =>
        Ok(new { id = await Mediator.Send(new AddOrgAssetLibraryCommand(body.SiteId, body.LibraryId, body.Kind, body.Name ?? "")) });

    [HttpDelete("asset-libraries/{id:guid}")]
    public async Task<IActionResult> RemoveAssetLibrary(Guid id)
    {
        await Mediator.Send(new RemoveOrgAssetLibraryCommand(id));
        return NoContent();
    }
}

/// <summary>Site owners' side of access reviews, and organisation assets for every signed-in user.</summary>
[Route("api/v1")]
[RequiresProduct(Products.Sites)]
public class SiteAccessReviewController : ApiControllerBase
{
    [HttpGet("sites/{siteId:guid}/access")]
    public Task<SiteAccessListDto> Access(Guid siteId) => Mediator.Send(new GetSiteAccessListQuery(siteId));

    [HttpGet("sites/{siteId:guid}/access-reviews")]
    public Task<IReadOnlyList<AccessReviewDto>> Reviews(Guid siteId) => Mediator.Send(new ListAccessReviewsQuery(siteId));

    [HttpGet("sites/access-reviews/mine")]
    public Task<IReadOnlyList<AccessReviewDto>> Mine() => Mediator.Send(new ListAccessReviewsQuery(null, true));

    [HttpPost("sites/access-reviews/{reviewId:guid}/confirm")]
    public async Task<IActionResult> Confirm(Guid reviewId, CompleteReviewBody body)
    {
        await Mediator.Send(new CompleteAccessReviewCommand(reviewId, body.Note));
        return NoContent();
    }

    [HttpGet("org-assets")]
    public Task<IReadOnlyList<OrgAssetDto>> Assets([FromQuery] OrgAssetKind kind = OrgAssetKind.Images, [FromQuery] string? query = null)
        => Mediator.Send(new ListOrgAssetsQuery(kind, query));
}
