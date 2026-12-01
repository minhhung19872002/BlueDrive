using System.Security.Claims;
using System.Threading.RateLimiting;
using BlueDrive.Application.Abstractions;
using BlueDrive.Application.Security;
using BlueDrive.Infrastructure.Security;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Tokens;

namespace BlueDrive.Api.Infrastructure;

public static class SecuritySetup
{
    public const string AuthRateLimit = "auth";
    public const string LoginRateLimit = "login";
    public const string PublicRateLimit = "public";
    public const string RefreshRateLimit = "refresh";

    public static IServiceCollection AddBlueDriveSecurity(this IServiceCollection services, IConfiguration config)
    {
        // BlueID signs people in (step B9 removed the built-in sign-in).
        services.AddBlueDriveBlueId(config);
        // BlueSite public API tokens (Phase 10): accepted only where a controller names this scheme (PublicApiControllerBase).
        services.AddAuthentication().AddScheme<Microsoft.AspNetCore.Authentication.AuthenticationSchemeOptions, AppTokenAuthenticationHandler>(AppTokenAuthenticationHandler.SchemeName, null);
        services.AddSingleton<IAuthorizationPolicyProvider, PermissionPolicyProvider>();
        services.AddScoped<IAuthorizationHandler, PermissionHandler>();
        services.AddAuthorization();
        AddRateLimits(services, config);
        return services;
    }

    private static void AddRateLimits(IServiceCollection services, IConfiguration config)
    {
        services.AddRateLimiter(o =>
        {
            o.RejectionStatusCode = 429;
            o.OnRejected = async (ctx, ct) =>
            {
                ctx.HttpContext.Response.ContentType = "application/problem+json";
                await ctx.HttpContext.Response.WriteAsJsonAsync(ProblemFactory.Create(429, "Bạn thao tác quá nhanh. Vui lòng thử lại sau ít phút."), ct);
            };
            var disabled = config.GetValue("RateLimit:Disabled", false);
            o.AddPolicy(AuthRateLimit, ctx => disabled ? RateLimitPartition.GetNoLimiter("off")
                : RateLimitPartition.GetFixedWindowLimiter(ctx.Connection.RemoteIpAddress?.ToString() ?? "unknown",
                    _ => new FixedWindowRateLimiterOptions { PermitLimit = config.GetValue("RateLimit:AuthPerMinute", 60), Window = TimeSpan.FromMinutes(1) }));
            // Login: a whole office behind one NAT address logs in at the start of the day. Password guessing is stopped by the
            // per-account lockout and the per-address failure guard (LoginIpGuard), so this only caps raw request floods.
            o.AddPolicy(LoginRateLimit, ctx => disabled ? RateLimitPartition.GetNoLimiter("off")
                : RateLimitPartition.GetFixedWindowLimiter(ctx.Connection.RemoteIpAddress?.ToString() ?? "unknown",
                    _ => new FixedWindowRateLimiterOptions { PermitLimit = config.GetValue("RateLimit:LoginPerMinute", 300), Window = TimeSpan.FromMinutes(1) }));
            // Token refresh happens every ~15 minutes per open tab; many users may share one office NAT address.
            o.AddPolicy(RefreshRateLimit, ctx => disabled ? RateLimitPartition.GetNoLimiter("off")
                : RateLimitPartition.GetFixedWindowLimiter(ctx.Connection.RemoteIpAddress?.ToString() ?? "unknown",
                    _ => new FixedWindowRateLimiterOptions { PermitLimit = config.GetValue("RateLimit:RefreshPerMinute", 600), Window = TimeSpan.FromMinutes(1) }));
            o.AddPolicy(PublicRateLimit, ctx => disabled ? RateLimitPartition.GetNoLimiter("off")
                : RateLimitPartition.GetFixedWindowLimiter(ctx.Connection.RemoteIpAddress?.ToString() ?? "unknown",
                    _ => new FixedWindowRateLimiterOptions { PermitLimit = config.GetValue("RateLimit:PublicPerMinute", 600), Window = TimeSpan.FromMinutes(1) }));
        });
    }
}

/// <summary>[HasPermission(Perm.OrgView)] → policy "perm:org.view" resolved dynamically from the permissions table.</summary>
public sealed class HasPermissionAttribute(string permission) : AuthorizeAttribute($"{PermissionPolicyProvider.Prefix}{permission}");

public sealed class PermissionRequirement(string permission) : IAuthorizationRequirement
{
    public string Permission { get; } = permission;
}

public sealed class PermissionPolicyProvider(IOptions<AuthorizationOptions> options) : DefaultAuthorizationPolicyProvider(options)
{
    public const string Prefix = "perm:";

    public override async Task<AuthorizationPolicy?> GetPolicyAsync(string policyName)
    {
        if (!policyName.StartsWith(Prefix, StringComparison.Ordinal)) return await base.GetPolicyAsync(policyName);
        var perms = policyName[Prefix.Length..].Split('|');
        // The default scheme: the local JWT, or with BlueID the policy scheme (BFF cookie or BlueID access token).
        return new AuthorizationPolicyBuilder().RequireAuthenticatedUser()
            .AddRequirements(perms.Select(p => new PermissionRequirement(p)).ToArray()).Build();
    }
}

public sealed class PermissionHandler(IPermissionService perms) : AuthorizationHandler<PermissionRequirement>
{
    protected override async Task HandleRequirementAsync(AuthorizationHandlerContext context, PermissionRequirement requirement)
    {
        if (Guid.TryParse(context.User.FindFirstValue("sub"), out var uid) && await perms.HasAsync(uid, requirement.Permission))
            context.Succeed(requirement);
    }
}
