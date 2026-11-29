using System.Text.Json;
using BlueDrive.Api.Infrastructure;
using BlueDrive.Application.Abstractions;
using BlueDrive.Application.Features.Extensibility;
using BlueDrive.Application.Features.Lists;
using BlueDrive.Application.Features.Pages;
using BlueDrive.Application.Features.Sites;
using BlueDrive.Domain.Enums;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace BlueDrive.Api.Controllers;

public sealed record PublicItemBody(Dictionary<string, JsonElement> Values);

public sealed record WebhookBody(string Url, string? ClientState, DateTime? ExpirationDateTime);

public sealed record WebhookRenewBody(DateTime ExpirationDateTime);

/// <summary>
/// BlueSite public API v1 (Phase 10, docs/bluesite-api.md): sites, pages, lists, items and list webhooks. Accepts a session, a personal token
/// (<c>bsa_</c>) or a web part token (<c>bsw_</c>); every answer is trimmed by the caller's permissions exactly like the web app.
/// </summary>
[Route("api/v1/public")]
public class PublicApiController : PublicApiControllerBase
{
    private async Task<Guid> SiteOfAsync(string kind, Guid id)
    {
        var site = await Mediator.Send(new SiteOfQuery(kind, id));
        EnsureSite(site);
        return site;
    }

    [HttpGet("sites"), AppScope(AppScopes.SitesRead)]
    public async Task<IReadOnlyList<SiteCardDto>> Sites([FromQuery] string? query = null)
    {
        var sites = await Mediator.Send(new ListMySitesQuery("all", query, 200));
        var limit = User.TokenSites();
        return limit.Count == 0 ? sites : sites.Where(s => limit.Contains(s.Id)).ToList();
    }

    [HttpGet("sites/{siteId:guid}"), AppScope(AppScopes.SitesRead)]
    public Task<SiteDto> Site(Guid siteId)
    {
        EnsureSite(siteId);
        return Mediator.Send(new GetSiteQuery(siteId));
    }

    [HttpGet("sites/{siteId:guid}/pages"), AppScope(AppScopes.PagesRead)]
    public Task<IReadOnlyList<PageSummaryDto>> Pages(Guid siteId, [FromQuery] string? query = null, [FromQuery] bool? news = null)
    {
        EnsureSite(siteId);
        return Mediator.Send(new ListPagesQuery(siteId, query, news));
    }

    [HttpGet("pages/{pageId:guid}"), AppScope(AppScopes.PagesRead)]
    public async Task<PageDto> Page(Guid pageId)
    {
        await SiteOfAsync("page", pageId);
        return await Mediator.Send(new GetPageQuery(pageId));
    }

    [HttpGet("sites/{siteId:guid}/lists"), AppScope(AppScopes.ListsRead)]
    public Task<IReadOnlyList<ListSummaryDto>> Lists(Guid siteId)
    {
        EnsureSite(siteId);
        return Mediator.Send(new ListSitesListsQuery(siteId));
    }

    [HttpGet("lists/{listId:guid}"), AppScope(AppScopes.ListsRead)]
    public async Task<ListDto> List(Guid listId)
    {
        await SiteOfAsync("list", listId);
        return await Mediator.Send(new GetListQuery(listId));
    }

    /// <summary>Items in id order; pass <c>nextCursor</c> back as <c>cursor</c> for the next page (keyset paging).</summary>
    [HttpGet("lists/{listId:guid}/items"), AppScope(AppScopes.ListsRead)]
    public async Task<ListItemsPage> Items(Guid listId, [FromQuery] string? cursor = null, [FromQuery] string? search = null, [FromQuery] int pageSize = 100)
    {
        await SiteOfAsync("list", listId);
        return await Mediator.Send(new ListItemsQuery(listId, null, null, null, null, search, cursor, 1, Math.Clamp(pageSize, 1, 500), false, true, true));
    }

    [HttpGet("items/{itemId:guid}"), AppScope(AppScopes.ListsRead)]
    public async Task<ListItemsPage> Item(Guid itemId)
    {
        await SiteOfAsync("item", itemId);
        return await Mediator.Send(new GetListItemQuery(itemId));
    }

    [HttpPost("lists/{listId:guid}/items"), AppScope(AppScopes.ListsWrite)]
    public async Task<ListItemDto> AddItem(Guid listId, PublicItemBody body)
    {
        await SiteOfAsync("list", listId);
        return await Mediator.Send(new CreateListItemCommand(listId, body.Values));
    }

    [HttpPatch("items/{itemId:guid}"), AppScope(AppScopes.ListsWrite)]
    public async Task<ListItemDto> UpdateItem(Guid itemId, PublicItemBody body)
    {
        await SiteOfAsync("item", itemId);
        return await Mediator.Send(new UpdateListItemCommand(itemId, body.Values));
    }

    [HttpDelete("lists/{listId:guid}/items/{itemId:guid}"), AppScope(AppScopes.ListsWrite)]
    public async Task<IActionResult> DeleteItem(Guid listId, Guid itemId)
    {
        await SiteOfAsync("list", listId);
        await Mediator.Send(new DeleteListItemsCommand(listId, [itemId]));
        return NoContent();
    }

    [HttpGet("lists/{listId:guid}/webhooks"), AppScope(AppScopes.ListsManage)]
    public async Task<IReadOnlyList<ListWebhookDto>> Webhooks(Guid listId)
    {
        await SiteOfAsync("list", listId);
        return await Mediator.Send(new ListListWebhooksQuery(listId));
    }

    /// <summary>Creates a subscription after the validation handshake; the answer holds the signing secret (shown once).</summary>
    [HttpPost("lists/{listId:guid}/webhooks"), AppScope(AppScopes.ListsManage)]
    public async Task<ListWebhookCreated> AddWebhook(Guid listId, WebhookBody body)
    {
        await SiteOfAsync("list", listId);
        return await Mediator.Send(new CreateListWebhookCommand(listId, body.Url, body.ClientState, body.ExpirationDateTime));
    }

    [HttpPatch("webhooks/{id:guid}"), AppScope(AppScopes.ListsManage)]
    public async Task<IActionResult> RenewWebhook(Guid id, WebhookRenewBody body)
    {
        await SiteOfAsync("webhook", id);
        await Mediator.Send(new RenewListWebhookCommand(id, body.ExpirationDateTime));
        return NoContent();
    }

    [HttpDelete("webhooks/{id:guid}"), AppScope(AppScopes.ListsManage)]
    public async Task<IActionResult> DeleteWebhook(Guid id)
    {
        await SiteOfAsync("webhook", id);
        await Mediator.Send(new DeleteListWebhookCommand(id));
        return NoContent();
    }
}

public sealed record WebPartPackageBody(CustomWebPartManifest Manifest, string Html);

public sealed record WebPartDecisionBody(CustomWebPartStatus Status, string? Note);

public sealed record WebPartSessionBody(string Key, Guid SiteId, Guid? PageId);

public sealed record AppTokenBody(string Name, IReadOnlyList<string> Scopes, IReadOnlyList<Guid>? SiteIds, int Days = 90);

/// <summary>Third-party web parts (Phase 10): submission, administrator approval, sessions (frame address + short-lived token), the sandboxed frame.</summary>
[Route("api/v1/webparts")]
[RequiresProduct(Products.Sites)]
public class CustomWebPartsController : ApiControllerBase
{
    [HttpGet]
    public Task<IReadOnlyList<CustomWebPartDto>> List([FromQuery] bool all = false) => Mediator.Send(new ListCustomWebPartsQuery(all));

    [HttpPost]
    public async Task<IActionResult> Submit(WebPartPackageBody body) => Ok(new { id = await Mediator.Send(new SubmitCustomWebPartCommand(body.Manifest, body.Html)) });

    [HttpPut("{id:guid}/decision")]
    public async Task<IActionResult> Decide(Guid id, WebPartDecisionBody body)
    {
        await Mediator.Send(new DecideCustomWebPartCommand(id, body.Status, body.Note));
        return NoContent();
    }

    [HttpPost("session")]
    public Task<WebPartSession> Session(WebPartSessionBody body) => Mediator.Send(new StartWebPartSessionCommand(body.Key, body.SiteId, body.PageId));

    /// <summary>
    /// The package's HTML with a CSP <c>sandbox</c> (opaque origin: no access to BlueSite cookies, storage or the parent page), loaded through a
    /// signed, expiring address. It talks to BlueSite only with the token it receives by postMessage.
    /// </summary>
    [HttpGet("{id:guid}/frame"), AllowAnonymous]
    [Produces("text/html")]
    public async Task<IActionResult> Frame(Guid id, [FromQuery] long exp, [FromQuery] string sig)
    {
        var html = await Mediator.Send(new GetWebPartFrameQuery(id, exp, sig));
        var h = Response.Headers;
        h["Content-Security-Policy"] = "sandbox allow-scripts allow-forms allow-popups; default-src 'none'; script-src 'unsafe-inline'; style-src 'unsafe-inline'; "
                                       + "img-src data: https:; font-src data: https:; connect-src 'self' https:; frame-ancestors 'self'; base-uri 'none'; form-action 'none'";
        h["Cache-Control"] = "private, max-age=300";
        h["Referrer-Policy"] = "no-referrer";
        return Content(html, "text/html; charset=utf-8");
    }
}

/// <summary>Personal API tokens (managed with a signed-in session only: a token cannot make tokens).</summary>
[Route("api/v1/app-tokens")]
[RequiresProduct(Products.Sites)]
public class AppTokensController : ApiControllerBase
{
    [HttpGet]
    public Task<IReadOnlyList<AppTokenDto>> Mine() => Mediator.Send(new ListMyAppTokensQuery());

    [HttpPost]
    public Task<AppTokenCreated> Create(AppTokenBody body) => Mediator.Send(new CreateAppTokenCommand(body.Name, body.Scopes, body.SiteIds, body.Days));

    [HttpDelete("{id:guid}")]
    public async Task<IActionResult> Revoke(Guid id)
    {
        await Mediator.Send(new RevokeAppTokenCommand(id));
        return NoContent();
    }
}
