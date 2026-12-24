using System.Diagnostics;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace BlueDrive.Sync.Client;

/// <summary>Tokens of one account on this computer (device session).</summary>
public sealed record DeviceTokens(
    [property: JsonPropertyName("access_token")] string AccessToken,
    [property: JsonPropertyName("refresh_token")] string RefreshToken,
    [property: JsonPropertyName("expires_in")] int ExpiresIn,
    [property: JsonPropertyName("device_id")] Guid DeviceId,
    [property: JsonPropertyName("device_secret")] string? DeviceSecret)
{
    [JsonIgnore] public DateTime AccessExpiresAt { get; init; } = DateTime.UtcNow.AddSeconds(Math.Max(30, ExpiresIn - 30));
}

/// <summary>Secure token storage: Credential Manager / DPAPI on Windows (BlueDrive.Desktop), memory in tests. Never logged.</summary>
public interface ITokenStore
{
    DeviceTokens? Load();
    void Save(DeviceTokens tokens);
    void Clear();
}

public sealed class MemoryTokenStore : ITokenStore
{
    private DeviceTokens? _tokens;
    public DeviceTokens? Load() => _tokens;
    public void Save(DeviceTokens tokens) => _tokens = tokens;
    public void Clear() => _tokens = null;
}

/// <summary>Information sent when the device signs in (shown in "Thiết bị đã kết nối").</summary>
public sealed record DeviceInfo(string Name, string Os, string AppVersion, string MachineId)
{
    public static DeviceInfo Current(string appVersion) => new(Environment.MachineName,
        $"{System.Runtime.InteropServices.RuntimeInformation.OSDescription} {System.Runtime.InteropServices.RuntimeInformation.OSArchitecture}",
        appVersion, MachineIdentity());

    private static string MachineIdentity()
    {
        // Stable per machine, hashed by the server; no hardware serials are read.
        var seed = $"{Environment.MachineName}|{Environment.UserName}|{Environment.GetFolderPath(Environment.SpecialFolder.UserProfile)}";
        return Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(seed)));
    }
}

/// <summary>Thrown when the device must sign in again (refresh token expired, device revoked or wiped).</summary>
/// <param name="claims">BlueID re-challenge (contract 7.6, <c>insufficient_claims</c>): pass it to the next sign-in.</param>
public sealed class SignInRequiredException(string message, string? claims = null) : Exception(message)
{
    public string? Claims { get; } = claims;
}

/// <summary>
/// Where BlueDrive Desktop signs in (docs/chuyen-sang-blueid.md "Thiết kế B4"): the server's <c>GET /api/v1/auth/desktop</c> plus BlueID's
/// discovery.
/// </summary>
public sealed record BlueIdDesktopConfig(string Issuer, string ClientId, string Resource, string Scopes, string RedirectPath, Uri AuthorizationEndpoint, Uri TokenEndpoint);

/// <summary>
/// BlueDrive Desktop sign-in: OAuth 2.0 authorization code + PKCE (S256) with a loopback redirect (RFC 8252). The system browser opens the
/// authorization page; the code comes back to http://127.0.0.1:{port}/….
/// The person signs in at BlueID as its public client <c>bluedrive-desktop</c> (contract 1.19 3.1); tokens come from BlueID's token endpoint
/// (rotating refresh tokens), then the installation is enrolled at BlueDrive (device id + secret). BlueDrive has no sign-in of its own
/// (step B9).
/// </summary>
public sealed class DesktopAuthenticator(Uri server, HttpMessageHandler? handler = null)
{
    public const string ClientId = "bluedrive-desktop";
    private readonly HttpClient _http = new(handler ?? CertificatePinning.Handler(allowRedirect: true), disposeHandler: handler is null) { BaseAddress = server };
    private readonly SemaphoreSlim _probe = new(1, 1);
    private BlueIdDesktopConfig? _blueId;

    /// <summary>The BlueID sign-in of this server. Asked once.</summary>
    public async Task<BlueIdDesktopConfig> BlueIdAsync(CancellationToken ct = default)
    {
        if (_blueId is not null) return _blueId;
        await _probe.WaitAsync(ct);
        try
        {
            if (_blueId is not null) return _blueId;
            using var res = await SendAsync(() => _http.GetAsync("api/v1/auth/desktop", ct));
            // A server from before BlueID: it signed people in itself, which this version no longer does.
            if (res.StatusCode == HttpStatusCode.NotFound)
                throw new SignInRequiredException(Tr("Máy chủ BlueDrive này chưa đăng nhập qua BlueID. Hãy cập nhật máy chủ hoặc dùng bản BlueDrive Desktop cũ hơn."));
            if (!res.IsSuccessStatusCode) throw new Core.RemoteTransientException(Tr($"Máy chủ trả lỗi {(int)res.StatusCode} khi hỏi cách đăng nhập."));
            var cfg = JsonDocument.Parse(await res.Content.ReadAsStringAsync(ct)).RootElement;
            var issuer = cfg.GetProperty("issuer").GetString()!;
            using var discovery = await SendAsync(() => BlueIdClient().GetAsync(new Uri(new Uri(issuer.EndsWith('/') ? issuer : issuer + "/"), ".well-known/openid-configuration"), ct));
            if (!discovery.IsSuccessStatusCode) throw new Core.RemoteTransientException(Tr($"BlueID trả lỗi {(int)discovery.StatusCode} khi đọc cấu hình đăng nhập."));
            var meta = JsonDocument.Parse(await discovery.Content.ReadAsStringAsync(ct)).RootElement;
            _blueId = new BlueIdDesktopConfig(issuer, cfg.GetProperty("clientId").GetString()!, cfg.GetProperty("resource").GetString()!,
                cfg.GetProperty("scopes").GetString()!, cfg.TryGetProperty("redirectPath", out var p) ? p.GetString()! : "/oauth/callback",
                new Uri(meta.GetProperty("authorization_endpoint").GetString()!), new Uri(meta.GetProperty("token_endpoint").GetString()!));
            return _blueId;
        }
        finally { _probe.Release(); }
    }

    /// <summary>Calls to BlueID itself (another host than the BlueDrive server: no BlueDrive certificate pin).</summary>
    private HttpClient BlueIdClient() => _blueIdHttp ??= new(handler ?? new HttpClientHandler(), disposeHandler: handler is null);

    private HttpClient? _blueIdHttp;

    private static async Task<HttpResponseMessage> SendAsync(Func<Task<HttpResponseMessage>> send)
    {
        try { return await send(); }
        catch (HttpRequestException ex) { throw new Core.RemoteTransientException(Tr("Không kết nối được máy chủ đăng nhập."), ex); }
    }


    public sealed record PkcePair(string Verifier, string Challenge)
    {
        public static PkcePair Create()
        {
            var verifier = Base64Url(RandomNumberGenerator.GetBytes(48));
            return new PkcePair(verifier, Base64Url(SHA256.HashData(Encoding.ASCII.GetBytes(verifier))));
        }
    }

    public static string Base64Url(byte[] b) => Convert.ToBase64String(b).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    /// <param name="claims">BlueID re-challenge (contract 7.6), passed on by the server to BlueID.</param>
    /// <param name="twoSteps">Ask for a new sign-in with two steps, whatever BlueID session the browser has.</param>
    public Uri AuthorizeUrl(string redirectUri, PkcePair pkce, string state, string deviceName, string? claims = null, bool twoSteps = false) => new(server,
        $"/connect/authorize?client_id={ClientId}&redirect_uri={Uri.EscapeDataString(redirectUri)}&code_challenge={pkce.Challenge}" +
        $"&code_challenge_method=S256&state={Uri.EscapeDataString(state)}&device_name={Uri.EscapeDataString(deviceName)}" +
        (claims is { Length: > 0 } ? $"&claims={Uri.EscapeDataString(claims)}" : "") + (twoSteps ? "&twoSteps=true" : ""));

    /// <summary>Full interactive sign-in: opens the browser, waits for the loopback callback, exchanges the code.</summary>
    /// <remarks>The loopback listener is a bare TCP socket on 127.0.0.1 (HttpListener needs a URL ACL on Windows for non-admin users).</remarks>
    /// <param name="claims">The re-challenge of an API that refused a revoked token (<see cref="SignInRequiredException.Claims"/>).</param>
    public async Task<DeviceTokens> SignInAsync(DeviceInfo device, Action<Uri>? openBrowser = null, TimeSpan? timeout = null, CancellationToken ct = default,
        string? claims = null) =>
        await EnrollAsync(await InBrowserAsync(device.Name, Tr("Đã đăng nhập BlueDrive Desktop. Bạn có thể đóng thẻ này."), openBrowser, timeout, claims, false, ct), device, ct);

    /// <summary>
    /// The person signs in again with two steps (Personal Vault). The tokens are a session of their own; the installation is not enrolled
    /// again, which would give it a new secret.
    /// </summary>
    public Task<DeviceTokens> ConfirmAsync(string deviceName, Action<Uri>? openBrowser = null, TimeSpan? timeout = null, CancellationToken ct = default) =>
        InBrowserAsync(deviceName, Tr("Đã xác nhận. Bạn có thể đóng thẻ này và quay lại BlueDrive Desktop."), openBrowser, timeout, null, true, ct);

    private async Task<DeviceTokens> InBrowserAsync(string deviceName, string done, Action<Uri>? openBrowser, TimeSpan? timeout, string? claims, bool twoSteps, CancellationToken ct)
    {
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        try
        {
            var port = ((IPEndPoint)listener.LocalEndpoint).Port;
            // The path BlueID has registered for the desktop (docs/12 4).
            const string path = "/oauth/callback";
            var redirect = $"http://127.0.0.1:{port}{path}";
            var pkce = PkcePair.Create();
            var state = Base64Url(RandomNumberGenerator.GetBytes(16));
            // The server's sign-in page, at once: it forwards to BlueID itself (/api/v1/auth/desktop/authorize).
            var url = AuthorizeUrl(redirect, pkce, state, deviceName, claims, twoSteps);
            (openBrowser ?? (u => Process.Start(new ProcessStartInfo(u.ToString()) { UseShellExecute = true })))(url);

            using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            cts.CancelAfter(timeout ?? TimeSpan.FromMinutes(5));
            while (true)
            {
                using var client = await listener.AcceptTcpClientAsync(cts.Token);
                await using var stream = client.GetStream();
                var target = await ReadRequestTargetAsync(stream, cts.Token);
                if (target is null || !target.StartsWith(path, StringComparison.Ordinal))
                {
                    await RespondAsync(stream, "404 Not Found", "", cts.Token); // favicon and other noise from the browser
                    continue;
                }
                var query = System.Web.HttpUtility.ParseQueryString(target.Contains('?') ? target[target.IndexOf('?')..] : "");
                var ok = query["state"] == state && query["code"] is not null;
                await RespondAsync(stream, "200 OK", ok
                    ? done
                    : Tr("Đăng nhập không thành công. Hãy thử lại từ ứng dụng BlueDrive Desktop."), cts.Token);
                if (!ok) throw new SignInRequiredException(query["error"] == "access_denied" ? Tr("Bạn đã từ chối đăng nhập.") : Tr("Phản hồi đăng nhập không hợp lệ."));
                return await BlueIdExchangeAsync(await BlueIdAsync(ct), query["code"]!, pkce.Verifier, redirect, ct);
            }
        }
        finally { listener.Stop(); }
    }

    private static async Task<string?> ReadRequestTargetAsync(Stream stream, CancellationToken ct)
    {
        const string EndOfHeaders = "\r\n\r\n";
        var buffer = new byte[8192];
        var total = 0;
        while (total < buffer.Length)
        {
            var n = await stream.ReadAsync(buffer.AsMemory(total), ct);
            if (n == 0) break;
            total += n;
            var text = Encoding.ASCII.GetString(buffer, 0, total);
            if (text.Contains(EndOfHeaders, StringComparison.Ordinal))
            {
                var parts = text[..text.IndexOf('\r')].Split(' ');
                return parts.Length >= 2 && parts[0] == "GET" ? parts[1] : null;
            }
        }
        return null;
    }

    /// <summary><paramref name="message"/> is one of our fixed texts (never request data).</summary>
    private static async Task RespondAsync(Stream stream, string status, string message, CancellationToken ct)
    {
        var html = Encoding.UTF8.GetBytes($"<!doctype html><meta charset=utf-8><title>BlueDrive</title><p style='font-family:sans-serif'>{message}</p>");
        var head = Encoding.ASCII.GetBytes(
            $"HTTP/1.1 {status}\r\nContent-Type: text/html; charset=utf-8\r\nContent-Length: {html.Length}\r\nConnection: close\r\nCache-Control: no-store\r\n\r\n");
        await stream.WriteAsync(head, ct);
        await stream.WriteAsync(html, ct);
    }

    /// <summary>A new access token; the refresh token rotates (the caller keeps the device id and secret it already has).</summary>
    public async Task<DeviceTokens> RefreshAsync(string refreshToken, CancellationToken ct = default)
    {
        var blueId = await BlueIdAsync(ct);
        return await BlueIdTokenAsync(blueId, new Dictionary<string, string>
        {
            ["grant_type"] = "refresh_token", ["refresh_token"] = refreshToken, ["client_id"] = blueId.ClientId, ["resource"] = blueId.Resource,
        }, ct);
    }

    /// <summary>BlueID: the code for tokens (public client, no secret).</summary>
    private Task<DeviceTokens> BlueIdExchangeAsync(BlueIdDesktopConfig c, string code, string verifier, string redirectUri, CancellationToken ct) =>
        BlueIdTokenAsync(c, new Dictionary<string, string>
        {
            ["grant_type"] = "authorization_code", ["code"] = code, ["code_verifier"] = verifier, ["redirect_uri"] = redirectUri,
            ["client_id"] = c.ClientId, ["resource"] = c.Resource,
        }, ct);

    /// <summary>This installation enrolled at BlueDrive with the tokens of a new sign-in.</summary>
    private async Task<DeviceTokens> EnrollAsync(DeviceTokens tokens, DeviceInfo device, CancellationToken ct)
    {
        using var enroll = new HttpRequestMessage(HttpMethod.Post, "api/v1/sync/devices/enroll")
        {
            Content = JsonContent.Create(new { name = device.Name, os = device.Os, appVersion = device.AppVersion, machineId = device.MachineId }),
        };
        enroll.Headers.Authorization = new AuthenticationHeaderValue("Bearer", tokens.AccessToken);
        using var res = await SendAsync(() => _http.SendAsync(enroll, ct));
        var text = await res.Content.ReadAsStringAsync(ct);
        if (res.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden)
            throw new SignInRequiredException(Detail(text) ?? Tr("Tài khoản này không dùng được BlueDrive Desktop."));
        if (!res.IsSuccessStatusCode) throw new Core.RemoteTransientException(Tr($"Máy chủ trả lỗi {(int)res.StatusCode} khi đăng ký thiết bị."));
        var dev = JsonDocument.Parse(text).RootElement;
        return tokens with { DeviceId = dev.GetProperty("deviceId").GetGuid(), DeviceSecret = dev.GetProperty("deviceSecret").GetString() };
    }

    private async Task<DeviceTokens> BlueIdTokenAsync(BlueIdDesktopConfig c, Dictionary<string, string> form, CancellationToken ct)
    {
        using var res = await SendAsync(() => BlueIdClient().PostAsync(c.TokenEndpoint, new FormUrlEncodedContent(form), ct));
        var text = await res.Content.ReadAsStringAsync(ct);
        // OAuth errors (RFC 6749 5.2): an expired, reused or revoked refresh token, a refused code — sign in again.
        if (res.StatusCode is HttpStatusCode.BadRequest or HttpStatusCode.Unauthorized)
        {
            string? description = null;
            try { description = JsonDocument.Parse(text).RootElement.TryGetProperty("error_description", out var d) ? d.GetString() : null; }
            catch (JsonException) { }
            throw new SignInRequiredException(description ?? Tr("Cần đăng nhập lại."));
        }
        if (!res.IsSuccessStatusCode) throw new Core.RemoteTransientException(Tr($"BlueID trả lỗi {(int)res.StatusCode} khi đăng nhập."));
        var t = JsonDocument.Parse(text).RootElement;
        var expiresIn = t.TryGetProperty("expires_in", out var e) && e.TryGetInt32(out var s) ? s : 300;
        return new DeviceTokens(t.GetProperty("access_token").GetString()!, t.TryGetProperty("refresh_token", out var r) ? r.GetString() ?? "" : "", expiresIn, Guid.Empty, null)
        {
            AccessExpiresAt = DateTime.UtcNow.AddSeconds(Math.Max(30, expiresIn - 30)),
        };
    }

    private static string? Detail(string problem)
    {
        try { return JsonDocument.Parse(problem).RootElement.TryGetProperty("detail", out var d) ? d.GetString() : null; }
        catch (JsonException) { return null; }
    }
}

/// <summary>Adds the device access token; refreshes it once on 401 (rotation). A failed refresh means "sign in again".</summary>
public sealed class DeviceAuthHandler(ITokenStore store, DesktopAuthenticator auth) : DelegatingHandler
{
    /// <summary>The enrolled installation (BlueID sign-in, "Thiết kế B4"): the server checks it belongs to the token's person and is active.</summary>
    public const string DeviceHeader = "X-BlueDrive-Device";
    private readonly SemaphoreSlim _refresh = new(1, 1);

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
    {
        var tokens = store.Load() ?? throw new SignInRequiredException(Tr("Chưa đăng nhập BlueDrive Desktop."));
        if (tokens.AccessExpiresAt <= DateTime.UtcNow) tokens = await RefreshAsync(tokens, ct);
        Stamp(request, tokens);
        var res = await base.SendAsync(request, ct);
        Revoked(res);
        if (res.StatusCode != HttpStatusCode.Unauthorized || request.Content is { } c && !CanResend(c)) return res;
        res.Dispose();
        tokens = await RefreshAsync(tokens, ct);
        using var retry = await CloneAsync(request, ct);
        Stamp(retry, tokens);
        var again = await base.SendAsync(retry, ct);
        Revoked(again);
        // Still refused with a fresh token: BlueID revoked the sign-in (contract 7.6) — sign in again, with the claims asked for.
        if (again.StatusCode == HttpStatusCode.Unauthorized && again.Headers.WwwAuthenticate.ToString() is var challenge && challenge.Contains("insufficient_claims"))
        {
            again.Dispose();
            throw new SignInRequiredException(Tr("Phiên đăng nhập đã bị thu hồi. Vui lòng đăng nhập lại."),
                System.Text.RegularExpressions.Regex.Match(challenge, "claims=\"([^\"]+)\"").Groups[1].Value is { Length: > 0 } claims ? claims : null);
        }
        return again;
    }

    private static void Stamp(HttpRequestMessage request, DeviceTokens tokens)
    {
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", tokens.AccessToken);
        // Messages, notifications and version notes of the server in the language of the app.
        request.Headers.AcceptLanguage.Clear();
        request.Headers.AcceptLanguage.ParseAdd(Language);
        request.Headers.Remove(DeviceHeader);
        if (tokens.DeviceId != Guid.Empty) request.Headers.TryAddWithoutValidation(DeviceHeader, tokens.DeviceId.ToString());
    }

    /// <summary>The server refuses this installation (revoked or wiped device): stop and ask for a new sign-in.</summary>
    private void Revoked(HttpResponseMessage res)
    {
        if (res.StatusCode != HttpStatusCode.Forbidden || !res.Headers.TryGetValues("X-BlueDrive-Device-Status", out var v) || !v.Contains("revoked")) return;
        res.Dispose();
        store.Clear();
        throw new SignInRequiredException(Tr("Thiết bị này đã bị thu hồi quyền truy cập. Vui lòng đăng nhập lại."));
    }

    public string? CurrentAccessToken() => store.Load()?.AccessToken;

    public async Task<DeviceTokens> RefreshAsync(DeviceTokens stale, CancellationToken ct)
    {
        await _refresh.WaitAsync(ct);
        try
        {
            var current = store.Load();
            if (current is not null && current.AccessToken != stale.AccessToken && current.AccessExpiresAt > DateTime.UtcNow) return current; // refreshed meanwhile
            try
            {
                var fresh = await auth.RefreshAsync((current ?? stale).RefreshToken, ct);
                // BlueID refreshes carry no device: the installation enrolled at sign-in stays.
                store.Save(fresh with
                {
                    DeviceId = fresh.DeviceId != Guid.Empty ? fresh.DeviceId : (current ?? stale).DeviceId,
                    DeviceSecret = fresh.DeviceSecret ?? (current ?? stale).DeviceSecret,
                });
                return store.Load()!;
            }
            catch (SignInRequiredException)
            {
                store.Clear();
                throw;
            }
        }
        finally { _refresh.Release(); }
    }

    private static bool CanResend(HttpContent c) => c is ByteArrayContent or StringContent or FormUrlEncodedContent || c is JsonContent;

    private static async Task<HttpRequestMessage> CloneAsync(HttpRequestMessage r, CancellationToken ct)
    {
        var clone = new HttpRequestMessage(r.Method, r.RequestUri) { Version = r.Version };
        foreach (var h in r.Headers) clone.Headers.TryAddWithoutValidation(h.Key, h.Value);
        if (r.Content is not null)
        {
            var bytes = await r.Content.ReadAsByteArrayAsync(ct);
            clone.Content = new ByteArrayContent(bytes);
            foreach (var h in r.Content.Headers) clone.Content.Headers.TryAddWithoutValidation(h.Key, h.Value);
        }
        return clone;
    }
}

public static class BlueDriveHttp
{
    /// <summary>HTTP client for the device: bearer + refresh, no automatic redirects (content redirects are followed explicitly).</summary>
    public static HttpClient Create(Uri server, ITokenStore store, DesktopAuthenticator auth, HttpMessageHandler? inner = null) =>
        new(new DeviceAuthHandler(store, auth)
        {
            InnerHandler = inner ?? CertificatePinning.Handler(),
        })
        { BaseAddress = Normalize(server), Timeout = TimeSpan.FromMinutes(10) };

    public static Uri Normalize(Uri server) => server.AbsoluteUri.EndsWith('/') ? server : new Uri(server.AbsoluteUri + "/");
}
