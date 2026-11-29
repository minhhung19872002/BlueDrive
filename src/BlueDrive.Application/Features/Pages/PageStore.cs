using System.Text.Json;
using System.Text.Json.Nodes;
using BlueDrive.Application.Abstractions;
using BlueDrive.Application.Common;
using BlueDrive.Application.Features.Access;
using BlueDrive.Application.Features.Libraries;
using BlueDrive.Application.Features.Sites;
using BlueDrive.Application.Settings;
using BlueDrive.Domain.Entities;
using BlueDrive.Domain.Enums;
using Microsoft.EntityFrameworkCore;

namespace BlueDrive.Application.Features.Pages;

/// <summary>Page approval flow of a site (spec 6.2.5).</summary>
public sealed class PageApprovalFlow
{
    public bool Enabled { get; set; }
    public List<ApprovalStepDefinition> Steps { get; set; } = [];

    public sealed class ApprovalStepDefinition
    {
        public List<Guid> ApproverIds { get; set; } = [];
    }
}

/// <summary>One step of a running approval.</summary>
public sealed class ApprovalStepState
{
    public List<Guid> Approvers { get; set; } = [];
    public string? Decision { get; set; }
    public Guid? DecidedBy { get; set; }
    public DateTime? DecidedAt { get; set; }
    public string? Comment { get; set; }
}

/// <summary>
/// The one place that writes pages (spec 11): content checked and cleaned, versions, publishing (now, at a time, after approval), the editing lock
/// (decision Z7), delete, copy. Rights are checked by the callers; this keeps the rules of the data.
/// </summary>
public interface IPageStore
{
    /// <summary>Editing lock lifetime without a sign of life (SharePoint: 5 minutes of inactivity).</summary>
    static readonly TimeSpan LockLifetime = TimeSpan.FromMinutes(5);

    Task<Page> CreateAsync(Site site, string title, PageLayout layout, JsonObject? content, string? language, bool isNews, CancellationToken ct, Guid? translationOf = null);
    Task<string> UniqueSlugAsync(Guid siteId, string title, string language, Guid? except, CancellationToken ct);
    /// <summary>Takes the editing lock (or refreshes it); false with the holder when someone else holds a live lock.</summary>
    Task<(bool Ok, Guid? Holder)> CheckOutAsync(Page page, Guid userId, CancellationToken ct);
    Task ReleaseAsync(Page page, CancellationToken ct);
    /// <summary>Auto-save of the working copy (no version), by the lock holder.</summary>
    Task<JsonObject> AutosaveAsync(Page page, Guid userId, string? title, string? description, JsonObject content, CancellationToken ct);
    /// <summary>"Lưu bản nháp": a minor version, lock released.</summary>
    Task<PageVersion> SaveDraftAsync(Page page, Guid userId, string? comment, CancellationToken ct);
    /// <summary>Publish now, at <paramref name="at"/>, or after approval when the site asks for it; returns the approval when one started.</summary>
    Task<PageApproval?> PublishAsync(Page page, Guid userId, string? comment, DateTime? at, CancellationToken ct);
    /// <summary>A major version readers see (used by publishing, approvals and the scheduler).</summary>
    Task<PageVersion> PublishNowAsync(Page page, Guid? by, string? comment, CancellationToken ct);
    Task DecideAsync(PageApproval approval, Guid userId, bool approve, string? comment, CancellationToken ct);
    Task UnpublishAsync(Page page, CancellationToken ct);
    Task DiscardAsync(Page page, CancellationToken ct);
    Task<PageVersion> RestoreVersionAsync(Page page, PageVersion version, Guid userId, CancellationToken ct);
    Task DeleteAsync(Page page, CancellationToken ct);
    Task RestoreAsync(Page page, CancellationToken ct);
    Task<Page> CopyAsync(Page page, Site target, string title, Guid userId, CancellationToken ct);
    /// <summary>Page details: title, slug, description, thumbnail, comments, the pages library's columns (shared column engine).</summary>
    Task UpdateDetailsAsync(Page page, string title, string slug, string? description, Guid? thumbnailFileId, bool commentsEnabled, IReadOnlyDictionary<string, JsonElement>? properties,
        CancellationToken ct);
    /// <summary>Scheduled pages whose time has come (the Worker's job).</summary>
    Task<int> PublishDueAsync(CancellationToken ct);
}

public sealed class PageStore(IAppDbContext db, AclEditor acl, IContentSanitizer sanitizer, ISettingsService settings, IUserNotifier notifier, IAuditLogger audit,
    TimeProvider clock, Search.ISearchIndexer search) : IPageStore
{
    private DateTime Now => clock.GetUtcNow().UtcDateTime;

    private async Task<WebPartContext> ContextAsync(CancellationToken ct) =>
        new(await settings.GetAsync(SettingKeys.SitesEmbedHosts, SettingKeys.DefaultOf<string[]>(SettingKeys.SitesEmbedHosts), ct));

    private async Task<JsonObject> CleanAsync(JsonObject content, CancellationToken ct) => PageContent.Validate(content, sanitizer, await ContextAsync(ct));

    private static string CheckTitle(string title)
    {
        title = title.Trim();
        if (title.Length is 0 or > 255) throw new AppException("Tiêu đề trang từ 1 đến 255 ký tự.");
        return title;
    }

    public async Task<string> UniqueSlugAsync(Guid siteId, string title, string language, Guid? except, CancellationToken ct)
    {
        var baseSlug = SiteAliases.Suggest(title);
        if (baseSlug.Length == 0) baseSlug = "page";
        var taken = await db.Pages.Where(p => p.SiteId == siteId && p.Language == language && p.DeletedAt == null && p.Id != except && p.Slug.StartsWith(baseSlug))
            .Select(p => p.Slug).ToListAsync(ct);
        var slug = baseSlug;
        for (var i = 2; taken.Contains(slug); i++) slug = $"{baseSlug}-{i}";
        return slug;
    }

    public async Task<Page> CreateAsync(Site site, string title, PageLayout layout, JsonObject? content, string? language, bool isNews, CancellationToken ct, Guid? translationOf = null)
    {
        title = CheckTitle(title);
        var lang = language ?? SiteJson.Read<SiteLanguages>(site.Languages).Default;
        var page = new Page
        {
            SiteId = site.Id, TenantId = site.TenantId, LibraryId = site.PagesLibraryId, Title = title, Layout = layout, Language = lang, IsNews = isNews,
            Status = PageStatus.Draft, Minor = 1, TranslationOfId = translationOf,
            Content = (await CleanAsync(content ?? PageContent.Default(layout, title), ct)).ToJsonString(),
            CommentsEnabled = layout != PageLayout.Home,
        };
        // The node first (same id), inheriting the library's permissions, then the row; the slug's unique index decides between two saves at once.
        await acl.AddNodeAsync(site.PagesLibraryId, page.Id, SecurableKind.Page, title, ct);
        for (var attempt = 0; ; attempt++)
        {
            page.Slug = await UniqueSlugAsync(site.Id, title, lang, null, ct);
            db.Pages.Add(page);
            db.PageVersions.Add(new PageVersion { PageId = page.Id, Major = 0, Minor = 1, Title = title, Content = page.Content, CreatedAt = Now, Comment = "Tạo trang" });
            try
            {
                await db.SaveChangesAsync(ct);
                return page;
            }
            catch (DbUpdateException) when (attempt < 3)
            {
                foreach (var e in db.ChangeTracker.Entries().Where(e => e.Entity is Page or PageVersion && e.State == EntityState.Added).ToList()) e.State = EntityState.Detached;
            }
        }
    }

    public async Task<(bool Ok, Guid? Holder)> CheckOutAsync(Page page, Guid userId, CancellationToken ct)
    {
        var now = Now;
        var stale = now - IPageStore.LockLifetime;
        // One conditional UPDATE: of two editors opening the page at once, one gets the lock (spec 9, Z7).
        var taken = await db.Pages.Where(p => p.Id == page.Id && (p.CheckedOutBy == null || p.CheckedOutBy == userId || p.CheckedOutAt < stale))
            .ExecuteUpdateAsync(u => u.SetProperty(p => p.CheckedOutBy, userId).SetProperty(p => p.CheckedOutAt, now), ct);
        if (taken == 1)
        {
            page.CheckedOutBy = userId;
            page.CheckedOutAt = now;
            return (true, userId);
        }
        return (false, await db.Pages.Where(p => p.Id == page.Id).Select(p => p.CheckedOutBy).FirstOrDefaultAsync(ct));
    }

    public async Task ReleaseAsync(Page page, CancellationToken ct)
    {
        page.CheckedOutBy = null;
        page.CheckedOutAt = null;
        await db.SaveChangesAsync(ct);
    }

    private async Task RequireLockAsync(Page page, Guid userId, CancellationToken ct)
    {
        var (ok, holder) = await CheckOutAsync(page, userId, ct);
        if (!ok)
        {
            var name = holder is { } h ? await db.Users.Where(u => u.Id == h).Select(u => u.FullName).FirstOrDefaultAsync(ct) : null;
            throw new ConflictException($"{name ?? "Người khác"} đang sửa trang này.");
        }
    }

    public async Task<JsonObject> AutosaveAsync(Page page, Guid userId, string? title, string? description, JsonObject content, CancellationToken ct)
    {
        await RequireLockAsync(page, userId, ct);
        if (title is not null) page.Title = CheckTitle(title);
        if (description is not null) page.Description = sanitizer.Text(description, 2000);
        var clean = await CleanAsync(content, ct);
        page.Content = clean.ToJsonString();
        page.CheckedOutAt = Now;
        await db.SaveChangesAsync(ct);
        await TouchNodeAsync(page, ct);
        return clean;
    }

    private async Task TouchNodeAsync(Page page, CancellationToken ct)
    {
        if (await db.Securables.FirstOrDefaultAsync(s => s.Id == page.Id, ct) is { } node && node.Name != page.Title)
        {
            node.Name = page.Title;
            await db.SaveChangesAsync(ct);
        }
    }

    private PageVersion Snapshot(Page page, int major, int minor, Guid? by, string? comment) => new()
    {
        PageId = page.Id, Major = major, Minor = minor, Title = page.Title, Description = page.Description, Content = page.Content, CreatedBy = by, CreatedAt = Now,
        Comment = comment is null ? null : sanitizer.Text(comment, 1000),
    };

    public async Task<PageVersion> SaveDraftAsync(Page page, Guid userId, string? comment, CancellationToken ct)
    {
        await RequireLockAsync(page, userId, ct);
        page.Minor++;
        var v = Snapshot(page, page.Major, page.Minor, userId, comment);
        db.PageVersions.Add(v);
        page.CheckedOutBy = null;
        page.CheckedOutAt = null;
        await db.SaveChangesAsync(ct);
        return v;
    }

    public async Task<PageApproval?> PublishAsync(Page page, Guid userId, string? comment, DateTime? at, CancellationToken ct)
    {
        await RequireLockAsync(page, userId, ct);
        var site = await db.Sites.AsNoTracking().FirstAsync(s => s.Id == page.SiteId, ct);
        if (at is { } when && when <= Now.AddMinutes(1)) at = null;
        var flow = SiteJson.Read<PageApprovalFlow>(site.PageApprovalFlow);
        var library = await db.LibrarySettings.AsNoTracking().FirstOrDefaultAsync(l => l.Id == page.LibraryId, ct);
        if (flow.Enabled || library?.ContentApproval == true)
        {
            // The draft goes to approval as a minor version; the approvers publish it (at the planned time if any).
            page.Minor++;
            var v = Snapshot(page, page.Major, page.Minor, userId, comment);
            db.PageVersions.Add(v);
            var steps = flow.Enabled && flow.Steps.Count > 0
                ? flow.Steps.Select(s => new ApprovalStepState { Approvers = s.ApproverIds }).ToList()
                : [new ApprovalStepState()];
            await db.PageApprovals.Where(a => a.PageId == page.Id && a.Status == PageApprovalStatus.Pending)
                .ExecuteUpdateAsync(u => u.SetProperty(a => a.Status, PageApprovalStatus.Cancelled), ct);
            var approval = new PageApproval
            {
                PageId = page.Id, TenantId = page.TenantId, VersionId = v.Id, RequestedBy = userId, Steps = JsonSerializer.Serialize(steps, SiteJson.Options),
                Status = PageApprovalStatus.Pending, PublishAt = at,
            };
            db.PageApprovals.Add(approval);
            page.Status = PageStatus.PendingApproval;
            page.ScheduledAt = at;
            page.CheckedOutBy = null;
            page.CheckedOutAt = null;
            await db.SaveChangesAsync(ct);
            await NotifyApproversAsync(page, site, steps[0], ct);
            return approval;
        }
        if (at is { } time)
        {
            page.Minor++;
            db.PageVersions.Add(Snapshot(page, page.Major, page.Minor, userId, comment));
            page.Status = PageStatus.Scheduled;
            page.ScheduledAt = time;
            page.CheckedOutBy = null;
            page.CheckedOutAt = null;
            await db.SaveChangesAsync(ct);
            return null;
        }
        await PublishNowAsync(page, userId, comment, ct);
        return null;
    }

    public async Task<PageVersion> PublishNowAsync(Page page, Guid? by, string? comment, CancellationToken ct)
    {
        page.Major++;
        page.Minor = 0;
        var v = Snapshot(page, page.Major, 0, by, comment);
        db.PageVersions.Add(v);
        page.PublishedVersionId = v.Id;
        page.PublishedAt = Now;
        page.Status = PageStatus.Published;
        page.ScheduledAt = null;
        page.CheckedOutBy = null;
        page.CheckedOutAt = null;
        await db.SaveChangesAsync(ct);
        await TouchNodeAsync(page, ct);
        await audit.LogAsync(new AuditEntry(AuditAction.Approve, ResourceType.Page, page.Id, page.Title, null, new { published = $"{page.Major}.0", comment }), ct);
        if (page.TranslationOfId is null) await PageTranslations.SourceChangedAsync(db, notifier, page, ct);
        await search.IndexPageAsync(page.Id, ct);
        return v;
    }

    private async Task NotifyApproversAsync(Page page, Site site, ApprovalStepState step, CancellationToken ct)
    {
        var alias = site.UrlAlias;
        var link = $"/sites/{alias}/pages/{page.Id}";
        IEnumerable<Guid> people = step.Approvers;
        if (step.Approvers.Count == 0)
        {
            // Anyone who may approve pages on this page: the principals holding ApprovePages on its scope, flattened to people.
            var scope = await db.Securables.Where(s => s.Id == page.Id).Select(s => s.AclScopeId).FirstAsync(ct);
            var principals = db.ScopeGrants.Where(g => g.ScopeId == scope && (g.Permissions & Domain.Permissions.AccessRight.ApprovePages) != 0).Select(g => g.PrincipalId);
            people = await db.PrincipalMemberships.Where(m => principals.Contains(m.PrincipalId)).Select(m => m.UserId).Distinct().Take(200).ToListAsync(ct);
        }
        foreach (var u in people)
            await notifier.NotifyUserAsync(u, "page_approval", $"Trang chờ duyệt: {page.Title}", null, link, ct);
    }

    public async Task DecideAsync(PageApproval approval, Guid userId, bool approve, string? comment, CancellationToken ct)
    {
        if (approval.Status != PageApprovalStatus.Pending) throw new ConflictException("Yêu cầu duyệt không còn chờ.");
        var steps = JsonSerializer.Deserialize<List<ApprovalStepState>>(approval.Steps, SiteJson.Options) ?? [];
        var step = steps[approval.CurrentStep];
        if (step.Approvers.Count > 0 && !step.Approvers.Contains(userId)) throw new ForbiddenException("Bạn không phải người duyệt của bước này.");
        if (!approve && string.IsNullOrWhiteSpace(comment)) throw new AppException("Vui lòng nhập lý do từ chối.");
        step.Decision = approve ? "approved" : "rejected";
        step.DecidedBy = userId;
        step.DecidedAt = Now;
        step.Comment = comment is null ? null : sanitizer.Text(comment, 1000);
        var page = await db.Pages.FirstAsync(p => p.Id == approval.PageId, ct);
        var site = await db.Sites.AsNoTracking().FirstAsync(s => s.Id == page.SiteId, ct);
        var link = $"/sites/{site.UrlAlias}/pages/{page.Id}";
        if (!approve)
        {
            approval.Status = PageApprovalStatus.Rejected;
            page.Status = page.PublishedVersionId is null ? PageStatus.Draft : PageStatus.Published;
            page.ScheduledAt = null;
        }
        else if (approval.CurrentStep + 1 < steps.Count)
        {
            approval.CurrentStep++;
        }
        else approval.Status = PageApprovalStatus.Approved;
        approval.Steps = JsonSerializer.Serialize(steps, SiteJson.Options);
        // Concurrency: the approval row carries a row version; of two decisions at once only the first is saved.
        try { await db.SaveChangesAsync(ct); }
        catch (DbUpdateConcurrencyException) { throw new ConflictException("Người khác vừa quyết định bước duyệt này."); }
        if (!approve)
        {
            await notifier.NotifyUserAsync(approval.RequestedBy, "page_approval", $"Trang bị từ chối: {page.Title}", step.Comment, link, ct);
        }
        else if (approval.Status == PageApprovalStatus.Pending)
            await NotifyApproversAsync(page, site, steps[approval.CurrentStep], ct);
        else
        {
            // Approved: the submitted version becomes the published one (now, or at the planned time).
            var submitted = await db.PageVersions.AsNoTracking().FirstAsync(v => v.Id == approval.VersionId, ct);
            if (approval.PublishAt is { } at && at > Now)
            {
                page.Status = PageStatus.Scheduled;
                page.ScheduledAt = at;
                await db.SaveChangesAsync(ct);
            }
            else
            {
                var working = (page.Title, page.Description, page.Content);
                (page.Title, page.Description, page.Content) = (submitted.Title, submitted.Description, submitted.Content);
                await PublishNowAsync(page, userId, $"Đã duyệt ({submitted.Major}.{submitted.Minor})", ct);
                (page.Title, page.Description, page.Content) = working;
                await db.SaveChangesAsync(ct);
            }
            await notifier.NotifyUserAsync(approval.RequestedBy, "page_approval", $"Trang đã được duyệt: {page.Title}", step.Comment, link, ct);
        }
        await audit.LogAsync(new AuditEntry(approve ? AuditAction.Approve : AuditAction.Reject, ResourceType.Page, page.Id, page.Title, null,
            new { approval = approval.Id, step = approval.CurrentStep, comment = step.Comment }), ct);
    }

    public async Task UnpublishAsync(Page page, CancellationToken ct)
    {
        page.PublishedVersionId = null;
        page.Status = PageStatus.Draft;
        page.ScheduledAt = null;
        await db.SaveChangesAsync(ct);
        await search.RemoveAsync(page.Id, ct);
    }

    public async Task DiscardAsync(Page page, CancellationToken ct)
    {
        var last = await db.PageVersions.AsNoTracking().Where(v => v.PageId == page.Id).OrderByDescending(v => v.Major).ThenByDescending(v => v.Minor).FirstAsync(ct);
        page.Title = last.Title;
        page.Description = last.Description;
        page.Content = last.Content;
        page.CheckedOutBy = null;
        page.CheckedOutAt = null;
        await db.SaveChangesAsync(ct);
    }

    public async Task<PageVersion> RestoreVersionAsync(Page page, PageVersion version, Guid userId, CancellationToken ct)
    {
        await RequireLockAsync(page, userId, ct);
        page.Title = version.Title;
        page.Description = version.Description;
        page.Content = PageContent.Parse(version.Content).ToJsonString();
        page.Minor++;
        var v = Snapshot(page, page.Major, page.Minor, userId, $"Khôi phục phiên bản {version.Major}.{version.Minor}");
        db.PageVersions.Add(v);
        page.CheckedOutBy = null;
        page.CheckedOutAt = null;
        await db.SaveChangesAsync(ct);
        return v;
    }

    public async Task DeleteAsync(Page page, CancellationToken ct)
    {
        page.DeletedAt = Now;
        page.CheckedOutBy = null;
        await db.Securables.Where(s => s.Id == page.Id).ExecuteUpdateAsync(u => u.SetProperty(s => s.IsDeleted, true), ct);
        await db.SaveChangesAsync(ct);
        await search.RemoveAsync(page.Id, ct);
    }

    public async Task RestoreAsync(Page page, CancellationToken ct)
    {
        if (await db.Pages.AnyAsync(p => p.SiteId == page.SiteId && p.Language == page.Language && p.Slug == page.Slug && p.DeletedAt == null && p.Id != page.Id, ct))
            page.Slug = await UniqueSlugAsync(page.SiteId, page.Title, page.Language, page.Id, ct);
        page.DeletedAt = null;
        await db.Securables.Where(s => s.Id == page.Id).ExecuteUpdateAsync(u => u.SetProperty(s => s.IsDeleted, false), ct);
        await db.SaveChangesAsync(ct);
        await search.IndexPageAsync(page.Id, ct);
    }

    public async Task<Page> CopyAsync(Page page, Site target, string title, Guid userId, CancellationToken ct)
    {
        var copy = await CreateAsync(target, title, page.Layout, PageContent.Parse(page.Content), target.Id == page.SiteId ? page.Language : null, page.IsNews, ct);
        copy.Description = page.Description;
        copy.AuthorByline = page.AuthorByline;
        copy.CommentsEnabled = page.CommentsEnabled;
        await db.SaveChangesAsync(ct);
        return copy;
    }

    public async Task UpdateDetailsAsync(Page page, string title, string slug, string? description, Guid? thumbnailFileId, bool commentsEnabled,
        IReadOnlyDictionary<string, JsonElement>? properties, CancellationToken ct)
    {
        page.Title = CheckTitle(title);
        slug = SiteAliases.Normalize(slug);
        if (SiteAliases.Problem(slug) is { } problem && !(slug.Length >= 1 && problem.Contains("dành riêng"))) throw new AppException("Tên trang (địa chỉ): " + problem);
        if (await db.Pages.AnyAsync(p => p.SiteId == page.SiteId && p.Language == page.Language && p.Slug == slug && p.Id != page.Id && p.DeletedAt == null, ct))
            throw new ConflictException($"Đã có trang \"{slug}\" trong site.");
        page.Slug = slug;
        page.Description = description is null ? null : sanitizer.Text(description, 2000);
        page.ThumbnailFileId = thumbnailFileId;
        page.CommentsEnabled = commentsEnabled;
        if (properties is not null)
        {
            // The pages library's metadata columns: the same column engine and rule as files (lesson 14.7).
            var columns = await db.LibraryColumns.AsNoTracking().Where(c => c.LibraryId == page.LibraryId).ToDictionaryAsync(c => c.Key, ct);
            var values = JsonNode.Parse(page.Properties) as JsonObject ?? new JsonObject();
            foreach (var (key, raw) in properties)
            {
                if (!columns.TryGetValue(key, out var column)) throw new AppException($"Thư viện trang không có cột \"{key}\".");
                var (json, _, _, _) = ColumnValues.Normalize(column, raw);
                if (json == "null") values.Remove(key);
                else values[key] = JsonNode.Parse(json);
            }
            foreach (var c in columns.Values.Where(c => c.Required && !values.ContainsKey(c.Key))) throw new AppException($"Cột \"{c.Name}\" là bắt buộc.");
            page.Properties = values.ToJsonString();
        }
        try { await db.SaveChangesAsync(ct); }
        catch (DbUpdateException) { throw new ConflictException($"Đã có trang \"{slug}\" trong site."); }
        await TouchNodeAsync(page, ct);
        await search.IndexPageAsync(page.Id, ct);
    }

    public async Task<int> PublishDueAsync(CancellationToken ct)
    {
        var now = Now;
        var due = await db.Pages.Where(p => p.Status == PageStatus.Scheduled && p.ScheduledAt <= now && p.DeletedAt == null).ToListAsync(ct);
        foreach (var page in due)
        {
            // The version planned is the last saved one (an approval saved its submitted version as the last minor one).
            var planned = await db.PageVersions.AsNoTracking().Where(v => v.PageId == page.Id).OrderByDescending(v => v.Major).ThenByDescending(v => v.Minor).FirstAsync(ct);
            var working = (page.Title, page.Description, page.Content);
            (page.Title, page.Description, page.Content) = (planned.Title, planned.Description, planned.Content);
            await PublishNowAsync(page, null, $"Xuất bản theo lịch ({planned.Major}.{planned.Minor})", ct);
            (page.Title, page.Description, page.Content) = working;
            await db.SaveChangesAsync(ct);
        }
        return due.Count;
    }
}
