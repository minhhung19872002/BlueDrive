using BlueDrive.Api.Infrastructure;
using BlueDrive.Application.Abstractions;
using BlueDrive.Application.Features.Lists;
using BlueDrive.Application.Features.Pages;
using Microsoft.AspNetCore.Mvc;

namespace BlueDrive.Api.Controllers;

public sealed record BoostBody(int? Order, DateTime? Until);

public sealed record OrgNewsBody(bool On);

public sealed record DigestScheduleBody(bool Enabled, string Frequency, int DayOfWeek, string Subject, string? Intro, IReadOnlyList<Guid>? UserIds, IReadOnlyList<Guid>? GroupIds);

public sealed record NewsLinkBody(string Url, string Title, string? Description, Guid? ThumbnailFileId);

public sealed record UrlBody(string Url);

public sealed record HighlightedBody(string Scope, Guid? SiteId, IReadOnlyList<string> Kinds, Guid? AuthorId = null, int? WithinDays = null, string? Search = null,
    string Sort = "modified", int Take = 12);

public sealed record StatsBody(IReadOnlyList<ListFilter>? Filters, string? GroupBy);

public sealed record RegisterBody(bool Register);

public sealed record ManagerBody(Guid? ManagerId);

/// <summary>News (S-501 …), highlighted content, events, people and activity — the data of Phase 4 web parts.</summary>
[Route("api/v1")]
[RequiresProduct(Products.Sites)]
public class NewsController : ApiControllerBase
{
    [HttpGet("news")]
    public Task<IReadOnlyList<NewsItemDto>> News([FromQuery] string source = "all", [FromQuery] Guid[]? siteIds = null, [FromQuery] Guid? authorId = null,
        [FromQuery] string? search = null, [FromQuery] int take = 10, [FromQuery] int skip = 0, [FromQuery] Guid[]? pinnedIds = null,
        [FromQuery] int? withinDays = null, [FromQuery] string[]? propertyKey = null, [FromQuery] string[]? propertyValue = null) =>
        Mediator.Send(new NewsQuery(source, siteIds, authorId, search, take, skip, pinnedIds, withinDays, propertyKey, propertyValue));

    [HttpPut("pages/{id:guid}/boost")]
    public async Task<IActionResult> Boost(Guid id, BoostBody body)
    {
        await Mediator.Send(new BoostNewsCommand(id, body.Order, body.Until));
        return NoContent();
    }

    [HttpPut("sites/{id:guid}/org-news")]
    public async Task<IActionResult> OrgNews(Guid id, OrgNewsBody body)
    {
        await Mediator.Send(new SetOrgNewsSiteCommand(id, body.On));
        return NoContent();
    }

    [HttpPost("link-preview")]
    public Task<LinkPreview> Preview(UrlBody body) => Mediator.Send(new PreviewLinkQuery(body.Url));

    [HttpPost("sites/{id:guid}/news-links")]
    public async Task<IActionResult> NewsLink(Guid id, NewsLinkBody body) =>
        Ok(new { id = await Mediator.Send(new CreateNewsLinkCommand(id, body.Url, body.Title, body.Description, body.ThumbnailFileId)) });

    [HttpPost("news-digests/preview")]
    public async Task<IActionResult> DigestPreview(NewsDigestInput body) => Content(await Mediator.Send(new PreviewNewsDigestQuery(body)), "text/html; charset=utf-8");

    [HttpPost("news-digests")]
    public async Task<IActionResult> Digest(NewsDigestInput body) => Ok(new { sent = await Mediator.Send(new SendNewsDigestCommand(body)) });

    /// <summary>Lịch tự gửi thư tóm tắt tin của site (SP-149); 204 khi chưa đặt.</summary>
    [HttpGet("sites/{id:guid}/news-digest-schedule")]
    public async Task<IActionResult> DigestSchedule(Guid id) => await Mediator.Send(new GetNewsDigestScheduleQuery(id)) is { } s ? Ok(s) : NoContent();

    [HttpPut("sites/{id:guid}/news-digest-schedule")]
    public Task<NewsDigestScheduleDto> SaveDigestSchedule(Guid id, DigestScheduleBody b) =>
        Mediator.Send(new SaveNewsDigestScheduleCommand(id, b.Enabled, b.Frequency, b.DayOfWeek, b.Subject, b.Intro, b.UserIds, b.GroupIds));

    [HttpPost("highlighted-content")]
    public Task<IReadOnlyList<HighlightedItemDto>> Highlighted(HighlightedBody b) =>
        Mediator.Send(new HighlightedContentQuery(b.Scope, b.SiteId, b.Kinds, b.AuthorId, b.WithinDays, b.Search, b.Sort, b.Take));

    [HttpPost("lists/{id:guid}/stats")]
    public Task<ListStatsDto> Stats(Guid id, StatsBody b) => Mediator.Send(new ListStatsQuery(id, b.Filters, b.GroupBy));

    [HttpGet("lists/{id:guid}/events")]
    public Task<IReadOnlyList<EventDto>> Events(Guid id, [FromQuery] DateTime? from = null, [FromQuery] int take = 10) => Mediator.Send(new EventsQuery(id, from, take));

    [HttpGet("hubs/{id:guid}/events")]
    public Task<IReadOnlyList<EventDto>> HubEvents(Guid id, [FromQuery] DateTime? from = null, [FromQuery] int take = 10) => Mediator.Send(new HubEventsQuery(id, from, take));

    [HttpPut("list-items/{id:guid}/registration")]
    public async Task<IActionResult> Register(Guid id, RegisterBody body) => Ok(new { count = await Mediator.Send(new RegisterEventCommand(id, body.Register)) });

    [HttpGet("list-items/{id:guid}/ics")]
    public async Task<IActionResult> Ics(Guid id)
    {
        var (name, content) = await Mediator.Send(new EventIcsQuery(id));
        return File(content, "text/calendar; charset=utf-8", name);
    }

    [HttpGet("people")]
    public Task<IReadOnlyList<PersonCardDto>> People([FromQuery] Guid[] ids) => Mediator.Send(new PeopleQuery(ids));

    [HttpGet("people/{id:guid}/org-chart")]
    public Task<OrgChartDto> OrgChart(Guid id) => Mediator.Send(new OrgChartQuery(id));

    [HttpGet("sites/{id:guid}/activity")]
    public Task<IReadOnlyList<SiteActivityDto>> Activity(Guid id, [FromQuery] int take = 20) => Mediator.Send(new SiteActivityQuery(id, take));
}

/// <summary>The directory's manager relation (org chart), set by user administrators — not a BlueSite licence matter.</summary>
[Route("api/v1/users/{id:guid}/manager")]
public class UserManagerController : ApiControllerBase
{
    [HttpPut]
    public async Task<IActionResult> Set(Guid id, ManagerBody body)
    {
        await Mediator.Send(new SetManagerCommand(id, body.ManagerId));
        return NoContent();
    }
}
