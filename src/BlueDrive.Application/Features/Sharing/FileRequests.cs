using BlueDrive.Application.Abstractions;
using BlueDrive.Application.Common;
using BlueDrive.Application.Features.Access;
using BlueDrive.Application.Features.Storage;
using BlueDrive.Application.Security;
using BlueDrive.Domain.Entities;
using BlueDrive.Domain.Enums;
using BlueDrive.Domain.Permissions;
using FluentValidation;
using MediatR;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;

namespace BlueDrive.Application.Features.Sharing;

// File requests (OneDrive "Request files", SharePoint "Request files" on a library folder): an anyone link to a folder that only takes uploads.
// The link is a ShareLink with FileRequest set: it is listed, revoked and expires like any link, the share-link endpoints never show it, and
// what is uploaded is saved as the person who asked, within that person's rights at the time of the upload (so taking away their right to
// upload there, or the organisation's anyone links, stops the request too).

public sealed record CreateFileRequestCommand(Guid FolderId, DateTime? ExpiresAt) : IRequest<ShareLinkDto>;

public sealed class CreateFileRequestValidator : AbstractValidator<CreateFileRequestCommand>
{
    public CreateFileRequestValidator() =>
        RuleFor(x => x.ExpiresAt).Must(d => d is null || d > DateTime.UtcNow).WithMessage("Ngày hết hạn phải ở tương lai.");
}

public sealed class CreateFileRequestHandler(IAppDbContext db, ICurrentUser me, IResourceAuthorizationService auth, IItemPermissionService engine,
    SharingPolicy policy, ITokenService tokens, IConfiguration config, IAuditLogger audit, TimeProvider clock) : IRequestHandler<CreateFileRequestCommand, ShareLinkDto>
{
    public async Task<ShareLinkDto> Handle(CreateFileRequestCommand cmd, CancellationToken ct)
    {
        var uid = me.RequireUserId();
        var folder = await db.Folders.AsNoTracking().FirstOrDefaultAsync(f => f.Id == cmd.FolderId && !f.IsDeleted, ct)
            ?? throw new NotFoundException("Không tìm thấy thư mục.");
        await auth.EnsureCanUploadAsync(uid, folder.WorkspaceId, folder.Id, ct);
        var (rights, _) = await engine.GetWithLockAsync(uid, folder.Id, ct);
        if ((rights & (AccessRight.ShareInternal | AccessRight.CreateLinks | AccessRight.ManagePermissions)) == 0)
            throw new ForbiddenException("Bạn không có quyền chia sẻ mục này.");
        var expiresAt = await policy.EnsureAnyoneLinkAsync(uid, folder.Id, cmd.ExpiresAt, ct);

        var link = new ShareLink
        {
            ResourceType = ResourceType.Folder, ResourceId = folder.Id, Scope = ShareLinkScope.Anyone, FileRequest = true,
            AllowView = false, AllowDownload = false, AllowEdit = false, RequireLogin = false, ExpiresAt = expiresAt,
        };
        link.TokenHash = PublicLinks.Hash(tokens.DeriveToken(ShareLinkMapping.TokenPurpose, link.Id));
        db.ShareLinks.Add(link);
        await db.SaveChangesAsync(ct);
        await audit.LogAsync(new AuditEntry(AuditAction.LinkCreated, ResourceType.Folder, folder.Id, folder.Name, folder.WorkspaceId,
            new { shareLink = link.Id, fileRequest = true, link.ExpiresAt }), ct);
        return (await ShareLinkMapping.ToDtosAsync(db, [link], tokens, config["App:PublicBaseUrl"] ?? "", clock.GetUtcNow().UtcDateTime, ct))[0];
    }
}

// ---------- Public side (/r/{token}): what the visitor sees, and the upload ----------

public sealed record FileRequestInfoDto(string FolderName, string RequestedByName, string? OrganizationName, DateTime? ExpiresAt);

public sealed record GetFileRequestQuery(string Token) : IRequest<FileRequestInfoDto>;

public sealed class GetFileRequestHandler(IAppDbContext db, TimeProvider clock) : IRequestHandler<GetFileRequestQuery, FileRequestInfoDto>
{
    public async Task<FileRequestInfoDto> Handle(GetFileRequestQuery q, CancellationToken ct)
    {
        var link = await PublicLinks.LoadActiveAsync(db, q.Token, clock.GetUtcNow().UtcDateTime, ct, fileRequest: true);
        var folder = await db.Folders.AsNoTracking().Where(f => f.Id == link.ResourceId).Select(f => f.Name).FirstAsync(ct);
        var by = await db.Users.AsNoTracking().Where(u => u.Id == link.CreatedBy)
            .Select(u => new { u.FullName, Org = u.Organization != null ? u.Organization.Name : null }).FirstOrDefaultAsync(ct);
        return new FileRequestInfoDto(folder, by?.FullName ?? "", by?.Org, link.ExpiresAt);
    }
}

/// <summary>
/// Before the bytes are taken: the request is alive, still allowed, and its maker can still upload there — the rest of the request then acts
/// as the maker (<see cref="IActingUser"/>), and the upload metadata it returns goes through the usual upload rules (type, size, quota, scan).
/// </summary>
public sealed record BeginFileRequestUploadCommand(string Token, string UploaderName, string FileName) : IRequest<UploadMetadata>;

public sealed class BeginFileRequestUploadValidator : AbstractValidator<BeginFileRequestUploadCommand>
{
    public BeginFileRequestUploadValidator()
    {
        RuleFor(x => x.UploaderName).Must(n => !string.IsNullOrWhiteSpace(n)).WithMessage("Vui lòng nhập tên của bạn.")
            .MaximumLength(100).WithMessage("Tên tối đa 100 ký tự.");
        RuleFor(x => x.FileName).NotEmpty().WithMessage("Thiếu tên tệp (name).");
    }
}

public sealed class BeginFileRequestUploadHandler(IAppDbContext db, IActingUser acting, IResourceAuthorizationService auth, SharingPolicy policy, TimeProvider clock)
    : IRequestHandler<BeginFileRequestUploadCommand, UploadMetadata>
{
    public async Task<UploadMetadata> Handle(BeginFileRequestUploadCommand cmd, CancellationToken ct)
    {
        var link = await PublicLinks.LoadActiveAsync(db, cmd.Token, clock.GetUtcNow().UtcDateTime, ct, fileRequest: true);
        var maker = link.CreatedBy is { } c ? await db.Users.AsNoTracking().FirstOrDefaultAsync(u => u.Id == c && u.IsActive && !u.IsGuest, ct) : null;
        if (maker is null) throw new AppException("Yêu cầu tệp này không còn nhận tệp.", 410);
        // The organisation (or the Space) may have stopped anyone links since the request was made.
        if ((await policy.EffectiveAsync(link.ResourceId, ct)).External < ExternalSharing.Anyone)
            throw new AppException("Yêu cầu tệp này không còn nhận tệp.", 410);
        var folder = await db.Folders.AsNoTracking().FirstAsync(f => f.Id == link.ResourceId, ct);
        try
        {
            await auth.EnsureCanUploadAsync(maker.Id, folder.WorkspaceId, folder.Id, ct);
        }
        catch (Exception e) when (e is ForbiddenException or NotFoundException)
        {
            throw new AppException("Yêu cầu tệp này không còn nhận tệp.", 410);
        }
        acting.ActAs(maker.Id);
        // Like OneDrive: the sender's name goes in front of the file name, so the person who asked sees who sent what.
        var name = FileNameSanitizer.Sanitize($"{cmd.UploaderName.Trim()} - {Path.GetFileName(cmd.FileName)}");
        return new UploadMetadata(name, folder.WorkspaceId, folder.Id, null, null, null, null, null, null, null);
    }
}

/// <summary>After the upload: counts it on the link, logs who sent it and tells the person who asked.</summary>
public sealed record FinishFileRequestUploadCommand(string Token, string UploaderName, UploadResult Upload) : IRequest<FileRequestUploadDto>;

public sealed record FileRequestUploadDto(string Name);

public sealed class FinishFileRequestUploadHandler(IAppDbContext db, IAuditLogger audit, IUserNotifier notify, TimeProvider clock)
    : IRequestHandler<FinishFileRequestUploadCommand, FileRequestUploadDto>
{
    public async Task<FileRequestUploadDto> Handle(FinishFileRequestUploadCommand cmd, CancellationToken ct)
    {
        var link = await PublicLinks.LoadActiveAsync(db, cmd.Token, clock.GetUtcNow().UtcDateTime, ct, fileRequest: true);
        await db.ShareLinks.Where(l => l.Id == link.Id).ExecuteUpdateAsync(s => s.SetProperty(l => l.AccessCount, l => l.AccessCount + 1), ct);
        var folder = await db.Folders.AsNoTracking().Where(f => f.Id == link.ResourceId).Select(f => new { f.Name, f.WorkspaceId }).FirstAsync(ct);
        var sender = cmd.UploaderName.Trim();
        await audit.LogAsync(new AuditEntry(AuditAction.LinkUsed, ResourceType.File, cmd.Upload.FileId, cmd.Upload.Name, folder.WorkspaceId,
            new { shareLink = link.Id, fileRequest = true, sender }), ct);
        if (link.CreatedBy is { } maker)
            await notify.NotifyUserAsync(maker, "file_request", $"{sender} đã gửi tệp \"{cmd.Upload.Name}\" vào \"{folder.Name}\"", null, $"/files/{cmd.Upload.FileId}", ct);
        // The visitor learns only the name the file was saved under: nothing of the folder.
        return new FileRequestUploadDto(cmd.Upload.Name);
    }
}
