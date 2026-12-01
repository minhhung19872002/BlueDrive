using System.Text.Json;
using BlueDrive.Api.Infrastructure;
using BlueDrive.Application.Common;
using BlueDrive.Application.Features.Sharing;
using BlueDrive.Application.Features.Sync;
using BlueDrive.Application.Security;
using BlueDrive.Domain.Enums;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace BlueDrive.Api.Controllers;

/// <summary>Đồng bộ BlueDrive Desktop: thiết bị, thư mục gốc, ảnh chụp cây, nhật ký thay đổi, nội dung, thao tác hàng loạt.</summary>
[Route("api/v1/sync")]
public class SyncController : ApiControllerBase
{
    /// <summary>Cập nhật đăng ký của thiết bị đang gọi (tên máy, hệ điều hành, phiên bản ứng dụng).</summary>
    [HttpPost("devices")]
    public Task<DeviceDto> RegisterDevice(RegisterDeviceCommand cmd) => Mediator.Send(cmd);

    /// <summary>
    /// BlueDrive Desktop, signed in at BlueID, enrols its installation (device id + secret). Every later call carries the device in
    /// <c>X-BlueDrive-Device</c> (docs/chuyen-sang-blueid.md "Thiết kế B4").
    /// </summary>
    [HttpPost("devices/enroll")]
    public async Task<IActionResult> Enroll(EnrollDeviceCommand cmd) => Ok(await Mediator.Send(cmd));

    /// <summary>Trạng thái thiết bị (thu hồi / lệnh xóa dữ liệu từ xa đã ký / yêu cầu cập nhật ứng dụng).</summary>
    [HttpGet("devices/current")]
    public Task<DeviceStatusDto> CurrentDevice([FromQuery] string? appVersion) => Mediator.Send(new GetDeviceStatusQuery(appVersion));

    /// <summary>Ứng dụng báo đã xóa xong dữ liệu theo lệnh xóa từ xa.</summary>
    [HttpPost("devices/current/wiped")]
    public async Task<IActionResult> Wiped() { await Mediator.Send(new ConfirmWipedCommand()); return NoContent(); }

    [HttpGet("policy")]
    public Task<SyncPolicyDto> Policy() => Mediator.Send(new GetSyncPolicyQuery());

    [HttpGet("roots")]
    public Task<IReadOnlyList<SyncRootDto>> Roots() => Mediator.Send(new ListSyncRootsQuery());

    /// <summary>Liệt kê toàn bộ cây của một thư mục gốc (1000 mục/trang), kèm cursor tại thời điểm bắt đầu.</summary>
    [HttpGet("snapshot")]
    public Task<SyncSnapshotDto> Snapshot([FromQuery(Name = "root_id")] string rootId, [FromQuery(Name = "page_token")] string? pageToken,
        [FromQuery(Name = "folder_id")] Guid? folderId) => Mediator.Send(new SyncSnapshotQuery(rootId, pageToken, folderId));

    /// <summary>Các thay đổi sau cursor mà người dùng được phép thấy; 410 khi cursor quá cũ (cần đồng bộ lại toàn bộ).</summary>
    [HttpGet("changes")]
    public Task<SyncChangesDto> Changes([FromQuery] long cursor, [FromQuery] int limit = 500) => Mediator.Send(new SyncChangesQuery(cursor, limit));

    [HttpGet("items/{id:guid}")]
    public async Task<SyncItemDto> Item(Guid id)
    {
        var item = await Mediator.Send(new GetSyncItemQuery(id));
        Response.Headers.ETag = item.ETag;
        return item;
    }

    /// <summary>Nội dung tệp: chuyển hướng tới URL ký ngắn hạn, hỗ trợ HTTP Range (tải tiếp, nạp từng đoạn).</summary>
    [HttpGet("items/{id:guid}/content")]
    public async Task<IActionResult> Content(Guid id, [FromQuery] Guid? version)
    {
        var url = await Mediator.Send(new GetSyncContentUrlQuery(id, version));
        return Redirect(url.Url);
    }

    /// <summary>Tài liệu đang được cùng soạn (người dùng xem được): tên tệp và những người đang chỉnh sửa.</summary>
    [HttpGet("editing")]
    public Task<IReadOnlyList<BlueDrive.Application.Features.Office.EditingFileDto>> Editing() =>
        Mediator.Send(new BlueDrive.Application.Features.Office.ListEditingFilesQuery());

    /// <summary>Đồng bộ trong mạng LAN: vé dùng một lần để lấy tệp từ máy BlueDrive khác cùng mạng (kiểm tra quyền và ghi nhật ký như tải xuống).</summary>
    [HttpPost("lan/tickets")]
    public Task<LanTicketDto> LanTicket(CreateLanTicketCommand cmd) => Mediator.Send(cmd);

    /// <summary>Máy cho tải xác nhận vé của máy cần tệp; trả mã băm và khóa mã hóa đường truyền.</summary>
    [HttpPost("lan/confirm")]
    public Task<LanTicketInfoDto> ConfirmLanTicket(ConfirmLanTicketCommand cmd) => Mediator.Send(cmd);

    /// <summary>Các khối nội dung (FastCDC) của phiên bản hiện tại, cho tải lên theo khối thay đổi.</summary>
    [HttpGet("items/{id:guid}/chunks")]
    public Task<ChunkListDto> Chunks(Guid id) => Mediator.Send(new GetFileChunksQuery(id));

    /// <summary>
    /// Phiên bản mới gửi theo khối thay đổi: <c>manifest</c> (JSON: mọi khối của nội dung mới, theo thứ tự) và <c>chunks</c> (chỉ các khối máy chủ
    /// chưa có, nối liền theo thứ tự). Kiểm tra như tải lên thường: base_etag (412), content_hash, hạn mức, quét, phiên bản, nhật ký.
    /// </summary>
    [HttpPost("items/{id:guid}/delta"), RequestSizeLimit(512L * 1024 * 1024), RequestFormLimits(MultipartBodyLengthLimit = 512L * 1024 * 1024)]
    public async Task<BlueDrive.Application.Features.Storage.UploadResult> Delta(Guid id, [FromForm] string manifest, IFormFile? chunks,
        [FromServices] Microsoft.Extensions.Options.IOptions<BlueDrive.Infrastructure.Storage.StorageOptions> storage,
        [FromForm(Name = "base_etag")] string? baseEtag = null, [FromForm(Name = "content_hash")] string? contentHash = null)
    {
        List<DeltaChunkDto> list;
        try { list = JsonSerializer.Deserialize<List<DeltaChunkDto>>(manifest, JsonSerializerOptions.Web) ?? []; }
        catch (JsonException) { throw new AppException("Danh sách khối không hợp lệ.", 422); }
        Directory.CreateDirectory(storage.Value.TempDirectory);
        var fresh = Path.Combine(storage.Value.TempDirectory, "delta-" + Guid.NewGuid().ToString("N"));
        var assembled = fresh + ".full";
        try
        {
            await using (var fs = System.IO.File.Create(fresh))
                if (chunks is not null) await chunks.CopyToAsync(fs);
            var a = await Mediator.Send(new AssembleDeltaCommand(id, list, fresh, assembled));
            var meta = new BlueDrive.Application.Features.Storage.UploadMetadata(a.FileName, a.WorkspaceId, null, null, id, null, null, null, null, null,
                baseEtag, contentHash, FailOnConflict: true);
            await Mediator.Send(new BlueDrive.Application.Features.Storage.ValidateUploadCommand(meta, a.Length));
            return await Mediator.Send(new BlueDrive.Application.Features.Storage.CompleteUploadCommand(assembled, meta));
        }
        finally
        {
            if (System.IO.File.Exists(fresh)) System.IO.File.Delete(fresh);
            if (System.IO.File.Exists(assembled)) System.IO.File.Delete(assembled);
        }
    }

    [HttpGet("items/{id:guid}/web-url")]
    public Task<SyncWebUrlDto> WebUrl(Guid id) => Mediator.Send(new GetSyncWebUrlQuery(id));

    [HttpPost("items/{id:guid}/share-link")]
    public Task<ShareLinkDto> ShareLink(Guid id, ShareLinkBody body) =>
        Mediator.Send(new CreateSyncShareLinkCommand(id, body.AllowDownload, body.ExpiresAt, body.RequireLogin));

    /// <summary>Nhiều thao tác trong một yêu cầu (tạo cây thư mục, di chuyển, đổi tên, xóa) — kết quả theo từng thao tác.</summary>
    [HttpPost("batch")]
    public Task<IReadOnlyList<SyncBatchResult>> Batch(SyncBatchCommand cmd) => Mediator.Send(cmd);

    public sealed record ShareLinkBody(bool AllowDownload = true, DateTime? ExpiresAt = null, bool RequireLogin = false);
}

/// <summary>Thiết bị đã kết nối: của tôi, hoặc toàn hệ thống (quản trị).</summary>
[Route("api/v1/devices")]
public class DevicesController : ApiControllerBase
{
    [HttpGet("mine")]
    public Task<IReadOnlyList<DeviceDto>> Mine() => Mediator.Send(new ListMyDevicesQuery());

    [HttpGet, HasPermission(Perm.DeviceView)]
    public Task<PagedResult<DeviceDto>> All([FromQuery] string? query, [FromQuery] DeviceStatus? status, [FromQuery] int page = 1, [FromQuery] int pageSize = 20) =>
        Mediator.Send(new ListDevicesQuery(query, status, page, pageSize));

    /// <summary>Thu hồi: dừng đồng bộ và đăng xuất ứng dụng trên máy đó.</summary>
    [HttpPost("{id:guid}/revoke")]
    public Task<DeviceDto> Revoke(Guid id) => Mediator.Send(new DeviceActionCommand(id, false));

    /// <summary>Xóa dữ liệu từ xa: ứng dụng xóa thư mục đồng bộ, bộ nhớ đệm và thông tin đăng nhập ở lần kết nối tới.</summary>
    [HttpPost("{id:guid}/wipe")]
    public Task<DeviceDto> Wipe(Guid id) => Mediator.Send(new DeviceActionCommand(id, true));
}

/// <summary>Cùng soạn thảo bằng ONLYOFFICE Desktop Editors: kiểm tra provider, địa chỉ mở tài liệu từ BlueDrive Desktop.</summary>
[Route("api/v1/onlyoffice-desktop")]
public class OnlyOfficeDesktopController : ApiControllerBase
{
    /// <summary>Kiểm tra provider ("check.url" trong config.json của ONLYOFFICE Desktop Editors): 200 + JSON.</summary>
    [HttpGet("status"), AllowAnonymous]
    public IActionResult Status() => Ok(new { provider = OnlyOfficeDesktop.ProviderId, name = "BlueDrive", ok = true });

    /// <summary>BlueDrive Desktop xin địa chỉ mở một tài liệu trong ONLYOFFICE Desktop Editors (trang soạn thảo web; đăng nhập qua BlueID).</summary>
    [HttpPost("tickets")]
    public Task<OnlyOfficeEditorLinkDto> Ticket(CreateEditorTicketCommand cmd) => Mediator.Send(cmd);
}
