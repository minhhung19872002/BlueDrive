using BlueDrive.Api.Infrastructure;
using BlueDrive.Application.Abstractions;
using BlueDrive.Application.Features.Sites;
using Microsoft.AspNetCore.Mvc;

namespace BlueDrive.Api.Controllers;

public sealed record OnBody(bool On);

public sealed record HubAssociationBody(Guid? HubId);

public sealed record HubJoinDecisionBody(bool Approve, string? Note);

public sealed record HubVisitorsBody(bool On, IReadOnlyList<Guid> PrincipalIds);

public sealed record PrincipalsBody(IReadOnlyList<Guid> PrincipalIds);

public sealed record GlobalNavigationBody(IReadOnlyList<NavigationNodeInput> Nodes);

/// <summary>Hubs, the organisation's home site and global navigation (S-701, S-702).</summary>
[Route("api/v1")]
[RequiresProduct(Products.Sites)]
public class HubsController : ApiControllerBase
{
    [HttpGet("hubs")]
    public Task<IReadOnlyList<HubCardDto>> Hubs() => Mediator.Send(new ListHubsQuery());

    [HttpPut("sites/{id:guid}/hub-registration")]
    public async Task<IActionResult> Register(Guid id, OnBody body)
    {
        await Mediator.Send(new RegisterHubCommand(id, body.On));
        return NoContent();
    }

    [HttpPut("sites/{id:guid}/hub")]
    public async Task<IActionResult> Associate(Guid id, HubAssociationBody body) =>
        // 202: the hub wants an approval, the site joins once its owners say yes.
        await Mediator.Send(new AssociateHubCommand(id, body.HubId)) ? Accepted(new { pending = true }) : NoContent();

    [HttpGet("sites/{id:guid}/hub-requests")]
    public Task<IReadOnlyList<HubJoinRequestDto>> SiteHubRequest(Guid id) => Mediator.Send(new GetSiteHubRequestQuery(id));

    [HttpDelete("sites/{id:guid}/hub-requests")]
    public async Task<IActionResult> CancelSiteHubRequest(Guid id)
    {
        await Mediator.Send(new CancelSiteHubRequestCommand(id));
        return NoContent();
    }

    [HttpPut("hubs/{id:guid}/approval")]
    public async Task<IActionResult> SetApproval(Guid id, OnBody body)
    {
        await Mediator.Send(new SetHubApprovalCommand(id, body.On));
        return NoContent();
    }

    [HttpGet("hubs/{id:guid}/join-requests")]
    public Task<IReadOnlyList<HubJoinRequestDto>> JoinRequests(Guid id) => Mediator.Send(new ListHubJoinRequestsQuery(id));

    [HttpPost("hubs/{id:guid}/join-requests/{requestId:guid}/decision")]
    public async Task<IActionResult> DecideJoin(Guid id, Guid requestId, HubJoinDecisionBody body)
    {
        await Mediator.Send(new DecideHubJoinCommand(id, requestId, body.Approve, body.Note));
        return NoContent();
    }

    [HttpGet("hubs/{id:guid}/permissions")]
    public Task<IReadOnlyList<Guid>> Permissions(Guid id) => Mediator.Send(new GetHubPermissionsQuery(id));

    [HttpPut("hubs/{id:guid}/permissions")]
    public async Task<IActionResult> SetPermissions(Guid id, PrincipalsBody body)
    {
        await Mediator.Send(new SetHubPermissionsCommand(id, body.PrincipalIds));
        return NoContent();
    }

    /// <summary>Visitors a hub shares with its sites, seen from the hub or from a joined site.</summary>
    [HttpGet("sites/{id:guid}/hub-visitors")]
    public Task<HubVisitorsDto> HubVisitors(Guid id) => Mediator.Send(new GetHubVisitorsQuery(id));

    [HttpPut("sites/{id:guid}/hub-visitors")]
    public async Task<IActionResult> AcceptHubVisitors(Guid id, OnBody body)
    {
        await Mediator.Send(new AcceptHubVisitorsCommand(id, body.On));
        return NoContent();
    }

    [HttpPut("hubs/{id:guid}/visitors")]
    public async Task<IActionResult> SetVisitors(Guid id, HubVisitorsBody body)
    {
        await Mediator.Send(new SetHubVisitorsCommand(id, body.On, body.PrincipalIds));
        return NoContent();
    }

    [HttpPut("sites/{id:guid}/home-site")]
    public async Task<IActionResult> HomeSite(Guid id, OnBody body)
    {
        await Mediator.Send(new SetHomeSiteCommand(id, body.On));
        return NoContent();
    }

    [HttpGet("global-navigation")]
    public Task<GlobalNavigationDto> GlobalNavigation([FromQuery] bool edit = false) => Mediator.Send(new GetGlobalNavigationQuery(edit));

    [HttpPut("global-navigation")]
    public async Task<IActionResult> SaveGlobalNavigation(GlobalNavigationBody body) => Ok(new { links = await Mediator.Send(new SaveGlobalNavigationCommand(body.Nodes)) });
}
