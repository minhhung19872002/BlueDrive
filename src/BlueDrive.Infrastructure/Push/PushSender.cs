using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using BlueDrive.Application.Features.Settings;
using BlueDrive.Domain.Entities;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace BlueDrive.Infrastructure.Push;

/// <summary>OD-172: credentials of Google (Firebase) and Apple for the phone app; a platform without its credentials gets nothing.</summary>
public sealed class PushOptions
{
    public const string Section = "Push";
    /// <summary>The key of a Firebase service account (JSON file).</summary>
    public string FcmKeyFile { get; set; } = "";
    public string FcmUrl { get; set; } = "https://fcm.googleapis.com";
    /// <summary>The APNs authentication key (.p8 file), its id and the Apple team it belongs to.</summary>
    public string ApnsKeyFile { get; set; } = "";
    public string ApnsKeyId { get; set; } = "";
    public string ApnsTeamId { get; set; } = "";
    /// <summary>The bundle id of the app.</summary>
    public string ApnsTopic { get; set; } = "vn.bluestar.bluedrive";
    public string ApnsUrl { get; set; } = "https://api.push.apple.com";
    public string ApnsSandboxUrl { get; set; } = "https://api.sandbox.push.apple.com";
}

public sealed class PushAvailability(IOptions<PushOptions> options) : IPushAvailability
{
    public bool Android => options.Value.FcmKeyFile.Length > 0;
    public bool Ios => options.Value is { ApnsKeyFile.Length: > 0, ApnsKeyId.Length: > 0, ApnsTeamId.Length: > 0 };
}

/// <param name="Link">Address in the web app; the phone app opens its own screen for it when it has one.</param>
public sealed record PushMessage(Guid Id, string Type, string Title, string? Body, string? Link, int Unread);

public enum PushOutcome
{
    Sent,
    /// <summary>The token is of no use any more: the app was removed, or the token replaced.</summary>
    Gone,
    /// <summary>Refused for good; logged.</summary>
    Refused,
}

/// <summary>Sends straight to Firebase Cloud Messaging (HTTP v1) and the Apple Push Notification service. A passing failure throws: the job tries again.</summary>
public sealed class PushSender(IHttpClientFactory http, IOptions<PushOptions> options, TimeProvider clock, ILogger<PushSender> logger)
{
    public const string ClientName = "push";
    private const string FcmScope = "https://www.googleapis.com/auth/firebase.messaging";
    // Both services take at most 4096 bytes: letters go as they are, not as \u escapes.
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    private readonly PushOptions _options = options.Value;
    private readonly ConcurrentDictionary<string, (string Token, DateTimeOffset Until)> _tokens = new();

    public Task<PushOutcome> SendAsync(PushDevice device, string token, PushMessage message, CancellationToken ct) =>
        device.Platform == PushDevice.Ios ? ApnsAsync(token, device, message, ct) : FcmAsync(token, message, ct);

    private async Task<PushOutcome> FcmAsync(string token, PushMessage m, CancellationToken ct)
    {
        using var key = JsonDocument.Parse(await File.ReadAllTextAsync(_options.FcmKeyFile, ct));
        var project = key.RootElement.GetProperty("project_id").GetString();
        // Data only, as expo-notifications reads it: it shows the text and hands "body" to the app when tapped.
        var data = new Dictionary<string, string>
        {
            ["channelId"] = "default", ["title"] = Cut(m.Title, 200), ["message"] = Cut(m.Body, 400), ["badge"] = m.Unread.ToString(),
            ["body"] = JsonSerializer.Serialize(new { id = m.Id, link = m.Link }, Json),
        };
        using var request = new HttpRequestMessage(HttpMethod.Post, $"{_options.FcmUrl}/v1/projects/{project}/messages:send")
        {
            Content = Body(new { message = new { token, data, android = new { priority = "high", ttl = "86400s" } } }),
        };
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", await FcmTokenAsync(key.RootElement, ct));
        using var response = await http.CreateClient(ClientName).SendAsync(request, ct);
        if (response.IsSuccessStatusCode) return PushOutcome.Sent;
        var text = await response.Content.ReadAsStringAsync(ct);
        var code = FcmError(text);
        // SENDER_ID_MISMATCH: the token belongs to another Firebase project (the app was built for one before).
        if (code is "UNREGISTERED" or "SENDER_ID_MISMATCH") return PushOutcome.Gone;
        if (response.StatusCode == HttpStatusCode.Unauthorized) _tokens.TryRemove("fcm", out _);
        return Failed("FCM", response.StatusCode, code);
    }

    private async Task<string> FcmTokenAsync(JsonElement key, CancellationToken ct)
    {
        if (_tokens.TryGetValue("fcm", out var kept) && kept.Until > clock.GetUtcNow().AddMinutes(5)) return kept.Token;
        var url = key.GetProperty("token_uri").GetString()!;
        var now = clock.GetUtcNow().ToUnixTimeSeconds();
        var text = Part(new { alg = "RS256", typ = "JWT" }) + "." +
                   Part(new { iss = key.GetProperty("client_email").GetString(), scope = FcmScope, aud = url, iat = now, exp = now + 3600 });
        using var rsa = RSA.Create();
        rsa.ImportFromPem(key.GetProperty("private_key").GetString());
        var assertion = text + "." + Base64Url(rsa.SignData(Encoding.ASCII.GetBytes(text), HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1));
        using var response = await http.CreateClient(ClientName).PostAsync(url,
            new FormUrlEncodedContent(new Dictionary<string, string> { ["grant_type"] = "urn:ietf:params:oauth:grant-type:jwt-bearer", ["assertion"] = assertion }), ct);
        if (!response.IsSuccessStatusCode) throw new HttpRequestException($"Google refused the push key: {(int)response.StatusCode}");
        using var answer = JsonDocument.Parse(await response.Content.ReadAsStringAsync(ct));
        var token = answer.RootElement.GetProperty("access_token").GetString()!;
        _tokens["fcm"] = (token, clock.GetUtcNow().AddSeconds(answer.RootElement.GetProperty("expires_in").GetInt32()));
        return token;
    }

    private async Task<PushOutcome> ApnsAsync(string token, PushDevice device, PushMessage m, CancellationToken ct)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, $"{(device.Sandbox ? _options.ApnsSandboxUrl : _options.ApnsUrl)}/3/device/{token}")
        {
            // Apple speaks HTTP/2 only.
            Version = HttpVersion.Version20, VersionPolicy = HttpVersionPolicy.RequestVersionExact,
            Content = Body(new Dictionary<string, object>
            {
                ["aps"] = new Dictionary<string, object>
                {
                    ["alert"] = new { title = Cut(m.Title, 200), body = Cut(m.Body, 400) }, ["sound"] = "default", ["badge"] = m.Unread, ["thread-id"] = m.Type,
                },
                // Where expo-notifications finds what it hands to the app.
                ["body"] = new { id = m.Id, link = m.Link },
            }),
        };
        request.Headers.Authorization = new AuthenticationHeaderValue("bearer", await ApnsTokenAsync(ct));
        request.Headers.Add("apns-topic", _options.ApnsTopic);
        request.Headers.Add("apns-push-type", "alert");
        request.Headers.Add("apns-priority", "10");
        request.Headers.Add("apns-expiration", clock.GetUtcNow().AddDays(1).ToUnixTimeSeconds().ToString());
        request.Headers.Add("apns-collapse-id", m.Id.ToString("N"));
        using var response = await http.CreateClient(ClientName).SendAsync(request, ct);
        if (response.IsSuccessStatusCode) return PushOutcome.Sent;
        var (reason, at) = ApnsError(await response.Content.ReadAsStringAsync(ct));
        // "Gone since …": the app may have been installed again after that.
        if (response.StatusCode == HttpStatusCode.Gone) return at > new DateTimeOffset(DateTime.SpecifyKind(device.LastSeenAt, DateTimeKind.Utc)) || at is null ? PushOutcome.Gone : PushOutcome.Refused;
        if (reason is "BadDeviceToken" or "DeviceTokenNotForTopic") return PushOutcome.Gone;
        if (reason is "ExpiredProviderToken" or "InvalidProviderToken") _tokens.TryRemove("apns", out _);
        return Failed("APNs", response.StatusCode, reason, retry: reason == "ExpiredProviderToken");
    }

    /// <summary>Apple wants the same token for at least 20 minutes and none older than an hour.</summary>
    private async Task<string> ApnsTokenAsync(CancellationToken ct)
    {
        if (_tokens.TryGetValue("apns", out var kept) && kept.Until > clock.GetUtcNow()) return kept.Token;
        var text = Part(new { alg = "ES256", kid = _options.ApnsKeyId }) + "." + Part(new { iss = _options.ApnsTeamId, iat = clock.GetUtcNow().ToUnixTimeSeconds() });
        using var key = ECDsa.Create();
        key.ImportFromPem(await File.ReadAllTextAsync(_options.ApnsKeyFile, ct));
        var token = text + "." + Base64Url(key.SignData(Encoding.ASCII.GetBytes(text), HashAlgorithmName.SHA256));
        _tokens["apns"] = (token, clock.GetUtcNow().AddMinutes(45));
        return token;
    }

    private PushOutcome Failed(string service, HttpStatusCode status, string? code, bool retry = false)
    {
        if (retry || status is HttpStatusCode.TooManyRequests or HttpStatusCode.Unauthorized || (int)status >= 500)
            throw new HttpRequestException($"{service}: {(int)status} {code}", null, status);
        logger.LogError("{Service} từ chối thông báo đẩy: {Status} {Code}", service, (int)status, code);
        return PushOutcome.Refused;
    }

    /// <summary><c>error.details[].errorCode</c>, else <c>error.status</c>.</summary>
    private static string? FcmError(string text)
    {
        try
        {
            using var doc = JsonDocument.Parse(text);
            var error = doc.RootElement.GetProperty("error");
            if (error.TryGetProperty("details", out var details))
                foreach (var d in details.EnumerateArray())
                    if (d.TryGetProperty("errorCode", out var c)) return c.GetString();
            return error.TryGetProperty("status", out var s) ? s.GetString() : null;
        }
        catch (Exception e) when (e is JsonException or KeyNotFoundException or InvalidOperationException)
        {
            return null;
        }
    }

    private static (string? Reason, DateTimeOffset? At) ApnsError(string text)
    {
        try
        {
            using var doc = JsonDocument.Parse(text);
            return (doc.RootElement.TryGetProperty("reason", out var r) ? r.GetString() : null,
                doc.RootElement.TryGetProperty("timestamp", out var t) && t.TryGetInt64(out var ms) ? DateTimeOffset.FromUnixTimeMilliseconds(ms) : null);
        }
        catch (Exception e) when (e is JsonException or InvalidOperationException)
        {
            return (null, null);
        }
    }

    private static StringContent Body(object value) => new(JsonSerializer.Serialize(value, Json), Encoding.UTF8, "application/json");
    private static string Cut(string? text, int length) => text is null ? "" : text.Length <= length ? text : text[..(char.IsHighSurrogate(text[length - 2]) ? length - 2 : length - 1)] + "…";
    private static string Part(object value) => Base64Url(JsonSerializer.SerializeToUtf8Bytes(value));
    private static string Base64Url(byte[] bytes) => Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');
}
