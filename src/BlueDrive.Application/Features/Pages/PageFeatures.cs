using BlueDrive.Application.Localization;
using System.Text.Json;
using System.Text.Json.Nodes;
using BlueDrive.Application.Abstractions;
using BlueDrive.Application.Common;
using BlueDrive.Application.Features.Access;
using BlueDrive.Application.Features.Sites;
using BlueDrive.Application.Features.Storage;
using BlueDrive.Application.Settings;
using BlueDrive.Domain.Entities;
using BlueDrive.Domain.Enums;
using BlueDrive.Domain.Permissions;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace BlueDrive.Application.Features.Pages;

// S-201 … S-207, S-210 (spec 6.2 steps 1–7, 10).

public sealed record PageSummaryDto(Guid Id, Guid SiteId, string Slug, string Title, string? Description, PageLayout Layout, PageStatus Status, bool IsNews, bool IsTemplate,
    bool IsHome, string Language, DateTime? PublishedAt, DateTime ModifiedAt, string? AuthorName, string Version, string? EditingBy, DateTime? ScheduledAt,
    bool PrivateDraft = false);

public sealed record PageLockDto(Guid UserId, string Name, DateTime Since, bool Mine);

public sealed record PageApprovalDto(Guid Id, PageApprovalStatus Status, int CurrentStep, JsonElement Steps, DateTime? PublishAt, bool CanDecide, Guid RequestedBy);

public sealed record PageDto(PageSummaryDto Summary, JsonElement Content, bool ShowsDraft, IReadOnlyDictionary<Guid, string> Media, PageRights Rights, PageLockDto? Lock,
    int Likes, bool LikedByMe, int Comments, long Views, bool SavedForLater, bool CommentsEnabled, JsonElement Properties, Guid? ThumbnailFileId,
    PageApprovalDto? Approval, string? PublishedVersion, bool HasUnpublishedChanges, string SiteAlias)
{
    /// <summary>The page in the site's other languages (spec 6.2.8) that the viewer can open, for the language switcher.</summary>
    public IReadOnlyList<PageTranslationDto> Translations { get; init; } = [];
    public IReadOnlyList<Guid> Audiences { get; init; } = [];
    public Guid? TranslationOfId { get; init; }
    public string? TranslationStatus { get; init; }
}

public sealed record PageTranslationDto(Guid PageId, string Language, TranslationStatus? Status, bool Published, Guid? TranslatorId, string? TranslatorName);

public sealed record PageVersionDto(Guid Id, string Version, string Title, Guid? CreatedBy, string? CreatedByName, DateTime CreatedAt, [property: Localized] string? Comment, bool IsPublished);

public sealed record PageDiffDto(string From, string To, bool TitleChanged, string FromTitle, string ToTitle, IReadOnlyList<WebPartDiff> Changes);

/// <param name="Kind">added, removed, changed.</param>
public sealed record WebPartDiff(string WebPartId, string Type, string Kind, string? Before, string? After);

public sealed record ListPagesQuery(Guid SiteId, string? Query = null, bool? News = null, bool Templates = false, bool Deleted = false) : IRequest<IReadOnlyList<PageSummaryDto>>;

/// <param name="PrivateDraft">Only its author sees it until it is first published (S-201).</param>
public sealed record CreatePageCommand(Guid SiteId, string Title, PageLayout Layout, Guid? TemplateId, bool IsNews = false, bool PrivateDraft = false) : IRequest<PageSummaryDto>;

/// <param name="Mode">"view": what readers see (the published version, or the draft for who may see drafts when never published); "edit": the working copy.</param>
public sealed record GetPageQuery(Guid Id, string Mode = "view") : IRequest<PageDto>;

public sealed record GetPageBySlugQuery(Guid SiteId, string Slug, string? Language) : IRequest<PageDto>;

public sealed record CheckOutPageCommand(Guid Id) : IRequest<PageLockDto>;

public sealed record ReleasePageCommand(Guid Id, bool Force) : IRequest<Unit>;

/// <summary>Returns the content as saved (cleaned; Markdown rendered) so the editor shows exactly what readers will get.</summary>
/// <param name="LiveEpoch">With <paramref name="LiveSeq"/>: the live session updates the content contains (Phase 11).</param>
public sealed record AutosavePageCommand(Guid Id, string? Title, string? Description, JsonElement Content, int? LiveEpoch = null, int? LiveSeq = null) : IRequest<JsonElement>;

public sealed record SavePageDraftCommand(Guid Id, string? Comment) : IRequest<PageVersionDto>;

public sealed record PublishPageCommand(Guid Id, string? Comment, DateTime? ScheduledAt) : IRequest<PageSummaryDto>;

public sealed record UnpublishPageCommand(Guid Id) : IRequest<Unit>;

public sealed record DiscardPageCommand(Guid Id) : IRequest<Unit>;

public sealed record ListPageVersionsQuery(Guid Id) : IRequest<IReadOnlyList<PageVersionDto>>;

public sealed record GetPageVersionQuery(Guid Id, Guid VersionId) : IRequest<JsonElement>;

public sealed record ComparePageVersionsQuery(Guid Id, Guid From, Guid To) : IRequest<PageDiffDto>;

public sealed record RestorePageVersionCommand(Guid Id, Guid VersionId) : IRequest<PageVersionDto>;

public sealed record UpdatePageDetailsCommand(Guid Id, string Title, string Slug, string? Description, Guid? ThumbnailFileId, bool CommentsEnabled,
    Dictionary<string, JsonElement>? Properties) : IRequest<Unit>;

public sealed record DeletePageCommand(Guid Id) : IRequest<Unit>;

public sealed record RestorePageCommand(Guid Id) : IRequest<Unit>;

public sealed record CopyPageCommand(Guid Id, Guid TargetSiteId, string Title) : IRequest<PageSummaryDto>;

public sealed record SetHomePageCommand(Guid Id) : IRequest<Unit>;

public sealed record SavePageAsTemplateCommand(Guid Id, string Title) : IRequest<PageSummaryDto>;

public sealed record PromotePageToNewsCommand(Guid Id, bool IsNews) : IRequest<Unit>;

public sealed record EmailPageCommand(Guid Id, IReadOnlyList<Guid> UserIds, string? Message) : IRequest<int>;

public sealed record DecidePageApprovalCommand(Guid ApprovalId, bool Approve, string? Comment) : IRequest<Unit>;

public sealed record GetApprovalFlowQuery(Guid SiteId) : IRequest<PageApprovalFlow>;

public sealed record SaveApprovalFlowCommand(Guid SiteId, PageApprovalFlow Flow) : IRequest<Unit>;

public sealed record ListWebPartsQuery : IRequest<JsonElement>;

public sealed class PageHandlers(IAppDbContext db, PageAccess access, SiteAccess siteAccess, IPageStore store, AccessFilter filter, IItemPermissionService engine,
    IContentTicketService tickets, IContentSanitizer sanitizer, ISettingsService settings, IEmailSender email, IAuditLogger audit, TimeProvider clock,
    PageLiveSessions live, ISensitiveDataProtector pii, Microsoft.Extensions.Configuration.IConfiguration config)
    : IRequestHandler<ListPagesQuery, IReadOnlyList<PageSummaryDto>>, IRequestHandler<CreatePageCommand, PageSummaryDto>, IRequestHandler<GetPageQuery, PageDto>,
      IRequestHandler<GetPageBySlugQuery, PageDto>, IRequestHandler<CheckOutPageCommand, PageLockDto>, IRequestHandler<ReleasePageCommand, Unit>,
      IRequestHandler<AutosavePageCommand, JsonElement>, IRequestHandler<SavePageDraftCommand, PageVersionDto>, IRequestHandler<PublishPageCommand, PageSummaryDto>,
      IRequestHandler<UnpublishPageCommand, Unit>, IRequestHandler<DiscardPageCommand, Unit>, IRequestHandler<ListPageVersionsQuery, IReadOnlyList<PageVersionDto>>,
      IRequestHandler<GetPageVersionQuery, JsonElement>, IRequestHandler<ComparePageVersionsQuery, PageDiffDto>, IRequestHandler<RestorePageVersionCommand, PageVersionDto>,
      IRequestHandler<UpdatePageDetailsCommand, Unit>, IRequestHandler<DeletePageCommand, Unit>, IRequestHandler<RestorePageCommand, Unit>,
      IRequestHandler<CopyPageCommand, PageSummaryDto>, IRequestHandler<SetHomePageCommand, Unit>, IRequestHandler<SavePageAsTemplateCommand, PageSummaryDto>,
      IRequestHandler<PromotePageToNewsCommand, Unit>, IRequestHandler<EmailPageCommand, int>, IRequestHandler<DecidePageApprovalCommand, Unit>,
      IRequestHandler<GetApprovalFlowQuery, PageApprovalFlow>, IRequestHandler<SaveApprovalFlowCommand, Unit>, IRequestHandler<ListWebPartsQuery, JsonElement>
{
    private static string Ver(int major, int minor) => $"{major}.{minor}";

    private async Task<Dictionary<Guid, string>> NamesAsync(IEnumerable<Guid?> ids, CancellationToken ct)
    {
        var list = ids.Where(i => i.HasValue).Select(i => i!.Value).Distinct().ToList();
        return await db.Users.AsNoTracking().Where(u => list.Contains(u.Id)).ToDictionaryAsync(u => u.Id, u => u.FullName, ct);
    }

    private PageSummaryDto Summary(Page p, Site site, IReadOnlyDictionary<Guid, string> names) => new(p.Id, p.SiteId, p.Slug, p.Title, p.Description, p.Layout, p.Status,
        p.IsNews, p.IsTemplate, site.HomePageId == p.Id, p.Language, p.PublishedAt, p.UpdatedAt ?? p.CreatedAt,
        p.CreatedBy is { } c ? names.GetValueOrDefault(c) : null, Ver(p.Major, p.Minor),
        p.CheckedOutBy is { } h && p.CheckedOutAt > clock.GetUtcNow().UtcDateTime - IPageStore.LockLifetime ? names.GetValueOrDefault(h) : null, p.ScheduledAt,
        p.IsPrivateDraft && p.PublishedVersionId == null);

    // ------------------------------------------------------------------------------------------------ listing

    public async Task<IReadOnlyList<PageSummaryDto>> Handle(ListPagesQuery q, CancellationToken ct)
    {
        var (site, _) = await siteAccess.LoadAsync(q.SiteId, ct);
        await siteAccess.DemandReadAsync(site, ct);
        var viewer = await filter.ForAsync(access.UserId, ct);
        IQueryable<Page> rows;
        if (q.Deleted)
        {
            // Deleted pages: for who may delete pages (site owners, administrators).
            if (!(await siteAccess.RightsAsync(site, ct)).Rights.Has(AccessRight.ManageSpace) && !await siteAccess.IsSiteAdminAsync(ct))
                throw new ForbiddenException("Chỉ chủ sở hữu site xem được trang đã xoá.");
            rows = db.Pages.AsNoTracking().Where(p => p.SiteId == site.Id && p.DeletedAt != null);
        }
        else
        {
            // Trimmed in SQL (spec 0.2.3): visible nodes, and drafts only for their author and who may edit, approve or see drafts; a private
            // draft only for its author (the engine's rule, Restrictions.Apply).
            var visible = filter.Visible(viewer);
            var reviewing = filter.Scopes(viewer, AccessRight.AddAndCustomizePages | AccessRight.EditItems | AccessRight.ApproveItems | AccessRight.ApprovePages | AccessRight.ViewDrafts);
            var reviewable = db.Securables.Where(s => reviewing.Contains(s.AclScopeId)).Select(s => s.Id);
            var uid = access.UserId;
            rows = db.Pages.AsNoTracking().Where(p => p.SiteId == site.Id && p.DeletedAt == null && visible.Contains(p.Id)
                                                      && (p.PublishedVersionId != null || p.CreatedBy == uid || (reviewable.Contains(p.Id) && !p.IsPrivateDraft)));
        }
        rows = rows.Where(p => p.IsTemplate == q.Templates);
        if (q.News is { } news) rows = rows.Where(p => p.IsNews == news);
        if (!string.IsNullOrWhiteSpace(q.Query))
        {
            var term = q.Query.Trim().ToLower();
            rows = rows.Where(p => DbFn.Unaccent(p.Title.ToLower()).Contains(DbFn.Unaccent(term)) || p.Slug.Contains(term));
        }
        var list = await rows.OrderByDescending(p => p.UpdatedAt ?? p.CreatedAt).ThenBy(p => p.Id).Take(1000).ToListAsync(ct);
        var names = await NamesAsync(list.Select(p => p.CreatedBy).Concat(list.Select(p => p.CheckedOutBy)), ct);
        return list.Select(p => Summary(p, site, names)).ToList();
    }

    public async Task<JsonElement> Handle(ListWebPartsQuery q, CancellationToken ct)
    {
        await Task.CompletedTask;
        return JsonSerializer.SerializeToElement(WebPartRegistry.Manifests());
    }

    // ------------------------------------------------------------------------------------------------ creating, reading

    public async Task<PageSummaryDto> Handle(CreatePageCommand cmd, CancellationToken ct)
    {
        var (site, _) = await siteAccess.LoadAsync(cmd.SiteId, ct);
        var lib = await engine.GetWithLockAsync(access.UserId, site.PagesLibraryId, ct);
        if (!lib.Rights.Has(AccessRight.ViewItems)) throw new NotFoundException("Không tìm thấy site.");
        if (!lib.Rights.Has(AccessRight.AddAndCustomizePages)) throw new ForbiddenException("Bạn không có quyền tạo trang trong site.");
        if (lib.Locked) throw new AppException("Site đang ở chế độ chỉ đọc.", 423);
        JsonObject? content = null;
        var layout = cmd.Layout;
        if (cmd.TemplateId is { } tid)
        {
            var template = await db.Pages.AsNoTracking().FirstOrDefaultAsync(p => p.Id == tid && p.SiteId == site.Id && p.IsTemplate && p.DeletedAt == null, ct)
                           ?? throw new NotFoundException("Không tìm thấy mẫu trang.");
            content = PageContent.Parse(template.Content);
            layout = template.Layout;
        }
        var page = await store.CreateAsync(site, cmd.Title, layout, content, null, cmd.IsNews, ct, privateDraft: cmd.PrivateDraft);
        await audit.LogAsync(new AuditEntry(AuditAction.Create, ResourceType.Page, page.Id, page.Title, site.SpaceId,
            new { site = site.Id, page.Layout, template = cmd.TemplateId, privateDraft = cmd.PrivateDraft }), ct);
        return Summary(page, site, await NamesAsync([page.CreatedBy], ct));
    }

    public async Task<PageDto> Handle(GetPageBySlugQuery q, CancellationToken ct)
    {
        var slug = SiteAliases.Normalize(q.Slug);
        var candidates = await db.Pages.AsNoTracking().Where(p => p.SiteId == q.SiteId && p.Slug == slug && p.DeletedAt == null).Select(p => new { p.Id, p.Language }).ToListAsync(ct);
        var preferred = candidates.FirstOrDefault(c => c.Language == q.Language);
        var id = preferred is not null && await engine.HasAsync(access.UserId, preferred.Id, AccessRight.ViewItems, ct) ? preferred.Id
            : (candidates.FirstOrDefault(c => c.Language != q.Language) ?? candidates.FirstOrDefault())?.Id ?? throw new NotFoundException("Không tìm thấy trang.");
        return await Handle(new GetPageQuery(id), ct);
    }

    public async Task<PageDto> Handle(GetPageQuery q, CancellationToken ct)
    {
        var (page, site) = await access.LoadAsync(q.Id, ct);
        var rights = await access.PageRightsAsync(page, ct);
        var uid = access.UserId;
        var (rawRights, _) = await access.RightsAsync(page, ct);
        var seesDrafts = rights.Edit || rights.Approve || rawRights.Has(AccessRight.ViewDrafts) || page.CreatedBy == uid;
        JsonObject content;
        bool showsDraft;
        if (q.Mode == "edit")
        {
            if (!rights.Edit) throw new ForbiddenException("Bạn không có quyền sửa trang.");
            content = PageContent.Parse(page.Content);
            showsDraft = true;
        }
        else if (page.PublishedVersionId is { } pv)
        {
            var v = await db.PageVersions.AsNoTracking().FirstAsync(x => x.Id == pv, ct);
            content = PageContent.Parse(v.Content);
            showsDraft = false;
        }
        else
        {
            if (!seesDrafts) throw new NotFoundException("Không tìm thấy trang.");
            content = PageContent.Parse(page.Content);
            showsDraft = true;
        }
        var viewer = await filter.ForAsync(uid, ct);
        // Editors see every section and web part (with their audiences); readers only theirs (spec 6.2.9).
        if (q.Mode != "edit") content = PageContent.ForViewer(content, viewer.Principals);
        // Readers get the text cleaned again before it is shown (spec 0.2.4).
        content = PageContent.Validate(content, sanitizer, new WebPartContext(await settings.GetAsync(SettingKeys.SitesEmbedHosts, SettingKeys.DefaultOf<string[]>(SettingKeys.SitesEmbedHosts), ct)));
        var media = new Dictionary<Guid, string>();
        foreach (var fid in PageContent.FileIds(content).Append(page.ThumbnailFileId ?? Guid.Empty).Where(g => g != Guid.Empty))
            if (await engine.HasAsync(uid, fid, AccessRight.OpenItems, ct)) media[fid] = ThumbnailUrls.For(tickets, uid, fid, large: true);
        var names = await NamesAsync([page.CreatedBy, page.CheckedOutBy], ct);
        var live = page.CheckedOutBy is { } holder && page.CheckedOutAt > clock.GetUtcNow().UtcDateTime - IPageStore.LockLifetime;
        var lockDto = live ? new PageLockDto(page.CheckedOutBy!.Value, names.GetValueOrDefault(page.CheckedOutBy!.Value, ""), page.CheckedOutAt!.Value, page.CheckedOutBy == uid) : null;
        var commentsOn = await settings.GetAsync(SettingKeys.SitesPageComments, true, ct) && page.CommentsEnabled && page.Layout != PageLayout.Home;
        PageApprovalDto? approval = null;
        if (await db.PageApprovals.AsNoTracking().Where(a => a.PageId == page.Id && a.Status == PageApprovalStatus.Pending).FirstOrDefaultAsync(ct) is { } ap && seesDrafts)
        {
            var steps = JsonSerializer.Deserialize<List<ApprovalStepState>>(ap.Steps, SiteJson.Options) ?? [];
            var step = steps.ElementAtOrDefault(ap.CurrentStep);
            var canDecide = step is not null && (step.Approvers.Count > 0 ? step.Approvers.Contains(uid) && rights.Approve || step.Approvers.Contains(uid) : rights.Approve);
            approval = new PageApprovalDto(ap.Id, ap.Status, ap.CurrentStep, JsonDocument.Parse(ap.Steps).RootElement.Clone(), ap.PublishAt, canDecide, ap.RequestedBy);
        }
        var published = page.PublishedVersionId is { } pid
            ? await db.PageVersions.AsNoTracking().Where(v => v.Id == pid).Select(v => v.Major + ".0").FirstOrDefaultAsync(ct) : null;
        return new PageDto(Summary(page, site, names), JsonSerializer.SerializeToElement(content), showsDraft, media, rights, lockDto,
            await db.PageLikes.CountAsync(l => l.PageId == page.Id, ct), await db.PageLikes.AnyAsync(l => l.PageId == page.Id && l.UserId == uid, ct),
            await db.Comments.CountAsync(c => c.FileId == page.Id && !c.IsDeleted, ct), await db.PageViews.LongCountAsync(v => v.PageId == page.Id, ct),
            await db.SavedForLater.AnyAsync(s => s.PageId == page.Id && s.UserId == uid && s.DeletedAt == null, ct), commentsOn,
            JsonDocument.Parse(page.Properties).RootElement.Clone(), page.ThumbnailFileId, approval, published,
            seesDrafts && page.PublishedVersionId is not null && page.Minor > 0, site.UrlAlias)
        {
            Translations = await PageTranslations.VisibleAsync(db, engine, uid, page, ct),
            Audiences = page.Audiences,
            TranslationOfId = page.TranslationOfId,
            TranslationStatus = page.TranslationStatus is { } ts ? System.Text.Json.JsonNamingPolicy.SnakeCaseLower.ConvertName(ts.ToString()) : null,
        };
    }

    // ------------------------------------------------------------------------------------------------ editing (lock, auto-save, draft, publish)

    public async Task<PageLockDto> Handle(CheckOutPageCommand cmd, CancellationToken ct)
    {
        var (page, _) = await access.LoadAsync(cmd.Id, ct);
        await access.DemandEditAsync(page, ct);
        var (ok, holder) = await store.CheckOutAsync(page, access.UserId, ct);
        var names = await NamesAsync([holder], ct);
        if (!ok) throw new ConflictException($"{names.GetValueOrDefault(holder ?? Guid.Empty, "Người khác")} đang sửa trang này.");
        return new PageLockDto(access.UserId, names.GetValueOrDefault(access.UserId, ""), page.CheckedOutAt!.Value, true);
    }

    public async Task<Unit> Handle(ReleasePageCommand cmd, CancellationToken ct)
    {
        var (page, _) = await access.LoadAsync(cmd.Id, ct);
        await access.DemandEditAsync(page, ct);
        if (page.CheckedOutBy is { } holder && holder != access.UserId)
        {
            if (!cmd.Force || !(await access.PageRightsAsync(page, ct)).Unlock) throw new ForbiddenException("Chỉ người đang sửa hoặc người quản lý thiết kế site mở khoá được trang.");
            await audit.LogAsync(new AuditEntry(AuditAction.ConfigChange, ResourceType.Page, page.Id, page.Title, null, new { unlocked = holder }), ct);
        }
        await store.ReleaseAsync(page, ct);
        return Unit.Value;
    }

    public async Task<JsonElement> Handle(AutosavePageCommand cmd, CancellationToken ct)
    {
        var (page, _) = await access.LoadAsync(cmd.Id, ct);
        await access.DemandEditAsync(page, ct);
        var content = JsonNode.Parse(cmd.Content.GetRawText()) as JsonObject ?? throw new AppException("Nội dung trang không hợp lệ.");
        var saved = await store.AutosaveAsync(page, access.UserId, cmd.Title, cmd.Description, content, ct);
        if (cmd is { LiveEpoch: { } epoch, LiveSeq: { } seq }) await live.SavedAsync(page.Id, epoch, seq, ct);
        return JsonSerializer.SerializeToElement(saved);
    }

    public async Task<PageVersionDto> Handle(SavePageDraftCommand cmd, CancellationToken ct)
    {
        var (page, _) = await access.LoadAsync(cmd.Id, ct);
        await access.DemandEditAsync(page, ct);
        var v = await store.SaveDraftAsync(page, access.UserId, cmd.Comment, ct);
        await audit.LogAsync(new AuditEntry(AuditAction.Edit, ResourceType.Page, page.Id, page.Title, null, new { draft = Ver(v.Major, v.Minor) }), ct);
        return await VersionDtoAsync(v, page, ct);
    }

    private async Task<PageVersionDto> VersionDtoAsync(PageVersion v, Page page, CancellationToken ct)
    {
        var names = await NamesAsync([v.CreatedBy], ct);
        return new PageVersionDto(v.Id, Ver(v.Major, v.Minor), v.Title, v.CreatedBy, v.CreatedBy is { } c ? names.GetValueOrDefault(c) : null, v.CreatedAt, v.Comment,
            v.Id == page.PublishedVersionId);
    }

    public async Task<PageSummaryDto> Handle(PublishPageCommand cmd, CancellationToken ct)
    {
        var (page, site) = await access.LoadAsync(cmd.Id, ct);
        await access.DemandEditAsync(page, ct);
        if (page.IsTemplate) throw new AppException("Mẫu trang không xuất bản.");
        var approval = await store.PublishAsync(page, access.UserId, cmd.Comment, cmd.ScheduledAt, ct);
        await audit.LogAsync(new AuditEntry(AuditAction.Edit, ResourceType.Page, page.Id, page.Title, site.SpaceId,
            new { publish = approval is null ? (page.Status == PageStatus.Scheduled ? "scheduled" : "now") : "approval", cmd.ScheduledAt }), ct);
        return Summary(page, site, await NamesAsync([page.CreatedBy], ct));
    }

    public async Task<Unit> Handle(UnpublishPageCommand cmd, CancellationToken ct)
    {
        var (page, site) = await access.LoadAsync(cmd.Id, ct);
        await access.DemandEditAsync(page, ct);
        if (site.HomePageId == page.Id) throw new AppException("Không bỏ xuất bản được trang chủ của site.");
        await store.UnpublishAsync(page, ct);
        await audit.LogAsync(new AuditEntry(AuditAction.Edit, ResourceType.Page, page.Id, page.Title, site.SpaceId, new { unpublished = true }), ct);
        return Unit.Value;
    }

    public async Task<Unit> Handle(DiscardPageCommand cmd, CancellationToken ct)
    {
        var (page, _) = await access.LoadAsync(cmd.Id, ct);
        await access.DemandEditAsync(page, ct);
        // Co-authoring (Phase 11): discarding drops the session's changes for everyone; the others are told and start again from the draft.
        await store.DiscardAsync(page, ct);
        return Unit.Value;
    }

    // ------------------------------------------------------------------------------------------------ versions

    public async Task<IReadOnlyList<PageVersionDto>> Handle(ListPageVersionsQuery q, CancellationToken ct)
    {
        var (page, _) = await access.LoadAsync(q.Id, ct);
        var (rights, _) = await access.RightsAsync(page, ct);
        // Readers see the published versions; editors, approvers and who sees drafts see the minor ones too (like files).
        var drafts = rights.Has(AccessRight.AddAndCustomizePages) || rights.Has(AccessRight.ApprovePages) || rights.Has(AccessRight.ViewDrafts);
        if (!rights.Has(AccessRight.ViewVersions)) throw new ForbiddenException("Bạn không có quyền xem các phiên bản.");
        var rows = await db.PageVersions.AsNoTracking().Where(v => v.PageId == page.Id && (drafts || v.Minor == 0)).OrderByDescending(v => v.Major).ThenByDescending(v => v.Minor)
            .ToListAsync(ct);
        var names = await NamesAsync(rows.Select(v => v.CreatedBy), ct);
        return rows.Select(v => new PageVersionDto(v.Id, Ver(v.Major, v.Minor), v.Title, v.CreatedBy, v.CreatedBy is { } c ? names.GetValueOrDefault(c) : null, v.CreatedAt,
            v.Comment, v.Id == page.PublishedVersionId)).ToList();
    }

    private async Task<PageVersion> VersionAsync(Page page, Guid versionId, CancellationToken ct)
    {
        var (rights, _) = await access.RightsAsync(page, ct);
        var v = await db.PageVersions.AsNoTracking().FirstOrDefaultAsync(x => x.Id == versionId && x.PageId == page.Id, ct) ?? throw new NotFoundException("Không tìm thấy phiên bản.");
        var drafts = rights.Has(AccessRight.AddAndCustomizePages) || rights.Has(AccessRight.ApprovePages) || rights.Has(AccessRight.ViewDrafts);
        if (!rights.Has(AccessRight.ViewVersions) || (v.Minor != 0 && !drafts)) throw new NotFoundException("Không tìm thấy phiên bản.");
        return v;
    }

    public async Task<JsonElement> Handle(GetPageVersionQuery q, CancellationToken ct)
    {
        var (page, _) = await access.LoadAsync(q.Id, ct);
        var v = await VersionAsync(page, q.VersionId, ct);
        var viewer = await filter.ForAsync(access.UserId, ct);
        return JsonSerializer.SerializeToElement(PageContent.ForViewer(PageContent.Parse(v.Content), viewer.Principals));
    }

    /// <summary>Two versions side by side (S-205): title, web parts added / removed / changed, with their text before and after.</summary>
    public async Task<PageDiffDto> Handle(ComparePageVersionsQuery q, CancellationToken ct)
    {
        var (page, _) = await access.LoadAsync(q.Id, ct);
        var a = await VersionAsync(page, q.From, ct);
        var b = await VersionAsync(page, q.To, ct);
        var before = PageContent.Texts(PageContent.Parse(a.Content), sanitizer).ToDictionary(x => x.WebPartId);
        var after = PageContent.Texts(PageContent.Parse(b.Content), sanitizer).ToDictionary(x => x.WebPartId);
        var changes = new List<WebPartDiff>();
        foreach (var (id, x) in before)
            if (!after.TryGetValue(id, out var y)) changes.Add(new WebPartDiff(id, x.Type, "removed", x.Text, null));
            else if (x.Text != y.Text || x.Type != y.Type) changes.Add(new WebPartDiff(id, y.Type, "changed", x.Text, y.Text));
        foreach (var (id, y) in after.Where(kv => !before.ContainsKey(kv.Key))) changes.Add(new WebPartDiff(id, y.Type, "added", null, y.Text));
        // Same text but other properties (image, layout, settings): compared on the whole web part.
        var rawA = WebParts(PageContent.Parse(a.Content));
        var rawB = WebParts(PageContent.Parse(b.Content));
        foreach (var (id, wa) in rawA)
            if (rawB.TryGetValue(id, out var wb) && !JsonNode.DeepEquals(wa, wb) && changes.All(c => c.WebPartId != id))
                changes.Add(new WebPartDiff(id, wb["type"]?.GetValue<string>() ?? "", "changed", null, null));
        return new PageDiffDto(Ver(a.Major, a.Minor), Ver(b.Major, b.Minor), a.Title != b.Title, a.Title, b.Title, changes);
    }

    private static Dictionary<string, JsonObject> WebParts(JsonObject content) =>
        (content["sections"] as JsonArray ?? []).OfType<JsonObject>().SelectMany(s => (s["columns"] as JsonArray ?? []).OfType<JsonObject>())
        .SelectMany(c => (c["webParts"] as JsonArray ?? []).OfType<JsonObject>()).Where(w => w["id"] is not null)
        .GroupBy(w => w["id"]!.GetValue<string>()).ToDictionary(g => g.Key, g => g.First());

    public async Task<PageVersionDto> Handle(RestorePageVersionCommand cmd, CancellationToken ct)
    {
        var (page, _) = await access.LoadAsync(cmd.Id, ct);
        await access.DemandEditAsync(page, ct);
        var v = await VersionAsync(page, cmd.VersionId, ct);
        var restored = await store.RestoreVersionAsync(page, v, access.UserId, ct);
        await audit.LogAsync(new AuditEntry(AuditAction.VersionRestore, ResourceType.Page, page.Id, page.Title, null, new { from = Ver(v.Major, v.Minor), to = Ver(restored.Major, restored.Minor) }), ct);
        return await VersionDtoAsync(restored, page, ct);
    }

    // ------------------------------------------------------------------------------------------------ page operations (S-207)

    public async Task<Unit> Handle(UpdatePageDetailsCommand cmd, CancellationToken ct)
    {
        var (page, _) = await access.LoadAsync(cmd.Id, ct);
        await access.DemandEditAsync(page, ct);
        if (cmd.ThumbnailFileId is { } thumb && !await engine.HasAsync(access.UserId, thumb, AccessRight.OpenItems, ct)) throw new AppException("Không mở được ảnh đại diện đã chọn.");
        await store.UpdateDetailsAsync(page, cmd.Title, cmd.Slug, cmd.Description, cmd.ThumbnailFileId, cmd.CommentsEnabled, cmd.Properties, ct);
        await audit.LogAsync(new AuditEntry(AuditAction.Edit, ResourceType.Page, page.Id, page.Title, null, new { details = new { cmd.Title, cmd.Slug, cmd.CommentsEnabled } }), ct);
        return Unit.Value;
    }

    public async Task<Unit> Handle(DeletePageCommand cmd, CancellationToken ct)
    {
        var (page, site) = await access.LoadAsync(cmd.Id, ct);
        if (!(await access.PageRightsAsync(page, ct)).Delete) throw new ForbiddenException("Chỉ chủ sở hữu site và quản trị viên xoá được trang.");
        if (site.HomePageId == page.Id) throw new AppException("Không xoá được trang chủ của site: hãy đặt trang khác làm trang chủ trước.");
        await store.DeleteAsync(page, ct);
        await audit.LogAsync(new AuditEntry(AuditAction.Delete, ResourceType.Page, page.Id, page.Title, site.SpaceId), ct);
        return Unit.Value;
    }

    public async Task<Unit> Handle(RestorePageCommand cmd, CancellationToken ct)
    {
        var (page, site) = await access.LoadAsync(cmd.Id, ct, includeDeleted: true);
        if (page.DeletedAt is null) throw new AppException("Trang không ở trong thùng rác.");
        if (!(await access.PageRightsAsync(page, ct)).Delete) throw new ForbiddenException("Chỉ chủ sở hữu site và quản trị viên khôi phục được trang.");
        await store.RestoreAsync(page, ct);
        await audit.LogAsync(new AuditEntry(AuditAction.Restore, ResourceType.Page, page.Id, page.Title, site.SpaceId), ct);
        return Unit.Value;
    }

    public async Task<PageSummaryDto> Handle(CopyPageCommand cmd, CancellationToken ct)
    {
        var (page, _) = await access.LoadAsync(cmd.Id, ct);
        var (rights, _) = await access.RightsAsync(page, ct);
        if (!rights.Has(AccessRight.AddAndCustomizePages) && page.PublishedVersionId is null) throw new NotFoundException("Không tìm thấy trang.");
        var (target, _) = await siteAccess.LoadAsync(cmd.TargetSiteId, ct);
        var lib = await engine.GetWithLockAsync(access.UserId, target.PagesLibraryId, ct);
        if (!lib.Rights.Has(AccessRight.AddAndCustomizePages) || lib.Locked) throw new ForbiddenException("Bạn không có quyền tạo trang trong site đích.");
        // A reader copies what they can read (the published version); an editor the working copy.
        var source = page;
        if (!rights.Has(AccessRight.AddAndCustomizePages) && page.PublishedVersionId is { } pv)
        {
            var v = await db.PageVersions.AsNoTracking().FirstAsync(x => x.Id == pv, ct);
            source = new Page { Layout = page.Layout, Content = v.Content, Language = page.Language, IsNews = page.IsNews, SiteId = page.SiteId };
        }
        var copy = await store.CopyAsync(source, target, cmd.Title, access.UserId, ct);
        await audit.LogAsync(new AuditEntry(AuditAction.Copy, ResourceType.Page, copy.Id, copy.Title, target.SpaceId, new { from = page.Id }), ct);
        return Summary(copy, target, await NamesAsync([copy.CreatedBy], ct));
    }

    public async Task<Unit> Handle(SetHomePageCommand cmd, CancellationToken ct)
    {
        var (page, site) = await access.LoadAsync(cmd.Id, ct);
        await access.DemandAsync(page, AccessRight.ManageSiteDesign, "Bạn không có quyền đặt trang chủ của site.", ct);
        if (page.PublishedVersionId is null) throw new AppException("Hãy xuất bản trang trước khi đặt làm trang chủ.");
        if (page.IsTemplate || page.IsNews) throw new AppException("Mẫu trang và tin không làm trang chủ được.");
        var tracked = await db.Sites.FirstAsync(s => s.Id == site.Id, ct);
        tracked.HomePageId = page.Id;
        await db.SaveChangesAsync(ct);
        await audit.LogAsync(new AuditEntry(AuditAction.ConfigChange, ResourceType.Site, site.Id, site.UrlAlias, site.SpaceId, new { homePage = page.Id }), ct);
        return Unit.Value;
    }

    public async Task<PageSummaryDto> Handle(SavePageAsTemplateCommand cmd, CancellationToken ct)
    {
        var (page, site) = await access.LoadAsync(cmd.Id, ct);
        await access.DemandEditAsync(page, ct);
        var template = await store.CopyAsync(page, site, cmd.Title, access.UserId, ct);
        template.IsTemplate = true;
        template.IsNews = false;
        await db.SaveChangesAsync(ct);
        await audit.LogAsync(new AuditEntry(AuditAction.Create, ResourceType.Page, template.Id, template.Title, site.SpaceId, new { templateFrom = page.Id }), ct);
        return Summary(template, site, await NamesAsync([template.CreatedBy], ct));
    }

    public async Task<Unit> Handle(PromotePageToNewsCommand cmd, CancellationToken ct)
    {
        var (page, site) = await access.LoadAsync(cmd.Id, ct);
        await access.DemandEditAsync(page, ct);
        if (site.HomePageId == page.Id && cmd.IsNews) throw new AppException("Trang chủ không chuyển thành tin được.");
        page.IsNews = cmd.IsNews;
        await db.SaveChangesAsync(ct);
        await audit.LogAsync(new AuditEntry(AuditAction.Edit, ResourceType.Page, page.Id, page.Title, site.SpaceId, new { news = cmd.IsNews }), ct);
        return Unit.Value;
    }

    /// <summary>"Gửi qua email" (S-207): a link and a message to people who can already open the page (it grants nothing, like SharePoint).</summary>
    public async Task<int> Handle(EmailPageCommand cmd, CancellationToken ct)
    {
        var (page, site) = await access.LoadAsync(cmd.Id, ct);
        await access.RightsAsync(page, ct);
        if (cmd.UserIds.Count is 0 or > 100) throw new AppException("Chọn từ 1 đến 100 người nhận.");
        var me = await db.Users.AsNoTracking().Where(u => u.Id == access.UserId).Select(u => u.FullName).FirstAsync(ct);
        var people = await db.Users.AsNoTracking().Where(u => cmd.UserIds.Contains(u.Id) && u.IsActive).Select(u => new { u.Id, u.Email }).ToListAsync(ct);
        var message = sanitizer.Text(cmd.Message, 2000);
        var baseUrl = (config["App:PublicBaseUrl"] ?? "http://localhost").TrimEnd('/');
        var sent = 0;
        foreach (var p in people)
        {
            var to = pii.Unprotect(p.Email);
            if (string.IsNullOrWhiteSpace(to) || !await engine.HasAsync(p.Id, page.Id, AccessRight.ViewItems, ct)) continue;
            var sentYou = Localization.RequestLanguage.Vietnamese ? "gửi bạn trang" : "sent you the page";
            var html = $"<p>{System.Net.WebUtility.HtmlEncode(me)} {sentYou} <a href=\"{baseUrl}/sites/{site.UrlAlias}/pages/{page.Id}\">{System.Net.WebUtility.HtmlEncode(page.Title)}</a>.</p>"
                       + (message.Length > 0 ? $"<blockquote>{System.Net.WebUtility.HtmlEncode(message)}</blockquote>" : "");
            await email.SendAsync(to, $"{me} {sentYou} \"{page.Title}\"", html, ct);
            sent++;
        }
        await audit.LogAsync(new AuditEntry(AuditAction.Share, ResourceType.Page, page.Id, page.Title, site.SpaceId, new { email = sent }), ct);
        return sent;
    }

    // ------------------------------------------------------------------------------------------------ approval

    public async Task<Unit> Handle(DecidePageApprovalCommand cmd, CancellationToken ct)
    {
        var approval = await db.PageApprovals.FirstOrDefaultAsync(a => a.Id == cmd.ApprovalId, ct) ?? throw new NotFoundException("Không tìm thấy yêu cầu duyệt.");
        var (page, _) = await access.LoadAsync(approval.PageId, ct);
        var rights = await access.PageRightsAsync(page, ct);
        var steps = JsonSerializer.Deserialize<List<ApprovalStepState>>(approval.Steps, SiteJson.Options) ?? [];
        var step = steps.ElementAtOrDefault(approval.CurrentStep) ?? throw new ConflictException("Yêu cầu duyệt không còn chờ.");
        if (step.Approvers.Count == 0 ? !rights.Approve : !step.Approvers.Contains(access.UserId)) throw new ForbiddenException("Bạn không phải người duyệt của bước này.");
        await store.DecideAsync(approval, access.UserId, cmd.Approve, cmd.Comment, ct);
        return Unit.Value;
    }

    public async Task<PageApprovalFlow> Handle(GetApprovalFlowQuery q, CancellationToken ct)
    {
        var (site, _) = await siteAccess.LoadAsync(q.SiteId, ct);
        await siteAccess.DemandReadAsync(site, ct);
        return SiteJson.Read<PageApprovalFlow>(site.PageApprovalFlow);
    }

    public async Task<Unit> Handle(SaveApprovalFlowCommand cmd, CancellationToken ct)
    {
        var (site, _) = await siteAccess.LoadAsync(cmd.SiteId, ct);
        await siteAccess.DemandWriteAsync(site, AccessRight.ManageSpace, "Chỉ chủ sở hữu site đặt được luồng duyệt trang.", ct);
        if (cmd.Flow.Steps.Count > 10) throw new AppException("Luồng duyệt có tối đa 10 bước.");
        var people = cmd.Flow.Steps.SelectMany(s => s.ApproverIds).Distinct().ToList();
        if (await db.Users.CountAsync(u => people.Contains(u.Id) && u.IsActive, ct) != people.Count) throw new AppException("Có người duyệt không tồn tại hoặc đã bị khoá.");
        if (cmd.Flow.Enabled && cmd.Flow.Steps.Count == 0) cmd.Flow.Steps.Add(new PageApprovalFlow.ApprovalStepDefinition());
        site.PageApprovalFlow = JsonSerializer.Serialize(cmd.Flow, SiteJson.Options);
        await db.SaveChangesAsync(ct);
        await audit.LogAsync(new AuditEntry(AuditAction.ConfigChange, ResourceType.Site, site.Id, site.UrlAlias, site.SpaceId, new { approvalFlow = cmd.Flow }), ct);
        return Unit.Value;
    }
}
