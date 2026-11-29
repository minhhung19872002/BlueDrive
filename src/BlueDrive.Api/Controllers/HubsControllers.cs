using BlueDrive.Api.Infrastructure;
using BlueDrive.Application.Abstractions;
using BlueDrive.Application.Features.Sites;
using Microsoft.AspNetCore.Mvc;

namespace BlueDrive.Api.Controllers;

public sealed record OnBody(bool On);

public sealed record HubAssociationBody(Guid? HubId);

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
    public async Task<IActionResult> Associate(Guid id, HubAssociationBody body)
    {
        await Mediator.Send(new AssociateHubCommand(id, body.HubId));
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
