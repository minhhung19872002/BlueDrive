using BlueDrive.Api.Infrastructure;
using BlueDrive.Application.Abstractions;
using BlueDrive.Application.Features.Analytics;
using Microsoft.AspNetCore.Mvc;

namespace BlueDrive.Api.Controllers;

public sealed record ReadTimeBody(int Seconds);

/// <summary>BlueSite analytics (S-211, S-901, S-902): site usage, page analytics, reading time, recomputation.</summary>
[Route("api/v1")]
[RequiresProduct(Products.Sites)]
public class AnalyticsController : ApiControllerBase
{
    [HttpGet("sites/{siteId:guid}/analytics")]
    public Task<SiteAnalyticsDto> Site(Guid siteId, [FromQuery] int days = 30) => Mediator.Send(new GetSiteAnalyticsQuery(siteId, days));

    [HttpGet("pages/{pageId:guid}/analytics")]
    public Task<PageAnalyticsDto> Page(Guid pageId, [FromQuery] int days = 30) => Mediator.Send(new GetPageAnalyticsQuery(pageId, days));

    /// <summary>Sent by the page screen when the reader leaves (fetch keepalive).</summary>
    [HttpPost("page-views/{viewId:guid}/read-time")]
    public async Task<IActionResult> ReadTime(Guid viewId, ReadTimeBody body)
    {
        await Mediator.Send(new RecordReadTimeCommand(viewId, body.Seconds));
        return NoContent();
    }

    [HttpPost("sites/analytics/recompute")]
    public async Task<IActionResult> Recompute([FromQuery] int days = 30) => Ok(new { rows = await Mediator.Send(new RecomputeAnalyticsCommand(days)) });
}
