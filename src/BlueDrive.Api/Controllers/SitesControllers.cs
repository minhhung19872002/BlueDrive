using BlueDrive.Api.Infrastructure;
using BlueDrive.Application.Abstractions;
using BlueDrive.Application.Features.Sites;
using BlueDrive.Domain.Enums;
using MediatR;
using Microsoft.AspNetCore.Mvc;

namespace BlueDrive.Api.Controllers;

/// <summary>Licences of the signed-in person (BlueSite and other products sold apart): the web app shows or hides their entry points.</summary>
[Route("api/v1/me/entitlements")]
public class EntitlementsController : ApiControllerBase
{
    [HttpGet]
    public Task<SiteEntitlementsDto> Get() => Mediator.Send(new GetMyEntitlementsQuery());
}

public sealed record DecideSiteRequestBody(bool Approve, string? Note);

public sealed record ChangeSiteAddressBody(string Alias);

public sealed record SetSiteLockBody(SiteLockState State);

public sealed record ApplyTemplateBody(Guid TemplateId);

public sealed record NavigationSourceBody(Guid? TermSetId);

public sealed record SaveNavigationBody(NavigationArea Area, IReadOnlyList<NavigationNodeInput> Nodes);

/// <summary>BlueSite: sites (S-101 … S-116), their look, navigation, templates, themes and creation requests.</summary>
[Route("api/v1/sites")]
[RequiresProduct(Products.Sites)]
public class SitesController : ApiControllerBase
{
    /// <summary>Sites I can open: all, followed, frequent (visited lately), member.</summary>
    [HttpGet]
    public Task<IReadOnlyList<SiteCardDto>> List([FromQuery] string kind = "all", [FromQuery] string? query = null, [FromQuery] int take = 100,
        [FromQuery] Guid? hubId = null, [FromQuery] SiteType? type = null) =>
        Mediator.Send(new ListMySitesQuery(kind, query, take, hubId, type));

    /// <summary>Creates a site — or, when the policy asks for an approval, a request for one.</summary>
    [HttpPost]
    public Task<CreateSiteResult> Create(CreateSiteCommand cmd) => Mediator.Send(cmd);

    /// <summary>Checks an address while it is typed (format, reserved, taken).</summary>
    [HttpGet("alias-check")]
    public Task<SiteAliasCheck> CheckAlias([FromQuery] string alias) => Mediator.Send(new CheckSiteAliasQuery(alias));

    /// <summary>The site at /sites/{alias}; an earlier address answers with the current one to redirect to.</summary>
    [HttpGet("by-alias/{alias}")]
    public Task<SiteLookupDto> ByAlias(string alias) => Mediator.Send(new GetSiteByAliasQuery(alias));

    [HttpGet("{id:guid}")]
    public Task<SiteDto> Get(Guid id) => Mediator.Send(new GetSiteQuery(id));

    [HttpPut("{id:guid}")]
    public async Task<IActionResult> UpdateInfo(Guid id, UpdateSiteInfoCommand cmd)
    {
        await Mediator.Send(cmd with { Id = id });
        return NoContent();
    }

    /// <summary>Theme, logo, header, footer ("Thay đổi giao diện").</summary>
    [HttpPut("{id:guid}/look")]
    public async Task<IActionResult> UpdateLook(Guid id, UpdateSiteLookCommand cmd)
    {
        await Mediator.Send(cmd with { Id = id });
        return NoContent();
    }

    [HttpPut("{id:guid}/regional")]
    public async Task<IActionResult> UpdateRegional(Guid id, UpdateSiteRegionalCommand cmd)
    {
        await Mediator.Send(cmd with { Id = id });
        return NoContent();
    }

    /// <summary>The navigation as its editor sees it (every link, with audiences).</summary>
    [HttpGet("{id:guid}/navigation")]
    public Task<IReadOnlyList<NavigationNodeDto>> Navigation(Guid id, [FromQuery] NavigationArea area = NavigationArea.Site) =>
        Mediator.Send(new GetSiteNavigationQuery(id, area));

    [HttpPut("{id:guid}/navigation")]
    public Task<int> SaveNavigation(Guid id, SaveNavigationBody body) => Mediator.Send(new SaveSiteNavigationCommand(id, body.Area, body.Nodes));

    /// <summary>SP-284: điều hướng của site lấy từ một tập thuật ngữ (null = các liên kết sửa trong site).</summary>
    [HttpPut("{id:guid}/navigation-source")]
    public async Task<IActionResult> NavigationSource(Guid id, NavigationSourceBody body)
    {
        await Mediator.Send(new SetSiteNavigationSourceCommand(id, body.TermSetId));
        return NoContent();
    }

    [HttpPost("{id:guid}/follow")]
    public async Task<IActionResult> Follow(Guid id)
    {
        await Mediator.Send(new FollowSiteCommand(id, true));
        return NoContent();
    }

    [HttpDelete("{id:guid}/follow")]
    public async Task<IActionResult> Unfollow(Guid id)
    {
        await Mediator.Send(new FollowSiteCommand(id, false));
        return NoContent();
    }

    /// <summary>"Nội dung site": libraries (and later pages, lists) with their size.</summary>
    [HttpGet("{id:guid}/contents")]
    public Task<SiteContentsDto> Contents(Guid id) => Mediator.Send(new GetSiteContentsQuery(id));

    [HttpPost("{id:guid}/template")]
    public Task<TemplateRunDto> ApplyTemplate(Guid id, ApplyTemplateBody body) => Mediator.Send(new ApplySiteTemplateCommand(id, body.TemplateId));

    [HttpGet("{id:guid}/template-runs")]
    public Task<IReadOnlyList<TemplateRunDto>> TemplateRuns(Guid id) => Mediator.Send(new ListTemplateRunsQuery(id));

    /// <summary>Administrators: new address, the old one redirects.</summary>
    [HttpPost("{id:guid}/address")]
    public Task<string> ChangeAddress(Guid id, ChangeSiteAddressBody body) => Mediator.Send(new ChangeSiteAddressCommand(id, body.Alias));

    /// <summary>Administrators: none / read_only / no_access.</summary>
    [HttpPost("{id:guid}/lock")]
    public async Task<IActionResult> Lock(Guid id, SetSiteLockBody body)
    {
        await Mediator.Send(new SetSiteLockCommand(id, body.State));
        return NoContent();
    }

    [HttpDelete("{id:guid}")]
    public async Task<IActionResult> Delete(Guid id)
    {
        await Mediator.Send(new DeleteSiteCommand(id));
        return NoContent();
    }

    [HttpPost("{id:guid}/restore")]
    public async Task<IActionResult> Restore(Guid id)
    {
        await Mediator.Send(new RestoreSiteCommand(id));
        return NoContent();
    }

    /// <summary>Xoá vĩnh viễn site đã xoá (quản trị BlueSite), không chờ hết 93 ngày.</summary>
    [HttpDelete("{id:guid}/purge")]
    public async Task<IActionResult> Purge(Guid id)
    {
        await Mediator.Send(new PurgeSiteCommand(id));
        return NoContent();
    }

    // ---------------------------------------------------------------- templates, themes

    [HttpGet("templates")]
    public Task<IReadOnlyList<SiteTemplateDto>> Templates([FromQuery] SiteType? type = null) => Mediator.Send(new ListSiteTemplatesQuery(type));

    [HttpPost("templates")]
    public Task<Guid> CreateTemplate(SaveSiteTemplateCommand cmd) => Mediator.Send(cmd with { Id = null });

    [HttpPut("templates/{templateId:guid}")]
    public Task<Guid> UpdateTemplate(Guid templateId, SaveSiteTemplateCommand cmd) => Mediator.Send(cmd with { Id = templateId });

    [HttpDelete("templates/{templateId:guid}")]
    public async Task<IActionResult> DeleteTemplate(Guid templateId)
    {
        await Mediator.Send(new DeleteSiteTemplateCommand(templateId));
        return NoContent();
    }

    [HttpGet("themes")]
    public Task<IReadOnlyList<ThemeDto>> Themes([FromQuery] bool includeHidden = false) => Mediator.Send(new ListThemesQuery(includeHidden));

    [HttpPost("themes")]
    public Task<Guid> CreateTheme(SaveThemeCommand cmd) => Mediator.Send(cmd with { Id = null });

    [HttpPut("themes/{themeId:guid}")]
    public Task<Guid> UpdateTheme(Guid themeId, SaveThemeCommand cmd) => Mediator.Send(cmd with { Id = themeId });

    [HttpDelete("themes/{themeId:guid}")]
    public async Task<IActionResult> DeleteTheme(Guid themeId)
    {
        await Mediator.Send(new DeleteThemeCommand(themeId));
        return NoContent();
    }

    // ---------------------------------------------------------------- creation requests

    /// <summary>pending=true: requests waiting for administrators; otherwise mine.</summary>
    [HttpGet("requests")]
    public Task<IReadOnlyList<SiteRequestDto>> Requests([FromQuery] bool pending = false) => Mediator.Send(new ListSiteRequestsQuery(pending));

    [HttpPost("requests/{requestId:guid}/decision")]
    public Task<CreateSiteResult> Decide(Guid requestId, DecideSiteRequestBody body) => Mediator.Send(new DecideSiteRequestCommand(requestId, body.Approve, body.Note));

    [HttpDelete("requests/{requestId:guid}")]
    public async Task<IActionResult> CancelRequest(Guid requestId)
    {
        await Mediator.Send(new CancelSiteRequestCommand(requestId));
        return NoContent();
    }
}
