using BlueDrive.Api.Infrastructure;
using BlueDrive.Application.Abstractions;
using BlueDrive.Application.Common;
using BlueDrive.Application.Features.Sharing;
using BlueDrive.Application.Features.Storage;
using BlueDrive.Application.Features.Users;
using BlueDrive.Application.Security;
using BlueDrive.Domain.Enums;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.EntityFrameworkCore;

namespace BlueDrive.Api.Controllers;

/// <summary>Phân quyền theo thư mục/tệp/nhóm (HSMT #30, #55, #56).</summary>
[Route("api/v1/access")]
public class AccessController : ApiControllerBase
{
    /// <summary>Danh sách quyền truy cập (trực tiếp, kế thừa, thành viên, chia sẻ).</summary>
    [HttpGet("{type}/{id:guid}")]
    public Task<ResourceAccessListDto> Get(ResourceType type, Guid id) => Mediator.Send(new GetResourceAccessQuery(type, id));

    /// <summary>Thay thế quyền trực tiếp và bật/tắt ngắt kế thừa (thư mục).</summary>
    [HttpPut("{type}/{id:guid}")]
    public async Task<IActionResult> Set(ResourceType type, Guid id, SetResourceAccessCommand cmd)
    {
        await Mediator.Send(cmd with { Type = type, Id = id });
        return NoContent();
    }
}

/// <summary>Chia sẻ nội bộ (HSMT #19, #49, #53).</summary>
[Route("api/v1/shares")]
public class SharesController : ApiControllerBase
{
    [HttpPost]
    public async Task<IActionResult> Create(CreateShareCommand cmd) => Ok(new { shared = await Mediator.Send(cmd) });

    [HttpGet]
    public Task<IReadOnlyList<ShareDto>> OfResource([FromQuery] ResourceType resourceType, [FromQuery] Guid resourceId) => Mediator.Send(new ListSharesOfResourceQuery(resourceType, resourceId));

    /// <summary>Hủy chia sẻ.</summary>
    [HttpDelete("{id:guid}")]
    public async Task<IActionResult> Delete(Guid id) { await Mediator.Send(new DeleteShareCommand(id)); return NoContent(); }

    /// <summary>Được chia sẻ với tôi.</summary>
    [HttpGet("with-me")]
    public Task<PagedResult<SharedItemDto>> WithMe([FromQuery] ListSharedWithMeQuery query) => Mediator.Send(query);

    /// <summary>Tôi đã chia sẻ (người được cấp quyền và liên kết còn hiệu lực).</summary>
    [HttpGet("by-me")]
    public Task<PagedResult<SharedByMeDto>> ByMe([FromQuery] ListSharedByMeQuery query) => Mediator.Send(query);

    /// <summary>Bộ nhớ: tệp trong Drive của tôi theo dung lượng (kể cả các phiên bản), lớn nhất trước.</summary>
    [HttpGet("~/api/v1/storage/usage")]
    public Task<PagedResult<StorageItemDto>> Storage([FromQuery] ListStorageQuery query) => Mediator.Send(query);

    /// <summary>SP-054: dung lượng theo thư mục (thư mục tính cả mọi thứ bên dưới), lớn nhất trước.</summary>
    [HttpGet("~/api/v1/storage/folders")]
    public Task<StorageFolderView> StorageByFolder([FromQuery] StorageByFolderQuery query) => Mediator.Send(query);

    /// <summary>Xóa phiên bản cũ của một tệp (giữ phiên bản hiện tại và bản đã xuất bản).</summary>
    [HttpPost("~/api/v1/files/{id:guid}/versions/prune")]
    public Task<PruneOldVersionsResult> PruneVersions(Guid id) => Mediator.Send(new PruneOldVersionsCommand(id));

    /// <summary>Xoá một phiên bản cũ (không phải bản hiện tại / đang xuất bản).</summary>
    [HttpDelete("~/api/v1/files/{id:guid}/versions/{versionId:guid}")]
    public Task<PruneOldVersionsResult> DeleteVersion(Guid id, Guid versionId) => Mediator.Send(new DeleteVersionCommand(id, versionId));

    [HttpGet("with-me/sharers")]
    public Task<IReadOnlyList<UserLookupDto>> Sharers() => Mediator.Send(new ListSharersQuery());

    /// <summary>OD-007: người mình hay chia sẻ tệp với (hai chiều).</summary>
    [HttpGet("people")]
    public Task<IReadOnlyList<CollaboratorDto>> People() => Mediator.Send(new ListCollaboratorsQuery());
}

/// <summary>Chia sẻ ra ngoài qua liên kết (HSMT #49).</summary>
[Route("api/v1/share-links")]
public class ShareLinksController : ApiControllerBase
{
    [HttpGet]
    public Task<IReadOnlyList<ShareLinkDto>> List([FromQuery] ResourceType resourceType, [FromQuery] Guid resourceId, [FromQuery] bool invited = false) =>
        Mediator.Send(new ListShareLinksQuery(resourceType, resourceId, invited));

    [HttpPost]
    public Task<ShareLinkDto> Create(SaveShareLinkCommand cmd) => Mediator.Send(cmd with { Id = null });

    [HttpPut("{id:guid}")]
    public Task<ShareLinkDto> Update(Guid id, SaveShareLinkCommand cmd) => Mediator.Send(cmd with { Id = id });

    /// <summary>Yêu cầu tệp cho một thư mục: liên kết bất kỳ ai chỉ để tải tệp lên (dừng bằng thu hồi như mọi liên kết).</summary>
    [HttpPost("file-requests")]
    public Task<ShareLinkDto> CreateFileRequest(CreateFileRequestCommand cmd) => Mediator.Send(cmd);

    /// <summary>Thu hồi liên kết.</summary>
    [HttpDelete("{id:guid}")]
    public async Task<IActionResult> Revoke(Guid id) { await Mediator.Send(new RevokeShareLinkCommand(id)); return NoContent(); }

    /// <summary>Gỡ một người ngoài tổ chức khỏi liên kết theo email; người cuối cùng thì liên kết bị thu hồi.</summary>
    [HttpDelete("{id:guid}/invites")]
    public async Task<IActionResult> RemoveInvite(Guid id, [FromQuery] string email) { await Mediator.Send(new RemoveLinkInviteCommand(id, email)); return NoContent(); }

    /// <summary>Mã QR của liên kết (PNG).</summary>
    [HttpGet("{id:guid}/qr")]
    public async Task<IActionResult> Qr(Guid id, [FromServices] IAppDbContext db, [FromServices] IConfiguration config)
    {
        var link = await db.ShareLinks.AsNoTracking().FirstOrDefaultAsync(l => l.Id == id) ?? throw new NotFoundException("Không tìm thấy liên kết chia sẻ.");
        var links = await Mediator.Send(new ListShareLinksQuery(link.ResourceType, link.ResourceId));
        var dto = links.FirstOrDefault(l => l.Id == id) ?? throw new ForbiddenException();
        using var gen = new QRCoder.QRCodeGenerator();
        using var data = gen.CreateQrCode(dto.Url, QRCoder.QRCodeGenerator.ECCLevel.M);
        var png = new QRCoder.PngByteQRCode(data).GetGraphic(8);
        return File(png, "image/png", $"qr-{link.Id.ToString()[..8]}.png");
    }
}

/// <summary>Trang công khai /s/{token}: xem ảnh, video, PDF, Office (chỉ xem), tải xuống nếu được phép.</summary>
[Route("api/v1/public/s/{token}")]
[AllowAnonymous]
[EnableRateLimiting(SecuritySetup.PublicRateLimit)]
public class PublicShareController(IAppDbContext db, IPublicLinkTickets tickets, IFileContentService content, IAuditLogger audit, TimeProvider clock,
    IResourceAuthorizationService auth, Application.Features.Access.IItemPermissionService engine, BlueID.AspNetCore.IBlueIdRevocations revocations,
    Application.Features.Access.SharingPolicy policy) : ApiControllerBase
{
    /// <summary>A restricted link is opened as the signed-in person: signed out since (password changed, session ended), they open it again.</summary>
    private async Task EnsureNotRevokedAsync(string access)
    {
        if (tickets.Read(access) is { UserId: { } uid, IssuedAt: { } issued } && await revocations.RevokedSinceAsync(db.TenantId, uid, issued, null, HttpContext.RequestAborted))
            throw new AppException("Phiên xem liên kết đã hết hạn. Vui lòng mở lại liên kết.", 401);
    }

    [HttpGet]
    public Task<PublicShareInfoDto> Info(string token, [FromQuery] string? access = null) => Mediator.Send(new GetPublicShareQuery(token, access));

    /// <summary>Mở liên kết (kiểm tra mật khẩu/đăng nhập, tính 1 lượt truy cập).</summary>
    [HttpPost("open")]
    public Task<PublicAccessGrant> Open(string token) => Mediator.Send(new OpenPublicShareCommand(token));

    /// <summary>Liên kết cho người ngoài theo email (OD-067): gửi mã xác minh tới địa chỉ nếu có trong danh sách; trả lời như nhau trong mọi trường hợp.</summary>
    [HttpPost("code")]
    public async Task<IActionResult> SendCode(string token, LinkCodeBody body) { await Mediator.Send(new SendLinkCodeCommand(token, body.Email)); return NoContent(); }

    /// <summary>Mở liên kết theo email bằng mã vừa nhận.</summary>
    [HttpPost("verify")]
    public Task<PublicAccessGrant> Verify(string token, LinkCodeBody body) => Mediator.Send(new OpenPublicShareCommand(token, body.Email, body.Code));

    public sealed record LinkCodeBody(string Email, string? Code = null);

    [HttpGet("items")]
    public async Task<PublicFolderListing> Items(string token, [FromQuery] string access, [FromQuery] Guid? folderId)
    {
        await EnsureNotRevokedAsync(access);
        return await Mediator.Send(new ListPublicShareItemsQuery(token, access, folderId));
    }

    /// <summary>Nội dung tệp (Range). download=true chỉ khi liên kết cho phép tải xuống. embed=true: trang nhúng /embed/{token} ở site khác (OD-052).</summary>
    [HttpGet("content")]
    public async Task Content(string token, [FromQuery] string access, [FromQuery] Guid? fileId, [FromQuery] bool download = false, [FromQuery] bool embed = false)
    {
        var link = await PublicLinks.LoadActiveAsync(db, token, clock.GetUtcNow().UtcDateTime, HttpContext.RequestAborted);
        var t = await PublicLinks.TicketAsync(db, tickets, link, access, HttpContext.RequestAborted);
        if (link.RequireLogin) await EnsureNotRevokedAsync(access);
        var file = await PublicLinks.FileInScopeAsync(db, auth, policy, link, t.UserId, fileId, HttpContext.RequestAborted);
        if (download && !await PublicLinks.CanDownloadAsync(auth, link, t.UserId, ResourceType.File, file.Id, HttpContext.RequestAborted))
            throw new ForbiddenException(link.RequireLogin ? "Bạn chỉ có quyền xem tài liệu này, không được tải xuống." : "Liên kết này không cho phép tải xuống.");
        var versionId = await PublicLinks.VersionAsync(engine, link, t.UserId, file, HttpContext.RequestAborted);
        var version = await db.FileVersions.AsNoTracking().FirstAsync(v => v.Id == versionId);
        // Count downloads (not every Range chunk of a video): only full/first-range requests are logged.
        var range = Request.Headers.Range.ToString();
        if (download && (string.IsNullOrEmpty(range) || range.StartsWith("bytes=0-")))
            await audit.LogAsync(new AuditEntry(AuditAction.Download, ResourceType.File, file.Id, file.Name, file.WorkspaceId, new { shareLink = link.Id, via = "public_link" }, t.UserId));
        if (embed && link.Scope == ShareLinkScope.Anyone) HttpContext.Items[SecurityHeaders.Embeddable] = true;
        await ContentStreaming.WriteFileAsync(HttpContext, content, version, file.Name, file.MimeType, !download);
    }


    /// <summary>Yêu cầu tệp (/r/{token}): tên thư mục và người yêu cầu — không lộ nội dung thư mục.</summary>
    [HttpGet("request")]
    public Task<FileRequestInfoDto> FileRequest(string token) => Mediator.Send(new GetFileRequestQuery(token));

    /// <summary>Gửi một tệp vào yêu cầu tệp (tối đa 512 MB mỗi tệp); tệp được lưu dưới tên người yêu cầu.</summary>
    [HttpPost("request/files"), RequestSizeLimit(512L * 1024 * 1024), RequestFormLimits(MultipartBodyLengthLimit = 512L * 1024 * 1024)]
    public async Task<FileRequestUploadDto> UploadToRequest(string token, IFormFile file, [FromForm] string? senderName,
        [FromServices] Microsoft.Extensions.Options.IOptions<BlueDrive.Infrastructure.Storage.StorageOptions> storage)
    {
        var sender = senderName ?? "";
        var meta = await Mediator.Send(new BeginFileRequestUploadCommand(token, sender, file.FileName));
        await Mediator.Send(new ValidateUploadCommand(meta, file.Length));
        Directory.CreateDirectory(storage.Value.TempDirectory);
        var tmp = Path.Combine(storage.Value.TempDirectory, "req-" + Guid.NewGuid().ToString("N"));
        try
        {
            await using (var fs = System.IO.File.Create(tmp)) await file.CopyToAsync(fs, HttpContext.RequestAborted);
            var result = await Mediator.Send(new CompleteUploadCommand(tmp, meta));
            return await Mediator.Send(new FinishFileRequestUploadCommand(token, sender, result));
        }
        finally { if (System.IO.File.Exists(tmp)) System.IO.File.Delete(tmp); }
    }
}

/// <summary>Phê duyệt tư liệu (vai trò Phê duyệt).</summary>
[Route("api/v1/approvals")]
public class ApprovalsController : ApiControllerBase
{
    [HttpGet]
    public Task<PagedResult<PendingApprovalDto>> List([FromQuery] ListPendingApprovalsQuery query) => Mediator.Send(query);

    [HttpPost("{fileId:guid}/approve")]
    public async Task<IActionResult> Approve(Guid fileId) { await Mediator.Send(new ReviewFileCommand(fileId, true, null)); return NoContent(); }

    [HttpPost("{fileId:guid}/reject")]
    public async Task<IActionResult> Reject(Guid fileId, [FromBody] RejectBody body) { await Mediator.Send(new ReviewFileCommand(fileId, false, body.Reason)); return NoContent(); }

    /// <summary>Gửi (lại) tư liệu để phê duyệt.</summary>
    [HttpPost("{fileId:guid}/submit")]
    public async Task<IActionResult> Submit(Guid fileId) { await Mediator.Send(new SubmitForApprovalCommand(fileId)); return NoContent(); }

    public sealed record RejectBody(string Reason);
}
