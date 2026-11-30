using System.Diagnostics;
using System.Net;
using System.Text;
using BlueDrive.Sync.Client;
using BlueDrive.Sync.Core;
using FluentAssertions;

namespace BlueDrive.Sync.Tests;

/// <summary>BlueDrive.Sync.Client without a server: PKCE loopback sign-in, bandwidth limit, streaming hash.</summary>
public class ClientTests
{
    /// <summary>Answers /api/v1/connect/token like the server; records the form it received.</summary>
    private sealed class TokenEndpoint : HttpMessageHandler
    {
        public Dictionary<string, string> Form = [];

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            // A server with the built-in sign-in: it does not know the BlueID desktop configuration.
            if (request.Method == HttpMethod.Get && request.RequestUri!.AbsolutePath == "/api/v1/auth/desktop") return new HttpResponseMessage(HttpStatusCode.NotFound);
            Form = (await request.Content!.ReadAsStringAsync(ct)).Split('&').Select(p => p.Split('='))
                .ToDictionary(p => WebUtility.UrlDecode(p[0]), p => WebUtility.UrlDecode(p[1]));
            if (Form["grant_type"] == "refresh_token" && Form["refresh_token"] == "dead")
                return new HttpResponseMessage(HttpStatusCode.BadRequest)
                    { Content = new StringContent("""{"error":"invalid_grant","error_description":"Thiết bị đã bị thu hồi."}""") };
            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent($$"""{"access_token":"at-{{Guid.NewGuid()}}","refresh_token":"rt-2","expires_in":900,"token_type":"Bearer","device_id":"{{Guid.Empty}}","device_secret":"s"}"""),
            };
        }
    }

    [Fact]
    public async Task Pkce_loopback_sign_in_receives_the_code_and_exchanges_it_with_the_verifier()
    {
        var endpoint = new TokenEndpoint();
        var auth = new DesktopAuthenticator(new Uri("https://bluedrive.example/"), endpoint);
        Uri? opened = null;
        using var browser = new HttpClient();
        var signIn = auth.SignInAsync(new DeviceInfo("PC-1", "Windows 11", "1.0.0", "m"), u => opened = u, TimeSpan.FromSeconds(20));

        // What the browser does after the user signs in on the web: the server redirects to the loopback address.
        while (opened is null) await Task.Delay(10);
        var q = System.Web.HttpUtility.ParseQueryString(opened.Query);
        opened.AbsolutePath.Should().Be("/connect/authorize");
        q["client_id"].Should().Be("bluedrive-desktop");
        q["code_challenge_method"].Should().Be("S256");
        var redirect = new Uri(q["redirect_uri"]!);
        redirect.Host.Should().Be("127.0.0.1");
        (await browser.GetAsync(new Uri(redirect, "/favicon.ico"))).StatusCode.Should().Be(HttpStatusCode.NotFound);
        var page = await browser.GetStringAsync($"{redirect}?code=abc&state={Uri.EscapeDataString(q["state"]!)}");
        page.Should().Contain("Đã đăng nhập BlueDrive Desktop");

        var tokens = await signIn;
        tokens.RefreshToken.Should().Be("rt-2");
        endpoint.Form["code"].Should().Be("abc");
        endpoint.Form["redirect_uri"].Should().Be(redirect.ToString());
        // The challenge sent to the browser is S256(verifier).
        DesktopAuthenticator.Base64Url(System.Security.Cryptography.SHA256.HashData(Encoding.ASCII.GetBytes(endpoint.Form["code_verifier"])))
            .Should().Be(q["code_challenge"]);
    }

    /// <summary>A BlueDrive server that signs people in through BlueID, and BlueID itself (discovery, token endpoint) — one handler.</summary>
    private sealed class BlueIdWorld : HttpMessageHandler
    {
        public List<Dictionary<string, string>> TokenForms { get; } = [];
        public string? EnrolledWith;
        public string? EnrollBody;
        public string? DeviceHeaderSeen;
        public bool RevokeDevice;
        public readonly Guid DeviceId = Guid.NewGuid();

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            var u = request.RequestUri!;
            if (u.Host == "drive.example" && u.AbsolutePath == "/api/v1/auth/desktop")
                return Json("""{"issuer":"https://id.example/","clientId":"bluedrive-desktop","resource":"https://api.drive.example","scopes":"openid profile email offline_access drive.read drive.write","redirectPath":"/oauth/callback"}""");
            if (u.Host == "id.example" && u.AbsolutePath == "/.well-known/openid-configuration")
                return Json("""{"issuer":"https://id.example/","authorization_endpoint":"https://id.example/connect/authorize","token_endpoint":"https://id.example/connect/token"}""");
            if (u.Host == "id.example" && u.AbsolutePath == "/connect/token")
            {
                var form = (await request.Content!.ReadAsStringAsync(ct)).Split('&').Select(p => p.Split('='))
                    .ToDictionary(p => WebUtility.UrlDecode(p[0]), p => WebUtility.UrlDecode(p[1]));
                TokenForms.Add(form);
                if (form.GetValueOrDefault("refresh_token") == "reused")
                    return new HttpResponseMessage(HttpStatusCode.BadRequest) { Content = new StringContent("""{"error":"invalid_grant","error_description":"Refresh token đã dùng."}""") };
                return Json($$"""{"access_token":"at-{{TokenForms.Count}}","refresh_token":"rt-{{TokenForms.Count}}","expires_in":900,"token_type":"Bearer"}""");
            }
            if (u.Host == "drive.example" && u.AbsolutePath == "/api/v1/sync/devices/enroll")
            {
                EnrolledWith = request.Headers.Authorization?.Parameter;
                EnrollBody = await request.Content!.ReadAsStringAsync(ct);
                return Json($$"""{"deviceId":"{{DeviceId}}","deviceSecret":"secret-1"}""");
            }
            if (u.Host == "drive.example" && u.AbsolutePath == "/api/v1/sync/roots")
            {
                DeviceHeaderSeen = request.Headers.TryGetValues(DeviceAuthHandler.DeviceHeader, out var v) ? v.Single() : null;
                if (!RevokeDevice) return Json("[]");
                var refused = new HttpResponseMessage(HttpStatusCode.Forbidden) { Content = new StringContent("""{"detail":"Thiết bị đã bị thu hồi."}""") };
                refused.Headers.Add("X-BlueDrive-Device-Status", "revoked");
                return refused;
            }
            return new HttpResponseMessage(HttpStatusCode.NotFound);
        }

        private static HttpResponseMessage Json(string body) => new(HttpStatusCode.OK) { Content = new StringContent(body, Encoding.UTF8, "application/json") };
    }

    [Fact]
    public async Task With_BlueID_the_desktop_signs_in_at_BlueID_as_a_public_client_and_enrols_the_installation()
    {
        var world = new BlueIdWorld();
        var auth = new DesktopAuthenticator(new Uri("https://drive.example/"), world);
        Uri? opened = null;
        var signIn = auth.SignInAsync(new DeviceInfo("PC-1", "Windows 11", "1.0.0", "m-1"), u => opened = u, TimeSpan.FromSeconds(20), claims:
            DesktopAuthenticator.Base64Url(Encoding.UTF8.GetBytes("""{"access_token":{"nbf":{"essential":true,"value":"1795000000"}}}""")));
        var started = DateTime.UtcNow;
        while (opened is null && !signIn.IsCompleted && DateTime.UtcNow - started < TimeSpan.FromSeconds(10)) await Task.Delay(10);
        opened.Should().NotBeNull(await Faulted(signIn));

        // The browser opens the server's sign-in page at once (the server sends it on to BlueID): PKCE S256, the loopback /oauth/callback
        // registered at BlueID, and the re-challenge to pass on.
        opened!.GetLeftPart(UriPartial.Path).Should().Be("https://drive.example/connect/authorize");
        var q = System.Web.HttpUtility.ParseQueryString(opened.Query);
        q["code_challenge_method"].Should().Be("S256");
        q["claims"].Should().NotBeNullOrEmpty();
        var redirect = new Uri(q["redirect_uri"]!);
        redirect.Host.Should().Be("127.0.0.1");
        redirect.AbsolutePath.Should().Be("/oauth/callback");
        using var browser = new HttpClient();
        (await browser.GetStringAsync($"{redirect}?code=abc&state={Uri.EscapeDataString(q["state"]!)}")).Should().Contain("Đã đăng nhập BlueDrive Desktop");

        var tokens = await signIn;
        var exchange = world.TokenForms.Single();
        exchange["grant_type"].Should().Be("authorization_code");
        exchange["client_id"].Should().Be("bluedrive-desktop");
        exchange.Should().NotContainKey("client_secret", "a public client has no secret");
        exchange["resource"].Should().Be("https://api.drive.example");
        DesktopAuthenticator.Base64Url(System.Security.Cryptography.SHA256.HashData(Encoding.ASCII.GetBytes(exchange["code_verifier"]))).Should().Be(q["code_challenge"]);
        world.EnrolledWith.Should().Be("at-1", "the installation is enrolled with the BlueID token");
        world.EnrollBody.Should().Contain("m-1");
        tokens.DeviceId.Should().Be(world.DeviceId);
        tokens.DeviceSecret.Should().Be("secret-1");
        tokens.RefreshToken.Should().Be("rt-1");

        // Calls carry the device; a refresh rotates the refresh token at BlueID and keeps the device.
        var store = new MemoryTokenStore();
        store.Save(tokens with { AccessExpiresAt = DateTime.UtcNow.AddMinutes(-1) });
        using var api = BlueDriveHttp.Create(new Uri("https://drive.example/"), store, auth, world);
        (await api.GetAsync("api/v1/sync/roots")).StatusCode.Should().Be(HttpStatusCode.OK);
        world.DeviceHeaderSeen.Should().Be(world.DeviceId.ToString());
        world.TokenForms.Last()["grant_type"].Should().Be("refresh_token");
        world.TokenForms.Last()["refresh_token"].Should().Be("rt-1");
        store.Load()!.RefreshToken.Should().Be("rt-2");
        store.Load()!.DeviceId.Should().Be(world.DeviceId);
        store.Load()!.DeviceSecret.Should().Be("secret-1");

        // The device revoked at BlueDrive: sync stops and asks for a new sign-in.
        world.RevokeDevice = true;
        await FluentActions.Awaiting(() => api.GetAsync("api/v1/sync/roots")).Should().ThrowAsync<SignInRequiredException>();
        store.Load().Should().BeNull();
    }

    private static async Task<string> Faulted(Task t)
    {
        if (!t.IsCompleted) return "";
        try { await t; return ""; }
        catch (Exception e) { return e.ToString(); }
    }

    [Fact]
    public async Task Callback_with_a_wrong_state_is_refused()
    {
        var auth = new DesktopAuthenticator(new Uri("https://bluedrive.example/"), new TokenEndpoint());
        Uri? opened = null;
        var signIn = auth.SignInAsync(new DeviceInfo("PC-1", "Windows 11", "1.0.0", "m"), u => opened = u, TimeSpan.FromSeconds(20));
        while (opened is null) await Task.Delay(10);
        var redirect = System.Web.HttpUtility.ParseQueryString(opened.Query)["redirect_uri"];
        using var browser = new HttpClient();
        await browser.GetStringAsync($"{redirect}?code=abc&state=forged");
        await FluentActions.Awaiting(() => signIn).Should().ThrowAsync<SignInRequiredException>();
    }

    [Fact]
    public async Task Failed_refresh_clears_the_tokens()
    {
        var auth = new DesktopAuthenticator(new Uri("https://bluedrive.example/"), new TokenEndpoint());
        var store = new MemoryTokenStore();
        store.Save(new DeviceTokens("old", "dead", 900, Guid.Empty, "s") { AccessExpiresAt = DateTime.UtcNow.AddMinutes(-1) });
        var handler = new DeviceAuthHandler(store, auth);
        await FluentActions.Awaiting(() => handler.RefreshAsync(store.Load()!, CancellationToken.None)).Should().ThrowAsync<SignInRequiredException>();
        store.Load().Should().BeNull();
    }

    [Fact]
    public async Task Bandwidth_limit_paces_reads_and_can_be_lifted()
    {
        var limiter = new BandwidthLimiter(200 * 1024);
        await using var s = new ThrottledStream(new MemoryStream(new byte[600 * 1024]), limiter);
        var watch = Stopwatch.StartNew();
        await s.CopyToAsync(Stream.Null);
        // 600 KB at 200 KB/s with a one-second burst allowance: at least ~2 s.
        watch.Elapsed.Should().BeGreaterThan(TimeSpan.FromSeconds(1.7));

        limiter.BytesPerSecond = 0;
        await using var fast = new ThrottledStream(new MemoryStream(new byte[5 * 1024 * 1024]), limiter);
        watch.Restart();
        await fast.CopyToAsync(Stream.Null);
        watch.Elapsed.Should().BeLessThan(TimeSpan.FromSeconds(1));
    }

    [Fact]
    public async Task Streaming_hash_matches_the_engine_hash()
    {
        var data = Encoding.UTF8.GetBytes(string.Concat(Enumerable.Repeat("Báo cáo dân số ", 200_000)));
        (await ContentHash.Sha256Async(new MemoryStream(data))).Should().Be(Content.Hash(data));
    }

    [Fact]
    public void Certificate_pinning_accepts_only_the_pinned_server_key()
    {
        using var key = System.Security.Cryptography.RSA.Create(2048);
        var req = new System.Security.Cryptography.X509Certificates.CertificateRequest("CN=bluedrive.noi-bo", key,
            System.Security.Cryptography.HashAlgorithmName.SHA256, System.Security.Cryptography.RSASignaturePadding.Pkcs1);
        using var cert = req.CreateSelfSigned(DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddDays(30));
        var old = CertificatePinning.Pins;
        try
        {
            CertificatePinning.Pins = [];
            CertificatePinning.Validate(cert, null, System.Net.Security.SslPolicyErrors.None).Should().BeTrue("no pins: normal TLS validation only");
            CertificatePinning.Validate(cert, null, System.Net.Security.SslPolicyErrors.RemoteCertificateChainErrors).Should().BeFalse();
            CertificatePinning.Pins = ["AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA="];
            CertificatePinning.Validate(cert, null, System.Net.Security.SslPolicyErrors.None).Should().BeFalse("another key");
            CertificatePinning.Pins = [" " + CertificatePinning.SpkiSha256(cert) + " "];
            CertificatePinning.Validate(cert, null, System.Net.Security.SslPolicyErrors.None).Should().BeTrue();
            CertificatePinning.Validate(cert, null, System.Net.Security.SslPolicyErrors.RemoteCertificateNameMismatch).Should().BeFalse("a pin never overrides TLS errors");
        }
        finally { CertificatePinning.Pins = old; }
    }

    [Fact]
    public async Task FastCdc_cuts_stable_boundaries_so_an_insertion_only_changes_nearby_chunks()
    {
        var data = new byte[8 * 1024 * 1024];
        new Random(7).NextBytes(data);
        var chunks = await FastCdc.SplitAllAsync(new MemoryStream(data));
        chunks.Sum(c => (long)c.Length).Should().Be(data.Length);
        chunks.SkipLast(1).Should().OnlyContain(c => c.Length >= FastCdc.MinSize && c.Length <= FastCdc.MaxSize);
        chunks.Select(c => c.Offset).Should().BeInAscendingOrder();
        (await FastCdc.SplitAllAsync(new MemoryStream(data))).Should().Equal(chunks, "deterministic (client and server must agree)");

        // 100 bytes inserted near the start: boundaries resynchronise, almost every chunk is still known.
        var inserted = data[..1000].Concat(new byte[100]).Concat(data[1000..]).ToArray();
        var after = await FastCdc.SplitAllAsync(new MemoryStream(inserted));
        var known = chunks.Select(c => c.Hash).ToHashSet();
        after.Count(c => !known.Contains(c.Hash)).Should().BeLessThanOrEqualTo(2);
    }
}
