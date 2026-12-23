using BlueDrive.Application.Abstractions;
using BlueDrive.Application.Common;
using BlueDrive.Application.Security;
using BlueDrive.Domain.Enums;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace BlueDrive.Application.Features.Storage;

/// <summary>Something recognised in a picture (OD-142), in both languages of the app.</summary>
public sealed record PictureLabelDto(string Code, string En, string Vi);

public interface IPictureLabelNames
{
    PictureLabelDto? Name(string code);
    /// <summary>The words pictures with these labels are found by, in both languages.</summary>
    string Words(IEnumerable<string> codes);
}

/// <summary>Takes a wrong label off a picture; it does not come back with later versions.</summary>
public sealed record RemovePictureLabelCommand(Guid FileId, string Code) : IRequest<Unit>;

public sealed class RemovePictureLabelHandler(IAppDbContext db, ICurrentUser me, IResourceAuthorizationService auth, IPictureLabelNames names, IAuditLogger audit)
    : IRequestHandler<RemovePictureLabelCommand, Unit>
{
    public async Task<Unit> Handle(RemovePictureLabelCommand cmd, CancellationToken ct)
    {
        await auth.EnsureAsync(me.RequireUserId(), ResourceType.File, cmd.FileId, AccessLevel.Edit, ct);
        var row = await db.PictureLabels.FirstOrDefaultAsync(l => l.FileId == cmd.FileId, ct);
        if (row is null || !row.Labels.Contains(cmd.Code)) throw new NotFoundException();
        row.Labels = [.. row.Labels.Where(c => c != cmd.Code)];
        row.Removed = [.. row.Removed, cmd.Code];
        row.Words = names.Words(row.Labels);
        await db.SaveChangesAsync(ct);
        var file = await db.Files.AsNoTracking().Where(f => f.Id == cmd.FileId).Select(f => new { f.Name, f.WorkspaceId }).FirstAsync(ct);
        await audit.LogAsync(new AuditEntry(AuditAction.Edit, ResourceType.File, cmd.FileId, file.Name, file.WorkspaceId, new { pictureLabelRemoved = cmd.Code }), ct);
        return Unit.Value;
    }
}
