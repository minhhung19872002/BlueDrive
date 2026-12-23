using System.Net.Http.Headers;
using System.Text.Json;
using BlueDrive.Api.Infrastructure;
using BlueID.AspNetCore;
using Microsoft.AspNetCore.Authentication;
using Microsoft.Extensions.Caching.Memory;

namespace BlueDrive.Api.BlueAdmin;

/// <summary>A custom app tile the organisation's administrator set in BlueAdmin (Settings › Organisation profile).</summary>
public sealed record LauncherTile(string Id, string Name, string Url, string? Description, string? IconUrl);

/// <summary>
/// The organisation's custom app tiles for the app launcher (BlueAdmin contract 2.5, P-DRIVE-15): the signed-in member's token is traded
/// for a BlueAdmin token with <c>launcher.read</c> (BlueID contract 1.38 section 3.5, Token Exchange), then
/// <c>GET {BlueAdmin}/api/launcher/tiles</c>. The tiles are the same for everyone of a tenant: kept an hour per <c>tid</c> (the
/// contract's <c>max-age</c>). Anything failing — guest, no token, BlueAdmin down — means no tiles, never an error for the page.
/// </summary>
public sealed class LauncherTiles(BlueIdSettings settings, IBlueIdTokenExchange exchange, IHttpClientFactory http, IMemoryCache cache,
    ILogger<LauncherTiles> log)
{
    public const string ClientName = "blueadmin";
    public const string Scope = "launcher.read";
    public static readonly TimeSpan KeepFor = TimeSpan.FromHours(1);
    /// <summary>After a failure for one person (stale web token, BlueAdmin down), how long before trying again for them.</summary>
    public static readonly TimeSpan RetryAfter = TimeSpan.FromMinutes(5);
    private const int MaxTiles = 24;

    public async Task<IReadOnlyList<LauncherTile>> ForAsync(HttpContext ctx, CancellationToken ct)
    {
        if (string.IsNullOrEmpty(settings.AdminResource) || string.IsNullOrEmpty(settings.AdminUrl)) return [];
        var user = ctx.User;
        // Guests get no launcher.read token (invalid_grant): nothing to ask.
        if (user.FindFirst("acct")?.Value == "guest" || user.FindFirst("tid")?.Value is not { Length: > 0 } tid || user.FindFirst("sub")?.Value is not { Length: > 0 } sub)
            return [];
        if (cache.TryGetValue(("launcher-tiles", tid), out IReadOnlyList<LauncherTile>? known)) return known!;
        if (cache.TryGetValue(("launcher-tiles-miss", sub), out _)) return [];
        try
        {
            var token = await UserTokenAsync(ctx);
            if (token is null) throw new InvalidOperationException("no access token in the request or the session");
            var admin = await exchange.ExchangeAsync(token, settings.AdminResource, Scope, ct);
            using var client = http.CreateClient(ClientName);
            using var req = new HttpRequestMessage(HttpMethod.Get, settings.AdminUrl.TrimEnd('/') + "/api/launcher/tiles");
            req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", admin.AccessToken);
            req.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
            using var res = await client.SendAsync(req, ct);
            if (!res.IsSuccessStatusCode) throw new InvalidOperationException($"BlueAdmin answered {(int)res.StatusCode}");
            var tiles = Parse(await res.Content.ReadAsStringAsync(ct));
            cache.Set(("launcher-tiles", tid), tiles, KeepFor);
            return tiles;
        }
        catch (Exception e) when (e is not OperationCanceledException || !ct.IsCancellationRequested)
        {
            log.LogWarning("Custom app tiles unavailable for tenant {Tid}: {Reason}", tid, e.Message);
            cache.Set(("launcher-tiles-miss", sub), true, RetryAfter);
            return [];
        }
    }

    /// <summary>The user's BlueDrive access token: the bearer of desktop/mobile calls, or the one kept in the web session.</summary>
    internal static async Task<string?> UserTokenAsync(HttpContext ctx)
    {
        var header = ctx.Request.Headers.Authorization.ToString();
        if (header.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase)) return header["Bearer ".Length..].Trim();
        return await ctx.GetTokenAsync(BlueIdSetup.CookieScheme, "access_token");
    }

    /// <summary>The contract's tiles, defensively: only https links, at most the 24 an organisation may set.</summary>
    public static IReadOnlyList<LauncherTile> Parse(string json)
    {
        using var doc = JsonDocument.Parse(json);
        if (!doc.RootElement.TryGetProperty("items", out var items) || items.ValueKind != JsonValueKind.Array) return [];
        var result = new List<LauncherTile>();
        foreach (var t in items.EnumerateArray())
        {
            if (result.Count == MaxTiles) break;
            var id = Text(t, "id");
            var name = Text(t, "name");
            var url = Text(t, "url");
            if (id is null || string.IsNullOrWhiteSpace(name) || !Https(url)) continue;
            var icon = Text(t, "iconUrl");
            result.Add(new LauncherTile(id, name, url!, Text(t, "description"), Https(icon) ? icon : null));
        }
        return result;
    }

    internal static string? Text(JsonElement e, string name) => e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;

    internal static bool Https(string? url) => Uri.TryCreate(url, UriKind.Absolute, out var u) && u.Scheme == Uri.UriSchemeHttps;
}

/// <summary>What BlueAdmin has for the web: the organisation's custom app tiles and its messages (empty when there are none or BlueAdmin cannot be reached).</summary>
[Microsoft.AspNetCore.Mvc.Route("api/v1/launcher")]
public sealed class LauncherController : Controllers.ApiControllerBase
{
    [Microsoft.AspNetCore.Mvc.HttpGet("tiles")]
    public async Task<object> Tiles(CancellationToken ct) =>
        new { items = HttpContext.RequestServices.GetService<LauncherTiles>() is { } tiles ? await tiles.ForAsync(HttpContext, ct) : [] };

    [Microsoft.AspNetCore.Mvc.HttpGet("messages")]
    public async Task<object> Messages(CancellationToken ct) =>
        new { items = HttpContext.RequestServices.GetService<OrgMessages>() is { } messages ? await messages.ForAsync(HttpContext, ct) : [] };

    [Microsoft.AspNetCore.Mvc.HttpPost("messages/{id}/events")]
    public async Task<Microsoft.AspNetCore.Mvc.IActionResult> MessageEvent(string id, OrgMessageEvent body, CancellationToken ct)
    {
        if (id.Length > 64 || !OrgMessages.Events.Contains(body.Event)) return BadRequest();
        if (HttpContext.RequestServices.GetService<OrgMessages>() is { } messages) await messages.ReportAsync(HttpContext, id, body.Event, ct);
        return NoContent();
    }
}
