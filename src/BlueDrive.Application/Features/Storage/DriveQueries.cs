using BlueDrive.Application.Abstractions;
using BlueDrive.Application.Common;
using BlueDrive.Application.Localization;
using BlueDrive.Application.Security;
using BlueDrive.Domain.Entities;
using BlueDrive.Domain.Enums;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace BlueDrive.Application.Features.Storage;

public sealed record DriveItemDto(
    Guid Id, string Type, string Name, Guid WorkspaceId, Guid? ParentId, long SizeBytes, MediaType? MediaType, string? Extension, string? MimeType,
    DateTime CreatedAt, DateTime? UpdatedAt, Guid? CreatedBy, string? CreatedByName, bool IsStarred, bool HasThumbnail, ApprovalStatus? ApprovalStatus,
    int? VersionNo, string? Title, IReadOnlyList<string>? Tags, string? WorkspaceName = null, string? ThumbnailUrl = null,
    Guid? ShortcutId = null, string? ShortcutState = null, Guid? CheckedOutBy = null, bool IsPinned = false, bool IsDocumentSet = false);

/// <summary>Adds short-lived signed thumbnail URLs (usable in &lt;img src&gt;) to listing items.</summary>
public static class ThumbnailUrls
{
    public static string For(IContentTicketService tickets, Guid userId, Guid fileId, bool large = false)
        => $"/api/v1/content/{Uri.EscapeDataString(tickets.Issue(new ContentTicket(userId, large ? "preview" : "thumb", fileId, null, true, null, null), TimeSpan.FromHours(6)))}";

    public static List<DriveItemDto> Apply(IEnumerable<DriveItemDto> items, IContentTicketService tickets, Guid userId)
        => items.Select(i => i.HasThumbnail && i.Type == "file" ? i with { ThumbnailUrl = For(tickets, userId, i.Id) } : i).ToList();
}

/// <param name="Shared">The "Được chia sẻ với tôi" entry standing for the levels above that the user may not see.</param>
public sealed record BreadcrumbItem(Guid? Id, string Name, bool Shared = false);

public sealed record AccessFlags(bool CanView, bool CanDownload, bool CanEdit, bool CanUpload, bool CanManage, bool CanApprove, bool WorkspaceLocked,
    bool CanShare = false, bool CanDelete = false)
{
    public static AccessFlags From(ResourceAccess a) => new(a.CanView, a.CanDownload, a.CanEdit, a.CanUpload && !a.WorkspaceLocked, a.CanManage, a.CanApprove, a.WorkspaceLocked,
        a.CanShare, a.CanDelete);
}

public sealed record FolderInfoDto(Guid? Id, string Name, Guid WorkspaceId, string WorkspaceName, WorkspaceType WorkspaceType, Guid? ParentId,
    bool RequiresApproval, bool BreakInheritance, IReadOnlyList<BreadcrumbItem> Breadcrumb, AccessFlags Access, bool IsDocumentSet = false);

/// <summary>
/// What a Drive is called on the screen. It is stored as "Tài liệu của <tên>"; in English one's own is "My files" and somebody else's goes by the
/// person's name.
/// </summary>
public static class DriveNames
{
    public static string Of(Workspace ws, Guid reader, string? ownerName) => ws.Type != WorkspaceType.Personal ? ws.Name
        : ws.OwnerId == reader ? LabelText.Localize("Tài liệu của tôi") : RequestLanguage.Vietnamese ? ws.Name : ownerName ?? ws.Name;

    public static async Task<string> OfAsync(IAppDbContext db, Workspace ws, Guid reader, CancellationToken ct) =>
        Of(ws, reader, ws.Type == WorkspaceType.Personal && ws.OwnerId != reader && !RequestLanguage.Vietnamese
            ? await db.Users.AsNoTracking().Where(u => u.Id == ws.OwnerId).Select(u => u.FullName).FirstOrDefaultAsync(ct) : null);
}

public static class DriveProjection
{
    // English: a Drive by its owner's name (DriveNames).
    private static bool ByOwner => !RequestLanguage.Vietnamese;

    public static IQueryable<DriveItemDto> Files(IAppDbContext db, IQueryable<StoredFile> q, Guid userId)
    {
        var byOwner = ByOwner;
        return q.Select(f => new DriveItemDto(
        f.Id, "file", f.Name, f.WorkspaceId, f.FolderId, f.SizeBytes, f.MediaType, f.Extension, f.MimeType, f.CreatedAt, f.UpdatedAt, f.CreatedBy,
        db.Users.Where(u => u.Id == f.CreatedBy).Select(u => u.FullName).FirstOrDefault(),
        db.UserFavorites.Any(s => s.UserId == userId && s.ItemType == FavoriteItemType.File && s.ItemId == f.Id),
        f.ThumbnailKey != null, f.ApprovalStatus, db.FileVersions.Where(v => v.Id == f.CurrentVersionId).Select(v => (int?)v.VersionNo).FirstOrDefault(),
        f.Title, f.Tags, byOwner && f.Workspace!.Type == WorkspaceType.Personal ? f.Workspace.Owner!.FullName : f.Workspace!.Name, null, null, null, f.CheckedOutBy, f.PinnedAt != null));
    }

    public static IQueryable<DriveItemDto> Folders(IAppDbContext db, IQueryable<Folder> q, Guid userId)
    {
        var byOwner = ByOwner;
        return q.Select(f => new DriveItemDto(
        f.Id, "folder", f.Name, f.WorkspaceId, f.ParentId, 0, null, null, null, f.CreatedAt, f.UpdatedAt, f.CreatedBy,
        db.Users.Where(u => u.Id == f.CreatedBy).Select(u => u.FullName).FirstOrDefault(),
        db.UserFavorites.Any(s => s.UserId == userId && s.ItemType == FavoriteItemType.Folder && s.ItemId == f.Id),
        false, null, null, null, null, byOwner && f.Workspace!.Type == WorkspaceType.Personal ? f.Workspace.Owner!.FullName : f.Workspace!.Name, null, null, null, null, f.PinnedAt != null, f.IsDocumentSet));
    }

    /// <summary>Hides not-yet-approved files from users who can neither edit nor approve (except their own uploads).</summary>
    public static IQueryable<StoredFile> VisibleApproval(IQueryable<StoredFile> q, ResourceAccess access, Guid userId)
        => access.Level >= AccessLevel.Edit || access.CanApprove ? q : q.Where(f => f.ApprovalStatus == ApprovalStatus.Approved || f.CreatedBy == userId);

    public static IQueryable<StoredFile> SortFiles(IQueryable<StoredFile> q, string? sort) => sort switch
    {
        "name" => q.OrderBy(f => f.Name),
        "-name" => q.OrderByDescending(f => f.Name),
        "size" => q.OrderBy(f => f.SizeBytes),
        "-size" => q.OrderByDescending(f => f.SizeBytes),
        "createdAt" => q.OrderBy(f => f.CreatedAt),
        "-createdAt" => q.OrderByDescending(f => f.CreatedAt),
        "updatedAt" => q.OrderBy(f => f.UpdatedAt ?? f.CreatedAt),
        "-updatedAt" => q.OrderByDescending(f => f.UpdatedAt ?? f.CreatedAt),
        _ => q.OrderBy(f => f.Name),
    };

    public static IQueryable<Folder> SortFolders(IQueryable<Folder> q, string? sort) => sort switch
    {
        "-name" => q.OrderByDescending(f => f.Name),
        "createdAt" => q.OrderBy(f => f.CreatedAt),
        "updatedAt" => q.OrderBy(f => f.UpdatedAt ?? f.CreatedAt),
        "-createdAt" or "-updatedAt" => q.OrderByDescending(f => f.UpdatedAt ?? f.CreatedAt),
        _ => q.OrderBy(f => f.Name),
    };
}

/// <summary>Folder contents: sub-folders first, then files; server-side paging across both (#18, #44).</summary>
public sealed record ListItemsQuery(Guid WorkspaceId, Guid? FolderId, MediaType? MediaType) : PageQuery, IRequest<PagedResult<DriveItemDto>>;

public sealed class ListItemsHandler(IAppDbContext db, ICurrentUser me, IResourceAuthorizationService auth, IContentTicketService tickets, Access.AccessFilter filter,
    Access.IItemPermissionService engine)
    : IRequestHandler<ListItemsQuery, PagedResult<DriveItemDto>>
{
    public async Task<PagedResult<DriveItemDto>> Handle(ListItemsQuery q, CancellationToken ct)
    {
        var uid = me.RequireUserId();
        var access = q.FolderId is { } fid ? await auth.GetAccessAsync(uid, ResourceType.Folder, fid, ct) : await auth.GetAccessAsync(uid, ResourceType.Workspace, q.WorkspaceId, ct);
        if (q.FolderId.HasValue && !await db.Folders.AnyAsync(f => f.Id == q.FolderId && f.WorkspaceId == q.WorkspaceId && !f.IsDeleted, ct))
            throw new NotFoundException("Không tìm thấy thư mục.");

        var folders = db.Folders.AsNoTracking().Where(f => f.WorkspaceId == q.WorkspaceId && f.ParentId == q.FolderId && !f.IsDeleted);
        var files = db.Files.AsNoTracking().Where(f => f.WorkspaceId == q.WorkspaceId && f.FolderId == q.FolderId && !f.IsDeleted);
        // Security trimming in SQL on the new permission model: each child is listed only to who may see it (its own ACL decides for
        // items that stopped inheriting; items shared alone show up even when the container itself is not visible).
        var viewer = await filter.ForAsync(uid, ct);
        folders = filter.Folders(folders, viewer);
        files = filter.Files(files, viewer);
        if (!access.CanView && !await folders.AnyAsync(ct) && !await files.AnyAsync(ct))
            throw new NotFoundException("Không tìm thấy thư mục hoặc bạn không có quyền truy cập.");

        if (!string.IsNullOrWhiteSpace(q.Q))
        {
            var term = TextUtil.Unaccent(q.Q.Trim());
            folders = folders.Where(f => DbFn.Unaccent(f.Name).Contains(term));
            files = files.Where(f => DbFn.Unaccent(f.Name).Contains(term) || (f.Title != null && DbFn.Unaccent(f.Title).Contains(term)));
        }
        if (q.MediaType.HasValue)
        {
            files = files.Where(f => f.MediaType == q.MediaType);
            folders = folders.Where(_ => false);
        }

        // Shortcuts of the folder first (spec 1.2), for who may see the folder; not when filtering by name or type.
        var shortcuts = access.CanView && string.IsNullOrWhiteSpace(q.Q) && !q.MediaType.HasValue
            ? await ShortcutListing.RowsAsync(db, engine, uid, q.WorkspaceId, q.FolderId, ct) : [];
        var folderCount = await folders.CountAsync(ct);
        var fileCount = await files.CountAsync(ct);
        var skip = (q.SafePage - 1) * q.SafePageSize;
        var take = q.SafePageSize;
        var items = new List<DriveItemDto>(take);
        items.AddRange(shortcuts.Skip(skip).Take(take));
        skip = Math.Max(0, skip - shortcuts.Count);
        take -= items.Count;
        if (take > 0 && skip < folderCount)
            items.AddRange(await DriveProjection.Folders(db, DriveProjection.SortFolders(folders, q.Sort).Skip(skip).Take(take), uid).ToListAsync(ct));
        var remaining = (q.SafePageSize - items.Count);
        if (remaining > 0)
        {
            var fileSkip = Math.Max(0, skip - folderCount);
            items.AddRange(await DriveProjection.Files(db, DriveProjection.SortFiles(files, q.Sort).Skip(fileSkip).Take(remaining), uid).ToListAsync(ct));
        }
        return new PagedResult<DriveItemDto>(ThumbnailUrls.Apply(items, tickets, uid), shortcuts.Count + folderCount + fileCount, q.SafePage, q.SafePageSize);
    }
}

public sealed record GetFolderInfoQuery(Guid WorkspaceId, Guid? FolderId) : IRequest<FolderInfoDto>;

public sealed class GetFolderInfoHandler(IAppDbContext db, ICurrentUser me, IResourceAuthorizationService auth, Access.AccessFilter filter)
    : IRequestHandler<GetFolderInfoQuery, FolderInfoDto>
{
    public async Task<FolderInfoDto> Handle(GetFolderInfoQuery q, CancellationToken ct)
    {
        var uid = me.RequireUserId();
        var ws = await db.Workspaces.AsNoTracking().FirstOrDefaultAsync(w => w.Id == q.WorkspaceId, ct) ?? throw new NotFoundException("Không tìm thấy nhóm tài nguyên.");
        var wsName = await DriveNames.OfAsync(db, ws, uid, ct);
        if (q.FolderId is not { } fid)
        {
            var a = await auth.GetAccessAsync(uid, ResourceType.Workspace, ws.Id, ct);
            // Spec 4.4 (no leaking existence): the root's name only to who may open it or holds something shared inside it.
            if (a.Level < AccessLevel.View && !await filter.Workspaces(await filter.ForAsync(uid, ct)).ContainsAsync(ws.Id, ct))
                throw new NotFoundException("Không tìm thấy nhóm tài nguyên.");
            return new FolderInfoDto(null, wsName, ws.Id, wsName, ws.Type, null, false, false, [new BreadcrumbItem(null, wsName)], AccessFlags.From(a));
        }
        var folder = await db.Folders.AsNoTracking().FirstOrDefaultAsync(f => f.Id == fid && f.WorkspaceId == ws.Id && !f.IsDeleted, ct) ?? throw new NotFoundException("Không tìm thấy thư mục.");
        var access = await auth.GetAccessAsync(uid, ResourceType.Folder, fid, ct);
        if (access.Level < AccessLevel.View) throw new NotFoundException("Không tìm thấy thư mục.");
        var crumbs = await FileLocation.BuildAsync(db, ws, folder, uid, ct, auth);
        return new FolderInfoDto(folder.Id, folder.Name, ws.Id, wsName, ws.Type, folder.ParentId, folder.RequiresApproval, folder.BreakInheritance, crumbs, AccessFlags.From(access), folder.IsDocumentSet);
    }
}

public sealed record FolderTreeNode(Guid Id, Guid? ParentId, string Name, List<FolderTreeNode> Children);

/// <summary>#82: folder tree of a workspace (used by pickers "Sao chép tới..." / "Di chuyển tới...").</summary>
public sealed record GetFolderTreeQuery(Guid WorkspaceId) : IRequest<IReadOnlyList<FolderTreeNode>>;

public sealed class GetFolderTreeHandler(IAppDbContext db, ICurrentUser me, IResourceAuthorizationService auth, Access.AccessFilter filter)
    : IRequestHandler<GetFolderTreeQuery, IReadOnlyList<FolderTreeNode>>
{
    public async Task<IReadOnlyList<FolderTreeNode>> Handle(GetFolderTreeQuery q, CancellationToken ct)
    {
        var uid = me.RequireUserId();
        await auth.EnsureAsync(uid, ResourceType.Workspace, q.WorkspaceId, AccessLevel.View, ct);
        // Review D4: the same SQL filter as the folder listing — a folder with broken inheritance the person may not open is not named
        // in the "Copy to / Move to" pickers either (one they may open under a hidden parent shows at the top).
        var viewer = await filter.ForAsync(uid, ct);
        var rows = await filter.Folders(db.Folders.AsNoTracking().Where(f => f.WorkspaceId == q.WorkspaceId && !f.IsDeleted), viewer).OrderBy(f => f.Name)
            .Select(f => new { f.Id, f.ParentId, f.Name }).ToListAsync(ct);
        var nodes = rows.ToDictionary(r => r.Id, r => new FolderTreeNode(r.Id, r.ParentId, r.Name, []));
        var roots = new List<FolderTreeNode>();
        foreach (var n in nodes.Values)
            if (n.ParentId is { } p && nodes.TryGetValue(p, out var parent)) parent.Children.Add(n); else roots.Add(n);
        return roots;
    }
}

/// <param name="Major">With <paramref name="Minor"/>: the 1.0 / 1.1 label (spec 1.4); a minor version is a draft.</param>
public sealed record FileVersionDto(Guid Id, int VersionNo, long SizeBytes, [property: Localized] string? ChangeNote, Guid? CreatedBy, string? CreatedByName, DateTime CreatedAt, bool IsCurrent,
    int Major = 0, int Minor = 0, bool IsPublished = true);

public sealed record CatalogTagDto(Guid Id, Guid CatalogId, string CatalogName, string Name);

public sealed record FileDetailDto(
    Guid Id, string Name, string? Title, string? Description, IReadOnlyList<string> Tags, string Extension, string MimeType, MediaType MediaType,
    [property: Localized] string MediaTypeName, long SizeBytes, Guid WorkspaceId, string WorkspaceName, WorkspaceType WorkspaceType, Guid? FolderId, IReadOnlyList<BreadcrumbItem> Location,
    Guid? CreatedBy, string? CreatedByName, DateTime CreatedAt, Guid? UpdatedBy, string? UpdatedByName, DateTime? UpdatedAt,
    ApprovalStatus ApprovalStatus, string? RejectionReason, ScanStatus ScanStatus, int? Width, int? Height, double? DurationSeconds,
    bool HasThumbnail, bool HasPreview, string? ChecksumSha256, IReadOnlyList<CatalogTagDto> Catalogs, IReadOnlyList<FileVersionDto> Versions,
    bool IsStarred, AccessFlags Access, bool IsDeleted, string? ThumbnailUrl = null, string? PreviewUrl = null, bool ContentBlocked = false,
    Guid? CheckedOutBy = null, string? CheckedOutByName = null, DateTime? CheckedOutAt = null, bool HasDraft = false, VersioningMode Versioning = VersioningMode.Major,
    bool RequireCheckout = false, string? LibraryName = null,
    string? LabelName = null, string? LabelColor = null, bool Watermark = false, PhotoInfoDto? Photo = null,
    string? RetentionName = null, DateTime? RetainUntil = null, IReadOnlyList<PictureLabelDto>? PictureLabels = null);

/// <summary>EXIF of a photo (OD-147). TakenAt is the camera's own clock without a zone ("yyyy-MM-ddTHH:mm:ss"), shown as written.</summary>
public sealed record PhotoInfoDto(string? TakenAt, string? Camera, double? Latitude, double? Longitude);

public sealed record GetFileDetailQuery(Guid Id, bool RecordView = true) : IRequest<FileDetailDto>;

public sealed class GetFileDetailHandler(IAppDbContext db, ICurrentUser me, IResourceAuthorizationService auth, IContentTicketService tickets, TimeProvider clock,
    Libraries.Libraries libraries, Access.IItemPermissionService engine, Access.Labels labels, BlueDrive.Application.Abstractions.ISettingsService settings,
    Retention.RetentionService retention, IPictureLabelNames pictureLabels)
    : IRequestHandler<GetFileDetailQuery, FileDetailDto>
{
    public async Task<FileDetailDto> Handle(GetFileDetailQuery q, CancellationToken ct)
    {
        var uid = me.RequireUserId();
        var access = await auth.EnsureAsync(uid, ResourceType.File, q.Id, AccessLevel.View, ct);
        var f = await db.Files.AsNoTracking().Include(x => x.Workspace).Include(x => x.Folder).FirstAsync(x => x.Id == q.Id, ct);
        var location = await FileLocation.BuildAsync(db, f.Workspace!, f.Folder, uid, ct, auth);
        var userIds = new[] { f.CreatedBy, f.UpdatedBy, f.CheckedOutBy }.Where(x => x.HasValue).Select(x => x!.Value).ToList();
        var users = await db.Users.AsNoTracking().Where(u => userIds.Contains(u.Id)).ToDictionaryAsync(u => u.Id, u => u.FullName, ct);
        // Drafts (minor versions) are listed only to who may see them (spec 1.4).
        var rights = await engine.GetEffectiveAsync(uid, f.Id, ct);
        var drafts = Domain.Permissions.AccessRights.Has(rights, Domain.Permissions.AccessRight.ViewDrafts);
        var versions = await db.FileVersions.AsNoTracking().Where(v => v.FileId == f.Id && (drafts || v.IsPublished)).OrderByDescending(v => v.VersionNo)
            .Select(v => new FileVersionDto(v.Id, v.VersionNo, v.SizeBytes, v.ChangeNote, v.CreatedBy,
                db.Users.Where(u => u.Id == v.CreatedBy).Select(u => u.FullName).FirstOrDefault(), v.CreatedAt, v.Id == f.CurrentVersionId, v.Major, v.Minor, v.IsPublished)).ToListAsync(ct);
        var library = await libraries.ForAsync(f.WorkspaceId, f.FolderId, ct);
        var label = (await labels.ForAsync(f.Id, ct))?.Label;
        // OD-145: the retention that keeps the file (its label's, its library's…), as OneDrive shows a retention label; legal holds stay unsaid.
        var kept = await retention.ForFileAsync(f.Id, ct);
        var catalogs = await db.FileCatalogItems.AsNoTracking().Where(c => c.FileId == f.Id)
            .Select(c => new CatalogTagDto(c.CatalogItemId, c.CatalogItem!.CatalogId, c.CatalogItem.Catalog!.Name, c.CatalogItem.Name)).ToListAsync(ct);
        var starred = await db.UserFavorites.AnyAsync(s => s.UserId == uid && s.ItemType == FavoriteItemType.File && s.ItemId == f.Id, ct);
        // OD-142: of the version people see now; one uploaded a moment ago has not been looked at yet.
        var shows = f.MediaType != MediaType.Image ? null
            : (await db.PictureLabels.AsNoTracking().Where(l => l.FileId == f.Id && l.VersionId == f.CurrentVersionId).Select(l => l.Labels).FirstOrDefaultAsync(ct))
                ?.Select(pictureLabels.Name).OfType<PictureLabelDto>().ToList();
        if (q.RecordView)
        {
            var now = clock.GetUtcNow().UtcDateTime;
            await RecentTracker.TouchAsync(db, uid, f.Id, "view", now, ct);
            // BlueSite analytics: views of files in a site's libraries (the user only when the tenant keeps viewer names).
            if (await db.Sites.AsNoTracking().Where(s => s.SpaceId == f.WorkspaceId && s.DeletedAt == null).Select(s => (Guid?)s.Id).FirstOrDefaultAsync(ct) is { } siteId)
            {
                var keep = await settings.GetAsync(BlueDrive.Application.Settings.SettingKeys.SitesTrackViewers, true, ct);
                db.FileViews.Add(new FileView { FileId = f.Id, SiteId = siteId, UserId = keep ? uid : null, ViewedAt = now });
                await db.SaveChangesAsync(ct);
            }
        }
        return new FileDetailDto(f.Id, f.Name, f.Title, f.Description, f.Tags, f.Extension, f.MimeType, f.MediaType, MediaTypeNames.Of(f.MediaType), f.SizeBytes,
            f.WorkspaceId, location[0].Name, f.Workspace!.Type, f.FolderId, location, f.CreatedBy, f.CreatedBy is { } c ? users.GetValueOrDefault(c) : null, f.CreatedAt,
            f.UpdatedBy, f.UpdatedBy is { } u2 ? users.GetValueOrDefault(u2) : null, f.UpdatedAt, f.ApprovalStatus, f.RejectionReason, f.ScanStatus,
            f.Width, f.Height, f.DurationSeconds, f.ThumbnailKey != null, f.PreviewKey != null, f.ChecksumSha256, catalogs, versions, starred,
            AccessFlags.From(access), f.IsDeleted,
            f.ThumbnailKey != null ? ThumbnailUrls.For(tickets, uid, f.Id) : null, f.PreviewKey != null ? ThumbnailUrls.For(tickets, uid, f.Id, large: true) : null,
            // Quarantined, or still waiting for its malware scan and uploaded by someone else: the UI shows why instead of the content.
            await ScanGate.BlockReasonAsync(db, f, null, uid, ct) is not null,
            f.CheckedOutBy, f.CheckedOutBy is { } co ? users.GetValueOrDefault(co) : null, f.CheckedOutAt, drafts && f.PublishedVersionId != f.CurrentVersionId,
            library.Versioning, library.RequireCheckout, library.Name,
            // Spec 11.9: a watermark for "Chỉ xem" and for labels requiring it.
            label?.Name, label?.Color, label?.Watermark == true || !access.CanDownload,
            f.TakenAt is null && f.Camera is null && f.Latitude is null ? null : new PhotoInfoDto(f.TakenAt?.ToString("yyyy-MM-dd'T'HH:mm:ss", System.Globalization.CultureInfo.InvariantCulture), f.Camera, f.Latitude, f.Longitude),
            kept?.PolicyName, kept?.RetainUntil, shows);
    }
}

public static class FileLocation
{
    /// <summary>
    /// Path of a folder or file. With <paramref name="auth"/> it starts at the highest level the user may see (spec 1.3): the names of the Space
    /// and folders above something shared with them are not shown, an "Được chia sẻ với tôi" entry stands for them.
    /// </summary>
    public static async Task<List<BreadcrumbItem>> BuildAsync(IAppDbContext db, Workspace ws, Folder? folder, Guid userId, CancellationToken ct,
        IResourceAuthorizationService? auth = null)
    {
        var wsName = await DriveNames.OfAsync(db, ws, userId, ct);
        var list = new List<BreadcrumbItem> { new(null, wsName) };
        if (folder is not null)
        {
            var ids = LegacyResourceAuthorizationService.PathIds(folder.Path);
            var names = await db.Folders.AsNoTracking().Where(f => ids.Contains(f.Id)).ToDictionaryAsync(f => f.Id, f => f.Name, ct);
            list.AddRange(ids.AsEnumerable().Reverse().Where(names.ContainsKey).Select(id => new BreadcrumbItem(id, names[id])));
        }
        if (auth is null || await auth.CanAsync(userId, ResourceType.Workspace, ws.Id, AccessLevel.View, ct)) return list;
        var first = 1;
        while (first < list.Count && !await auth.CanAsync(userId, ResourceType.Folder, list[first].Id!.Value, AccessLevel.View, ct)) first++;
        return [new BreadcrumbItem(null, LabelText.Localize("Được chia sẻ với tôi"), Shared: true), .. list.Skip(first)];
    }

    public static string ToText(IEnumerable<BreadcrumbItem> crumbs) => string.Join(" / ", crumbs.Select(c => c.Name));
}

// ---------- Recent (#18), starred (#23), favorites ----------
public sealed record ListRecentQuery(int Take = 50) : IRequest<IReadOnlyList<DriveItemDto>>;

public sealed class ListRecentHandler(IAppDbContext db, ICurrentUser me, IResourceAuthorizationService auth, IContentTicketService tickets, Access.AccessFilter filter)
    : IRequestHandler<ListRecentQuery, IReadOnlyList<DriveItemDto>>
{
    public async Task<IReadOnlyList<DriveItemDto>> Handle(ListRecentQuery q, CancellationToken ct)
    {
        var uid = me.RequireUserId();
        var ids = await db.RecentItems.AsNoTracking().Where(r => r.UserId == uid && r.Action != Sites.SiteVisits.Action).OrderByDescending(r => r.AccessedAt).Take(Math.Clamp(q.Take, 1, 200) * 2)
            .Select(r => r.ItemId).ToListAsync(ct);
        // Trimmed in SQL first (review D1): the per-item check below then runs about once per row shown, not once per candidate.
        var viewer = await filter.ForAsync(uid, ct);
        var items = await DriveProjection.Files(db, filter.Files(db.Files.AsNoTracking().Where(f => ids.Contains(f.Id) && !f.IsDeleted), viewer), uid).ToListAsync(ct);
        var order = ids.Select((id, i) => (id, i)).ToDictionary(x => x.id, x => x.i);
        var result = new List<DriveItemDto>();
        foreach (var it in items.OrderBy(i => order[i.Id]))
        {
            if (result.Count >= q.Take) break;
            if (await auth.CanAsync(uid, ResourceType.File, it.Id, AccessLevel.View, ct)) result.Add(it);
        }
        return ThumbnailUrls.Apply(result, tickets, uid);
    }
}

public sealed record ListStarredQuery : IRequest<IReadOnlyList<DriveItemDto>>
{
    /// <summary>The most recently starred items shown (review D1): every one still gets a precise access check.</summary>
    public const int Limit = 500;
}

public sealed class ListStarredHandler(IAppDbContext db, ICurrentUser me, IResourceAuthorizationService auth, IContentTicketService tickets, Access.AccessFilter filter)
    : IRequestHandler<ListStarredQuery, IReadOnlyList<DriveItemDto>>
{
    public async Task<IReadOnlyList<DriveItemDto>> Handle(ListStarredQuery q, CancellationToken ct)
    {
        var uid = me.RequireUserId();
        var favs = await db.UserFavorites.AsNoTracking().Where(s => s.UserId == uid).OrderByDescending(s => s.CreatedAt).Take(ListStarredQuery.Limit).ToListAsync(ct);
        var fileIds = favs.Where(f => f.ItemType == FavoriteItemType.File).Select(f => f.ItemId).ToList();
        var folderIds = favs.Where(f => f.ItemType == FavoriteItemType.Folder).Select(f => f.ItemId).ToList();
        var viewer = await filter.ForAsync(uid, ct);
        var items = await DriveProjection.Folders(db, filter.Folders(db.Folders.AsNoTracking().Where(f => folderIds.Contains(f.Id) && !f.IsDeleted), viewer), uid).ToListAsync(ct);
        items.AddRange(await DriveProjection.Files(db, filter.Files(db.Files.AsNoTracking().Where(f => fileIds.Contains(f.Id) && !f.IsDeleted), viewer), uid).ToListAsync(ct));
        var result = new List<DriveItemDto>();
        foreach (var it in items)
            if (await auth.CanAsync(uid, it.Type == "file" ? ResourceType.File : ResourceType.Folder, it.Id, AccessLevel.View, ct)) result.Add(it);
        return ThumbnailUrls.Apply(result, tickets, uid);
    }
}

public sealed record SetFavoriteCommand(FavoriteItemType ItemType, Guid ItemId, bool Starred) : IRequest<Unit>;

public sealed class SetFavoriteHandler(IAppDbContext db, ICurrentUser me, IResourceAuthorizationService auth, TimeProvider clock) : IRequestHandler<SetFavoriteCommand, Unit>
{
    public async Task<Unit> Handle(SetFavoriteCommand cmd, CancellationToken ct)
    {
        var uid = me.RequireUserId();
        await auth.EnsureAsync(uid, cmd.ItemType == FavoriteItemType.File ? ResourceType.File : ResourceType.Folder, cmd.ItemId, AccessLevel.View, ct);
        var existing = await db.UserFavorites.FirstOrDefaultAsync(s => s.UserId == uid && s.ItemType == cmd.ItemType && s.ItemId == cmd.ItemId, ct);
        if (cmd.Starred && existing is null) db.UserFavorites.Add(new UserFavorite { UserId = uid, ItemType = cmd.ItemType, ItemId = cmd.ItemId, CreatedAt = clock.GetUtcNow().UtcDateTime });
        if (!cmd.Starred && existing is not null) db.UserFavorites.Remove(existing);
        await db.SaveChangesAsync(ct);
        return Unit.Value;
    }
}
