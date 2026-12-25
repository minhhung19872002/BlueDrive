using System.Net;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using BlueDrive.Application.Abstractions;
using BlueDrive.Application.Common;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.IdentityModel.Tokens;
using Npgsql;

namespace BlueDrive.Api.Infrastructure;

/// <summary>
/// BlueSite at addresses of its own (<see cref="ISiteAddresses"/>), served by the same API and web app as BlueDrive. The host name says which
/// organisation's sites are asked for; it never gives access by itself: the signed-in person's tenant must be that organisation.
/// </summary>
public static class SiteHosts
{
    private static readonly object Key = new();

    /// <summary>Entry points that must work whoever is signed in, or nobody.</summary>
    private static readonly PathString[] SignIn = ["/api/v1/auth/mode", "/api/v1/auth/signin", "/api/v1/auth/signout", SiteSignIn.SessionPath];
    private static readonly PathString[] Health = ["/health", "/api/health"];
    /// <summary>All the common address answers: it holds no session and no data.</summary>
    private static readonly PathString[] AtRoot = ["/api/v1/auth/mode", "/api/v1/auth/signin", SiteSignIn.StartPath, "/signin-oidc", "/signout-callback-oidc"];
    /// <summary>What other servers and programs call at BlueDrive's address, and only there.</summary>
    private static readonly PathString[] DriveOnly =
    [
        "/signin-oidc", "/signout-callback-oidc", SiteSignIn.StartPath, "/blueid", "/blueadmin", "/dav", "/internal", "/api/office/callback", "/api/v1/wopi/files",
        "/api/v1/auth/desktop", "/api/v1/auth/mobile",
    ];

    /// <summary>The host this request came to.</summary>
    public static SiteHost SiteHost(this HttpContext ctx) => ctx.Items[Key] as SiteHost ?? Application.Abstractions.SiteHost.Drive;

    /// <summary>First of all (before authentication): names the host and refuses what its address does not offer.</summary>
    public static void UseSiteHosts(this IApplicationBuilder app) => app.Use(async (ctx, next) =>
    {
        var addresses = ctx.RequestServices.GetRequiredService<ISiteAddresses>();
        if (addresses.Root is null)
        {
            await next();
            return;
        }
        var host = await addresses.ResolveAsync(ctx.Request.Host.Host, ctx.RequestAborted);
        ctx.Items[Key] = host;
        var offered = Any(ctx, Health) || host.Kind switch
        {
            SiteHostKind.Drive => !Any(ctx, SiteSignIn.StartPath, SiteSignIn.SessionPath),
            SiteHostKind.Root => Any(ctx, AtRoot),
            SiteHostKind.Site => !Any(ctx, DriveOnly),
            // The same answer whether the name was never used or was given up.
            _ => Any(ctx, "/api/v1/auth/mode"),
        };
        if (!offered)
        {
            await RefuseAsync(ctx, 404, "Không tìm thấy trang.");
            return;
        }
        // The addresses are one "site" to the browser, which then sends the cookies of one to a WebSocket opened by a page of another.
        // Everything else needs a header such a page cannot send; a WebSocket has only its Origin.
        if (ctx.Request.Path.StartsWithSegments("/hubs") && Uri.TryCreate(ctx.Request.Headers.Origin.ToString(), UriKind.Absolute, out var origin)
            && !string.Equals(origin.Host, ctx.Request.Host.Host, StringComparison.OrdinalIgnoreCase)
            && (host.Kind != SiteHostKind.Drive || (await addresses.ResolveAsync(origin.Host, ctx.RequestAborted)).Kind != SiteHostKind.Drive))
        {
            await RefuseAsync(ctx, 403, "Bạn không có quyền thực hiện chức năng này.");
            return;
        }
        await next();
    });

    /// <summary>After authorization (which signs in the callers of the public API): the caller must belong to the organisation of the address.</summary>
    public static void UseSiteHostTenant(this IApplicationBuilder app) => app.Use(async (ctx, next) =>
    {
        if (ctx.SiteHost() is { Kind: SiteHostKind.Site, TenantId: { } tenant } && ctx.User.Identity?.IsAuthenticated == true && !Any(ctx, SignIn)
            && Tenancy.FromBlueId(ctx.User.FindFirstValue("tid")) != tenant)
        {
            await RefuseAsync(ctx, 403, "Tài khoản này thuộc một tổ chức khác, không dùng được ở địa chỉ này.", ErrorCodes.WrongTenant);
            return;
        }
        await next();
    });

    /// <summary>
    /// For the proxy that gets certificates on demand (Caddy <c>on_demand_tls ask</c>, docs/huong-dan-cai-dat.md): 200 only for the common
    /// address and names that belong to an organisation. The web server does not pass this path on for public host names.
    /// </summary>
    public static void MapSiteDomainCheck(this IEndpointRouteBuilder app) =>
        app.MapGet("/internal/site-domain", async (string? domain, ISiteAddresses addresses, CancellationToken ct) =>
            domain is { Length: > 0 and < 254 } && (await addresses.ResolveAsync(domain, ct)).Kind is SiteHostKind.Root or SiteHostKind.Site or SiteHostKind.Moved
                ? Results.Ok() : Results.NotFound()).AllowAnonymous();

    internal static Task RefuseAsync(HttpContext ctx, int status, string detail, string? code = null)
    {
        ctx.Response.StatusCode = status;
        var problem = ProblemFactory.Create(status, detail);
        if (code is not null) problem.Extensions["code"] = code;
        return ctx.Response.WriteAsJsonAsync(problem, problem.GetType(), (JsonSerializerOptions?)null, "application/problem+json");
    }

    private static bool Any(HttpContext ctx, params PathString[] paths) => paths.Any(p => ctx.Request.Path.StartsWithSegments(p));
}

/// <summary>
/// Signing in at an organisation's BlueSite address. BlueID knows one callback for all of them, at the common address:
/// <list type="number">
/// <item>the organisation's address gives the browser a random value in a cookie of its own and sends it to the common address with the hash;</item>
/// <item>the common address runs the ordinary BlueID sign-in, checks that the person belongs to the organisation, keeps the finished session
/// (encrypted, for a minute) and sends the browser back with a code;</item>
/// <item>the organisation's address takes the code once, only from the browser holding the cookie, and starts the session: a host-only cookie.</item>
/// </list>
/// The common address never has a session. A link to step 2 or 3 made by someone else signs nobody in: their cookie is not in this browser.
/// </summary>
public static class SiteSignIn
{
    public const string StartPath = "/api/v1/auth/site-signin", SessionPath = "/api/v1/auth/site-session";
    internal const string NonceCookie = "__Host-bd_site_signin";
    /// <summary>Properties of the sign-in at the common address: the organisation's address and the hash of the browser's value.</summary>
    private const string SiteItem = "site", NonceItem = "site_nonce", HomeItem = "site_home", ReturnItem = "site_return";
    private static readonly TimeSpan CodeLifetime = TimeSpan.FromMinutes(1);

    /// <summary>What /api/v1/auth/signin does at a BlueSite address; null: an ordinary sign-in (BlueDrive's address).</summary>
    public static IResult? Start(HttpContext ctx, string returnUrl)
    {
        var host = ctx.SiteHost();
        if (host.Kind != SiteHostKind.Site) return null;
        // Two tabs signing in at once share the value: the second must not undo the first.
        if (ctx.Request.Cookies[NonceCookie] is not { Length: 43 } nonce) nonce = Base64UrlEncoder.Encode(RandomNumberGenerator.GetBytes(32));
        ctx.Response.Cookies.Append(NonceCookie, nonce, new CookieOptions
            { HttpOnly = true, Secure = true, SameSite = SameSiteMode.Lax, Path = "/", MaxAge = TimeSpan.FromMinutes(30), IsEssential = true });
        var query = QueryString.Create(ctx.Request.Query.Where(q => q.Key is "claims" or "twoSteps" or "otherAccount"))
            .Add("site", new Uri(host.Url!).Host).Add("nonce", Hash(nonce)).Add("returnUrl", returnUrl);
        return Results.Redirect(ctx.RequestServices.GetRequiredService<ISiteAddresses>().Root!.GetLeftPart(UriPartial.Authority) + StartPath + query);
    }

    /// <summary>Puts where the sign-in goes afterwards into its properties. false: no such address.</summary>
    public static async Task<bool> PrepareAsync(HttpContext ctx, AuthenticationProperties props, string? site, string? nonce)
    {
        if (site is null)
        {
            // Straight at the common address: whose BlueSite it is shows once the person has signed in.
            props.Items[HomeItem] = "1";
            return true;
        }
        if (nonce is not { Length: 64 }) return false;
        if (await ctx.RequestServices.GetRequiredService<ISiteAddresses>().ResolveAsync(site, ctx.RequestAborted) is not { Kind: SiteHostKind.Site } host) return false;
        props.Items[SiteItem] = host.Url;
        props.Items[NonceItem] = nonce;
        return true;
    }

    /// <summary>The organisation's address the sign-in was for; null at BlueDrive's.</summary>
    public static string? SiteOf(AuthenticationProperties? props) => props is not null && props.Items.TryGetValue(SiteItem, out var url) ? url : null;

    /// <summary>BlueID's sign-in is complete: at the common address no session starts here, the browser goes on.</summary>
    public static async Task TicketReceivedAsync(TicketReceivedContext ctx)
    {
        var http = ctx.HttpContext;
        var props = ctx.Properties!;
        var back = ctx.ReturnUri is { Length: > 0 } uri ? uri : "/";
        var addresses = http.RequestServices.GetRequiredService<ISiteAddresses>();
        var tenant = Tenancy.FromBlueId(ctx.Principal!.FindFirstValue("tid"))!.Value;
        if (props.Items.ContainsKey(HomeItem))
        {
            ctx.HandleResponse();
            // On to the organisation's own address, which signs in for itself (BlueID already knows the person: nothing is asked again).
            await ContinueAsync(http, await addresses.UrlAsync(tenant, http.RequestAborted) is { } home ? home + back : "/login?error=no_site_address");
            return;
        }
        if (SiteOf(props) is not { } site) return;
        ctx.HandleResponse();
        if (await addresses.ResolveAsync(new Uri(site).Host, http.RequestAborted) is not { Kind: SiteHostKind.Site } host || host.TenantId != tenant)
        {
            await ContinueAsync(http, FailedPage(site, ErrorCodes.WrongTenant, back));
            return;
        }
        var nonce = props.Items[NonceItem]!;
        props.Items.Remove(SiteItem);
        props.Items.Remove(NonceItem);
        props.Items[ReturnItem] = back;
        var code = Base64UrlEncoder.Encode(RandomNumberGenerator.GetBytes(32));
        var now = http.RequestServices.GetRequiredService<TimeProvider>().GetUtcNow().UtcDateTime;
        await using var cmd = http.RequestServices.GetRequiredService<NpgsqlDataSource>().CreateCommand("""
            WITH old AS (DELETE FROM site_sign_in_codes WHERE expires_at < @now)
            INSERT INTO site_sign_in_codes (code_hash, nonce_hash, tenant_id, payload, expires_at) VALUES (@code, @nonce, @tenant, @payload, @expires)
            """);
        cmd.Parameters.AddWithValue("now", now);
        cmd.Parameters.AddWithValue("code", Hash(code));
        cmd.Parameters.AddWithValue("nonce", nonce);
        cmd.Parameters.AddWithValue("tenant", tenant);
        cmd.Parameters.AddWithValue("payload", Protector(http).Protect(TicketSerializer.Default.Serialize(new AuthenticationTicket(ctx.Principal!, props, BlueIdSetup.CookieScheme))));
        cmd.Parameters.AddWithValue("expires", now + CodeLifetime);
        await cmd.ExecuteNonQueryAsync(http.RequestAborted);
        await ContinueAsync(http, $"{host.Url}{SessionPath}?code={code}");
    }

    /// <summary>Step 3, at the organisation's address.</summary>
    public static async Task<IResult> CompleteAsync(HttpContext ctx, string? code)
    {
        ctx.Response.Headers.CacheControl = "no-store";
        var host = ctx.SiteHost();
        var nonce = ctx.Request.Cookies[NonceCookie];
        AuthenticationTicket? ticket = null;
        if (code is { Length: 43 } && nonce is { Length: 43 })
        {
            // The browser's value is part of the lookup: a code shown to another browser is refused without being used up.
            await using var cmd = ctx.RequestServices.GetRequiredService<NpgsqlDataSource>().CreateCommand("""
                DELETE FROM site_sign_in_codes WHERE code_hash = @code AND nonce_hash = @nonce AND tenant_id = @tenant AND expires_at >= @now RETURNING payload
                """);
            cmd.Parameters.AddWithValue("code", Hash(code));
            cmd.Parameters.AddWithValue("nonce", Hash(nonce));
            cmd.Parameters.AddWithValue("tenant", host.TenantId!.Value);
            cmd.Parameters.AddWithValue("now", ctx.RequestServices.GetRequiredService<TimeProvider>().GetUtcNow().UtcDateTime);
            if (await cmd.ExecuteScalarAsync(ctx.RequestAborted) is byte[] payload) ticket = TicketSerializer.Default.Deserialize(Protector(ctx).Unprotect(payload));
        }
        if (ticket is null) return Results.Redirect(FailedPage("", "signin_failed", "/"));
        // The browser's value stays until it expires: another tab may be on its way back with a code of its own.
        var back = ticket.Properties.Items.TryGetValue(ReturnItem, out var path) ? path : null;
        ticket.Properties.Items.Remove(ReturnItem);
        await ctx.SignInAsync(BlueIdSetup.CookieScheme, ticket.Principal, ticket.Properties);
        return Results.Redirect(BlueIdSetup.LocalUrl(back));
    }

    /// <summary>The page that says why a sign-in failed, at the address it was for (<paramref name="site"/> "" or null: this one).</summary>
    public static string FailedPage(string? site, string code, string? returnUrl) =>
        $"{site}/login?error={code}&returnUrl={Uri.EscapeDataString(BlueIdSetup.LocalUrl(returnUrl))}";

    /// <summary>
    /// Sends the browser on. BlueID's callback is a form post, and a browser applies the posting page's form-action policy to redirects that
    /// follow it: to another address the way on is a page of our own instead of a redirect.
    /// </summary>
    public static Task ContinueAsync(HttpContext ctx, string url)
    {
        if (url.StartsWith('/'))
        {
            ctx.Response.Redirect(url);
            return Task.CompletedTask;
        }
        var href = WebUtility.HtmlEncode(url);
        ctx.Response.Headers.CacheControl = "no-store";
        ctx.Response.Headers["Content-Security-Policy"] = "default-src 'none'; frame-ancestors 'none'; base-uri 'none'";
        ctx.Response.ContentType = "text/html; charset=utf-8";
        return ctx.Response.WriteAsync($"<!doctype html><html lang=\"en\"><head><meta charset=\"utf-8\"><meta name=\"viewport\" content=\"width=device-width\"><title>BlueSite</title>"
            + $"<meta http-equiv=\"refresh\" content=\"0;url={href}\"></head><body><a href=\"{href}\">Continue to BlueSite</a></body></html>");
    }

    private static string Hash(string value) => Convert.ToHexStringLower(SHA256.HashData(Encoding.ASCII.GetBytes(value)));

    private static IDataProtector Protector(HttpContext ctx) => ctx.RequestServices.GetRequiredService<IDataProtectionProvider>().CreateProtector("BlueSite.SignIn.v1");
}
