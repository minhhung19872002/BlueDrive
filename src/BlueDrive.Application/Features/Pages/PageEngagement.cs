using BlueDrive.Application.Abstractions;
using BlueDrive.Application.Common;
using BlueDrive.Application.Features.Access;
using BlueDrive.Application.Features.Comments;
using BlueDrive.Application.Features.Sites;
using BlueDrive.Application.Features.Storage;
using BlueDrive.Application.Settings;
using BlueDrive.Domain.Entities;
using BlueDrive.Domain.Enums;
using BlueDrive.Domain.Permissions;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace BlueDrive.Application.Features.Pages;

// S-210: likes, comments (with @mentions, the comments table of BlueDrive), views, saved for later; web part data trimmed to the viewer.

public sealed record LikePageCommand(Guid Id, bool Like) : IRequest<int>;

public sealed record ListPageLikesQuery(Guid Id) : IRequest<IReadOnlyList<string>>;

public sealed record ListPageCommentsQuery(Guid Id) : IRequest<IReadOnlyList<CommentDto>>;

public sealed record AddPageCommentCommand(Guid Id, Guid? ParentId, string Content, IReadOnlyList<Guid>? Mentions) : IRequest<CommentDto>;

public sealed record RecordPageViewCommand(Guid Id, ViewDevice Device, int? DurationBucket) : IRequest<Guid>;

public sealed record SavePageForLaterCommand(Guid Id, bool Save) : IRequest<Unit>;

public sealed record SavedPageDto(Guid PageId, string Title, string SiteAlias, string SiteTitle, bool IsNews, DateTime SavedAt);

public sealed record ListSavedForLaterQuery : IRequest<IReadOnlyList<SavedPageDto>>;

public sealed record RecentDocumentDto(Guid Id, string Name, string Extension, MediaType MediaType, DateTime ModifiedAt, string? ModifiedBy, string? ThumbnailUrl);

public sealed record RecentDocumentsQuery(Guid SiteId, int Count) : IRequest<IReadOnlyList<RecentDocumentDto>>;

public sealed class PageEngagementHandlers(IAppDbContext db, PageAccess access, SiteAccess siteAccess, AccessFilter filter, IItemPermissionService engine,
    ISettingsService settings, IUserNotifier notify, IContentTicketService tickets, IAuditLogger audit, TimeProvider clock)
    : IRequestHandler<LikePageCommand, int>, IRequestHandler<ListPageLikesQuery, IReadOnlyList<string>>, IRequestHandler<ListPageCommentsQuery, IReadOnlyList<CommentDto>>,
      IRequestHandler<AddPageCommentCommand, CommentDto>, IRequestHandler<RecordPageViewCommand, Guid>, IRequestHandler<SavePageForLaterCommand, Unit>,
      IRequestHandler<ListSavedForLaterQuery, IReadOnlyList<SavedPageDto>>, IRequestHandler<RecentDocumentsQuery, IReadOnlyList<RecentDocumentDto>>
{
    private async Task<(Page Page, Site Site)> ReadableAsync(Guid id, CancellationToken ct)
    {
        var (page, site) = await access.LoadAsync(id, ct);
        await access.RightsAsync(page, ct);
        return (page, site);
    }

    private async Task<bool> InteractiveAsync(Page page, CancellationToken ct) =>
        page.Layout != PageLayout.Home && page.PublishedVersionId is not null && !(await access.RightsAsync(page, ct)).Locked;

    public async Task<int> Handle(LikePageCommand cmd, CancellationToken ct)
    {
        var (page, site) = await ReadableAsync(cmd.Id, ct);
        if (!await InteractiveAsync(page, ct)) throw new AppException("Trang này không nhận lượt thích.");
        var uid = access.UserId;
        if (cmd.Like)
        {
            // One like per person (primary key), even when the same person clicks twice at once.
            if (!await db.PageLikes.AnyAsync(l => l.PageId == page.Id && l.UserId == uid, ct))
            {
                db.PageLikes.Add(new PageLike { PageId = page.Id, UserId = uid, CreatedAt = clock.GetUtcNow().UtcDateTime });
                try
                {
                    await db.SaveChangesAsync(ct);
                    if (page.CreatedBy is { } author && author != uid)
                    {
                        var name = await db.Users.Where(u => u.Id == uid).Select(u => u.FullName).FirstAsync(ct);
                        await notify.NotifyUserAsync(author, "page_like", $"{name} đã thích \"{page.Title}\"", null, $"/sites/{site.UrlAlias}/pages/{page.Id}", ct);
                    }
                }
                catch (DbUpdateException)
                {
                    foreach (var e in db.ChangeTracker.Entries<PageLike>().ToList()) e.State = EntityState.Detached;
                }
            }
        }
        else await db.PageLikes.Where(l => l.PageId == page.Id && l.UserId == uid).ExecuteDeleteAsync(ct);
        // Counted from the rows themselves (spec 11: copied counters are recomputed from the source).
        return await db.PageLikes.CountAsync(l => l.PageId == page.Id, ct);
    }

    public async Task<IReadOnlyList<string>> Handle(ListPageLikesQuery q, CancellationToken ct)
    {
        var (page, _) = await ReadableAsync(q.Id, ct);
        return await db.PageLikes.AsNoTracking().Where(l => l.PageId == page.Id).OrderByDescending(l => l.CreatedAt)
            .Join(db.Users, l => l.UserId, u => u.Id, (l, u) => u.FullName).Take(500).ToListAsync(ct);
    }

    private async Task<bool> CommentsOnAsync(Page page, CancellationToken ct) =>
        await settings.GetAsync(SettingKeys.SitesPageComments, true, ct) && page.CommentsEnabled && await InteractiveAsync(page, ct);

    public async Task<IReadOnlyList<CommentDto>> Handle(ListPageCommentsQuery q, CancellationToken ct)
    {
        var (page, _) = await ReadableAsync(q.Id, ct);
        var rows = await db.Comments.AsNoTracking().Where(c => c.FileId == page.Id).OrderBy(c => c.CreatedAt).ToListAsync(ct);
        return await CommentMapping.MapAsync(db, rows, access.UserId, ct);
    }

    public async Task<CommentDto> Handle(AddPageCommentCommand cmd, CancellationToken ct)
    {
        var (page, site) = await ReadableAsync(cmd.Id, ct);
        if (!await CommentsOnAsync(page, ct)) throw new AppException("Bình luận đang tắt trên trang này.");
        var content = cmd.Content?.Trim() ?? "";
        if (content.Length is 0 or > 5000) throw new AppException("Bình luận từ 1 đến 5000 ký tự.");
        if (cmd.ParentId is { } pid && !await db.Comments.AnyAsync(c => c.Id == pid && c.FileId == page.Id, ct)) throw new NotFoundException("Không tìm thấy bình luận được trả lời.");
        var uid = access.UserId;
        var mentions = (cmd.Mentions ?? []).Distinct().ToList();
        mentions = await db.Users.Where(u => mentions.Contains(u.Id) && u.IsActive).Select(u => u.Id).ToListAsync(ct);
        var comment = new Comment { FileId = page.Id, ParentId = cmd.ParentId, Content = content, Mentions = mentions };
        db.Comments.Add(comment);
        await db.SaveChangesAsync(ct);
        var dto = (await CommentMapping.MapAsync(db, [comment], uid, ct))[0];
        var link = $"/sites/{site.UrlAlias}/pages/{page.Id}#comments";
        var preview = content.Length > 120 ? content[..120] + "…" : content;
        // @mentioned people are told only when they can open the page; the author is told of comments (SharePoint emails both).
        foreach (var m in mentions.Where(m => m != uid))
            if (await engine.HasAsync(m, page.Id, AccessRight.ViewItems, ct))
                await notify.NotifyUserAsync(m, "mention", $"{dto.AuthorName} đã nhắc đến bạn trong \"{page.Title}\"", preview, link, ct);
        if (page.CreatedBy is { } author && author != uid && !mentions.Contains(author))
            await notify.NotifyUserAsync(author, "comment", $"{dto.AuthorName} đã bình luận về \"{page.Title}\"", preview, link, ct);
        await audit.LogAsync(new AuditEntry(AuditAction.Comment, ResourceType.Page, page.Id, page.Title, site.SpaceId, new { commentId = comment.Id, mentions }), ct);
        return dto;
    }

    public async Task<Guid> Handle(RecordPageViewCommand cmd, CancellationToken ct)
    {
        var (page, site) = await ReadableAsync(cmd.Id, ct);
        var keepUser = await settings.GetAsync(SettingKeys.SitesTrackViewers, true, ct);
        var view = new PageView
        {
            PageId = page.Id, SiteId = site.Id, UserId = keepUser ? access.UserId : null, ViewedAt = clock.GetUtcNow().UtcDateTime, Device = cmd.Device,
            DurationBucket = cmd.DurationBucket is { } d ? Math.Clamp(d, 0, 100) : null,
        };
        db.PageViews.Add(view);
        await db.SaveChangesAsync(ct);
        return view.Id;
    }

    public async Task<Unit> Handle(SavePageForLaterCommand cmd, CancellationToken ct)
    {
        var (page, _) = await ReadableAsync(cmd.Id, ct);
        var uid = access.UserId;
        // Not for guests (SharePoint: "Save for later is not supported for guest users").
        if (await db.Users.AnyAsync(u => u.Id == uid && u.IsGuest, ct)) throw new ForbiddenException("Khách bên ngoài không dùng được \"Lưu để đọc sau\".");
        if (cmd.Save)
        {
            if (!await db.SavedForLater.AnyAsync(s => s.UserId == uid && s.PageId == page.Id, ct))
            {
                db.SavedForLater.Add(new SavedForLater { UserId = uid, PageId = page.Id, TenantId = page.TenantId });
                try { await db.SaveChangesAsync(ct); }
                catch (DbUpdateException) { foreach (var e in db.ChangeTracker.Entries<SavedForLater>().ToList()) e.State = EntityState.Detached; }
            }
            else await db.SavedForLater.Where(s => s.UserId == uid && s.PageId == page.Id).ExecuteUpdateAsync(u => u.SetProperty(s => s.DeletedAt, (DateTime?)null), ct);
        }
        else await db.SavedForLater.Where(s => s.UserId == uid && s.PageId == page.Id).ExecuteDeleteAsync(ct);
        return Unit.Value;
    }

    public async Task<IReadOnlyList<SavedPageDto>> Handle(ListSavedForLaterQuery q, CancellationToken ct)
    {
        var uid = access.UserId;
        var viewer = await filter.ForAsync(uid, ct);
        var visible = filter.Visible(viewer);
        var saved = await db.SavedForLater.AsNoTracking().Where(s => s.UserId == uid && s.DeletedAt == null).Select(s => new { s.PageId, s.CreatedAt }).ToListAsync(ct);
        var ids = saved.Select(s => s.PageId).ToList();
        var pages = await db.Pages.AsNoTracking().Where(p => ids.Contains(p.Id) && p.DeletedAt == null && p.PublishedVersionId != null && visible.Contains(p.Id))
            .Join(db.Sites, p => p.SiteId, s => s.Id, (p, s) => new { p.Id, p.Title, p.IsNews, s.UrlAlias, s.SpaceId })
            .Join(db.Workspaces, x => x.SpaceId, w => w.Id, (x, w) => new { x.Id, x.Title, x.IsNews, x.UrlAlias, SiteTitle = w.Name }).ToListAsync(ct);
        var when = saved.ToDictionary(s => s.PageId, s => s.CreatedAt);
        return pages.Select(p => new SavedPageDto(p.Id, p.Title, p.UrlAlias, p.SiteTitle, p.IsNews, when[p.Id])).OrderByDescending(p => p.SavedAt).Take(200).ToList();
    }

    /// <summary>"Tài liệu gần đây" web part: the site's documents changed lately, trimmed in SQL to what the viewer may see.</summary>
    public async Task<IReadOnlyList<RecentDocumentDto>> Handle(RecentDocumentsQuery q, CancellationToken ct)
    {
        var (site, _) = await siteAccess.LoadAsync(q.SiteId, ct);
        await siteAccess.DemandReadAsync(site, ct);
        var uid = access.UserId;
        var viewer = await filter.ForAsync(uid, ct);
        var rows = await filter.Files(db.Files.AsNoTracking().Where(f => f.WorkspaceId == site.SpaceId && !f.IsDeleted), viewer)
            .OrderByDescending(f => f.UpdatedAt ?? f.CreatedAt).ThenBy(f => f.Id).Take(Math.Clamp(q.Count, 1, 30))
            .Select(f => new { f.Id, f.Name, f.Extension, f.MediaType, Modified = f.UpdatedAt ?? f.CreatedAt, By = f.UpdatedBy ?? f.CreatedBy, f.ThumbnailKey }).ToListAsync(ct);
        var ids = rows.Where(r => r.By.HasValue).Select(r => r.By!.Value).Distinct().ToList();
        var names = await db.Users.AsNoTracking().Where(u => ids.Contains(u.Id)).ToDictionaryAsync(u => u.Id, u => u.FullName, ct);
        return rows.Select(r => new RecentDocumentDto(r.Id, r.Name, r.Extension, r.MediaType, r.Modified, r.By is { } b ? names.GetValueOrDefault(b) : null,
            r.ThumbnailKey is null ? null : ThumbnailUrls.For(tickets, uid, r.Id))).ToList();
    }
}
