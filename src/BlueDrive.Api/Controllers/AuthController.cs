using BlueDrive.Api.Infrastructure;
using BlueDrive.Application.Abstractions;
using BlueDrive.Application.Features.Auth;
using BlueDrive.Application.Features.Settings;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace BlueDrive.Api.Controllers;

/// <summary>
/// Tài khoản đang đăng nhập. Đăng nhập, mật khẩu, phiên và khách bên ngoài do BlueID đảm nhận (bước B9): web đăng nhập qua
/// <c>/api/v1/auth/signin</c> (BFF), desktop và di động bằng thẻ BlueID.
/// </summary>
[Route("api/v1/auth")]
public class AuthController : ApiControllerBase
{
    /// <summary>Thông tin tài khoản đang đăng nhập và danh sách quyền.</summary>
    [HttpGet("me")]
    public Task<UserProfileDto> Me() => Mediator.Send(new GetMeQuery());

    /// <summary>Cập nhật hồ sơ cá nhân.</summary>
    [HttpPut("me")]
    public async Task<IActionResult> UpdateProfile(UpdateProfileCommand cmd)
    {
        await Mediator.Send(cmd);
        return NoContent();
    }

    /// <summary>Email nào người đang đăng nhập muốn nhận (OD-171).</summary>
    [HttpGet("me/notification-preferences")]
    public Task<NotificationPreferencesDto> NotificationPreferences() => Mediator.Send(new GetNotificationPreferencesQuery());

    [HttpPut("me/notification-preferences")]
    public Task<NotificationPreferencesDto> SaveNotificationPreferences(SaveNotificationPreferencesCommand cmd) => Mediator.Send(cmd);

    /// <summary>Cách web đăng nhập: luôn "bff" (BlueID, thẻ giữ ở máy chủ, cookie phiên) và cổng BlueID quản lý người, nhóm, đơn vị.</summary>
    [HttpGet("mode"), AllowAnonymous]
    public IActionResult Mode([FromServices] IConfiguration config) =>
        Ok(new
        {
            mode = "bff",
            directoryUrl = config["BlueId:PortalUrl"] is { Length: > 0 } portal ? portal : config["BlueId:Issuer"],
            // Which address this is (BlueSite may have its own): the web shows BlueDrive, BlueSite, or the way to the right address.
            host = HttpContext.SiteHost().Kind,
            siteUrl = HttpContext.SiteHost().Kind == SiteHostKind.Moved ? HttpContext.SiteHost().Url : null,
            driveUrl = HttpContext.SiteHost().Kind == SiteHostKind.Drive ? null : config["App:PublicBaseUrl"]?.TrimEnd('/'),
        });

    /// <summary>Thông tin hiển thị (tên phần mềm, đơn vị, logo).</summary>
    [HttpGet("branding"), AllowAnonymous]
    public Task<Dictionary<string, string>> Branding() => Mediator.Send(new GetBrandingQuery());
}
