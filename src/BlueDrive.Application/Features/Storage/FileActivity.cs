using BlueDrive.Application.Abstractions;
using BlueDrive.Application.Common;
using BlueDrive.Application.Security;
using BlueDrive.Domain.Enums;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace BlueDrive.Application.Features.Storage;

/// <summary>One line of a file's activity: who did what, when (the name the file had then).</summary>
public sealed record FileActivityDto(long Id, DateTime OccurredAt, Guid? UserId, string? FullName, AuditAction Action, string? ResourceName);

/// <summary>
/// OneDrive's "Activity" in a file's details pane (OD-139): what happened to this one file, for anyone who may open it. Only the content
/// events (created, uploaded, edited, renamed, moved, copied, shared, commented, approved, restored…); views and downloads stay in the
/// "Người xem" list and the audit log. The audit detail (link ids, recipients…) is not shown: only who, what and when.
/// </summary>
public sealed record GetFileActivityQuery(Guid FileId) : PageQuery, IRequest<PagedResult<FileActivityDto>>;

public sealed class GetFileActivityHandler(IAppDbContext db, ICurrentUser me, IResourceAuthorizationService auth)
    : IRequestHandler<GetFileActivityQuery, PagedResult<FileActivityDto>>
{
    private static readonly AuditAction[] Shown =
    [
        AuditAction.Create, AuditAction.Upload, AuditAction.Edit, AuditAction.Rename, AuditAction.Move, AuditAction.Copy,
        AuditAction.Delete, AuditAction.Restore, AuditAction.VersionRestore, AuditAction.Comment, AuditAction.Share, AuditAction.Unshare,
        AuditAction.Approve, AuditAction.Reject, AuditAction.OwnershipTransferred, AuditAction.LabelChanged,
    ];

    public async Task<PagedResult<FileActivityDto>> Handle(GetFileActivityQuery q, CancellationToken ct)
    {
        var uid = me.RequireUserId();
        var access = await auth.GetAccessAsync(uid, ResourceType.File, q.FileId, ct);
        if (access.Level < AccessLevel.View || !await db.Files.AnyAsync(f => f.Id == q.FileId && !f.IsDeleted, ct))
            throw new NotFoundException("Không tìm thấy tệp.");
        return await db.AuditLogs.AsNoTracking()
            .Where(a => a.ResourceId == q.FileId && a.ResourceType == ResourceType.File && Shown.Contains(a.Action))
            .OrderByDescending(a => a.OccurredAt).ThenByDescending(a => a.Id)
            .Select(a => new FileActivityDto(a.Id, a.OccurredAt, a.UserId, db.Users.Where(u => u.Id == a.UserId).Select(u => u.FullName).FirstOrDefault(),
                a.Action, a.ResourceName))
            .ToPagedAsync(q, ct);
    }
}
