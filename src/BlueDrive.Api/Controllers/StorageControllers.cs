using System.IO.Compression;
using System.Security.Claims;
using BlueDrive.Api.Infrastructure;
using BlueDrive.Api.Storage;
using BlueDrive.Application.Abstractions;
using BlueDrive.Application.Common;
using BlueDrive.Application.Features.Operations;
using BlueDrive.Application.Features.Storage;
using BlueDrive.Application.Features.Workspaces;
using BlueDrive.Application.Security;
using BlueDrive.Domain.Enums;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.EntityFrameworkCore;
using Microsoft.Net.Http.Headers;
using tusdotnet.Stores;

namespace BlueDrive.Api.Controllers;

/// <summary>Kho cá nhân (OD-013): mở sau khi đăng nhập lại bằng hai bước, tự khoá khi không dùng.</summary>
[Route("api/v1/vault")]
public class VaultController : ApiControllerBase
{
    [HttpGet]
    public Task<VaultDto> Get() => Mediator.Send(new GetVaultQuery());

    /// <summary>Mở kho trong phiên này (lần đầu thì tạo). 403 <c>vault_sign_in</c>: cần đăng nhập lại bằng hai bước trước.</summary>
    [HttpPost("open")]
    public Task<VaultDto> Open() => Mediator.Send(new OpenVaultCommand());

    /// <summary>Người dùng vẫn đang làm việc: tính lại thời gian tự khoá.</summary>
    [HttpPost("extend")]
    public Task<VaultDto> Extend() => Mediator.Send(new ExtendVaultCommand());

    [HttpPost("lock")]
    public Task<VaultDto> Lock([FromQuery] bool here = false) => Mediator.Send(new LockVaultCommand(here));
}

public sealed record PhotoAlbumBody(string Name, IReadOnlyList<Guid>? FileIds);

public sealed record PhotoAlbumUpdateBody(string? Name, Guid? CoverFileId);

public sealed record PhotoAlbumFilesBody(IReadOnlyList<Guid> FileIds);

public sealed record PhotoAlbumMembersBody(IReadOnlyList<Guid> UserIds);

/// <summary>Thư viện tài liệu của Space: cài đặt phiên bản, check-out, phê duyệt, định dạng.</summary>
[Route("api/v1")]
public class LibrariesController : ApiControllerBase
{
    [HttpGet("workspaces/{id:guid}/libraries")]
    public Task<IReadOnlyList<Application.Features.Libraries.LibraryDto>> List(Guid id) => Mediator.Send(new Application.Features.Libraries.ListLibrariesQuery(id));

    [HttpPost("workspaces/{id:guid}/libraries")]
    public async Task<IActionResult> Create(Guid id, Application.Features.Libraries.CreateLibraryCommand cmd) =>
        Ok(new { id = await Mediator.Send(cmd with { WorkspaceId = id }) });

    [HttpPut("workspaces/{id:guid}/libraries/{libraryId:guid}")]
    public async Task<IActionResult> Save(Guid id, Guid libraryId, Application.Features.Libraries.SaveLibrarySettingsCommand cmd)
    {
        await Mediator.Send(cmd with { WorkspaceId = id, Id = libraryId });
        return NoContent();
    }

    /// <summary>Xuất bản bản nháp hiện tại thành phiên bản chính.</summary>
    [HttpPost("files/{id:guid}/publish")]
    public async Task<IActionResult> Publish(Guid id) => Ok(new { version = await Mediator.Send(new Application.Features.Libraries.PublishFileCommand(id)) });

    /// <summary>step = check_out | check_in | discard | force_check_in.</summary>
    [HttpPost("files/{id:guid}/checkout/{step:regex(^(check_out|check_in|discard|force_check_in)$)}")]
    public async Task<IActionResult> CheckOut(Guid id, string step, [FromBody] CheckInBody? body)
    {
        await Mediator.Send(new Application.Features.Libraries.CheckOutCommand(id, step, body?.Note, body?.Publish ?? false));
        return NoContent();
    }

    public sealed record CheckInBody(string? Note, bool Publish = false);

    // ---- columns
    [HttpGet("workspaces/{id:guid}/libraries/{libraryId:guid}/columns")]
    public Task<IReadOnlyList<Application.Features.Libraries.LibraryColumnDto>> Columns(Guid id, Guid libraryId) => Mediator.Send(new Application.Features.Libraries.ListColumnsQuery(id, libraryId));

    [HttpPost("workspaces/{id:guid}/libraries/{libraryId:guid}/columns")]
    public async Task<IActionResult> AddColumn(Guid id, Guid libraryId, Application.Features.Libraries.SaveColumnCommand cmd) =>
        Ok(new { id = await Mediator.Send(cmd with { WorkspaceId = id, LibraryId = libraryId, Id = null }) });

    [HttpPut("workspaces/{id:guid}/libraries/{libraryId:guid}/columns/{columnId:guid}")]
    public async Task<IActionResult> SaveColumn(Guid id, Guid libraryId, Guid columnId, Application.Features.Libraries.SaveColumnCommand cmd)
    {
        await Mediator.Send(cmd with { WorkspaceId = id, LibraryId = libraryId, Id = columnId });
        return NoContent();
    }

    // ---- rules (SP-181)
    [HttpGet("workspaces/{id:guid}/libraries/{libraryId:guid}/rules")]
    public Task<IReadOnlyList<Application.Features.Libraries.LibraryRuleDto>> Rules(Guid id, Guid libraryId) =>
        Mediator.Send(new Application.Features.Libraries.ListLibraryRulesQuery(id, libraryId));

    [HttpPost("workspaces/{id:guid}/libraries/{libraryId:guid}/rules")]
    public Task<Application.Features.Libraries.LibraryRuleDto> AddRule(Guid id, Guid libraryId, Application.Features.Libraries.SaveLibraryRuleCommand cmd) =>
        Mediator.Send(cmd with { WorkspaceId = id, LibraryId = libraryId, Id = null });

    [HttpPut("workspaces/{id:guid}/libraries/{libraryId:guid}/rules/{ruleId:guid}")]
    public Task<Application.Features.Libraries.LibraryRuleDto> SaveRule(Guid id, Guid libraryId, Guid ruleId, Application.Features.Libraries.SaveLibraryRuleCommand cmd) =>
        Mediator.Send(cmd with { WorkspaceId = id, LibraryId = libraryId, Id = ruleId });

    [HttpDelete("workspaces/{id:guid}/libraries/{libraryId:guid}/rules/{ruleId:guid}")]
    public async Task<IActionResult> DeleteRule(Guid id, Guid libraryId, Guid ruleId)
    {
        await Mediator.Send(new Application.Features.Libraries.DeleteLibraryRuleCommand(id, libraryId, ruleId));
        return NoContent();
    }

    [HttpDelete("workspaces/{id:guid}/libraries/{libraryId:guid}/columns/{columnId:guid}")]
    public async Task<IActionResult> DeleteColumn(Guid id, Guid libraryId, Guid columnId)
    {
        await Mediator.Send(new Application.Features.Libraries.DeleteColumnCommand(id, libraryId, columnId));
        return NoContent();
    }

    /// <summary>Giá trị các cột thông tin của tệp.</summary>
    [HttpGet("files/{id:guid}/columns")]
    public Task<IReadOnlyList<Application.Features.Libraries.FileColumnDto>> FileColumns(Guid id) => Mediator.Send(new Application.Features.Libraries.GetFileColumnsQuery(id));

    /// <summary>Sửa giá trị cột của một hoặc nhiều tệp (lưới sửa nhanh).</summary>
    [HttpPut("files/columns")]
    public async Task<IActionResult> SetFileColumns(Application.Features.Libraries.SetFileColumnsCommand cmd) => Ok(new { updated = await Mediator.Send(cmd) });

    // ---- document sets (SP-172)
    [HttpPost("workspaces/{id:guid}/document-sets")]
    public Task<Application.Features.Storage.DriveItemDto> CreateDocumentSet(Guid id, Application.Features.Libraries.CreateDocumentSetCommand cmd) => Mediator.Send(cmd with { WorkspaceId = id });

    [HttpGet("folders/{id:guid}/document-set")]
    public Task<Application.Features.Libraries.DocumentSetDto> DocumentSet(Guid id) => Mediator.Send(new Application.Features.Libraries.GetDocumentSetQuery(id));

    [HttpPut("folders/{id:guid}/document-set")]
    public async Task<IActionResult> SaveDocumentSet(Guid id, Application.Features.Libraries.SaveDocumentSetCommand cmd)
    {
        await Mediator.Send(cmd with { FolderId = id });
        return NoContent();
    }

    [HttpDelete("folders/{id:guid}/document-set")]
    public async Task<IActionResult> RemoveDocumentSet(Guid id)
    {
        await Mediator.Send(new Application.Features.Libraries.RemoveDocumentSetCommand(id));
        return NoContent();
    }

    [HttpPost("folders/{id:guid}/document-set/versions")]
    public async Task<IActionResult> CaptureDocumentSet(Guid id, Application.Features.Libraries.CaptureDocumentSetCommand cmd) =>
        Ok(new { number = await Mediator.Send(cmd with { FolderId = id }) });

    [HttpGet("folders/{id:guid}/document-set/versions/{versionId:guid}")]
    public Task<IReadOnlyList<Application.Features.Libraries.DocumentSetFileDto>> DocumentSetVersion(Guid id, Guid versionId) =>
        Mediator.Send(new Application.Features.Libraries.GetDocumentSetVersionQuery(id, versionId));

    [HttpPost("folders/{id:guid}/document-set/versions/{versionId:guid}/restore")]
    public Task<Application.Features.Libraries.DocumentSetRestoreDto> RestoreDocumentSet(Guid id, Guid versionId) =>
        Mediator.Send(new Application.Features.Libraries.RestoreDocumentSetCommand(id, versionId));

    [HttpGet("folders/{id:guid}/column-defaults")]
    public Task<IReadOnlyDictionary<string, System.Text.Json.JsonElement?>> FolderDefaults(Guid id) => Mediator.Send(new Application.Features.Libraries.GetFolderDefaultsQuery(id));

    [HttpPut("folders/{id:guid}/column-defaults")]
    public async Task<IActionResult> SetFolderDefaults(Guid id, Application.Features.Libraries.SetFolderDefaultsCommand cmd)
    {
        await Mediator.Send(cmd with { FolderId = id });
        return NoContent();
    }

    // ---- views
    [HttpGet("workspaces/{id:guid}/libraries/{libraryId:guid}/views")]
    public Task<IReadOnlyList<Application.Features.Libraries.LibraryViewDto>> Views(Guid id, Guid libraryId) => Mediator.Send(new Application.Features.Libraries.ListViewsQuery(id, libraryId));

    [HttpPost("workspaces/{id:guid}/libraries/{libraryId:guid}/views")]
    public async Task<IActionResult> AddView(Guid id, Guid libraryId, Application.Features.Libraries.SaveViewCommand cmd) =>
        Ok(new { id = await Mediator.Send(cmd with { WorkspaceId = id, LibraryId = libraryId, Id = null }) });

    [HttpPut("workspaces/{id:guid}/libraries/{libraryId:guid}/views/{viewId:guid}")]
    public async Task<IActionResult> SaveView(Guid id, Guid libraryId, Guid viewId, Application.Features.Libraries.SaveViewCommand cmd)
    {
        await Mediator.Send(cmd with { WorkspaceId = id, LibraryId = libraryId, Id = viewId });
        return NoContent();
    }

    [HttpDelete("workspaces/{id:guid}/libraries/{libraryId:guid}/views/{viewId:guid}")]
    public async Task<IActionResult> DeleteView(Guid id, Guid libraryId, Guid viewId)
    {
        await Mediator.Send(new Application.Features.Libraries.DeleteViewCommand(id, libraryId, viewId));
        return NoContent();
    }

    /// <summary>Nội dung thư viện theo một dạng xem (cột, lọc, sắp xếp, nhóm, phẳng), đã lọc theo quyền.</summary>
    [HttpGet("workspaces/{id:guid}/libraries/{libraryId:guid}/items")]
    public Task<Application.Features.Libraries.LibraryPageDto> Items(Guid id, Guid libraryId, [FromQuery] Application.Features.Libraries.QueryLibraryQuery query) =>
        Mediator.Send(query with { WorkspaceId = id, LibraryId = libraryId });

    // ---- templates
    [HttpGet("workspaces/{id:guid}/libraries/{libraryId:guid}/templates")]
    public Task<IReadOnlyList<Application.Features.Libraries.LibraryTemplateDto>> Templates(Guid id, Guid libraryId) => Mediator.Send(new Application.Features.Libraries.ListTemplatesQuery(id, libraryId));

    [HttpPost("workspaces/{id:guid}/libraries/{libraryId:guid}/templates")]
    public async Task<IActionResult> AddTemplate(Guid id, Guid libraryId, Application.Features.Libraries.AddTemplateCommand cmd) =>
        Ok(new { id = await Mediator.Send(cmd with { WorkspaceId = id, LibraryId = libraryId }) });

    [HttpDelete("workspaces/{id:guid}/libraries/{libraryId:guid}/templates/{templateId:guid}")]
    public async Task<IActionResult> DeleteTemplate(Guid id, Guid libraryId, Guid templateId)
    {
        await Mediator.Send(new Application.Features.Libraries.DeleteTemplateCommand(id, libraryId, templateId));
        return NoContent();
    }

    /// <summary>"Mới" theo mẫu: bản sao của mẫu trong thư mục.</summary>
    [HttpPost("workspaces/{id:guid}/libraries/{libraryId:guid}/templates/{templateId:guid}/create")]
    public async Task<IActionResult> FromTemplate(Guid id, Guid libraryId, Guid templateId, Application.Features.Libraries.CreateFromTemplateCommand cmd) =>
        Ok(new { fileId = await Mediator.Send(cmd with { WorkspaceId = id, LibraryId = libraryId, TemplateId = templateId }) });
}

/// <summary>Chuyển quyền sở hữu tư liệu trong Drive của tôi (người nhận chấp nhận).</summary>
[Route("api/v1/ownership-transfers")]
public class OwnershipTransfersController : ApiControllerBase
{
    [HttpPost]
    public async Task<IActionResult> Offer(OfferOwnershipCommand cmd) => Ok(new { id = await Mediator.Send(cmd) });

    /// <summary>incoming = gửi tới tôi; false = tôi đã gửi.</summary>
    [HttpGet]
    public Task<IReadOnlyList<OwnershipTransferDto>> List([FromQuery] bool incoming = true) => Mediator.Send(new ListOwnershipTransfersQuery(incoming));

    [HttpGet("{id:guid}")]
    public Task<OwnershipTransferDto> Get(Guid id) => Mediator.Send(new GetOwnershipTransferQuery(id));

    /// <summary>decision = accept | decline | cancel.</summary>
    [HttpPost("{id:guid}/{decision:regex(^(accept|decline|cancel)$)}")]
    public async Task<IActionResult> Decide(Guid id, string decision)
    {
        await Mediator.Send(new DecideOwnershipTransferCommand(id, decision));
        return NoContent();
    }
}

/// <summary>Lối tắt tới tệp / thư mục (không mang quyền).</summary>
[Route("api/v1/shortcuts")]
public class ShortcutsController : ApiControllerBase
{
    /// <summary>Thêm lối tắt (mặc định vào Drive của tôi; hoặc vào thư mục có quyền thêm).</summary>
    [HttpPost]
    public async Task<IActionResult> Create(CreateShortcutCommand cmd) => Ok(new { id = await Mediator.Send(cmd) });

    /// <summary>Xóa lối tắt (đích vẫn còn).</summary>
    [HttpDelete("{id:guid}")]
    public async Task<IActionResult> Delete(Guid id)
    {
        await Mediator.Send(new DeleteShortcutCommand(id));
        return NoContent();
    }
}

/// <summary>Nhóm tài nguyên/không gian lưu trữ (HSMT #28, #57–60).</summary>
[Route("api/v1/workspaces")]
public class WorkspacesController : ApiControllerBase
{
    /// <summary>Các không gian của tôi (cá nhân + nhóm/đơn vị tham gia).</summary>
    [HttpGet]
    public Task<IReadOnlyList<WorkspaceDto>> Mine([FromQuery] WorkspaceType? type, [FromQuery] bool includeArchived = false) =>
        Mediator.Send(new ListMyWorkspacesQuery(type, includeArchived));

    /// <summary>Mẫu Space (trống, phòng ban, dự án, chiến dịch truyền thông).</summary>
    [HttpGet("templates")]
    public Task<IReadOnlyList<SpaceTemplate>> Templates() => Mediator.Send(new ListSpaceTemplatesQuery());

    /// <summary>Nhóm người dùng / đơn vị là thành viên Space.</summary>
    [HttpGet("{id:guid}/group-members")]
    public Task<IReadOnlyList<SpaceGroupMemberDto>> GroupMembers(Guid id) => Mediator.Send(new ListSpaceGroupMembersQuery(id));

    [HttpPost("{id:guid}/group-members")]
    public async Task<IActionResult> AddGroupMembers(Guid id, AddSpaceGroupMembersCommand cmd) => Ok(new { count = await Mediator.Send(cmd with { WorkspaceId = id }) });

    [HttpDelete("{id:guid}/group-members/{principalId:guid}")]
    public async Task<IActionResult> RemoveGroupMember(Guid id, Guid principalId)
    {
        await Mediator.Send(new RemoveSpaceGroupMemberCommand(id, principalId));
        return NoContent();
    }

    /// <summary>Lưu trữ (chỉ đọc) / hoạt động lại.</summary>
    [HttpPut("{id:guid}/status")]
    public async Task<IActionResult> Status(Guid id, SetSpaceStatusCommand cmd)
    {
        await Mediator.Send(cmd with { WorkspaceId = id });
        return NoContent();
    }

    /// <summary>Trang chủ Space: mô tả, ảnh bìa, thành viên, tài liệu gần đây, dung lượng, thư viện.</summary>
    [HttpGet("{id:guid}/home")]
    public Task<SpaceHomeDto> Home(Guid id) => Mediator.Send(new GetSpaceHomeQuery(id));

    /// <summary>Quyền của Space: các thư mục, tệp có quyền riêng.</summary>
    [HttpGet("{id:guid}/unique-scopes")]
    public Task<IReadOnlyList<UniqueScopeDto>> UniqueScopes(Guid id) => Mediator.Send(new ListUniqueScopesQuery(id));

    [HttpGet("{id:guid}/settings")]
    public Task<SpaceSettingsDto> Settings(Guid id) => Mediator.Send(new GetSpaceSettingsQuery(id));

    [HttpPut("{id:guid}/settings")]
    public async Task<IActionResult> SetSettings(Guid id, SetSpaceSettingsCommand cmd)
    {
        await Mediator.Send(cmd with { WorkspaceId = id });
        return NoContent();
    }

    /// <summary>Thùng rác Space của hệ thống (Space đã xóa, giữ 93 ngày).</summary>
    [HttpGet("trash"), HasPermission(Perm.WorkspaceAdmin)]
    public Task<IReadOnlyList<DeletedSpaceDto>> Trash() => Mediator.Send(new ListDeletedSpacesQuery());

    [HttpPost("trash/{id:guid}/restore"), HasPermission(Perm.WorkspaceAdmin)]
    public async Task<IActionResult> RestoreSpace(Guid id)
    {
        await Mediator.Send(new RestoreSpaceCommand(id));
        return NoContent();
    }

    [HttpDelete("trash/{id:guid}"), HasPermission(Perm.WorkspaceAdmin)]
    public async Task<IActionResult> PurgeSpace(Guid id)
    {
        await Mediator.Send(new PurgeSpaceCommand(id));
        return NoContent();
    }

    /// <summary>Toàn bộ nhóm tài nguyên (màn hình Cấu hình nhóm tài nguyên).</summary>
    [HttpGet("all"), HasPermission(Perm.WorkspaceAdmin)]
    public Task<PagedResult<WorkspaceDto>> All([FromQuery] ListAllWorkspacesQuery query) => Mediator.Send(query);

    [HttpGet("{id:guid}")]
    public Task<WorkspaceDto> Get(Guid id) => Mediator.Send(new GetWorkspaceQuery(id));

    [HttpPost, HasPermission(Perm.WorkspaceCreate)]
    public async Task<IActionResult> Create(SaveWorkspaceCommand cmd) => Ok(new { id = await Mediator.Send(cmd with { Id = null }) });

    [HttpPut("{id:guid}")]
    public async Task<IActionResult> Update(Guid id, SaveWorkspaceCommand cmd) => Ok(new { id = await Mediator.Send(cmd with { Id = id }) });

    [HttpDelete("{id:guid}")]
    public async Task<IActionResult> Delete(Guid id)
    {
        await Mediator.Send(new DeleteWorkspaceCommand(id));
        return NoContent();
    }

    /// <summary>Khóa nhóm (chỉ xem, không ghi được).</summary>
    [HttpPost("{id:guid}/lock")]
    public async Task<IActionResult> Lock(Guid id) { await Mediator.Send(new SetWorkspaceLockCommand(id, true)); return NoContent(); }

    [HttpPost("{id:guid}/unlock")]
    public async Task<IActionResult> Unlock(Guid id) { await Mediator.Send(new SetWorkspaceLockCommand(id, false)); return NoContent(); }

    [HttpGet("{id:guid}/members")]
    public Task<IReadOnlyList<WorkspaceMemberDto>> Members(Guid id) => Mediator.Send(new ListWorkspaceMembersQuery(id));

    /// <summary>Thêm thành viên hoặc đổi vai trò thành viên.</summary>
    [HttpPost("{id:guid}/members")]
    public async Task<IActionResult> SetMembers(Guid id, SetWorkspaceMembersCommand cmd) => Ok(new { updated = await Mediator.Send(cmd with { WorkspaceId = id }) });

    [HttpDelete("{id:guid}/members/{userId:guid}")]
    public async Task<IActionResult> RemoveMember(Guid id, Guid userId) { await Mediator.Send(new RemoveWorkspaceMemberCommand(id, userId)); return NoContent(); }

    [HttpPost("{id:guid}/transfer-owner")]
    public async Task<IActionResult> TransferOwner(Guid id, TransferWorkspaceOwnerCommand cmd) { await Mediator.Send(cmd with { WorkspaceId = id }); return NoContent(); }

    /// <summary>Cấu hình dung lượng nhóm (#60).</summary>
    [HttpPut("{id:guid}/quota"), HasPermission(Perm.WorkspaceAdmin)]
    public async Task<IActionResult> SetQuota(Guid id, [FromBody] QuotaBody body) { await Mediator.Send(new SetWorkspaceQuotaCommand(id, body.QuotaGb)); return NoContent(); }

    /// <summary>Danh sách thư mục/tệp trong thư mục (folderId trống = gốc).</summary>
    [HttpGet("{id:guid}/items")]
    public Task<PagedResult<DriveItemDto>> Items(Guid id, [FromQuery] ListItemsQuery query) => Mediator.Send(query with { WorkspaceId = id });

    /// <summary>Khôi phục về một thời điểm (OD-098, SP-271): số thay đổi mỗi ngày trong 30 ngày qua.</summary>
    [HttpGet("{id:guid}/point-restore/days")]
    public Task<IReadOnlyList<RestoreDayDto>> RestoreDays(Guid id, [FromQuery] int offsetMinutes = 0) => Mediator.Send(new RestoreDaysQuery(id, offsetMinutes));

    [HttpGet("{id:guid}/point-restore/changes")]
    public Task<RestoreChangesDto> RestoreChanges(Guid id, [FromQuery] long? before) => Mediator.Send(new RestoreChangesQuery(id, before));

    [HttpGet("{id:guid}/point-restore/preview")]
    public Task<RestorePreviewDto> RestorePreview(Guid id, [FromQuery] DateTimeOffset at) => Mediator.Send(new RestorePreviewQuery(id, at.UtcDateTime));

    /// <summary>Mỗi lượt làm trong vài giây; <c>more</c> = gọi lại với cùng thời điểm để làm tiếp.</summary>
    [HttpPost("{id:guid}/point-restore")]
    public Task<RestoreRunDto> RestoreToPoint(Guid id, [FromBody] RestorePointBody body) => Mediator.Send(new RestoreToPointCommand(id, body.At.UtcDateTime));

    public sealed record RestorePointBody(DateTimeOffset At);

    /// <summary>"Báo cho tôi" của thư mục/thư viện (SP-182): trạng thái của người đang đăng nhập.</summary>
    [HttpGet("{id:guid}/alert")]
    public Task<FolderAlertDto> Alert(Guid id, [FromQuery] Guid? folderId) => Mediator.Send(new GetFolderAlertQuery(id, folderId));

    [HttpPut("{id:guid}/alert")]
    public Task<FolderAlertDto> SetAlert(Guid id, SetFolderAlertCommand cmd) => Mediator.Send(cmd with { WorkspaceId = id });

    /// <summary>Truy cập nhanh (OD-167): các nhóm/thư viện người dùng ghim vào menu bên trái.</summary>
    [HttpGet("quick-access")]
    public Task<IReadOnlyList<QuickAccessDto>> QuickAccess() => Mediator.Send(new ListQuickAccessQuery());

    [HttpPut("{id:guid}/quick-access")]
    public async Task<IActionResult> SetQuickAccess(Guid id, QuickAccessBody body)
    {
        await Mediator.Send(new SetQuickAccessCommand(id, body.Pinned));
        return NoContent();
    }

    /// <summary>Mục được ghim lên đầu thư mục (tối đa 3, SP-177).</summary>
    [HttpGet("{id:guid}/pinned")]
    public Task<IReadOnlyList<DriveItemDto>> Pinned(Guid id, [FromQuery] Guid? folderId) => Mediator.Send(new ListPinnedItemsQuery(id, folderId));

    /// <summary>Thông tin thư mục hiện tại: đường dẫn, quyền.</summary>
    [HttpGet("{id:guid}/folder-info")]
    public Task<FolderInfoDto> FolderInfo(Guid id, [FromQuery] Guid? folderId) => Mediator.Send(new GetFolderInfoQuery(id, folderId));

    /// <summary>Tên nào trong các tệp sắp tải lên đã có trong thư mục (OD-038: hỏi Thay thế / Giữ cả hai / Bỏ qua).</summary>
    [HttpPost("{id:guid}/upload-conflicts")]
    public Task<IReadOnlyList<UploadConflictDto>> UploadConflicts(Guid id, [FromBody] UploadConflictsBody body) =>
        Mediator.Send(new GetUploadConflictsQuery(id, body.FolderId, body.Names ?? []));

    public sealed record UploadConflictsBody(Guid? FolderId, List<string>? Names);

    /// <summary>Cây thư mục (#82).</summary>
    [HttpGet("{id:guid}/folder-tree")]
    public Task<IReadOnlyList<FolderTreeNode>> FolderTree(Guid id) => Mediator.Send(new GetFolderTreeQuery(id));

    /// <summary>Thùng rác của không gian (#61).</summary>
    // The role's trash functions are checked inside: the owner of a "Tài liệu của tôi" uses its trash whatever the role.
    [HttpGet("{id:guid}/trash")]
    public Task<PagedResult<TrashItemDto>> Trash(Guid id, [FromQuery] ListTrashQuery query) => Mediator.Send(query with { WorkspaceId = id });

    /// <summary>Dọn sạch thùng rác.</summary>
    [HttpPost("{id:guid}/trash/empty")]
    public async Task<IActionResult> EmptyTrash(Guid id, [FromQuery] int stage = 1)
    {
        var r = await Mediator.Send(new PurgeItemsCommand(null, id, stage));
        return Ok(new { purged = r.Purged, remaining = r.Remaining });
    }

    public sealed record QuotaBody(double QuotaGb);
}

/// <summary>Cấu hình dung lượng cá nhân (#59).</summary>
[Route("api/v1/quotas")]
public class QuotasController : ApiControllerBase
{
    [HttpPut("personal"), HasPermission(Perm.WorkspaceAdmin)]
    public async Task<IActionResult> SetPersonal(SetPersonalQuotaCommand cmd) => Ok(new { updated = await Mediator.Send(cmd) });
}

/// <summary>Thư mục và tệp (HSMT #18–24, #39–40, #44–48).</summary>
[Route("api/v1")]
public class DriveController : ApiControllerBase
{
    [HttpPost("folders")]
    public Task<DriveItemDto> CreateFolder(CreateFolderCommand cmd) => Mediator.Send(cmd);

    /// <summary>Đổi tên thư mục / bật "cần phê duyệt".</summary>
    [HttpPut("folders/{id:guid}"), SyncIfMatch]
    public async Task<IActionResult> UpdateFolder(Guid id, UpdateFolderCommand cmd) { await Mediator.Send(cmd with { Id = id }); return NoContent(); }

    /// <summary>Chi tiết tệp (panel thông tin).</summary>
    /// <param name="id">Mã tệp.</param>
    /// <param name="recordView">true khi mở xem tệp (ghi vào "Gần đây"); false khi chỉ mở panel thông tin.</param>
    [HttpGet("files/{id:guid}")]
    public Task<FileDetailDto> File(Guid id, [FromQuery] bool recordView = false) => Mediator.Send(new GetFileDetailQuery(id, recordView));

    /// <summary>Người đã mở tệp (như "Người xem tệp" của OneDrive): chỉ người sửa được tệp, khi quản trị không tắt.</summary>
    [HttpGet("files/{id:guid}/viewers")]
    public Task<FileViewersDto> FileViewers(Guid id) => Mediator.Send(new GetFileViewersQuery(id));

    [HttpPut("files/{id:guid}/name"), SyncIfMatch]
    public async Task<IActionResult> RenameFile(Guid id, [FromBody] NameBody body) { await Mediator.Send(new RenameFileCommand(id, body.Name)); return NoContent(); }

    /// <summary>Cập nhật tiêu đề, mô tả, thẻ, danh mục (một hoặc nhiều tệp).</summary>
    [HttpPut("files/metadata")]
    public async Task<IActionResult> Metadata(UpdateFileMetadataCommand cmd) => Ok(new { updated = await Mediator.Send(cmd) });

    /// <summary>Trước khi di chuyển: ai sẽ mất / được thêm quyền, có bị chặn không.</summary>
    [HttpPost("items/move-preview")]
    public Task<MovePreviewDto> MovePreview(MovePreviewQuery query) => Mediator.Send(query);

    [HttpPost("items/move"), SyncIfMatch]
    public async Task<IActionResult> Move(MoveItemsCommand cmd) => Ok(new { moved = await Mediator.Send(cmd) });

    [HttpPost("items/copy")]
    public async Task<IActionResult> Copy(CopyItemsCommand cmd) => Ok(new { copied = await Mediator.Send(cmd) });

    /// <summary>Xóa (chuyển vào thùng rác).</summary>
    [HttpPost("items/delete"), SyncIfMatch]
    public async Task<IActionResult> Delete(DeleteItemsCommand cmd) => Ok(new { deleted = await Mediator.Send(cmd) });

    /// <summary>Thùng rác của tôi: những gì của tôi bị xóa, ở mọi nơi.</summary>
    [HttpGet("trash/mine")]
    public Task<PagedResult<TrashItemDto>> MyTrash([FromQuery] ListMyTrashQuery query) => Mediator.Send(query);

    [HttpPost("trash/restore")]
    public async Task<IActionResult> Restore(RestoreItemsCommand cmd) => Ok(new { restored = await Mediator.Send(cmd) });

    /// <summary>Xóa vĩnh viễn các mục được chọn.</summary>
    [HttpPost("trash/purge")]
    public async Task<IActionResult> Purge([FromBody] IReadOnlyList<ItemRef> items) => Ok(new { purged = (await Mediator.Send(new PurgeItemsCommand(items, null))).Purged });

    [HttpGet("recent")]
    public Task<IReadOnlyList<DriveItemDto>> Recent([FromQuery] int take = 50) => Mediator.Send(new ListRecentQuery(take));

    /// <summary>Ảnh và video trong Drive của tôi theo ngày chụp (không có thì ngày tải lên), mới nhất trước.</summary>
    [HttpGet("photos")]
    public Task<PhotoPageDto> Photos([FromQuery] string? month, [FromQuery] string? cursor, [FromQuery] int take = 100) => Mediator.Send(new ListPhotosQuery(month, cursor, take));

    [HttpGet("photos/months")]
    public Task<IReadOnlyList<PhotoMonthDto>> PhotoMonths() => Mediator.Send(new ListPhotoMonthsQuery());

    /// <summary>Ảnh chụp đúng ngày này những năm trước.</summary>
    [HttpGet("photos/on-this-day")]
    public Task<IReadOnlyList<PhotoDto>> PhotosOnThisDay([FromQuery] DateOnly date) => Mediator.Send(new PhotosOnThisDayQuery(date));

    /// <summary>Album ảnh của tôi và album được chia sẻ với tôi.</summary>
    [HttpGet("photos/albums")]
    public Task<IReadOnlyList<PhotoAlbumDto>> PhotoAlbums() => Mediator.Send(new ListPhotoAlbumsQuery());

    [HttpGet("photos/albums/{id:guid}")]
    public Task<PhotoAlbumDetailDto> PhotoAlbum(Guid id) => Mediator.Send(new GetPhotoAlbumQuery(id));

    [HttpPost("photos/albums")]
    public async Task<IActionResult> CreatePhotoAlbum(PhotoAlbumBody body) => Ok(new { id = await Mediator.Send(new CreatePhotoAlbumCommand(body.Name, body.FileIds ?? [])) });

    [HttpPut("photos/albums/{id:guid}")]
    public async Task<IActionResult> UpdatePhotoAlbum(Guid id, PhotoAlbumUpdateBody body)
    {
        await Mediator.Send(new UpdatePhotoAlbumCommand(id, body.Name, body.CoverFileId));
        return NoContent();
    }

    /// <summary>Các lời gọi đổi album trả more = true khi còn quyền phải cấp / thu hồi: gọi tiếp /access cho đến khi hết.</summary>
    [HttpDelete("photos/albums/{id:guid}")]
    public Task<PhotoAlbumAccessDto> DeletePhotoAlbum(Guid id) => Mediator.Send(new DeletePhotoAlbumCommand(id));

    [HttpPost("photos/albums/{id:guid}/photos")]
    public Task<PhotoAlbumAccessDto> AddToPhotoAlbum(Guid id, PhotoAlbumFilesBody body) => Mediator.Send(new ChangePhotoAlbumItemsCommand(id, body.FileIds, true));

    [HttpPost("photos/albums/{id:guid}/photos/remove")]
    public Task<PhotoAlbumAccessDto> RemoveFromPhotoAlbum(Guid id, PhotoAlbumFilesBody body) => Mediator.Send(new ChangePhotoAlbumItemsCommand(id, body.FileIds, false));

    [HttpPut("photos/albums/{id:guid}/members")]
    public Task<PhotoAlbumAccessDto> SharePhotoAlbum(Guid id, PhotoAlbumMembersBody body) => Mediator.Send(new SharePhotoAlbumCommand(id, body.UserIds));

    [HttpPost("photos/albums/{id:guid}/access")]
    public Task<PhotoAlbumAccessDto> ContinuePhotoAlbumAccess(Guid id) => Mediator.Send(new ContinuePhotoAlbumAccessCommand(id));

    [HttpGet("favorites")]
    public Task<IReadOnlyList<DriveItemDto>> Favorites() => Mediator.Send(new ListStarredQuery());

    /// <summary>Đánh dấu / bỏ đánh dấu quan trọng.</summary>
    [HttpPut("favorites")]
    public async Task<IActionResult> SetFavorite(SetFavoriteCommand cmd) { await Mediator.Send(cmd); return NoContent(); }

    /// <summary>Ghim / bỏ ghim một tệp hoặc thư mục lên đầu thư mục chứa nó (cần quyền chỉnh sửa thư mục đó).</summary>
    [HttpPut("pinned")]
    public async Task<IActionResult> SetPinned(SetPinnedCommand cmd) { await Mediator.Send(cmd); return NoContent(); }

    /// <summary>URL ký ngắn hạn để xem (inline=true) hoặc tải xuống tệp; hỗ trợ HTTP Range.</summary>
    /// <summary>The file's content: a 302 to a short-lived signed URL (the same as <c>download-url</c>; Range supported there).</summary>
    [HttpGet("files/{id:guid}/content")]
    public async Task<IActionResult> FileContent(Guid id, [FromQuery] bool inline = false) =>
        Redirect((await Mediator.Send(new GetDownloadUrlQuery(id, null, inline))).Url);

    /// <summary>OD-126: the entries of a .zip (needs View), for the viewer.</summary>
    [HttpGet("files/{id:guid}/archive")]
    public Task<ArchiveListingDto> Archive(Guid id) => Mediator.Send(new GetArchiveEntriesQuery(id));

    [HttpGet("files/{id:guid}/download-url")]
    public Task<DownloadUrlDto> DownloadUrl(Guid id, [FromQuery] Guid? versionId, [FromQuery] bool inline = false) => Mediator.Send(new GetDownloadUrlQuery(id, versionId, inline));

    /// <summary>Tải nhiều tệp/thư mục dạng zip (nén trực tiếp khi truyền).</summary>
    [HttpPost("downloads/zip")]
    public Task<DownloadUrlDto> Zip(GetZipUrlCommand cmd) => Mediator.Send(cmd);

    /// <summary>Tải lên nhanh qua multipart (tệp nhỏ, ứng dụng di động). Tệp lớn dùng tus tại /tus.</summary>
    [HttpPost("files/upload"), RequestSizeLimit(512L * 1024 * 1024), RequestFormLimits(MultipartBodyLengthLimit = 512L * 1024 * 1024)]
    public async Task<UploadResult> Upload(IFormFile file, [FromForm] Guid workspaceId, [FromForm] Guid? folderId, [FromForm] Guid? targetFileId,
        [FromForm] string? title, [FromForm] string? description, [FromForm] string? tags, [FromForm] string? relativePath, [FromForm] string? changeNote,
        [FromServices] Microsoft.Extensions.Options.IOptions<BlueDrive.Infrastructure.Storage.StorageOptions> storage,
        [FromForm(Name = "base_etag")] string? baseEtag = null, [FromForm(Name = "content_hash")] string? contentHash = null, [FromForm] string? conflict = null,
        [FromForm] DateTime? modifiedAt = null)
    {
        var meta = new UploadMetadata(file.FileName, workspaceId, folderId, relativePath, targetFileId, title, description,
            tags?.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries), null, changeNote, baseEtag, contentHash, conflict == "fail", modifiedAt);
        await Mediator.Send(new ValidateUploadCommand(meta, file.Length));
        Directory.CreateDirectory(storage.Value.TempDirectory);
        var tmp = Path.Combine(storage.Value.TempDirectory, "mp-" + Guid.NewGuid().ToString("N"));
        try
        {
            await using (var fs = System.IO.File.Create(tmp)) await file.CopyToAsync(fs);
            return await Mediator.Send(new CompleteUploadCommand(tmp, meta));
        }
        finally { if (System.IO.File.Exists(tmp)) System.IO.File.Delete(tmp); }
    }

    /// <summary>
    /// Saves the request body as a file in a folder (other products: BlueMail saves an attachment). <c>conflict=rename</c> (default) names a
    /// second copy "Tên (1).ext", <c>fail</c> answers 409. Up to 512 MB; larger files go through tus.
    /// </summary>
    [HttpPut("folders/{id:guid}/content"), RequestSizeLimit(512L * 1024 * 1024)]
    public async Task<UploadResult> PutContent(Guid id, [FromQuery] string? name, [FromQuery] string? conflict,
        [FromServices] Microsoft.Extensions.Options.IOptions<BlueDrive.Infrastructure.Storage.StorageOptions> storage)
    {
        if (string.IsNullOrWhiteSpace(name)) throw new AppException("Thiếu tên tệp (name).");
        if (conflict is not (null or "rename" or "fail")) throw new AppException("Giá trị conflict phải là rename hoặc fail.");
        var length = Request.ContentLength ?? throw new AppException("Thiếu độ dài nội dung (Content-Length).", 411);
        var workspace = await Mediator.Send(new FolderWorkspaceQuery(id));
        var meta = new UploadMetadata(name, workspace, id, null, null, null, null, null, null, null, FailOnConflict: conflict == "fail");
        await Mediator.Send(new ValidateUploadCommand(meta, length));
        Directory.CreateDirectory(storage.Value.TempDirectory);
        var tmp = Path.Combine(storage.Value.TempDirectory, "put-" + Guid.NewGuid().ToString("N"));
        try
        {
            await using (var fs = System.IO.File.Create(tmp)) await Request.Body.CopyToAsync(fs, HttpContext.RequestAborted);
            if (new FileInfo(tmp).Length != length) throw new AppException("Nội dung nhận được không đủ độ dài đã khai báo.");
            return await Mediator.Send(new CompleteUploadCommand(tmp, meta));
        }
        finally { if (System.IO.File.Exists(tmp)) System.IO.File.Delete(tmp); }
    }

    /// <summary>
    /// The origins the file picker (<c>/picker</c>, opened in a popup by another product: BlueMail D2) may send what was picked to with
    /// <c>postMessage</c>; from configuration <c>Picker:AllowedOrigins</c> (comma separated).
    /// </summary>
    [HttpGet("picker/origins")]
    public IReadOnlyList<string> PickerOrigins([FromServices] IConfiguration config) =>
        (config["Picker:AllowedOrigins"] ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(o => o.TrimEnd('/')).Distinct(StringComparer.OrdinalIgnoreCase).ToList();

    /// <summary>A special folder of the caller's own Drive, made when missing (BlueMail: <c>email-attachments</c>).</summary>
    [HttpPost("me/special-folders/{kind}")]
    public Task<SpecialFolderDto> SpecialFolder(string kind) => Mediator.Send(new EnsureSpecialFolderCommand(kind));

    public sealed record NameBody(string Name);
}

/// <summary>Hoàn tất phiên tải lên tus (tạo tệp/phiên bản).</summary>
[Route("api/v1/uploads")]
public class UploadsController : ApiControllerBase
{
    [HttpPost("{tusId}/complete")]
    public async Task<UploadResult> Complete(string tusId, UploadMetadata meta)
    {
        if (!System.Text.RegularExpressions.Regex.IsMatch(tusId, "^[a-zA-Z0-9]{8,64}$")) throw new NotFoundException("Không tìm thấy phiên tải lên.");
        var dir = TusSetup.TusDirectory(HttpContext.RequestServices);
        var ownerFile = Path.Combine(dir, tusId + ".owner");
        if (!System.IO.File.Exists(ownerFile) || (await System.IO.File.ReadAllTextAsync(ownerFile)).Trim() != User.FindFirstValue("sub"))
            throw new NotFoundException("Không tìm thấy phiên tải lên.");
        var store = new TusDiskStore(dir);
        var length = await store.GetUploadLengthAsync(tusId, HttpContext.RequestAborted);
        var offset = await store.GetUploadOffsetAsync(tusId, HttpContext.RequestAborted);
        if (length is null || offset != length) throw new AppException("Tệp chưa được tải lên đầy đủ.", 409);
        UploadResult result;
        try
        {
            result = await Mediator.Send(new CompleteUploadCommand(Path.Combine(dir, tusId), meta));
        }
        catch (Exception ex) when (IsFinal(ex))
        {
            await DiscardAsync(store, tusId, ownerFile);
            throw;
        }
        // Review A1: any other failure (storage full 413, a locked Space 423, a server error) keeps the received bytes —
        // the client completes again once the cause is gone instead of uploading everything again; tus expiry removes them after a day.
        await DiscardAsync(store, tusId, ownerFile);
        return result;
    }

    /// <summary>Failures a second attempt cannot change: the bytes are of no further use.</summary>
    private static bool IsFinal(Exception ex) =>
        ex is FluentValidation.ValidationException || ex is AppException { StatusCode: 400 or 403 or 404 or 409 or 412 or 415 or 507 };

    private static async Task DiscardAsync(TusDiskStore store, string tusId, string ownerFile)
    {
        await store.DeleteFileAsync(tusId, CancellationToken.None);
        System.IO.File.Delete(ownerFile);
    }
}

/// <summary>Truyền nội dung tệp theo URL ký (hỗ trợ Range để tua video), hoặc zip nhiều mục.</summary>
[Route("api/v1/content")]
[AllowAnonymous]
public class ContentController(IContentTicketService tickets, IFileContentService content, IResourceAuthorizationService auth, IAppDbContext db,
    Application.Features.Access.IVaultGate vault, BlueID.AspNetCore.IBlueIdRevocations revocations) : ApiControllerBase
{
    /// <summary>Whether the person was signed out (password changed, session ended, account disabled, organisation suspended) after the address was given.</summary>
    private async Task<bool> RevokedAsync(ContentTicket ticket)
    {
        if (ticket.IssuedAt is not { } issued) return false;
        List<Claim> claims = [new("sub", ticket.UserId.ToString()), new("tid", db.TenantId.ToString()), new("iat", issued.ToString(System.Globalization.CultureInfo.InvariantCulture))];
        if (ticket.SessionId is { } session) claims.Add(new("sid", session));
        return await revocations.CheckAsync(new ClaimsPrincipal(new ClaimsIdentity(claims)), HttpContext.RequestAborted) is not null;
    }

    [HttpGet("{token}")]
    public async Task Get(string token)
    {
        var ticket = tickets.Read(token);
        if (ticket is null || await RevokedAsync(ticket))
        {
            Response.StatusCode = 410;
            await Response.WriteAsJsonAsync(ProblemFactory.Create(410, "Liên kết đã hết hạn hoặc không hợp lệ. Vui lòng mở lại tài liệu."));
            return;
        }
        if (ticket.FromVault) vault.OpenForRequest(ticket.UserId);
        else if (ticket.SessionId is { } session) vault.ReadAs(ticket.UserId, session);
        if (ticket.Kind == "zip")
        {
            await StreamZipAsync(ticket);
            return;
        }
        if (ticket.Kind is "thumb" or "preview")
        {
            await StreamDerivedAsync(ticket);
            return;
        }
        if (ticket.Kind == "report")
        {
            var job = await db.ReportJobs.AsNoTracking().FirstOrDefaultAsync(j => j.Id == ticket.FileId && j.RequestedBy == ticket.UserId);
            if (job?.ResultKey is null)
            {
                Response.StatusCode = 404;
                return;
            }
            Stream stream;
            if (job.ResultKey.StartsWith(DataExport.KeyPrefix, StringComparison.Ordinal))
                stream = HttpContext.RequestServices.GetRequiredService<IDataExporter>().Open(job.ResultKey[DataExport.KeyPrefix.Length..]);
            else
            {
                var (key, encrypted, wrapped) = BlueDrive.Infrastructure.Media.DerivedKeys.Parse(job.ResultKey);
                stream = await content.OpenReadAsync(key, encrypted, wrapped, HttpContext.RequestAborted);
            }
            var mime = job.Format switch { "pdf" => "application/pdf", "zip" => "application/zip", _ => "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet" };
            Response.Headers.ContentDisposition = ContentStreaming.Disposition("attachment", job.ResultFileName);
            await Results.File(stream, mime, enableRangeProcessing: stream.CanSeek).ExecuteAsync(HttpContext);
            return;
        }
        if (ticket.Kind == "backup")
        {
            var backup = await db.BackupJobs.AsNoTracking().FirstOrDefaultAsync(b => b.Id == ticket.FileId);
            if (backup is null || !await HttpContext.RequestServices.GetRequiredService<IPermissionService>().HasAsync(ticket.UserId, Perm.BackupAdmin))
            {
                Response.StatusCode = 404;
                return;
            }
            var part = ticket.Items?.FirstOrDefault()?.Type ?? "db";
            var stream = await HttpContext.RequestServices.GetRequiredService<IBackupRunner>().OpenArtifactAsync(backup, part, HttpContext.RequestAborted);
            Response.Headers.ContentDisposition = ContentStreaming.Disposition("attachment", ticket.ZipName);
            await Results.File(stream, "application/octet-stream", enableRangeProcessing: true).ExecuteAsync(HttpContext);
            return;
        }
        // Access is re-checked on every request (revoked shares stop working immediately).
        var level = ticket.Inline ? AccessLevel.View : AccessLevel.Download;
        var allowed = ticket.Kind == "attachment"
            ? await CanSeeAttachmentAsync(ticket)
            : await auth.CanAsync(ticket.UserId, ResourceType.File, ticket.FileId!.Value, level, HttpContext.RequestAborted);
        if (!allowed)
        {
            Response.StatusCode = 403;
            await Response.WriteAsJsonAsync(ProblemFactory.Create(403, "Bạn không còn quyền truy cập tài liệu này."));
            return;
        }
        var file = await db.Files.AsNoTracking().FirstAsync(f => f.Id == ticket.FileId);
        // Re-checked per request too: a ticket issued before the file was found infected stops working.
        if (await ScanGate.BlockReasonAsync(db, file, ticket.VersionId, ticket.UserId, HttpContext.RequestAborted) is { } blocked)
        {
            Response.StatusCode = 423;
            await Response.WriteAsJsonAsync(ProblemFactory.Create(423, blocked));
            return;
        }
        var version = await db.FileVersions.AsNoTracking().FirstAsync(v => v.Id == ticket.VersionId);
        await ContentStreaming.WriteFileAsync(HttpContext, content, version, file.Name, file.MimeType, ticket.Inline, keep: !vault.Used);
    }

    /// <summary>Comment attachments are visible to everyone who can view the commented file.</summary>
    private async Task<bool> CanSeeAttachmentAsync(ContentTicket ticket)
    {
        var commentId = ticket.Items?.FirstOrDefault()?.Id;
        var comment = await db.Comments.AsNoTracking().FirstOrDefaultAsync(c => c.Id == commentId && !c.IsDeleted);
        return comment is not null && comment.AttachmentFileIds.Contains(ticket.FileId!.Value)
               && await auth.CanAsync(ticket.UserId, ResourceType.File, comment.FileId, AccessLevel.View, HttpContext.RequestAborted);
    }

    private async Task StreamDerivedAsync(ContentTicket ticket)
    {
        if (!await auth.CanAsync(ticket.UserId, ResourceType.File, ticket.FileId!.Value, AccessLevel.View, HttpContext.RequestAborted))
        {
            Response.StatusCode = 403;
            return;
        }
        var file = await db.Files.AsNoTracking().FirstAsync(f => f.Id == ticket.FileId);
        var composed = ticket.Kind == "preview" ? file.PreviewKey ?? file.ThumbnailKey : file.ThumbnailKey;
        if (composed is null)
        {
            Response.StatusCode = 404;
            return;
        }
        var (key, encrypted, wrapped) = BlueDrive.Infrastructure.Media.DerivedKeys.Parse(composed);
        var stream = await content.OpenReadAsync(key, encrypted, wrapped, HttpContext.RequestAborted);
        Response.Headers.CacheControl = vault.Used ? "no-store" : "private, max-age=21600";
        await Results.File(stream, "image/jpeg").ExecuteAsync(HttpContext);
    }

    private async Task StreamZipAsync(ContentTicket ticket)
    {
        var entries = await Mediator.Send(new ResolveZipEntriesQuery(ticket.UserId, ticket.Items ?? []));
        Response.ContentType = "application/zip";
        Response.Headers.ContentDisposition = ContentStreaming.Disposition("attachment", ticket.ZipName ?? "BlueDrive.zip");
        HttpContext.Features.Get<Microsoft.AspNetCore.Http.Features.IHttpResponseBodyFeature>()?.DisableBuffering();
        await using var zip = new ZipArchive(Response.BodyWriter.AsStream(), ZipArchiveMode.Create, leaveOpen: true, System.Text.Encoding.UTF8);
        foreach (var e in entries)
        {
            var v = await db.FileVersions.AsNoTracking().FirstAsync(x => x.Id == e.VersionId);
            var entry = zip.CreateEntry(e.EntryPath, CompressionLevel.Fastest);
            entry.LastWriteTime = e.ModifiedAt.AddHours(7);
            await using var src = await content.OpenReadAsync(v, HttpContext.RequestAborted);
            await using var dst = entry.Open();
            await src.CopyToAsync(dst, 1 << 16, HttpContext.RequestAborted);
        }
    }
}

public static class ContentStreaming
{
    private static readonly HashSet<string> ActiveTypes = new(StringComparer.OrdinalIgnoreCase) { "image/svg+xml", "text/html", "application/xhtml+xml", "text/xml" };

    /// <summary>Content-Disposition with the UTF-8 name in <c>filename*</c> plus an ASCII <c>filename</c> fallback for browsers that ignore <c>filename*</c>.</summary>
    public static string Disposition(string type, string? fileName)
    {
        var name = string.IsNullOrWhiteSpace(fileName) ? "download" : fileName;
        return new ContentDispositionHeaderValue(type) { FileName = $"\"{TextUtil.AsciiFileName(name)}\"", FileNameStar = name }.ToString();
    }

    /// <summary>Range-enabled streaming of a (possibly encrypted) version without loading it into memory.</summary>
    public static async Task WriteFileAsync(HttpContext ctx, IFileContentService content, Domain.Entities.FileVersion version, string fileName, string mime, bool inline, bool keep = true)
    {
        var stream = await content.OpenReadAsync(version, ctx.RequestAborted);
        ctx.Response.Headers.ContentDisposition = Disposition(inline ? "inline" : "attachment", fileName);
        ctx.Response.Headers.CacheControl = keep ? "private, max-age=3600" : "no-store";
        ctx.Response.Headers["X-Content-Type-Options"] = "nosniff";
        // Never let user content run scripts in our origin (SVG/HTML).
        if (ActiveTypes.Contains(mime)) ctx.Response.Headers.ContentSecurityPolicy = "sandbox; default-src 'none'; img-src 'self' data:; style-src 'unsafe-inline'";
        var result = Results.File(stream, mime, enableRangeProcessing: stream.CanSeek, lastModified: version.CreatedAt);
        await result.ExecuteAsync(ctx);
    }
}

public sealed record QuickAccessBody(bool Pinned);
