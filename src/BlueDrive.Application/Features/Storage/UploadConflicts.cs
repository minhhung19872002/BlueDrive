using BlueDrive.Application.Abstractions;
using BlueDrive.Application.Common;
using BlueDrive.Application.Security;
using BlueDrive.Domain.Enums;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace BlueDrive.Application.Features.Storage;

/// <summary>A file of the folder that already has the name of a file about to be uploaded.</summary>
/// <param name="CanReplace">The person may add a version to it (edit right on that file), so "Replace" uploads a new version.</param>
public sealed record UploadConflictDto(string Name, Guid FileId, bool CanReplace);

/// <summary>
/// OneDrive's "a file with this name already exists" (OD-038): before uploading, the web asks which of the chosen names are taken in the
/// target folder, then offers Replace (a new version of that file) / Keep both (the server names the copy "Tên (1).ext") / Skip.
/// Only for who may upload there; names are compared like <see cref="UploadRules.NameTakenAsync"/> (case-insensitive).
/// </summary>
public sealed record GetUploadConflictsQuery(Guid WorkspaceId, Guid? FolderId, IReadOnlyList<string> Names) : IRequest<IReadOnlyList<UploadConflictDto>>;

public sealed class GetUploadConflictsHandler(IAppDbContext db, ICurrentUser me, IResourceAuthorizationService auth)
    : IRequestHandler<GetUploadConflictsQuery, IReadOnlyList<UploadConflictDto>>
{
    public const int MaxNames = 1000;

    public async Task<IReadOnlyList<UploadConflictDto>> Handle(GetUploadConflictsQuery q, CancellationToken ct)
    {
        var uid = me.RequireUserId();
        if (q.Names.Count > MaxNames) throw new AppException("Mỗi lần kiểm tối đa 1000 tên tệp.");
        var target = q.FolderId is { } fid
            ? await auth.GetAccessAsync(uid, ResourceType.Folder, fid, ct)
            : await auth.GetAccessAsync(uid, ResourceType.Workspace, q.WorkspaceId, ct);
        if (target.Level < AccessLevel.View) throw new NotFoundException("Không tìm thấy thư mục.");
        if (target.Level < AccessLevel.Edit) throw new ForbiddenException("Bạn không có quyền tải lên thư mục này.");
        if (q.FolderId is { } f && !await db.Folders.AnyAsync(x => x.Id == f && x.WorkspaceId == q.WorkspaceId && !x.IsDeleted, ct))
            throw new NotFoundException("Không tìm thấy thư mục.");

        var wanted = q.Names.Select(n => n.Trim()).Where(n => n.Length > 0).Select(n => n.ToLowerInvariant()).Distinct().ToList();
        if (wanted.Count == 0) return [];
        var taken = await db.Files.AsNoTracking()
            .Where(x => x.WorkspaceId == q.WorkspaceId && x.FolderId == q.FolderId && !x.IsDeleted && wanted.Contains(x.Name.ToLower()))
            .Select(x => new { x.Id, x.Name })
            .ToListAsync(ct);
        var result = new List<UploadConflictDto>(taken.Count);
        foreach (var file in taken)
        {
            // A file may carry its own permissions (broken inheritance): replacing needs edit on the file itself.
            var access = await auth.GetAccessAsync(uid, ResourceType.File, file.Id, ct);
            if (access.Level < AccessLevel.View) continue;
            result.Add(new UploadConflictDto(file.Name, file.Id, access.Level >= AccessLevel.Edit));
        }
        return result;
    }
}
