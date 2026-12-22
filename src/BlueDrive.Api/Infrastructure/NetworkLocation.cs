using System.Text.RegularExpressions;
using BlueDrive.Application.Abstractions;
using BlueDrive.Application.Common;
using BlueDrive.Application.Security;
using BlueDrive.Application.Settings;

namespace BlueDrive.Api.Infrastructure;

/// <summary>
/// Network location (SP-297, SharePoint "Allow access only from specific IP address ranges"): when the organisation lists ranges
/// (<see cref="SettingKeys.AccessAllowedNetworks"/>), everything of it answers only to those addresses — web, apps, tokens and public links.
/// After authorization, when the person (or the token, or the link's organisation) is known. Left out: signing in and out, the BlueAdmin
/// contract, and calls of the servers beside the API (ONLYOFFICE callbacks, WOPI, signed content tickets — handed out inside the network).
/// </summary>
public static partial class NetworkLocation
{
    /// <summary>For the operator of an installation whose administrators shut themselves out.</summary>
    public const string DisabledKey = "NetworkLocation:Disabled";

    [GeneratedRegex(@"^/api/v1/(?:public/s/|office/public-config/|webparts/[0-9a-fA-F-]{36}/frame)", RegexOptions.CultureInvariant)]
    private static partial Regex AnonymousContent();

    public static void UseNetworkLocation(this WebApplication app)
    {
        if (app.Configuration.GetValue(DisabledKey, false)) return;
        app.Use(async (ctx, next) =>
        {
            if (!Applies(ctx) || await AllowsAsync(ctx))
            {
                await next();
                return;
            }
            // The desktop app takes 403 as a refusal of each file; 503 makes it wait and go on by itself once back in the network.
            var desktop = ctx.Request.Headers.ContainsKey(BlueIdSetup.DeviceHeader);
            var problem = ProblemFactory.Create(desktop ? 503 : 403, "Tổ chức chỉ cho phép truy cập từ các mạng đã chỉ định. Hãy kết nối mạng của tổ chức (hoặc VPN) rồi thử lại.");
            problem.Extensions["code"] = ErrorCodes.NetworkLocation;
            ctx.Response.StatusCode = desktop ? 503 : 403;
            await ctx.Response.WriteAsJsonAsync(problem, problem.GetType(), (System.Text.Json.JsonSerializerOptions?)null, "application/problem+json");
        });
    }

    private static bool Applies(HttpContext ctx)
    {
        if (BlueAdmin.BlueAdminContract.Applies(ctx)) return false;
        var path = ctx.Request.Path;
        if (ctx.User.Identity?.IsAuthenticated != true) return AnonymousContent().IsMatch(path.Value ?? "");
        return !path.StartsWithSegments("/api/v1/auth") || path.StartsWithSegments("/api/v1/auth/me");
    }

    private static async Task<bool> AllowsAsync(HttpContext ctx)
    {
        var ranges = await ctx.RequestServices.GetRequiredService<ISettingsService>().GetAsync(SettingKeys.AccessAllowedNetworks, Array.Empty<string>(), ctx.RequestAborted);
        return ranges.Length == 0 || NetworkRanges.Contains(ranges, ctx.Connection.RemoteIpAddress);
    }
}
