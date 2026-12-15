using BlueDrive.Application.Abstractions;
using BlueDrive.Application.Common;
using BlueDrive.Application.Security;
using BlueDrive.Domain.Entities;
using BlueDrive.Domain.Enums;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace BlueDrive.Application.Features.Storage;

// OneDrive's "Quick access" (OD-167): the groups / libraries a person pins stay at hand in the side menu, in the order they were pinned.
// Places the person can no longer open (left the group, the group was deleted) drop out of the list without being unpinned.

public sealed record QuickAccessDto(Guid WorkspaceId, string Name, WorkspaceType Type, SpaceStatus Status, DateTime PinnedAt);

public sealed record ListQuickAccessQuery : IRequest<IReadOnlyList<QuickAccessDto>>;

public sealed record SetQuickAccessCommand(Guid WorkspaceId, bool Pinned) : IRequest;

public sealed class QuickAccessHandlers(IAppDbContext db, ICurrentUser me, IResourceAuthorizationService auth, TimeProvider clock)
    : IRequestHandler<ListQuickAccessQuery, IReadOnlyList<QuickAccessDto>>, IRequestHandler<SetQuickAccessCommand>
{
    /// <summary>At most this many places are pinned.</summary>
    public const int Max = 30;

    public async Task<IReadOnlyList<QuickAccessDto>> Handle(ListQuickAccessQuery q, CancellationToken ct)
    {
        var uid = me.RequireUserId();
        var pins = await (from p in db.QuickAccessPins.AsNoTracking()
                          join w in db.Workspaces.AsNoTracking() on p.WorkspaceId equals w.Id
                          where p.UserId == uid && w.Status != SpaceStatus.Deleted
                          orderby p.PinnedAt
                          select new QuickAccessDto(w.Id, w.Name, w.Type, w.Status, p.PinnedAt)).ToListAsync(ct);
        var shown = new List<QuickAccessDto>(pins.Count);
        foreach (var p in pins)
            if ((await auth.GetAccessAsync(uid, ResourceType.Workspace, p.WorkspaceId, ct)).CanView) shown.Add(p);
        return shown;
    }

    public async Task Handle(SetQuickAccessCommand cmd, CancellationToken ct)
    {
        var uid = me.RequireUserId();
        var pin = await db.QuickAccessPins.FirstOrDefaultAsync(x => x.UserId == uid && x.WorkspaceId == cmd.WorkspaceId, ct);
        if (!cmd.Pinned)
        {
            // Unpinning needs no access: a place the person lost can still be taken off the list.
            if (pin is null) return;
            db.QuickAccessPins.Remove(pin);
            await db.SaveChangesAsync(ct);
            return;
        }
        if (pin is not null) return;
        var exists = await db.Workspaces.AnyAsync(w => w.Id == cmd.WorkspaceId && w.Status != SpaceStatus.Deleted, ct);
        if (!exists || !(await auth.GetAccessAsync(uid, ResourceType.Workspace, cmd.WorkspaceId, ct)).CanView)
            throw new NotFoundException("Không tìm thấy nhóm hoặc bạn không có quyền truy cập.");
        if (await db.QuickAccessPins.CountAsync(x => x.UserId == uid, ct) >= Max)
            throw new AppException("Truy cập nhanh có tối đa 30 mục. Hãy bỏ ghim một mục trước.");
        db.QuickAccessPins.Add(new QuickAccessPin { UserId = uid, WorkspaceId = cmd.WorkspaceId, PinnedAt = clock.GetUtcNow().UtcDateTime });
        await db.SaveChangesAsync(ct);
    }
}
