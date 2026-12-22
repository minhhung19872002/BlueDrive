using BlueDrive.Api.Infrastructure;
using BlueDrive.Application.Abstractions;
using BlueDrive.Application.Features.Search;
using Microsoft.AspNetCore.Mvc;

namespace BlueDrive.Api.Controllers;

public sealed record BookmarkBody(string Title, string? Url, string? Description, IReadOnlyList<string>? Keywords, IReadOnlyList<Guid>? Audiences, DateTime? ValidFrom, DateTime? ValidTo,
    BlueDrive.Domain.Enums.SearchAnswerKind Kind = BlueDrive.Domain.Enums.SearchAnswerKind.Bookmark, string? StandsFor = null);

public sealed record VerticalBody(Guid? SiteId, string Name, IReadOnlyList<string> Kinds, string? QueryTemplate, int SortOrder = 0);

/// <summary>BlueSite unified search (S-801 … S-805): pages, news, files, list items, sites, people; bookmarks and verticals.</summary>
[Route("api/v1/search")]
[RequiresProduct(Products.Sites)]
public class UnifiedSearchController : ApiControllerBase
{
    [HttpPost("all")]
    public Task<UnifiedSearchResult> Search(UnifiedSearchQuery query) => Mediator.Send(query);

    [HttpGet("suggest")]
    public Task<IReadOnlyList<SearchSuggestion>> Suggest([FromQuery] string q) => Mediator.Send(new SuggestQuery(q ?? ""));

    [HttpGet("verticals")]
    public Task<IReadOnlyList<SearchVerticalDto>> Verticals([FromQuery] Guid? siteId = null) => Mediator.Send(new ListVerticalsQuery(siteId));

    [HttpPost("verticals")]
    public async Task<IActionResult> AddVertical(VerticalBody b) => Ok(new { id = await Mediator.Send(new SaveVerticalCommand(null, b.SiteId, b.Name, b.Kinds, b.QueryTemplate, b.SortOrder)) });

    [HttpPut("verticals/{id:guid}")]
    public async Task<IActionResult> UpdateVertical(Guid id, VerticalBody b) => Ok(new { id = await Mediator.Send(new SaveVerticalCommand(id, b.SiteId, b.Name, b.Kinds, b.QueryTemplate, b.SortOrder)) });

    [HttpDelete("verticals/{id:guid}")]
    public async Task<IActionResult> DeleteVertical(Guid id)
    {
        await Mediator.Send(new DeleteVerticalCommand(id));
        return NoContent();
    }

    [HttpGet("bookmarks")]
    public Task<IReadOnlyList<SearchBookmarkDto>> Bookmarks() => Mediator.Send(new ListBookmarksQuery());

    [HttpPost("bookmarks")]
    public async Task<IActionResult> AddBookmark(BookmarkBody b) =>
        Ok(new { id = await Mediator.Send(new SaveBookmarkCommand(null, b.Title, b.Url, b.Description, b.Keywords, b.Audiences, b.ValidFrom, b.ValidTo, b.Kind, b.StandsFor)) });

    [HttpPut("bookmarks/{id:guid}")]
    public async Task<IActionResult> UpdateBookmark(Guid id, BookmarkBody b) =>
        Ok(new { id = await Mediator.Send(new SaveBookmarkCommand(id, b.Title, b.Url, b.Description, b.Keywords, b.Audiences, b.ValidFrom, b.ValidTo, b.Kind, b.StandsFor)) });

    [HttpDelete("bookmarks/{id:guid}")]
    public async Task<IActionResult> DeleteBookmark(Guid id)
    {
        await Mediator.Send(new DeleteBookmarkCommand(id));
        return NoContent();
    }

    [HttpPost("reindex")]
    public async Task<IActionResult> Reindex() => Ok(new { indexed = await Mediator.Send(new ReindexSearchCommand()) });
}
