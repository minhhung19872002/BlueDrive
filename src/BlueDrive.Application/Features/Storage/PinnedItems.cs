using BlueDrive.Application.Abstractions;
using BlueDrive.Application.Common;
using BlueDrive.Application.Security;
using BlueDrive.Domain.Enums;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace BlueDrive.Application.Features.Storage;

// SharePoint's "Pin to top" (SP-177): up to three files or folders of a folder (or of the top of a library) shown as cards above its list.
// Whoever may edit the folder pins and unpins, for everyone; each viewer sees only the pinned items they may see.

public static class PinnedItems
{
    public const int MaxPerFolder = 3;
}

public sealed record ListPinnedItemsQuery(Guid WorkspaceId, Guid? FolderId) : IRequest<IReadOnlyList<DriveItemDto>>;

public sealed class ListPinnedItemsHandler(IAppDbContext db, ICurrentUser me, IContentTicketService tickets, Access.AccessFilter filter)
    : IRequestHandler<ListPinnedItemsQuery, IReadOnlyList<DriveItemDto>>
{
    public async Task<IReadOnlyList<DriveItemDto>> Handle(ListPinnedItemsQuery q, CancellationToken ct)
    {
        var uid = me.RequireUserId();
        var viewer = await filter.ForAsync(uid, ct);
        var folders = filter.Folders(db.Folders.AsNoTracking()
            .Where(f => f.WorkspaceId == q.WorkspaceId && f.ParentId == q.FolderId && f.PinnedAt != null && !f.IsDeleted), viewer);
        var files = filter.Files(db.Files.AsNoTracking()
            .Where(f => f.WorkspaceId == q.WorkspaceId && f.FolderId == q.FolderId && f.PinnedAt != null && !f.IsDeleted), viewer);
        var pinned = await folders.Select(f => new { f.Id, f.PinnedAt }).ToListAsync(ct);
        pinned.AddRange(await files.Select(f => new { f.Id, f.PinnedAt }).ToListAsync(ct));
        // Items moved in from another folder keep their pin: the first three pinned are shown.
        var shown = pinned.OrderBy(p => p.PinnedAt).Take(PinnedItems.MaxPerFolder).Select(p => p.Id).ToList();
        var items = await DriveProjection.Folders(db, folders.Where(f => shown.Contains(f.Id)), uid).ToListAsync(ct);
        items.AddRange(await DriveProjection.Files(db, files.Where(f => shown.Contains(f.Id)), uid).ToListAsync(ct));
        return ThumbnailUrls.Apply(items.OrderBy(i => shown.IndexOf(i.Id)), tickets, uid);
    }
}

public sealed record SetPinnedCommand(ResourceType ResourceType, Guid Id, bool Pinned) : IRequest<Unit>;

public sealed class SetPinnedHandler(IAppDbContext db, ICurrentUser me, IResourceAuthorizationService auth, IAuditLogger audit, TimeProvider clock)
    : IRequestHandler<SetPinnedCommand, Unit>
{
    public async Task<Unit> Handle(SetPinnedCommand cmd, CancellationToken ct)
    {
        var uid = me.RequireUserId();
        if (cmd.ResourceType is not (ResourceType.File or ResourceType.Folder)) throw new AppException("Chỉ ghim được tệp hoặc thư mục.");
        await auth.EnsureAsync(uid, cmd.ResourceType, cmd.Id, AccessLevel.View, ct);
        Guid workspaceId;
        Guid? parentId;
        string name;
        DateTime? pinnedAt;
        if (cmd.ResourceType == ResourceType.File)
        {
            var f = await db.Files.FirstOrDefaultAsync(x => x.Id == cmd.Id && !x.IsDeleted, ct) ?? throw new NotFoundException("Không tìm thấy tệp.");
            (workspaceId, parentId, name, pinnedAt) = (f.WorkspaceId, f.FolderId, f.Name, f.PinnedAt);
        }
        else
        {
            var f = await db.Folders.FirstOrDefaultAsync(x => x.Id == cmd.Id && !x.IsDeleted, ct) ?? throw new NotFoundException("Không tìm thấy thư mục.");
            (workspaceId, parentId, name, pinnedAt) = (f.WorkspaceId, f.ParentId, f.Name, f.PinnedAt);
        }
        // Pinning changes what everyone sees at the top of the folder: an edit of the folder (the library at its top), like SharePoint.
        var where = parentId is { } p ? await auth.GetAccessAsync(uid, ResourceType.Folder, p, ct) : await auth.GetAccessAsync(uid, ResourceType.Workspace, workspaceId, ct);
        if (!where.CanEdit) throw new ForbiddenException("Bạn cần quyền chỉnh sửa thư mục này để ghim hoặc bỏ ghim.");
        if (cmd.Pinned == (pinnedAt is not null)) return Unit.Value;

        if (cmd.Pinned)
        {
            var count = await db.Folders.CountAsync(f => f.WorkspaceId == workspaceId && f.ParentId == parentId && f.PinnedAt != null && !f.IsDeleted, ct)
                + await db.Files.CountAsync(f => f.WorkspaceId == workspaceId && f.FolderId == parentId && f.PinnedAt != null && !f.IsDeleted, ct);
            if (count >= PinnedItems.MaxPerFolder) throw new AppException($"Mỗi thư mục chỉ ghim được tối đa {PinnedItems.MaxPerFolder} mục. Hãy bỏ ghim một mục trước.");
        }
        var at = cmd.Pinned ? clock.GetUtcNow().UtcDateTime : (DateTime?)null;
        if (cmd.ResourceType == ResourceType.File) await db.Files.Where(f => f.Id == cmd.Id).ExecuteUpdateAsync(s => s.SetProperty(f => f.PinnedAt, at), ct);
        else await db.Folders.Where(f => f.Id == cmd.Id).ExecuteUpdateAsync(s => s.SetProperty(f => f.PinnedAt, at), ct);
        await audit.LogAsync(new AuditEntry(AuditAction.Edit, cmd.ResourceType, cmd.Id, name, workspaceId, new { pinned = cmd.Pinned }), ct);
        return Unit.Value;
    }
}
