using System.Text.Json;
using BlueDrive.Api.Infrastructure;
using BlueDrive.Application.Abstractions;
using BlueDrive.Application.Features.Comments;
using BlueDrive.Application.Features.Pages;
using BlueDrive.Domain.Enums;
using Microsoft.AspNetCore.Mvc;

namespace BlueDrive.Api.Controllers;

public sealed record CreatePageBody(string Title, PageLayout Layout, Guid? TemplateId, bool IsNews = false, bool PrivateDraft = false);

public sealed record AutosaveBody(string? Title, string? Description, JsonElement Content, int? LiveEpoch = null, int? LiveSeq = null);
public sealed record LiveUpdateBody(int Epoch, string Data, string? Origin);
public sealed record LiveCompactBody(int Epoch, int UpTo, string Data);

public sealed record CommentBody(string? Comment);

public sealed record PublishBody(string? Comment, DateTime? ScheduledAt);

public sealed record CopyPageBody(Guid TargetSiteId, string Title);

public sealed record TitleBody(string Title);

public sealed record NewsBody(bool IsNews);

public sealed record EmailPageBody(IReadOnlyList<Guid> UserIds, string? Message);

public sealed record DecisionBody(bool Approve, string? Comment);

public sealed record PageCommentBody(Guid? ParentId, string Content, IReadOnlyList<Guid>? Mentions);

public sealed record ViewBody(ViewDevice Device, int? DurationBucket);

/// <summary>Pages of a site (S-201 … S-207, S-210).</summary>
[Route("api/v1/sites/{siteId:guid}")]
[RequiresProduct(Products.Sites)]
public class SitePagesController : ApiControllerBase
{
    [HttpGet("pages")]
    public Task<IReadOnlyList<PageSummaryDto>> List(Guid siteId, [FromQuery] string? query = null, [FromQuery] bool? news = null, [FromQuery] bool templates = false,
        [FromQuery] bool deleted = false) => Mediator.Send(new ListPagesQuery(siteId, query, news, templates, deleted));

    [HttpPost("pages")]
    public Task<PageSummaryDto> Create(Guid siteId, CreatePageBody body) => Mediator.Send(new CreatePageCommand(siteId, body.Title, body.Layout, body.TemplateId, body.IsNews, body.PrivateDraft));

    [HttpGet("pages/by-slug/{slug}")]
    public Task<PageDto> BySlug(Guid siteId, string slug, [FromQuery] string? language = null) => Mediator.Send(new GetPageBySlugQuery(siteId, slug, language));

    [HttpGet("approval-flow")]
    public Task<PageApprovalFlow> ApprovalFlow(Guid siteId) => Mediator.Send(new GetApprovalFlowQuery(siteId));

    [HttpPut("approval-flow")]
    public async Task<IActionResult> SaveApprovalFlow(Guid siteId, PageApprovalFlow flow)
    {
        await Mediator.Send(new SaveApprovalFlowCommand(siteId, flow));
        return NoContent();
    }

    /// <summary>"Tài liệu gần đây" web part data, trimmed to the viewer.</summary>
    [HttpGet("webpart-data/recent-documents")]
    public Task<IReadOnlyList<RecentDocumentDto>> RecentDocuments(Guid siteId, [FromQuery] int count = 10) => Mediator.Send(new RecentDocumentsQuery(siteId, count));
}

[Route("api/v1/pages")]
[RequiresProduct(Products.Sites)]
public class PagesController : ApiControllerBase
{
    /// <summary>mode=view (readers: published version), mode=edit (the working copy, editors).</summary>
    [HttpGet("{id:guid}")]
    public Task<PageDto> Get(Guid id, [FromQuery] string mode = "view") => Mediator.Send(new GetPageQuery(id, mode));

    /// <summary>Takes (or refreshes) the editing lock; 409 with who is editing.</summary>
    [HttpPost("{id:guid}/checkout")]
    public Task<PageLockDto> CheckOut(Guid id) => Mediator.Send(new CheckOutPageCommand(id));

    [HttpDelete("{id:guid}/checkout")]
    public async Task<IActionResult> Release(Guid id, [FromQuery] bool force = false)
    {
        await Mediator.Send(new ReleasePageCommand(id, force));
        return NoContent();
    }

    /// <summary>Auto-save of the working copy (no version).</summary>
    [HttpPut("{id:guid}/content")]
    public Task<JsonElement> Autosave(Guid id, AutosaveBody body) =>
        Mediator.Send(new AutosavePageCommand(id, body.Title, body.Description, body.Content, body.LiveEpoch, body.LiveSeq));

    // ---------- live editing session (Phase 11): the shared document's update log; changes reach the others through /hubs/notifications

    /// <summary>Joins the session: the generation, the working copy and the log so far.</summary>
    [HttpPost("{id:guid}/live")]
    public Task<PageLiveStateDto> JoinLive(Guid id) => Mediator.Send(new JoinPageLiveCommand(id));

    /// <summary>One change; 409 when the session started again (join again).</summary>
    [HttpPost("{id:guid}/live/updates")]
    [RequestSizeLimit(4 * 1024 * 1024)]
    public Task<PageLivePushDto> PushLive(Guid id, LiveUpdateBody body) => Mediator.Send(new PushPageLiveCommand(id, body.Epoch, body.Data, body.Origin));

    [HttpGet("{id:guid}/live/updates")]
    public Task<IReadOnlyList<PageLiveUpdateDto>> PullLive(Guid id, [FromQuery] int epoch, [FromQuery] int after = 0) => Mediator.Send(new PullPageLiveQuery(id, epoch, after));

    [HttpPost("{id:guid}/live/compact")]
    [RequestSizeLimit(24 * 1024 * 1024)]
    public async Task<IActionResult> CompactLive(Guid id, LiveCompactBody body)
    {
        await Mediator.Send(new CompactPageLiveCommand(id, body.Epoch, body.UpTo, body.Data));
        return NoContent();
    }

    [HttpPost("{id:guid}/live/awareness")]
    public async Task<IActionResult> Awareness(Guid id, LiveUpdateBody body)
    {
        await Mediator.Send(new PageAwarenessCommand(id, body.Epoch, body.Data, body.Origin));
        return NoContent();
    }

    [HttpPost("{id:guid}/save-draft")]
    public Task<PageVersionDto> SaveDraft(Guid id, CommentBody body) => Mediator.Send(new SavePageDraftCommand(id, body.Comment));

    [HttpPost("{id:guid}/publish")]
    public Task<PageSummaryDto> Publish(Guid id, PublishBody body) => Mediator.Send(new PublishPageCommand(id, body.Comment, body.ScheduledAt));

    [HttpPost("{id:guid}/unpublish")]
    public async Task<IActionResult> Unpublish(Guid id)
    {
        await Mediator.Send(new UnpublishPageCommand(id));
        return NoContent();
    }

    [HttpPost("{id:guid}/discard")]
    public async Task<IActionResult> Discard(Guid id)
    {
        await Mediator.Send(new DiscardPageCommand(id));
        return NoContent();
    }

    [HttpGet("{id:guid}/versions")]
    public Task<IReadOnlyList<PageVersionDto>> Versions(Guid id) => Mediator.Send(new ListPageVersionsQuery(id));

    [HttpGet("{id:guid}/versions/{versionId:guid}")]
    public Task<JsonElement> Version(Guid id, Guid versionId) => Mediator.Send(new GetPageVersionQuery(id, versionId));

    [HttpGet("{id:guid}/compare")]
    public Task<PageDiffDto> Compare(Guid id, [FromQuery] Guid from, [FromQuery] Guid to) => Mediator.Send(new ComparePageVersionsQuery(id, from, to));

    [HttpPost("{id:guid}/versions/{versionId:guid}/restore")]
    public Task<PageVersionDto> RestoreVersion(Guid id, Guid versionId) => Mediator.Send(new RestorePageVersionCommand(id, versionId));

    [HttpPut("{id:guid}/details")]
    public async Task<IActionResult> Details(Guid id, UpdatePageDetailsCommand cmd)
    {
        await Mediator.Send(cmd with { Id = id });
        return NoContent();
    }

    [HttpDelete("{id:guid}")]
    public async Task<IActionResult> Delete(Guid id)
    {
        await Mediator.Send(new DeletePageCommand(id));
        return NoContent();
    }

    [HttpPost("{id:guid}/restore")]
    public async Task<IActionResult> Restore(Guid id)
    {
        await Mediator.Send(new RestorePageCommand(id));
        return NoContent();
    }

    [HttpPost("{id:guid}/copy")]
    public Task<PageSummaryDto> Copy(Guid id, CopyPageBody body) => Mediator.Send(new CopyPageCommand(id, body.TargetSiteId, body.Title));

    [HttpPost("{id:guid}/set-home")]
    public async Task<IActionResult> SetHome(Guid id)
    {
        await Mediator.Send(new SetHomePageCommand(id));
        return NoContent();
    }

    [HttpPost("{id:guid}/save-as-template")]
    public Task<PageSummaryDto> SaveAsTemplate(Guid id, TitleBody body) => Mediator.Send(new SavePageAsTemplateCommand(id, body.Title));

    [HttpPost("{id:guid}/news")]
    public async Task<IActionResult> News(Guid id, NewsBody body)
    {
        await Mediator.Send(new PromotePageToNewsCommand(id, body.IsNews));
        return NoContent();
    }

    [HttpPost("{id:guid}/email")]
    public Task<int> Email(Guid id, EmailPageBody body) => Mediator.Send(new EmailPageCommand(id, body.UserIds, body.Message));

    [HttpPost("approvals/{approvalId:guid}/decision")]
    public async Task<IActionResult> Decide(Guid approvalId, DecisionBody body)
    {
        await Mediator.Send(new DecidePageApprovalCommand(approvalId, body.Approve, body.Comment));
        return NoContent();
    }

    [HttpPost("{id:guid}/like")]
    public Task<int> Like(Guid id) => Mediator.Send(new LikePageCommand(id, true));

    [HttpDelete("{id:guid}/like")]
    public Task<int> Unlike(Guid id) => Mediator.Send(new LikePageCommand(id, false));

    [HttpGet("{id:guid}/likes")]
    public Task<IReadOnlyList<string>> Likes(Guid id) => Mediator.Send(new ListPageLikesQuery(id));

    [HttpGet("{id:guid}/comments")]
    public Task<IReadOnlyList<CommentDto>> Comments(Guid id) => Mediator.Send(new ListPageCommentsQuery(id));

    [HttpPost("{id:guid}/comments")]
    public Task<CommentDto> AddComment(Guid id, PageCommentBody body) => Mediator.Send(new AddPageCommentCommand(id, body.ParentId, body.Content, body.Mentions));

    [HttpPost("{id:guid}/views")]
    public async Task<IActionResult> View(Guid id, ViewBody body) => Ok(new { id = await Mediator.Send(new RecordPageViewCommand(id, body.Device, body.DurationBucket)) });

    [HttpPost("{id:guid}/save-for-later")]
    public async Task<IActionResult> SaveForLater(Guid id)
    {
        await Mediator.Send(new SavePageForLaterCommand(id, true));
        return NoContent();
    }

    [HttpDelete("{id:guid}/save-for-later")]
    public async Task<IActionResult> Unsave(Guid id)
    {
        await Mediator.Send(new SavePageForLaterCommand(id, false));
        return NoContent();
    }

    [HttpGet("saved-for-later")]
    public Task<IReadOnlyList<SavedPageDto>> Saved() => Mediator.Send(new ListSavedForLaterQuery());

    /// <summary>Web part manifests (properties schema of each type).</summary>
    [HttpGet("web-parts")]
    public Task<JsonElement> WebParts() => Mediator.Send(new ListWebPartsQuery());
}
