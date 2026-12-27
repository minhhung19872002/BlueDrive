using BlueDrive.Application.Common;
using System.Net;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text.Json;
using BlueDrive.Application.Abstractions;
using BlueDrive.Application.Features.Identity;
using BlueID.AspNetCore;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authentication.OpenIdConnect;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Protocols.OpenIdConnect;
using Microsoft.IdentityModel.Tokens;

namespace BlueDrive.Api.Infrastructure;

/// <summary>Sign-in through BlueID (docs/chuyen-sang-blueid.md, step B1). Configuration section "BlueId"; switched on by Identity:Mode = blueid.</summary>
public sealed class BlueIdSettings
{
    /// <summary>How long a web session (cookie) nobody uses stays valid. Revocations are kept longer (<see cref="PgBlueIdRevocations.Retention"/>).</summary>
    public static readonly TimeSpan WebSessionLifetime = TimeSpan.FromDays(14);
    /// <summary>Issuer exactly as discovery gives it (trailing "/"), e.g. https://id.blue.test:54443/.</summary>
    public string Issuer { get; set; } = "";
    /// <summary>The BlueDrive resource identifier (aud of its access tokens), e.g. https://api.drive.blue.test.</summary>
    public string Resource { get; set; } = "";
    public string ClientId { get; set; } = "bluedrive";
    /// <summary>PEM file of the client's private key (private_key_jwt); the private key never leaves BlueDrive.</summary>
    public string KeyFile { get; set; } = "";
    public string KeyId { get; set; } = "bluedrive-1";
    /// <summary>Step B1–B7: the only BlueID tenant (claim tid) this installation serves; tokens of another tenant are refused.</summary>
    public string TenantId { get; set; } = "";
    /// <summary>Dev only: a root CA trusted for BlueID's certificate (Caddy's internal CA, BlueID docs/12 section 3).</summary>
    public string? CaFile { get; set; }
    /// <summary>Dev only: "id.blue.test=127.0.0.1" — test domains without editing the hosts file.</summary>
    public string? DevHosts { get; set; }
    /// <summary>Bearer token BlueID sends with pushed events, when the resource is configured with one.</summary>
    public string? EventBearerToken { get; set; }
    /// <summary>Also fetch events BlueID could not deliver (contract 7.4: 10 days back), next to receiving them.</summary>
    public bool PollEvents { get; set; }
    /// <summary>Step B3: minutes between two directory delta rounds (0 = only at start-up and when an event asks for one).</summary>
    public int DirectorySyncMinutes { get; set; } = 15;
    /// <summary>Step B4: the public client of BlueDrive Desktop at BlueID (product clients file, <c>"type": "public"</c>).</summary>
    public string DesktopClientId { get; set; } = "bluedrive-desktop";
    /// <summary>Step B5: the public client of the BlueDrive mobile app at BlueID and its registered redirect (custom scheme, docs/12 4).</summary>
    public string MobileClientId { get; set; } = "bluedrive-mobile";
    public string MobileRedirectUri { get; set; } = "vn.bluestar.bluedrive:/oauth";

    /// <summary>
    /// BlueAdmin's resource identifier (BID_RESOURCE_ADMIN) and address: the organisation's custom app tiles are read there with a
    /// <c>launcher.read</c> token (BlueAdmin contract 2.5, BlueID contract 1.38 section 3.5). Either empty: no tiles.
    /// </summary>
    public string? AdminResource { get; set; }
    public string? AdminUrl { get; set; }

    public static readonly string[] Scopes = ["openid", "profile", "email", "offline_access", "drive.read", "drive.write"];
}

public static class BlueIdSetup
{
    public const string PolicyScheme = "BlueDrive", CookieScheme = "BlueDriveSession", OidcScheme = "BlueIdOidc";
    /// <summary>Header every cookie-authenticated write must carry (a cross-site form or image cannot send it).</summary>
    public const string CsrfHeader = "X-BlueDrive-Csrf";

    public static void AddBlueDriveBlueId(this IServiceCollection services, IConfiguration config)
    {
        var settings = config.GetSection("BlueId").Get<BlueIdSettings>() ?? new BlueIdSettings();
        if (string.IsNullOrEmpty(settings.Issuer) || string.IsNullOrEmpty(settings.Resource) || string.IsNullOrEmpty(settings.TenantId))
            throw new InvalidOperationException("BlueDrive đăng nhập qua BlueID: cần BlueId:Issuer, BlueId:Resource và BlueId:TenantId.");
        var pem = File.Exists(settings.KeyFile) ? File.ReadAllText(settings.KeyFile)
            : throw new InvalidOperationException($"Không đọc được khoá của ứng dụng BlueID (BlueId:KeyFile = '{settings.KeyFile}').");
        var key = RSA.Create();
        key.ImportFromPem(pem);
        services.AddSingleton(settings);
        services.AddSingleton(new BlueIdClientKey(key, settings.KeyId));
        services.AddSingleton(new BlueIdBackchannel(CreateHandler(settings)));

        // Revocations and handled events shared by every API node, on PostgreSQL (registered before AddBlueId, which only adds its
        // in-memory ones when none is there). Then what BlueDrive does with each event (docs/chuyen-sang-blueid.md 3.4).
        services.AddSingleton<IBlueIdRevocations, PgBlueIdRevocations>();
        services.AddSingleton<IBlueIdEventStore, PgBlueIdEventStore>();
        services.AddScoped<IBlueIdEventHandler, BlueDriveEventHandler>();
        services.AddScoped<BlueIdLegalHolds>();
        services.AddScoped<BlueAdmin.LauncherTiles>();
        services.AddScoped<BlueAdmin.OrgMessages>();
        services.AddHttpClient(BlueAdmin.LauncherTiles.ClientName, c => c.Timeout = TimeSpan.FromSeconds(5));
        services.AddScoped<IBlueIdTenantStatusProvider, BlueDriveTenantStatus>();
        services.AddSingleton<HubConnections>();
        services.AddOptions<Microsoft.AspNetCore.SignalR.HubOptions>().Configure<HubConnections>((o, hubs) => Microsoft.AspNetCore.SignalR.HubOptionsExtensions.AddFilter(o, hubs));
        services.AddHostedService<HubRevocationSweeper>();
        services.AddSingleton<BlueIdDirectorySync>();
        services.AddHostedService(sp => sp.GetRequiredService<BlueIdDirectorySync>());
        services.AddScoped<BlueIdDirectoryEvents>();
        services.AddScoped<BlueIdGroupOwners>();

        services.AddBlueId(o =>
        {
            o.Issuer = settings.Issuer;
            o.Resource = settings.Resource;
            o.ClientId = settings.ClientId;
            o.PrivateKeyPem = pem;
            o.KeyId = settings.KeyId;
            // docker-compose passes an unset variable as "": that is no bearer, not one BlueID would have to send.
            o.EventBearerToken = string.IsNullOrWhiteSpace(settings.EventBearerToken) ? null : settings.EventBearerToken;
            o.PollEvents = settings.PollEvents;
        });
        services.AddOptions<BlueIdOptions>().Configure<BlueIdBackchannel>((o, h) => o.BackchannelHandler = h.Handler);
        services.AddScoped<IProductEntitlements, LicenseEntitlements>();

        services.AddAuthentication(o =>
            {
                o.DefaultScheme = PolicyScheme;
                o.DefaultChallengeScheme = PolicyScheme;
            })
            // Desktop, mobile and SignalR from them send a BlueID access token; the web sends the BFF cookie.
            .AddPolicyScheme(PolicyScheme, null, o => o.ForwardDefaultSelector = ctx =>
                ctx.Request.Headers.Authorization.ToString().StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase) ? BlueIdDefaults.Scheme : CookieScheme)
            // The BlueSite public API names the scheme "Bearer" (the built-in JWT): with BlueID it is BlueID's access tokens. Same handler,
            // same cached result in the request, so claims the gate added stay.
            .AddPolicyScheme("Bearer", null, o => o.ForwardDefault = BlueIdDefaults.Scheme)
            .AddCookie(CookieScheme, o =>
            {
                o.Cookie.Name = "__Host-bd_session";
                o.Cookie.HttpOnly = true;
                o.Cookie.SecurePolicy = CookieSecurePolicy.Always;
                o.Cookie.SameSite = SameSiteMode.Lax;
                o.Cookie.Path = "/";
                o.ExpireTimeSpan = BlueIdSettings.WebSessionLifetime;
                o.SlidingExpiration = true;
                // The API answers 401/403 itself; the web goes to /api/v1/auth/signin.
                o.Events.OnRedirectToLogin = ctx => Problem(ctx.HttpContext, 401, "Phiên đăng nhập không hợp lệ hoặc đã hết hạn. Vui lòng đăng nhập lại.");
                o.Events.OnRedirectToAccessDenied = ctx => Problem(ctx.HttpContext, 403, "Bạn không có quyền thực hiện chức năng này.");
                o.Events.OnValidatePrincipal = async ctx =>
                {
                    // Revoked by a BlueID event (user disabled, sessions revoked, tenant suspended…): the local session ends with it.
                    var revocations = ctx.HttpContext.RequestServices.GetRequiredService<IBlueIdRevocations>();
                    if (ctx.Principal is not { } p || Tenancy.FromBlueId(p.FindFirstValue("tid")) is null || await revocations.CheckAsync(p, ctx.HttpContext.RequestAborted) is not null)
                    {
                        ctx.RejectPrincipal();
                        await ctx.HttpContext.SignOutAsync(CookieScheme);
                    }
                };
            })
            .AddOpenIdConnect(OidcScheme, o =>
            {
                o.Authority = settings.Issuer;
                o.ClientId = settings.ClientId;
                o.ResponseType = OpenIdConnectResponseType.Code;
                o.UsePkce = true;
                o.MapInboundClaims = false;
                o.SaveTokens = true;
                o.GetClaimsFromUserInfoEndpoint = false;
                o.SignInScheme = CookieScheme;
                o.CallbackPath = "/signin-oidc";
                o.SignedOutCallbackPath = "/signout-callback-oidc";
                o.Scope.Clear();
                foreach (var s in BlueIdSettings.Scopes) o.Scope.Add(s);
                o.TokenValidationParameters.NameClaimType = "name";
                // A user-level revocation applies to sign-ins at or before the event (contract 7.5): keep iat.
                o.ClaimActions.Remove("iat");
                // How the person signed in (contract 5.3.1): the Personal Vault asks for two steps.
                o.ClaimActions.Remove("acr");
                o.Events.OnRedirectToIdentityProvider = ctx =>
                {
                    ctx.ProtocolMessage.SetParameter("resource", settings.Resource);
                    ctx.ProtocolMessage.SetParameter("claims", ClaimsRequest(ctx.Properties.Items.TryGetValue("claims", out var c) ? c : null));
                    if (ctx.Properties.Items.ContainsKey(TwoSteps))
                    {
                        // Sign in again now, with two steps (contract 4.2, 5.3.1): a new session at BlueID.
                        ctx.ProtocolMessage.SetParameter("acr_values", "urn:blueid:acr:mfa");
                        ctx.ProtocolMessage.SetParameter("max_age", "0");
                    }
                    // Another account, chosen on BlueID's own page, then back here (contract 1.15).
                    if (ctx.Properties.Items.ContainsKey(OtherAccount)) ctx.ProtocolMessage.Prompt = "select_account";
                    return Task.CompletedTask;
                };
                o.Events.OnPushAuthorization = async ctx =>
                {
                    var issuer = (await ctx.Options.ConfigurationManager!.GetConfigurationAsync(ctx.HttpContext.RequestAborted)).Issuer;
                    ctx.ProtocolMessage.ClientSecret = null;
                    ctx.ProtocolMessage.ClientAssertionType = "urn:ietf:params:oauth:client-assertion-type:jwt-bearer";
                    ctx.ProtocolMessage.ClientAssertion = ctx.HttpContext.RequestServices.GetRequiredService<BlueIdClientKey>().Assertion(settings.ClientId, issuer);
                    ctx.HandleClientAuthentication();
                };
                o.Events.OnAuthorizationCodeReceived = async ctx =>
                {
                    var issuer = (await ctx.Options.ConfigurationManager!.GetConfigurationAsync(ctx.HttpContext.RequestAborted)).Issuer;
                    ctx.TokenEndpointRequest!.ClientSecret = null;
                    ctx.TokenEndpointRequest.ClientAssertionType = "urn:ietf:params:oauth:client-assertion-type:jwt-bearer";
                    ctx.TokenEndpointRequest.ClientAssertion = ctx.HttpContext.RequestServices.GetRequiredService<BlueIdClientKey>().Assertion(settings.ClientId, issuer);
                    ctx.TokenEndpointRequest.SetParameter("resource", settings.Resource);
                };
                o.Events.OnTokenValidated = async ctx =>
                {
                    var identity = (ClaimsIdentity)ctx.Principal!.Identity!;
                    // Licences and app roles are in the access token of the resource, not in the ID token (contract 5.3). The token came
                    // straight from BlueID's token endpoint over TLS in this exchange.
                    if (ctx.TokenEndpointResponse?.AccessToken is { Length: > 0 } at)
                    {
                        var jwt = new JsonWebToken(at);
                        foreach (var name in new[] { "lic", "roles", "bid_admin_roles" })
                            foreach (var v in StringList(jwt, name))
                                if (!identity.HasClaim(name, v)) identity.AddClaim(new Claim(name, v));
                    }
                    var who = Identity(ctx.Principal);
                    if (who is null || Tenancy.FromBlueId(who.TenantId) is not { } tenant)
                    {
                        ctx.Fail(new SignInRefusedException("no_organization", ctx.Properties));
                        return;
                    }
                    if (!who.MayUseProduct) { ctx.Fail(new SignInRefusedException(ErrorCodes.NotLicensed, ctx.Properties)); return; }
                    // Every tenant with a BlueDrive licence is served (step B8c). The sign-in is not the request's user yet: its tenant is set
                    // for this scope before the tenant is provisioned and the person copied.
                    var services = ctx.HttpContext.RequestServices;
                    services.GetRequiredService<ITenantSwitch>().Use(tenant);
                    await services.GetRequiredService<ITenantStore>().EnsureAsync(tenant, null, ctx.HttpContext.RequestAborted);
                    // A tenant met now: its people, groups and units (and demo data) come with a directory round now, not in 15 minutes.
                    if (await services.GetRequiredService<BlueDrive.Infrastructure.MultiTenancy.TenantProvisioner>().EnsureAsync(ctx.HttpContext.RequestAborted))
                        services.GetRequiredService<BlueIdDirectorySync>().RequestRun();
                    await services.GetRequiredService<BlueIdUsers>().SyncAsync(who, ctx.HttpContext.RequestAborted);
                };
                o.Events.OnRemoteFailure = ctx =>
                {
                    ctx.HandleResponse();
                    // The person gave up signing in again: they are still signed in, back to where they came from.
                    if (ctx.Properties is { RedirectUri: { Length: > 0 } back } again && again.Items.ContainsKey(TwoSteps))
                    {
                        return SiteSignIn.ContinueAsync(ctx.HttpContext, SiteSignIn.SiteOf(again) + back.Split('?')[0]);
                    }
                    // A code, not a text: the page shows its own words for it, and does not start the sign-in again by itself.
                    var refused = ctx.Failure as SignInRefusedException;
                    var props = refused?.Properties ?? ctx.Properties;
                    return SiteSignIn.ContinueAsync(ctx.HttpContext, SiteSignIn.FailedPage(SiteSignIn.SiteOf(props), refused?.Code ?? "signin_failed", props?.RedirectUri));
                };
                o.Events.OnTicketReceived = SiteSignIn.TicketReceivedAsync;
                o.Events.OnRedirectToIdentityProviderForSignOut = ctx =>
                {
                    // BlueID knows one address to come back to for every organisation's BlueSite.
                    if (ctx.HttpContext.SiteHost().Kind == SiteHostKind.Site)
                        ctx.ProtocolMessage.PostLogoutRedirectUri =
                            ctx.HttpContext.RequestServices.GetRequiredService<ISiteAddresses>().Root!.GetLeftPart(UriPartial.Authority) + ctx.Options.SignedOutCallbackPath;
                    return Task.CompletedTask;
                };
            });
        services.AddOptions<OpenIdConnectOptions>(OidcScheme).Configure<BlueIdBackchannel>((o, h) => o.BackchannelHttpHandler = h.Handler);
    }

    /// <summary>After UseAuthentication: one tenant, a licence, the local copy of the person, CSRF for cookie writes; SignalR bearer from the query.</summary>
    public static void UseBlueIdGate(this IApplicationBuilder app)
    {
        app.Use(async (ctx, next) =>
        {
            // The BlueAdmin administration contract has its own tokens, rules and answers.
            if (BlueAdmin.BlueAdminContract.Applies(ctx))
            {
                await BlueAdmin.BlueAdminGate.HandleAsync(ctx, next);
                return;
            }
            var user = ctx.User;
            if (user.Identity?.IsAuthenticated != true)
            {
                await next();
                return;
            }
            var settings = ctx.RequestServices.GetRequiredService<BlueIdSettings>();
            if (user.FindFirstValue("idtyp") == "app")
            {
                await ApplicationAsync(ctx, user, settings, next);
                return;
            }
            // A token BlueAdmin got to administer BlueDrive (scope drive.admin) is for /blueadmin/v1 only, not for the person's files.
            if (BlueAdmin.BlueAdminGate.IsAdminToken(user))
            {
                await Problem(ctx, 403, "Thẻ quản trị BlueAdmin chỉ dùng cho /blueadmin/v1.");
                return;
            }
            var who = Identity(user);
            // Every tenant with a BlueDrive licence is served (step B8c); its data is its own (step B7).
            if (who is null || Tenancy.FromBlueId(who.TenantId) is null)
            {
                await Problem(ctx, 401, "Tài khoản không thuộc tổ chức nào.");
                return;
            }
            if (!who.MayUseProduct)
            {
                await Problem(ctx, 403, "Tài khoản chưa được cấp giấy phép BlueDrive / BlueSite.", ErrorCodes.NotLicensed);
                return;
            }
            // Another product acting for the person (BlueID contract 9, Token Exchange: act.client_id): what BlueID's exchange rule granted
            // decides — drive.write to change anything, drive.read or drive.write to read. The person's own tokens are not limited here.
            if (ActingClient(user) is not null)
            {
                var scopes = user.FindAll("scp").Concat(user.FindAll("scope")).SelectMany(c => c.Value.Split(' ', StringSplitOptions.RemoveEmptyEntries)).ToHashSet(StringComparer.Ordinal);
                var reads = HttpMethods.IsGet(ctx.Request.Method) || HttpMethods.IsHead(ctx.Request.Method) || HttpMethods.IsOptions(ctx.Request.Method);
                if (!scopes.Contains("drive.write") && !(reads && scopes.Contains("drive.read")))
                {
                    await Problem(ctx, 403, reads ? "Thẻ của ứng dụng gọi thay người dùng thiếu phạm vi drive.read." : "Thẻ của ứng dụng gọi thay người dùng thiếu phạm vi drive.write.",
                        ErrorCodes.InsufficientScope);
                    return;
                }
            }
            // A tenant is created the first time it is met (docs/chuyen-sang-blueid.md 3.7, lazy provisioning).
            await ctx.RequestServices.GetRequiredService<ITenantStore>().EnsureAsync(Tenancy.FromBlueId(who.TenantId)!.Value, null, ctx.RequestAborted);
            // Its reference data (system roles…) before anything maps BlueID's roles onto them (step B8b).
            if (await ctx.RequestServices.GetRequiredService<BlueDrive.Infrastructure.MultiTenancy.TenantProvisioner>().EnsureAsync(ctx.RequestAborted))
                ctx.RequestServices.GetRequiredService<BlueIdDirectorySync>().RequestRun();
            var viaCookie = !ctx.Request.Headers.Authorization.ToString().StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase);
            if (viaCookie && !HttpMethods.IsGet(ctx.Request.Method) && !HttpMethods.IsHead(ctx.Request.Method) && !HttpMethods.IsOptions(ctx.Request.Method)
                && !ctx.Request.Headers.ContainsKey(CsrfHeader))
            {
                await Problem(ctx, 403, "Yêu cầu thiếu dấu chống giả mạo (CSRF).");
                return;
            }
            if (!viaCookie)
            {
                await ctx.RequestServices.GetRequiredService<BlueIdUsers>().SyncAsync(who, ctx.RequestAborted);
                if (!await DeviceAsync(ctx, user, who.Sub)) return;
            }
            await next();
        });
    }

    /// <summary>The kind claim of a BlueID application on the public API (beside the "bsa"/"bsw" BlueSite tokens).</summary>
    public const string ApplicationKind = "blueid_app";

    /// <summary>
    /// Step B6: an application of the tenant (client credentials, <c>idtyp = app</c>) reaches only the BlueSite public API, acting as its
    /// application principal; its app roles become the public API scopes, and every site carries the roles' system ACL entries.
    /// </summary>
    private static async Task ApplicationAsync(HttpContext ctx, ClaimsPrincipal user, BlueIdSettings settings, Func<Task> next)
    {
        if (!BlueIdIds.TryParse(user.FindFirstValue("sub"), out var sub) || Tenancy.FromBlueId(user.FindFirstValue("tid")) is not { } tenant)
        {
            await Problem(ctx, 401, "Ứng dụng không thuộc tổ chức nào.");
            return;
        }
        if (!ctx.Request.Path.StartsWithSegments("/api/v1/public"))
        {
            await Problem(ctx, 403, "Thẻ ứng dụng chỉ dùng cho API công khai BlueSite.");
            return;
        }
        var app = new BlueIdApp(sub, user.FindFirstValue("tid")!, user.FindFirstValue("client_id") ?? user.FindFirstValue("azp") ?? sub.ToString(), Values(user, "roles"));
        if (!app.Reads)
        {
            await Problem(ctx, 403, "Ứng dụng chưa được gán vai trò Site.Read.All, Site.ReadWrite.All hoặc Lists.ReadWrite.All ở BlueID.");
            return;
        }
        await ctx.RequestServices.GetRequiredService<ITenantStore>().EnsureAsync(tenant, null, ctx.RequestAborted);
        await ctx.RequestServices.GetRequiredService<BlueDrive.Infrastructure.MultiTenancy.TenantProvisioner>().EnsureAsync(ctx.RequestAborted);
        var apps = ctx.RequestServices.GetRequiredService<BlueIdApps>();
        await apps.SyncAsync(app, ctx.RequestAborted);
        await apps.EnsureSiteAccessAsync(ctx.RequestAborted);
        var identity = (ClaimsIdentity)user.Identity!;
        identity.AddClaim(new Claim(AppTokenAuthenticationHandler.KindClaim, ApplicationKind));
        foreach (var scope in app.Scopes) identity.AddClaim(new Claim(AppTokenAuthenticationHandler.ScopeClaim, scope));
        await next();
    }

    /// <summary>The device header of BlueDrive Desktop (B4): which enrolled installation of the person makes the call.</summary>
    public const string DeviceHeader = "X-BlueDrive-Device";

    /// <summary>
    /// A call naming a device (header, or <c>?device=</c> on the hubs) must name an active device of the token's person; it then carries the
    /// claim <c>did</c> as the former device sessions did. A revoked or wiped device gets 403 with <c>X-BlueDrive-Device-Status: revoked</c>
    /// (the desktop stops syncing). The device state is cached 10 seconds.
    /// </summary>
    private static async Task<bool> DeviceAsync(HttpContext ctx, ClaimsPrincipal user, Guid sub)
    {
        var raw = ctx.Request.Headers[DeviceHeader].ToString();
        if (raw.Length == 0 && ctx.Request.Path.StartsWithSegments("/hubs")) raw = ctx.Request.Query["device"].ToString();
        if (raw.Length == 0) return true;
        if (!Guid.TryParse(raw, out var deviceId))
        {
            await Problem(ctx, 400, "Mã thiết bị không hợp lệ.");
            return false;
        }
        var cache = ctx.RequestServices.GetRequiredService<Microsoft.Extensions.Caching.Memory.IMemoryCache>();
        var state = await cache.GetOrCreateAsync(("bd-device", deviceId), async e =>
        {
            e.AbsoluteExpirationRelativeToNow = TimeSpan.FromSeconds(10);
            var db = ctx.RequestServices.GetRequiredService<IAppDbContext>();
            return await Microsoft.EntityFrameworkCore.EntityFrameworkQueryableExtensions.FirstOrDefaultAsync(
                db.Devices.Where(d => d.Id == deviceId).Select(d => new DeviceState(d.UserId, d.Status)), ctx.RequestAborted);
        });
        // A device with a remote wipe pending still reads its signed command and reports it done — nothing else (found in step B9a).
        var wipeCall = ctx.Request.Path.StartsWithSegments("/api/v1/sync/devices/current");
        var usable = state is { } d && d.UserId == sub
            && (d.Status == Domain.Enums.DeviceStatus.Active || (d.Status == Domain.Enums.DeviceStatus.WipePending && wipeCall));
        if (!usable)
        {
            ctx.Response.Headers["X-BlueDrive-Device-Status"] = "revoked";
            await Problem(ctx, 403, "Thiết bị này đã bị thu hồi quyền truy cập. Vui lòng đăng nhập lại.");
            return false;
        }
        ((ClaimsIdentity)user.Identity!).AddClaim(new Claim("did", deviceId.ToString()));
        return true;
    }

    private sealed record DeviceState(Guid UserId, Domain.Enums.DeviceStatus Status);

    /// <summary>SignalR clients with a bearer token (desktop, mobile) put it in ?access_token= (WebSockets cannot send headers).</summary>
    public static void UseHubQueryToken(this IApplicationBuilder app) => app.Use((ctx, next) =>
    {
        if (ctx.Request.Path.StartsWithSegments("/hubs") && ctx.Request.Query["access_token"].ToString() is { Length: > 0 } token
            && string.IsNullOrEmpty(ctx.Request.Headers.Authorization))
            ctx.Request.Headers.Authorization = "Bearer " + token;
        return next(ctx);
    });

    /// <summary>The BFF entry points of the web: sign in (optionally with the claims an API asked for, contract 7.6) and sign out.</summary>
    public static void MapBlueIdBff(this IEndpointRouteBuilder app)
    {
        app.MapGet("/api/v1/auth/signin", (HttpContext http, string? returnUrl, string? claims, bool? twoSteps, bool? otherAccount) =>
            SiteSignIn.Start(http, LocalUrl(returnUrl)) is { } site ? Task.FromResult(site) : SignInAsync(http, returnUrl, claims, twoSteps, otherAccount, null, null)).AllowAnonymous();
        // BlueSite's own addresses: the sign-in at the common address, and the way back (SiteSignIn).
        app.MapGet(SiteSignIn.StartPath, (HttpContext http, string site, string nonce, string? returnUrl, string? claims, bool? twoSteps, bool? otherAccount) =>
            SignInAsync(http, returnUrl, claims, twoSteps, otherAccount, site, nonce)).AllowAnonymous();
        app.MapGet(SiteSignIn.SessionPath, SiteSignIn.CompleteAsync).AllowAnonymous();
        static async Task<IResult> SignInAsync(HttpContext http, string? returnUrl, string? claims, bool? twoSteps, bool? otherAccount, string? site, string? nonce)
        {
            var props = new AuthenticationProperties { RedirectUri = LocalUrl(returnUrl) };
            if (http.SiteHost().Kind == SiteHostKind.Root && !await SiteSignIn.PrepareAsync(http, props, site, nonce))
                return Results.Problem(statusCode: 404, detail: "Không tìm thấy trang.");
            if (twoSteps == true) props.Items[TwoSteps] = "1";
            if (otherAccount == true) props.Items[OtherAccount] = "1";
            if (claims is { Length: > 0 and < 2048 }) props.Items["claims"] = claims;
            return Results.Challenge(props, [OidcScheme]);
        }
        // An organisation's BlueSite comes back from BlueID by way of the common address: a full address then.
        app.MapGet("/api/v1/auth/signout", (HttpContext http) =>
            Results.SignOut(new AuthenticationProperties { RedirectUri = http.SiteHost() is { Kind: SiteHostKind.Site, Url: { } url } ? url + "/" : "/" }, [CookieScheme, OidcScheme]))
            .AllowAnonymous();

        // BlueDrive Desktop learns where to sign in from the server it is pointed at (public client, contract 1.19 section 3.1).
        app.MapGet("/api/v1/auth/desktop", (BlueIdSettings s) => Results.Ok(new
        {
            issuer = s.Issuer, clientId = s.DesktopClientId, resource = s.Resource, scopes = string.Join(' ', BlueIdSettings.Scopes),
            redirectPath = "/oauth/callback",
        })).AllowAnonymous();

        // The mobile app signs in at BlueID itself (expo-auth-session, code + PKCE) as its public client (contract 1.19 3.1, step B5).
        app.MapGet("/api/v1/auth/mobile", (BlueIdSettings s) => Results.Ok(new
        {
            issuer = s.Issuer, clientId = s.MobileClientId, resource = s.Resource, scopes = string.Join(' ', BlueIdSettings.Scopes),
            redirectUri = s.MobileRedirectUri,
        })).AllowAnonymous();

        // The desktop always opens the server's sign-in page; with BlueID it lands here and goes on to BlueID's authorization endpoint as
        // the public client of the desktop (contract 1.19 3.1): the code comes back to the desktop's loopback address, not to this server.
        app.MapGet("/api/v1/auth/desktop/authorize", async (HttpContext http, BlueIdSettings s, Microsoft.Extensions.Options.IOptionsMonitor<OpenIdConnectOptions> oidc,
            [FromQuery(Name = "redirect_uri")] string? redirectUri, [FromQuery(Name = "code_challenge")] string? challenge,
            [FromQuery(Name = "code_challenge_method")] string? method, string? state, string? claims, bool? twoSteps) =>
        {
            if (redirectUri is null || !DesktopRedirect(redirectUri) || method != "S256" || challenge is not { Length: >= 43 and <= 128 })
                return Results.Problem(statusCode: 400, detail: "Yêu cầu đăng nhập của BlueDrive Desktop không hợp lệ.");
            var meta = await oidc.Get(OidcScheme).ConfigurationManager!.GetConfigurationAsync(http.RequestAborted);
            var url = $"{meta.AuthorizationEndpoint}?response_type=code&client_id={Uri.EscapeDataString(s.DesktopClientId)}&redirect_uri={Uri.EscapeDataString(redirectUri)}" +
                $"&scope={Uri.EscapeDataString(string.Join(' ', BlueIdSettings.Scopes))}&resource={Uri.EscapeDataString(s.Resource)}" +
                $"&code_challenge={Uri.EscapeDataString(challenge)}&code_challenge_method=S256&claims={Uri.EscapeDataString(ClaimsRequest(claims is { Length: < 2048 } ? claims : null))}" +
                (state is { Length: > 0 and < 512 } ? $"&state={Uri.EscapeDataString(state)}" : "") +
                // The Personal Vault: sign in again now, with two steps, as on the web.
                (twoSteps == true ? "&acr_values=urn%3Ablueid%3Aacr%3Amfa&max_age=0" : "");
            return Results.Redirect(url);
        }).AllowAnonymous();

        // BlueID's calls (contract 6, 7.3, 7.7): back-channel logout, pushed security events, tenant status for the platform operators.
        app.MapPost("/blueid/backchannel-logout", BlueIdBackchannelLogout.HandleAsync).AllowAnonymous().DisableAntiforgery();
        app.MapBlueIdEvents("/blueid/events");
        app.MapBlueIdTenantStatus("/blueid/tenants/{tid}/status").AllowAnonymous();
    }

    /// <summary>The desktop's loopback address as BlueID registered it (docs/12 4): http://127.0.0.1 or [::1], any port, path /oauth/callback.</summary>
    public static bool DesktopRedirect(string redirectUri) =>
        Uri.TryCreate(redirectUri, UriKind.Absolute, out var u) && u.Scheme == Uri.UriSchemeHttp && u.Port > 1023
        && (u.Host == "127.0.0.1" || u.Host == "[::1]") && u.AbsolutePath == "/oauth/callback" && u.Query.Length == 0 && u.Fragment.Length == 0;

    /// <summary>The person a BlueID principal (access token or BFF cookie) names, or null when it is not one.</summary>
    public static BlueIdIdentity? Identity(ClaimsPrincipal p)
    {
        if (!BlueIdIds.TryParse(p.FindFirstValue("sub"), out var sub) || p.FindFirstValue("tid") is not { Length: > 0 } tid) return null;
        return new BlueIdIdentity(sub, tid, p.FindFirstValue("name"), p.FindFirstValue("preferred_username"), p.FindFirstValue("email"),
            p.FindFirstValue("acct") == "guest", Values(p, "roles"), Values(p, "lic"),
            long.TryParse(p.FindFirstValue("iat"), out var iat) ? DateTimeOffset.FromUnixTimeSeconds(iat) : null, Values(p, "bid_admin_roles"));
    }

    /// <summary>A claim given as several claims, one JSON array, or (before contract 1.18) a single string: all accepted (contract 5.3).</summary>
    internal static List<string> Values(ClaimsPrincipal p, string name) =>
        p.FindAll(name).SelectMany(c => c.Value.StartsWith('[') ? ParseArray(c.Value) : [c.Value]).Where(v => v.Length > 0).Distinct(StringComparer.Ordinal).ToList();

    private static IEnumerable<string> StringList(JsonWebToken jwt, string name)
    {
        if (!jwt.TryGetClaim(name, out var claim)) return [];
        return claim.Value.StartsWith('[') ? ParseArray(claim.Value) : jwt.Claims.Where(c => c.Type == name).Select(c => c.Value);
    }

    private static IEnumerable<string> ParseArray(string json)
    {
        try
        {
            using var doc = JsonDocument.Parse(json);
            return doc.RootElement.ValueKind == JsonValueKind.Array ? doc.RootElement.EnumerateArray().Select(e => e.ToString()).ToList() : [json];
        }
        catch (JsonException)
        {
            return [json];
        }
    }

    /// <summary>{"access_token":{"xms_cc":{"values":["cp1"]}, "nbf": …}}: always cp1 (contract 7.6); nbf only from a well-formed demand.</summary>
    /// <summary>Property of a sign-in asked for again with two steps.</summary>
    private const string TwoSteps = "two_steps";
    private const string OtherAccount = "other_account";

    private static string ClaimsRequest(string? demandBase64Url)
    {
        var accessToken = new Dictionary<string, object> { ["xms_cc"] = new { values = new[] { "cp1" } } };
        if (demandBase64Url is not null)
        {
            try
            {
                using var doc = JsonDocument.Parse(Base64UrlEncoder.Decode(demandBase64Url));
                if (doc.RootElement.TryGetProperty("access_token", out var at) && at.TryGetProperty("nbf", out var nbf)) accessToken["nbf"] = nbf.Clone();
            }
            catch (Exception e) when (e is JsonException or FormatException or ArgumentException)
            {
                // Not a demand from our API: sign in without it.
            }
        }
        return JsonSerializer.Serialize(new { access_token = accessToken });
    }

    internal static string LocalUrl(string? url) =>
        url is { Length: > 0 } && url.StartsWith('/') && !url.StartsWith("//", StringComparison.Ordinal) && !url.StartsWith("/\\", StringComparison.Ordinal) ? url : "/";

    /// <summary>
    /// The product acting for the person after a BlueID Token Exchange (contract 5.3/9: <c>act = { sub, client_id }</c>); null for the person's
    /// own token and for a support session of the platform operator (<c>act.bid_support</c>, which acts as the person).
    /// </summary>
    public static string? ActingClient(ClaimsPrincipal? user)
    {
        if (user?.FindFirstValue("act") is not { Length: > 0 } act) return null;
        try
        {
            using var doc = JsonDocument.Parse(act);
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object || (root.TryGetProperty("bid_support", out var support) && support.ValueKind == JsonValueKind.True)) return null;
            return root.TryGetProperty("client_id", out var id) && id.ValueKind == JsonValueKind.String ? id.GetString()
                : root.TryGetProperty("sub", out var sub) && sub.ValueKind == JsonValueKind.String ? sub.GetString() : "unknown";
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static Task Problem(HttpContext ctx, int status, string detail, string? code = null)
    {
        ctx.Response.StatusCode = status;
        var problem = ProblemFactory.Create(status, detail);
        if (code is not null) problem.Extensions["code"] = code;
        return ctx.Response.WriteAsJsonAsync(problem, problem.GetType(), (JsonSerializerOptions?)null, "application/problem+json");
    }

    private static HttpMessageHandler CreateHandler(BlueIdSettings s)
    {
        var handler = new SocketsHttpHandler();
        var map = (s.DevHosts ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(p => p.Split('=', 2)).Where(p => p.Length == 2).ToDictionary(p => p[0], p => IPAddress.Parse(p[1]), StringComparer.OrdinalIgnoreCase);
        if (map.Count > 0)
            handler.ConnectCallback = async (ctx, ct) =>
            {
                var socket = new System.Net.Sockets.Socket(System.Net.Sockets.SocketType.Stream, System.Net.Sockets.ProtocolType.Tcp);
                try
                {
                    await (map.TryGetValue(ctx.DnsEndPoint.Host, out var ip) ? socket.ConnectAsync(new IPEndPoint(ip, ctx.DnsEndPoint.Port), ct) : socket.ConnectAsync(ctx.DnsEndPoint, ct));
                    return new System.Net.Sockets.NetworkStream(socket, ownsSocket: true);
                }
                catch
                {
                    socket.Dispose();
                    throw;
                }
            };
        if (s.CaFile is { Length: > 0 } file)
        {
            var ca = System.Security.Cryptography.X509Certificates.X509CertificateLoader.LoadCertificateFromFile(file);
            handler.SslOptions.RemoteCertificateValidationCallback = (_, cert, chain, errors) =>
            {
                if (errors == System.Net.Security.SslPolicyErrors.None) return true;
                if (cert is null || chain is null) return false;
                using var custom = new System.Security.Cryptography.X509Certificates.X509Chain();
                custom.ChainPolicy.TrustMode = System.Security.Cryptography.X509Certificates.X509ChainTrustMode.CustomRootTrust;
                custom.ChainPolicy.CustomTrustStore.Add(ca);
                custom.ChainPolicy.RevocationMode = System.Security.Cryptography.X509Certificates.X509RevocationMode.NoCheck;
                foreach (var element in chain.ChainElements) custom.ChainPolicy.ExtraStore.Add(element.Certificate);
                return custom.Build(new System.Security.Cryptography.X509Certificates.X509Certificate2(cert));
            };
        }
        return handler;
    }
}

/// <summary>The HTTP handler BlueDrive reaches BlueID with (tests replace it with the fake BlueID).</summary>
public sealed record BlueIdBackchannel(HttpMessageHandler Handler);

/// <summary>The client's private key: RFC 7523 client assertions (iss = sub = client_id, aud = issuer, one-time jti, 2 minutes).</summary>
public sealed class BlueIdClientKey(RSA key, string keyId)
{
    public string Assertion(string clientId, string issuer) => new JsonWebTokenHandler().CreateToken(new SecurityTokenDescriptor
    {
        Issuer = clientId,
        Audience = issuer,
        Expires = DateTime.UtcNow.AddMinutes(2),
        // draft-ietf-oauth-rfc7523bis explicit type, required by BlueID (contract 4).
        TokenType = "client-authentication+jwt",
        Claims = new Dictionary<string, object> { ["sub"] = clientId, ["jti"] = Guid.NewGuid().ToString("N") },
        SigningCredentials = new SigningCredentials(new RsaSecurityKey(key) { KeyId = keyId }, SecurityAlgorithms.RsaSha256),
    });
}

/// <summary>BlueID signed the person in, BlueDrive does not let them in; <see cref="Code"/> goes to the web's sign-in page.</summary>
internal sealed class SignInRefusedException(string code, AuthenticationProperties? properties) : Exception("Sign-in refused: " + code)
{
    public string Code => code;

    /// <summary>Where the person was going (the failure event no longer has the sign-in's properties).</summary>
    public AuthenticationProperties? Properties => properties;
}
