using System.Security.Claims;
using BlueDrive.Application.Abstractions;
using BlueDrive.Application.Common;
using BlueDrive.Application.Features.Access;
using BlueDrive.Domain.Enums;

namespace BlueDrive.Api.Infrastructure;

/// <summary>
/// Devices that are not the organisation's (OD-086, SP-296; BlueID contract 8.7). "Blocked": nothing but signing in and out answers. "Web only":
/// the web and the other Blue products go on without downloading (<see cref="ItemPermissionService"/>), the apps, which keep copies, do not.
/// Links for anyone and the servers beside the API have no person and are not concerned.
/// </summary>
public static class UnmanagedDevices
{
    /// <summary>For the operator of an installation whose administrators shut themselves out.</summary>
    public const string DisabledKey = "UnmanagedDevices:Disabled";

    public static void UseUnmanagedDevices(this WebApplication app) => app.Use(async (ctx, next) =>
    {
        var path = ctx.Request.Path;
        var signing = path.StartsWithSegments("/api/v1/auth") && !path.StartsWithSegments("/api/v1/auth/me");
        if (signing || BlueAdmin.BlueAdminContract.Applies(ctx) || ctx.User.Identity?.IsAuthenticated != true
            || await ctx.RequestServices.GetRequiredService<DevicePolicy>().OrganizationAsync(ctx.RequestAborted) is var access && access == UnmanagedDeviceAccess.Full
            || (access == UnmanagedDeviceAccess.WebOnly && !IsApp(ctx)))
        {
            await next();
            return;
        }
        // As for the network location: the desktop app waits on 503 and keeps its files, 403 would be a refusal of each one.
        var status = ctx.Request.Headers.ContainsKey(BlueIdSetup.DeviceHeader) ? 503 : 403;
        var problem = ProblemFactory.Create(status, access == UnmanagedDeviceAccess.Blocked
            ? "Tổ chức chỉ cho phép truy cập từ thiết bị của tổ chức. Nếu đây là thiết bị của tổ chức, hãy đăng xuất rồi đăng nhập lại."
            : "Trên thiết bị không phải của tổ chức, chỉ dùng được BlueDrive trong trình duyệt. Nếu đây là thiết bị của tổ chức, hãy đăng xuất rồi đăng nhập lại.");
        problem.Extensions["code"] = ErrorCodes.UnmanagedDevice;
        ctx.Response.StatusCode = status;
        await ctx.Response.WriteAsJsonAsync(problem, problem.GetType(), (System.Text.Json.JsonSerializerOptions?)null, "application/problem+json");
    });

    /// <summary>An app of the person's own (desktop, mobile, a script): a token instead of the web's cookie, not one another product exchanged.</summary>
    private static bool IsApp(HttpContext ctx) =>
        ctx.Request.Headers.Authorization.ToString().StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase) && ctx.User.FindFirstValue("act") is null;
}
