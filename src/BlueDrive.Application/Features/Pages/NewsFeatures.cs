using System.Net;
using System.Text;
using System.Text.Json;
using BlueDrive.Application.Abstractions;
using BlueDrive.Application.Common;
using BlueDrive.Application.Features.Access;
using BlueDrive.Application.Features.Sites;
using BlueDrive.Domain.Entities;
using BlueDrive.Domain.Enums;
using BlueDrive.Domain.Permissions;
using MediatR;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;

namespace BlueDrive.Application.Features.Pages;

// Spec 6.5: news (pages flagged as news, news links), boosting, the organisation's news sites, the News web part's query, news digests.

/// <summary>Title and description of a web page for a news link (fetched by the server with SSRF guards).</summary>
public sealed record LinkPreview(string Url, string? Title, string? Description, string? SiteName);

public interface ILinkPreviewService
{
    /// <summary>Null when the address cannot be read (private network, not HTML, too slow, too big).</summary>
    Task<LinkPreview?> PreviewAsync(string url, CancellationToken ct);
}

public sealed record NewsItemDto(Guid PageId, Guid SiteId, string SiteAlias, string SiteTitle, string Title, string? Description, Guid? ThumbnailFileId, string? AuthorName,
    DateTime? PublishedAt, bool IsLink, string? LinkUrl, bool Boosted, bool OrgNews, string? TopicHeader, int Likes, int Comments);

/// <param name="Source">"site" (SiteIds[0]), "sites" (SiteIds), "all" (every site the person can read), "forMe" (followed and visited sites, and the organisation's news sites),
/// "hub" (the sites of the hub SiteIds[0], nested hubs included).</param>
/// <param name="PinnedIds">News pinned to the first positions, in this order, from any site (SharePoint "Organize"); trimmed like the others, left out
/// where the reader may not open them.</param>
/// <param name="WithinDays">Published in the last so many days (SharePoint "Recently added").</param>
/// <param name="PropertyKeys">With <paramref name="PropertyValues"/> (same count): news whose page properties (columns of the pages library) have these
/// values, every condition at once (SharePoint's page property filters); at most <see cref="MaxPropertyFilters"/>.</param>
public sealed record NewsQuery(string Source, IReadOnlyList<Guid>? SiteIds, Guid? AuthorId, string? Search, int Take = 10, int Skip = 0, IReadOnlyList<Guid>? PinnedIds = null,
    int? WithinDays = null, IReadOnlyList<string>? PropertyKeys = null, IReadOnlyList<string>? PropertyValues = null)
    : IRequest<IReadOnlyList<NewsItemDto>>
{
    public const int MaxPropertyFilters = 5;
}

public sealed record BoostNewsCommand(Guid PageId, int? Order, DateTime? Until) : IRequest<Unit>;

public sealed record SetOrgNewsSiteCommand(Guid SiteId, bool On) : IRequest<Unit>;

public sealed record PreviewLinkQuery(string Url) : IRequest<LinkPreview>;

public sealed record CreateNewsLinkCommand(Guid SiteId, string Url, string Title, string? Description, Guid? ThumbnailFileId) : IRequest<Guid>;

public sealed record NewsDigestInput(Guid SiteId, string Subject, string? Intro, IReadOnlyList<Guid> PageIds, IReadOnlyList<Guid>? UserIds, IReadOnlyList<Guid>? GroupIds);

public sealed record PreviewNewsDigestQuery(NewsDigestInput Input) : IRequest<string>;

public sealed record SendNewsDigestCommand(NewsDigestInput Input) : IRequest<int>;

public sealed class NewsHandlers(IAppDbContext db, PageAccess access, SiteAccess sites, AccessFilter filter, IItemPermissionService engine, IPageStore store,
    ILinkPreviewService previews, IEmailSender email, ISensitiveDataProtector pii, IConfiguration config, IAuditLogger audit, TimeProvider clock)
    : IRequestHandler<NewsQuery, IReadOnlyList<NewsItemDto>>, IRequestHandler<BoostNewsCommand, Unit>, IRequestHandler<SetOrgNewsSiteCommand, Unit>,
      IRequestHandler<PreviewLinkQuery, LinkPreview>, IRequestHandler<CreateNewsLinkCommand, Guid>, IRequestHandler<PreviewNewsDigestQuery, string>,
      IRequestHandler<SendNewsDigestCommand, int>
{
    private DateTime Now => clock.GetUtcNow().UtcDateTime;

    public const int MaxPinned = 10;

    public async Task<IReadOnlyList<NewsItemDto>> Handle(NewsQuery q, CancellationToken ct)
    {
        var uid = access.UserId;
        var viewer = await filter.ForAsync(uid, ct);
        var visible = filter.Visible(viewer);
        var now = Now;
        // Readers see published news only, trimmed in SQL (spec 0.2.3); sites deleted or with no access are left out.
        var rows = db.Pages.AsNoTracking().Where(p => p.IsNews && !p.IsTemplate && p.DeletedAt == null && p.PublishedVersionId != null && visible.Contains(p.Id))
            .Join(db.Sites.Where(s => s.DeletedAt == null && s.LockState != SiteLockState.NoAccess), p => p.SiteId, s => s.Id, (p, s) => new { p, s });
        // Audience targeting (spec 6.2.9): a targeted page shows to its audiences (and its author), filtered here, not in the browser.
        var principals = viewer.Principals;
        rows = rows.Where(x => x.p.Audiences.Count == 0 || x.p.CreatedBy == uid || x.p.Audiences.Any(a => principals.Contains(a)));
        var pinnedIds = (q.PinnedIds ?? []).Distinct().Take(MaxPinned).ToList();
        var pinned = pinnedIds.Count == 0 ? [] : (await rows.Where(x => pinnedIds.Contains(x.p.Id)).ToListAsync(ct)).OrderBy(x => pinnedIds.IndexOf(x.p.Id)).ToList();
        if (pinnedIds.Count > 0) rows = rows.Where(x => !pinnedIds.Contains(x.p.Id));
        var ids = (q.SiteIds ?? []).Distinct().Take(50).ToList();
        switch (q.Source)
        {
            case "site" or "sites":
                rows = rows.Where(x => ids.Contains(x.s.Id));
                break;
            case "forMe":
            {
                var since = now.AddDays(-30);
                var followed = db.SiteFollows.Where(f => f.UserId == uid && f.TargetKind == FollowTargetKind.Site).Select(f => f.TargetId);
                var visited = db.PageViews.Where(v => v.UserId == uid && v.ViewedAt >= since).Select(v => v.SiteId);
                rows = rows.Where(x => x.s.IsOrgNewsSite || followed.Contains(x.s.Id) || visited.Contains(x.s.Id));
                break;
            }
            case "hub":
            {
                // News of the hub's sites (and nested hubs), spec 6.7.1.
                var hubSites = ids.Count == 0 ? [] : await HubHandlers.HubSitesAsync(db, ids[0], ct);
                rows = rows.Where(x => hubSites.Contains(x.s.Id));
                break;
            }
            case "all":
                break;
            default:
                throw new AppException("Nguồn tin không hợp lệ.");
        }
        if (q.AuthorId is { } author) rows = rows.Where(x => x.p.CreatedBy == author);
        if (!string.IsNullOrWhiteSpace(q.Search))
        {
            var term = q.Search.Trim().ToLower();
            rows = rows.Where(x => DbFn.Unaccent(x.p.Title.ToLower()).Contains(DbFn.Unaccent(term)));
        }
        if (q.WithinDays is > 0 and <= 3650)
        {
            var since = now.AddDays(-q.WithinDays.Value);
            rows = rows.Where(x => x.p.PublishedAt >= since);
        }
        var keys = q.PropertyKeys ?? [];
        var values = q.PropertyValues ?? [];
        if (keys.Count != values.Count || keys.Count > NewsQuery.MaxPropertyFilters) throw new AppException("Bộ lọc thuộc tính trang không hợp lệ.");
        for (var i = 0; i < keys.Count; i++)
        {
            if (string.IsNullOrWhiteSpace(keys[i])) continue;
            if (keys[i].Length > 64 || values[i].Length > 255) throw new AppException("Bộ lọc thuộc tính trang không hợp lệ.");
            var key = keys[i].Trim();
            var wanted = values[i];
            rows = rows.Where(x => DbFn.JsonText(x.p.Properties, key) == wanted);
        }
        // Pinned news take the first positions; paging goes on through the others.
        var take = Math.Clamp(q.Take, 1, 50);
        var skip = Math.Max(0, q.Skip);
        var head = pinned.Skip(skip).Take(take).ToList();
        var rest = head.Count >= take ? [] : await rows
            .OrderByDescending(x => x.p.BoostUntil != null && x.p.BoostUntil > now)
            .ThenBy(x => x.p.BoostUntil != null && x.p.BoostUntil > now ? x.p.BoostOrder ?? int.MaxValue : int.MaxValue)
            .ThenByDescending(x => x.s.IsOrgNewsSite && q.Source != "site")
            .ThenByDescending(x => x.p.PublishedAt).ThenBy(x => x.p.Id)
            .Skip(Math.Max(0, skip - pinned.Count)).Take(take - head.Count).ToListAsync(ct);
        var page = head.Concat(rest).ToList();
        var pageIds = page.Select(x => x.p.Id).ToList();
        var spaceIds = page.Select(x => x.s.SpaceId).Distinct().ToList();
        var titles = await db.Workspaces.AsNoTracking().Where(w => spaceIds.Contains(w.Id)).ToDictionaryAsync(w => w.Id, w => w.Name, ct);
        var authors = page.Where(x => x.p.CreatedBy.HasValue).Select(x => x.p.CreatedBy!.Value).Distinct().ToList();
        var names = await db.Users.AsNoTracking().Where(u => authors.Contains(u.Id)).ToDictionaryAsync(u => u.Id, u => u.FullName, ct);
        var likes = await db.PageLikes.AsNoTracking().Where(l => pageIds.Contains(l.PageId)).GroupBy(l => l.PageId).Select(g => new { g.Key, N = g.Count() }).ToDictionaryAsync(x => x.Key, x => x.N, ct);
        var comments = await db.Comments.AsNoTracking().Where(c => pageIds.Contains(c.FileId) && !c.IsDeleted).GroupBy(c => c.FileId).Select(g => new { g.Key, N = g.Count() })
            .ToDictionaryAsync(x => x.Key, x => x.N, ct);
        return page.Select(x => new NewsItemDto(x.p.Id, x.s.Id, x.s.UrlAlias, titles.GetValueOrDefault(x.s.SpaceId, ""), x.p.Title, x.p.Description, x.p.ThumbnailFileId,
            x.p.CreatedBy is { } a ? names.GetValueOrDefault(a) : null, x.p.PublishedAt, x.p.NewsKind == NewsKind.Link, x.p.NewsLinkUrl,
            x.p.BoostUntil > now, x.s.IsOrgNewsSite, x.p.TopicHeader, likes.GetValueOrDefault(x.p.Id), comments.GetValueOrDefault(x.p.Id))).ToList();
    }

    public async Task<Unit> Handle(BoostNewsCommand cmd, CancellationToken ct)
    {
        var (page, site) = await access.LoadAsync(cmd.PageId, ct);
        await access.DemandEditAsync(page, ct);
        if (!page.IsNews || page.PublishedVersionId is null) throw new AppException("Chỉ đẩy lên đầu được tin đã xuất bản.");
        if (cmd.Until is { } until && until <= Now) throw new AppException("Hạn đẩy tin phải ở tương lai.");
        if (cmd.Order is < 1 or > 100) throw new AppException("Thứ tự đẩy tin từ 1 đến 100.");
        page.BoostOrder = cmd.Until is null ? null : cmd.Order ?? 1;
        page.BoostUntil = cmd.Until;
        await db.SaveChangesAsync(ct);
        await audit.LogAsync(new AuditEntry(AuditAction.ConfigChange, ResourceType.Page, page.Id, page.Title, site.SpaceId, new { boostOrder = page.BoostOrder, boostUntil = page.BoostUntil }), ct);
        return Unit.Value;
    }

    public async Task<Unit> Handle(SetOrgNewsSiteCommand cmd, CancellationToken ct)
    {
        await sites.DemandAdminAsync(ct);
        var (site, _) = await sites.LoadAsync(cmd.SiteId, ct);
        site.IsOrgNewsSite = cmd.On;
        await db.SaveChangesAsync(ct);
        await audit.LogAsync(new AuditEntry(AuditAction.ConfigChange, ResourceType.Site, site.Id, site.UrlAlias, site.SpaceId, new { orgNewsSite = cmd.On }), ct);
        return Unit.Value;
    }

    private static Uri CheckUrl(string url)
    {
        if (!Uri.TryCreate(url?.Trim(), UriKind.Absolute, out var uri) || uri.Scheme is not ("http" or "https") || url.Length > 2000)
            throw new AppException("Địa chỉ phải là liên kết http(s) hợp lệ.");
        return uri;
    }

    public async Task<LinkPreview> Handle(PreviewLinkQuery q, CancellationToken ct)
    {
        var uri = CheckUrl(q.Url);
        return await previews.PreviewAsync(uri.ToString(), ct) ?? new LinkPreview(uri.ToString(), null, null, uri.Host);
    }

    public async Task<Guid> Handle(CreateNewsLinkCommand cmd, CancellationToken ct)
    {
        var (site, _) = await sites.LoadAsync(cmd.SiteId, ct);
        await sites.DemandWriteAsync(site, AccessRight.AddAndCustomizePages, "Bạn không có quyền đăng tin trên site này.", ct);
        var uri = CheckUrl(cmd.Url);
        var title = cmd.Title?.Trim() ?? "";
        if (title.Length is 0 or > 255) throw new AppException("Tiêu đề tin từ 1 đến 255 ký tự.");
        var page = await store.CreateAsync(site, title, PageLayout.Article, null, null, isNews: true, ct);
        page.NewsKind = NewsKind.Link;
        page.NewsLinkUrl = uri.ToString();
        await store.UpdateDetailsAsync(page, title, page.Slug, cmd.Description?.Trim(), cmd.ThumbnailFileId, page.CommentsEnabled, null, ct);
        await store.PublishNowAsync(page, access.UserId, null, ct);
        await audit.LogAsync(new AuditEntry(AuditAction.Create, ResourceType.Page, page.Id, title, site.SpaceId, new { newsLink = page.NewsLinkUrl }), ct);
        return page.Id;
    }

    // ------------------------------------------------------------------ digest

    private async Task<(Site Site, List<Page> Pages)> DigestPagesAsync(NewsDigestInput input, CancellationToken ct)
    {
        var (site, _) = await sites.LoadAsync(input.SiteId, ct);
        await sites.DemandWriteAsync(site, AccessRight.AddAndCustomizePages, "Bạn không có quyền gửi thư tóm tắt tin của site này.", ct);
        if (string.IsNullOrWhiteSpace(input.Subject) || input.Subject.Length > 255) throw new AppException("Tiêu đề thư từ 1 đến 255 ký tự.");
        if ((input.Intro?.Length ?? 0) > 4000) throw new AppException("Lời dẫn tối đa 4000 ký tự.");
        var ids = input.PageIds.Distinct().Take(30).ToList();
        if (ids.Count == 0) throw new AppException("Chọn ít nhất một tin.");
        var pages = await db.Pages.AsNoTracking().Where(p => ids.Contains(p.Id) && p.IsNews && p.DeletedAt == null && p.PublishedVersionId != null).ToListAsync(ct);
        // The sender sends only what they can read themselves.
        var readable = new List<Page>();
        foreach (var p in ids.Select(id => pages.FirstOrDefault(x => x.Id == id)).OfType<Page>())
            if (await engine.HasAsync(access.UserId, p.Id, AccessRight.ViewItems, ct)) readable.Add(p);
        if (readable.Count == 0) throw new AppException("Không có tin nào đã xuất bản trong lựa chọn.");
        return (site, readable);
    }

    private string Html(NewsDigestInput input, IEnumerable<(Page Page, string SiteAlias)> news) => NewsDigestMail.Html(config, input.Subject, input.Intro, news);

    public async Task<string> Handle(PreviewNewsDigestQuery q, CancellationToken ct)
    {
        var (site, pages) = await DigestPagesAsync(q.Input, ct);
        return Html(q.Input, pages.Select(p => (p, site.UrlAlias)));
    }

    /// <summary>Sends the digest: each recipient gets only the news they can open (none → no mail); at most 2,000 recipients.</summary>
    public async Task<int> Handle(SendNewsDigestCommand cmd, CancellationToken ct)
    {
        var input = cmd.Input;
        var (site, pages) = await DigestPagesAsync(input, ct);
        var groups = (input.GroupIds ?? []).Distinct().ToList();
        var sent = await NewsDigestMail.SendAsync(db, engine, email, pii, config, site, input.Subject.Trim(), input.Intro, pages, input.UserIds ?? [], groups, ct);
        db.NewsDigests.Add(new NewsDigest
        {
            SiteId = site.Id, Subject = input.Subject.Trim(), Intro = input.Intro, PageIds = JsonSerializer.Serialize(pages.Select(p => p.Id)),
            Recipients = JsonSerializer.Serialize(new { userIds = input.UserIds ?? [], groupIds = groups }), SentAt = Now, SentCount = sent, TenantId = site.TenantId,
        });
        await db.SaveChangesAsync(ct);
        await audit.LogAsync(new AuditEntry(AuditAction.Share, ResourceType.Site, site.Id, input.Subject, site.SpaceId, new { digest = true, news = pages.Count, sent }), ct);
        return sent;
    }
}

/// <summary>The digest mail, shared by the digest sent by hand (S-504) and the automatic one (SP-149).</summary>
public static class NewsDigestMail
{
    public const int MaxRecipients = 2000;

    /// <summary>Everyone in <paramref name="userIds"/> and in <paramref name="groupIds"/>; throws when nobody or too many.</summary>
    public static async Task<HashSet<Guid>> RecipientsAsync(IAppDbContext db, IEnumerable<Guid> userIds, IReadOnlyCollection<Guid> groupIds, CancellationToken ct)
    {
        var users = new HashSet<Guid>(userIds);
        if (groupIds.Count > 0) foreach (var u in await db.UserGroupMembers.AsNoTracking().Where(m => groupIds.Contains(m.GroupId) && m.Group!.RemovedAt == null).Select(m => m.UserId).ToListAsync(ct)) users.Add(u);
        if (users.Count == 0) throw new AppException("Chọn người hoặc nhóm nhận thư.");
        if (users.Count > MaxRecipients) throw new AppException("Thư tóm tắt gửi tối đa 2.000 người mỗi lần.");
        return users;
    }

    /// <summary>Mails each recipient the news they can open (none → no mail); returns how many were mailed.</summary>
    public static async Task<int> SendAsync(IAppDbContext db, IItemPermissionService engine, IEmailSender email, ISensitiveDataProtector pii, IConfiguration config,
        Site site, string subject, string? intro, IReadOnlyList<Page> pages, IEnumerable<Guid> userIds, IReadOnlyCollection<Guid> groupIds, CancellationToken ct)
    {
        var users = await RecipientsAsync(db, userIds, groupIds, ct);
        var recipients = await db.Users.AsNoTracking().Where(u => users.Contains(u.Id) && u.IsActive && u.Email != null).Select(u => new { u.Id, u.Email }).ToListAsync(ct);
        var sent = 0;
        foreach (var r in recipients)
        {
            var mine = new List<Page>();
            foreach (var p in pages)
                if (await engine.HasAsync(r.Id, p.Id, AccessRight.ViewItems, ct)) mine.Add(p);
            var to = pii.Unprotect(r.Email!);
            if (mine.Count == 0 || string.IsNullOrWhiteSpace(to)) continue;
            await email.SendAsync(to, subject, Html(config, subject, intro, mine.Select(p => (p, site.UrlAlias))), ct);
            sent++;
        }
        return sent;
    }

    public static string Html(IConfiguration config, string subject, string? intro, IEnumerable<(Page Page, string SiteAlias)> news)
    {
        var baseUrl = (config["App:PublicBaseUrl"] ?? "http://localhost").TrimEnd('/');
        var sb = new StringBuilder();
        sb.Append("<div style=\"font-family:Segoe UI,Arial,sans-serif;max-width:640px\">");
        sb.Append($"<h2>{WebUtility.HtmlEncode(subject)}</h2>");
        if (!string.IsNullOrWhiteSpace(intro)) sb.Append($"<p style=\"white-space:pre-wrap\">{WebUtility.HtmlEncode(intro)}</p>");
        foreach (var (p, alias) in news)
        {
            var link = p.NewsKind == NewsKind.Link && p.NewsLinkUrl is not null ? p.NewsLinkUrl : $"{baseUrl}/sites/{alias}/pages/{p.Id}";
            sb.Append("<div style=\"border-top:1px solid #ddd;padding:12px 0\">");
            sb.Append($"<a href=\"{WebUtility.HtmlEncode(link)}\" style=\"font-size:18px;font-weight:600\">{WebUtility.HtmlEncode(p.Title)}</a>");
            if (!string.IsNullOrWhiteSpace(p.Description)) sb.Append($"<p style=\"margin:4px 0 0\">{WebUtility.HtmlEncode(p.Description)}</p>");
            sb.Append("</div>");
        }
        sb.Append("</div>");
        return sb.ToString();
    }
}
