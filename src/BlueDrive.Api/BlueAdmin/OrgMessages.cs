using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using BlueDrive.Api.Infrastructure;
using BlueDrive.Application.Localization;
using BlueID.AspNetCore;
using Microsoft.Extensions.Caching.Memory;

namespace BlueDrive.Api.BlueAdmin;

/// <summary>A short message the organisation's administrator wrote in BlueAdmin for its people. Plain text, never HTML.</summary>
public sealed record OrgMessage(string Id, string Title, string? Body, string? ButtonText, string? ButtonUrl, bool Urgent, DateTimeOffset? EndAt);

/// <summary>
/// The organisation's messages (BlueAdmin contract 2.6, P-DRIVE-16), with the same traded token as the tiles (<see cref="LauncherTiles"/>).
/// BlueAdmin filters them for the person in the token — groups, time, what they closed in any product — so they are kept per person and
/// language, five minutes at most. Anything failing means no messages, never an error for the page; an event that fails is dropped.
/// </summary>
public sealed class OrgMessages(BlueIdSettings settings, IBlueIdTokenExchange exchange, IHttpClientFactory http, IMemoryCache cache,
    TimeProvider clock, ILogger<OrgMessages> log)
{
    public static readonly TimeSpan KeepFor = TimeSpan.FromMinutes(5);
    public static readonly IReadOnlySet<string> Events = new HashSet<string>(StringComparer.Ordinal) { "SHOWN", "CLICKED", "DISMISSED" };
    private const string Product = "DRIVE";
    private const int MaxMessages = 5;
    private static readonly string[] Languages = ["en", "vi"];

    public async Task<IReadOnlyList<OrgMessage>> ForAsync(HttpContext ctx, CancellationToken ct)
    {
        if (Person(ctx) is not { } person) return [];
        var language = RequestLanguage.Vietnamese ? "vi" : "en";
        var key = Key(person, language);
        if (!cache.TryGetValue(key, out IReadOnlyList<OrgMessage>? messages))
        {
            messages = [];
            try
            {
                using var res = await SendAsync(ctx, HttpMethod.Get, $"/api/launcher/messages?product={Product}&locale={language}", null, ct);
                if (!res.IsSuccessStatusCode) throw new InvalidOperationException($"BlueAdmin answered {(int)res.StatusCode}");
                messages = Parse(await res.Content.ReadAsStringAsync(ct));
            }
            catch (Exception e) when (e is not OperationCanceledException || !ct.IsCancellationRequested)
            {
                log.LogWarning("Messages of the organisation unavailable for tenant {Tid}: {Reason}", person.Tid, e.Message);
            }
            // A failure is kept as long: the page asks again by itself.
            cache.Set(key, messages, KeepFor);
        }
        var now = clock.GetUtcNow();
        return messages!.Where(m => m.EndAt is not { } end || end > now).ToList();
    }

    public async Task ReportAsync(HttpContext ctx, string id, string name, CancellationToken ct)
    {
        if (Person(ctx) is not { } person) return;
        // Closed here is closed at once, whatever BlueAdmin answers.
        if (name == "DISMISSED")
            foreach (var key in Languages.Select(l => Key(person, l)))
                if (cache.TryGetValue(key, out IReadOnlyList<OrgMessage>? known)) cache.Set(key, (IReadOnlyList<OrgMessage>)known!.Where(m => m.Id != id).ToList(), KeepFor);
        try
        {
            using var res = await SendAsync(ctx, HttpMethod.Post, $"/api/launcher/messages/{Uri.EscapeDataString(id)}/events", JsonContent.Create(new { product = Product, @event = name }), ct);
            if (!res.IsSuccessStatusCode && res.StatusCode != System.Net.HttpStatusCode.NotFound) throw new InvalidOperationException($"BlueAdmin answered {(int)res.StatusCode}");
        }
        catch (Exception e) when (e is not OperationCanceledException || !ct.IsCancellationRequested)
        {
            log.LogWarning("Event {Event} of a message of tenant {Tid} was not recorded: {Reason}", name, person.Tid, e.Message);
        }
    }

    /// <summary>Who to ask for; null for guests (they get no <c>launcher.read</c> token) and where BlueAdmin is not configured.</summary>
    private (string Tid, string Sub)? Person(HttpContext ctx) =>
        !string.IsNullOrEmpty(settings.AdminResource) && !string.IsNullOrEmpty(settings.AdminUrl) && ctx.User.FindFirst("acct")?.Value != "guest"
        && ctx.User.FindFirst("tid")?.Value is { Length: > 0 } tid && ctx.User.FindFirst("sub")?.Value is { Length: > 0 } sub ? (tid, sub) : null;

    private static (string, string, string, string) Key((string Tid, string Sub) person, string language) => ("org-messages", person.Tid, person.Sub, language);

    private async Task<HttpResponseMessage> SendAsync(HttpContext ctx, HttpMethod method, string path, HttpContent? body, CancellationToken ct)
    {
        var token = await LauncherTiles.UserTokenAsync(ctx) ?? throw new InvalidOperationException("no access token in the request or the session");
        var admin = await exchange.ExchangeAsync(token, settings.AdminResource!, LauncherTiles.Scope, ct);
        using var client = http.CreateClient(LauncherTiles.ClientName);
        using var req = new HttpRequestMessage(method, settings.AdminUrl!.TrimEnd('/') + path) { Content = body };
        req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", admin.AccessToken);
        req.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
        return await client.SendAsync(req, ct);
    }

    /// <summary>The contract's messages, defensively: a title, at most five, and a button only with a text and an https link.</summary>
    public static IReadOnlyList<OrgMessage> Parse(string json)
    {
        using var doc = JsonDocument.Parse(json);
        if (!doc.RootElement.TryGetProperty("items", out var items) || items.ValueKind != JsonValueKind.Array) return [];
        var result = new List<OrgMessage>();
        foreach (var m in items.EnumerateArray())
        {
            if (result.Count == MaxMessages) break;
            if (LauncherTiles.Text(m, "id") is not { Length: > 0 } id || LauncherTiles.Text(m, "title") is not { } title || string.IsNullOrWhiteSpace(title)) continue;
            var text = LauncherTiles.Text(m, "buttonText");
            var url = LauncherTiles.Text(m, "buttonUrl");
            var button = !string.IsNullOrWhiteSpace(text) && LauncherTiles.Https(url);
            var urgent = m.TryGetProperty("urgent", out var u) && u.ValueKind == JsonValueKind.True;
            DateTimeOffset? end = m.TryGetProperty("endAt", out var e) && e.ValueKind == JsonValueKind.String && e.TryGetDateTimeOffset(out var at) ? at : null;
            result.Add(new OrgMessage(id, title, LauncherTiles.Text(m, "body"), button ? text : null, button ? url : null, urgent, end));
        }
        return result;
    }
}

/// <param name="Event">SHOWN, CLICKED or DISMISSED.</param>
public sealed record OrgMessageEvent(string Event);
