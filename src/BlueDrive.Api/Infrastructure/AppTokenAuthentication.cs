using System.Security.Claims;
using System.Text.Encodings.Web;
using BlueDrive.Application.Abstractions;
using BlueDrive.Application.Common;
using BlueDrive.Application.Features.Extensibility;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.Extensions.Options;

namespace BlueDrive.Api.Infrastructure;

/// <summary>
/// BlueSite public API (Phase 10): <c>Authorization: Bearer bsw_…</c> (web part token). Only the public API controllers accept this scheme;
/// every other endpoint keeps the BlueID token or session. (BlueID application tokens go through the Bearer scheme, step B6.) The principal acts as its user through the same permission engine.
/// </summary>
public sealed class AppTokenAuthenticationHandler(IOptionsMonitor<AuthenticationSchemeOptions> options, ILoggerFactory logger, UrlEncoder encoder, IAppTokenValidator validator)
    : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
{
    public const string SchemeName = "BlueSiteApp";
    public const string KindClaim = "bs_kind", ScopeClaim = "scp", SiteClaim = "bs_site", TokenClaim = "bs_token";

    protected override async Task<AuthenticateResult> HandleAuthenticateAsync()
    {
        var header = Request.Headers.Authorization.ToString();
        if (!header.StartsWith("Bearer bs", StringComparison.Ordinal)) return AuthenticateResult.NoResult();
        var token = header["Bearer ".Length..].Trim();
        var app = await validator.ValidateAsync(token, Context.RequestAborted);
        if (app is null) return AuthenticateResult.Fail("Thẻ không hợp lệ, đã thu hồi hoặc hết hạn.");
        // tid: the token's tenant, which the rest of the request runs in (HttpTenantContext reads it, step B8a).
        var claims = new List<Claim> { new("sub", app.UserId.ToString()), new("tid", app.TenantId.ToString()), new(KindClaim, app.Kind), new(TokenClaim, app.TokenId.ToString()) };
        claims.AddRange(app.Scopes.Select(s => new Claim(ScopeClaim, s)));
        claims.AddRange(app.SiteIds.Select(s => new Claim(SiteClaim, s.ToString())));
        return AuthenticateResult.Success(new AuthenticationTicket(new ClaimsPrincipal(new ClaimsIdentity(claims, SchemeName)), SchemeName));
    }

    protected override async Task HandleChallengeAsync(AuthenticationProperties properties)
    {
        // The public API names two schemes: the session scheme may already have answered the challenge.
        if (Response.HasStarted) return;
        Response.StatusCode = 401;
        await Response.WriteAsJsonAsync(ProblemFactory.Create(401, "Thẻ truy cập không hợp lệ hoặc đã hết hạn."), (System.Text.Json.JsonSerializerOptions?)null, "application/problem+json");
    }
}

public static class AppPrincipalExtensions
{
    /// <summary>An app token (not a signed-in session).</summary>
    public static bool IsAppToken(this ClaimsPrincipal user) => user.HasClaim(c => c.Type == AppTokenAuthenticationHandler.KindClaim);

    /// <summary>Sites a token is limited to (empty = all the user may open).</summary>
    public static IReadOnlyList<Guid> TokenSites(this ClaimsPrincipal user) =>
        user.FindAll(AppTokenAuthenticationHandler.SiteClaim).Select(c => Guid.TryParse(c.Value, out var g) ? g : Guid.Empty).Where(g => g != Guid.Empty).ToList();
}

/// <summary>
/// Public API action filter: a token must carry the scope (a session has every scope), the user must hold the BlueSite licence, and a token
/// limited to sites only reaches those sites (checked by the controller once the object's site is known).
/// </summary>
[AttributeUsage(AttributeTargets.Method)]
public sealed class AppScopeAttribute(string scope) : Attribute, IAsyncActionFilter
{
    public string Scope { get; } = scope;

    public async Task OnActionExecutionAsync(ActionExecutingContext context, ActionExecutionDelegate next)
    {
        var user = context.HttpContext.User;
        if (user.IsAppToken() && !user.HasClaim(AppTokenAuthenticationHandler.ScopeClaim, Scope))
            throw new ForbiddenException($"Thẻ không có phạm vi \"{Scope}\".");
        var me = context.HttpContext.RequestServices.GetRequiredService<ICurrentUser>();
        var entitlements = context.HttpContext.RequestServices.GetRequiredService<IProductEntitlements>();
        // A BlueID application of the tenant holds no personal licence: its app roles are what BlueID granted (step B6).
        var application = user.HasClaim(AppTokenAuthenticationHandler.KindClaim, BlueIdSetup.ApplicationKind);
        if (me.UserId is not { } uid || (!application && !await entitlements.HasAsync(Products.Sites, uid, context.HttpContext.RequestAborted)))
            throw new NotFoundException("Không tìm thấy trang.");
        await next();
    }
}

public static class PublicApiCors
{
    /// <summary>Web parts run in a sandboxed iframe (origin "null") and integrations anywhere: tokens travel in a header, never in cookies.</summary>
    public const string Policy = "bluesite-public";
}

[ApiController]
[Produces("application/json")]
[Microsoft.AspNetCore.Authorization.Authorize(AuthenticationSchemes = "Bearer," + AppTokenAuthenticationHandler.SchemeName)]
[Microsoft.AspNetCore.Cors.EnableCors(PublicApiCors.Policy)]
public abstract class PublicApiControllerBase : ControllerBase
{
    private MediatR.ISender? _sender;
    protected MediatR.ISender Mediator => _sender ??= HttpContext.RequestServices.GetRequiredService<MediatR.ISender>();

    /// <summary>A token limited to sites answers 404 for other sites (their existence is not revealed).</summary>
    protected void EnsureSite(Guid siteId)
    {
        var sites = User.TokenSites();
        if (sites.Count > 0 && !sites.Contains(siteId)) throw new NotFoundException("Không tìm thấy.");
    }
}
