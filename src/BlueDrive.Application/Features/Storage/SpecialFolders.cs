using BlueDrive.Application.Abstractions;
using BlueDrive.Application.Common;
using BlueDrive.Domain.Enums;
using MediatR;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;

namespace BlueDrive.Application.Features.Storage;

/// <summary>
/// A folder another product saves into for the person (BlueMail: attachments saved from a mail, docs/16 §3.1 of BlueMail), at the root of
/// their own Drive. Found by its name, made when missing: renamed or deleted, the next save makes it again.
/// </summary>
public sealed record EnsureSpecialFolderCommand(string Kind) : IRequest<SpecialFolderDto>;

public sealed record SpecialFolderDto(Guid Id, string Name, Guid WorkspaceId, string WebUrl);

public static class SpecialFolders
{
    public const string EmailAttachments = "email-attachments";
    /// <summary>Photos the phone uploads by itself (OD-196).</summary>
    public const string CameraRoll = "camera-roll";

    /// <summary>The kinds and the name of their folder (English: the product's base language; the name is the person's to change).</summary>
    public static readonly IReadOnlyDictionary<string, string> Names = new Dictionary<string, string>
    {
        [EmailAttachments] = "Email attachments",
        [CameraRoll] = "Camera roll",
    };
}

public sealed class EnsureSpecialFolderHandler(IAppDbContext db, ICurrentUser me, IConfiguration config) : IRequestHandler<EnsureSpecialFolderCommand, SpecialFolderDto>
{
    public async Task<SpecialFolderDto> Handle(EnsureSpecialFolderCommand cmd, CancellationToken ct)
    {
        var uid = me.RequireUserId();
        var name = SpecialFolders.Names.GetValueOrDefault(cmd.Kind) ?? throw new NotFoundException("Không có thư mục đặc biệt này.");
        var drive = await db.Workspaces.Where(w => w.OwnerId == uid && w.Type == WorkspaceType.Personal).Select(w => (Guid?)w.Id).FirstOrDefaultAsync(ct)
                    ?? throw new NotFoundException("Tài khoản chưa có Drive của tôi.");
        var folder = await FolderChain.EnsureAsync(db, drive, null, name, ct) ?? throw new InvalidOperationException("FolderChain returned no folder for a name.");
        var web = (config["App:PublicBaseUrl"] ?? "").TrimEnd('/');
        return new SpecialFolderDto(folder.Id, folder.Name, drive, $"{web}/my-drive?folder={folder.Id}");
    }
}

/// <summary>The workspace of a folder that is not deleted (rights are checked by the upload itself).</summary>
public sealed record FolderWorkspaceQuery(Guid FolderId) : IRequest<Guid>;

public sealed class FolderWorkspaceHandler(IAppDbContext db) : IRequestHandler<FolderWorkspaceQuery, Guid>
{
    public async Task<Guid> Handle(FolderWorkspaceQuery q, CancellationToken ct) =>
        await db.Folders.Where(f => f.Id == q.FolderId && !f.IsDeleted).Select(f => (Guid?)f.WorkspaceId).FirstOrDefaultAsync(ct)
        ?? throw new NotFoundException("Không tìm thấy thư mục.");
}
