using System.Net;
using System.Net.Http.Headers;
using System.Runtime.CompilerServices;
using System.Text.Json;
using BlueDrive.Application.Features.M365;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace BlueDrive.Infrastructure.M365;

public sealed class M365Options
{
    public const string Section = "Migration:M365";
    public string GraphBaseUrl { get; set; } = "https://graph.microsoft.com/v1.0";
    public string LoginBaseUrl { get; set; } = "https://login.microsoftonline.com";
    /// <summary>Attempts of one call through throttling and transient failures.</summary>
    public int MaxAttempts { get; set; } = 8;
    /// <summary>Longest wait without a Retry-After (exponential back-off is capped here).</summary>
    public int MaxBackoffSeconds { get; set; } = 300;
    /// <summary>Bytes per download range.</summary>
    public int ChunkBytes { get; set; } = 10 * 1024 * 1024;
}

/// <summary>
/// Microsoft Graph over plain HTTP (no Microsoft client library): the token from the v2.0 token endpoint (client credentials), calls decorated
/// with the User-Agent Microsoft asks ISVs for, 429/503/504 waited out (<c>Retry-After</c>, else exponential back-off with jitter).
/// </summary>
public sealed class GraphClient(IHttpClientFactory http, IOptions<M365Options> options, TimeProvider clock, ILogger<GraphClient> logger) : IM365Graph
{
    public const string ClientName = "m365graph";
    private static readonly string UserAgent = $"ISV|BlueStar|BlueDrive/{typeof(GraphClient).Assembly.GetName().Version?.ToString(3) ?? "1.0.0"}";
    private M365Options O => options.Value;

    public int ChunkBytes => Math.Max(64 * 1024, O.ChunkBytes);

    private HttpClient Client()
    {
        var c = http.CreateClient(ClientName);
        c.DefaultRequestHeaders.UserAgent.Clear();
        c.DefaultRequestHeaders.TryAddWithoutValidation("User-Agent", UserAgent);
        return c;
    }

    public async Task SignInAsync(M365Session session, CancellationToken ct)
    {
        if (session.AccessToken is not null && session.TokenExpiresAt > clock.GetUtcNow().AddMinutes(5)) return;
        var tokenEndpoint = $"{O.LoginBaseUrl.TrimEnd('/')}/{Uri.EscapeDataString(session.DirectoryId)}/oauth2/v2.0/token";
        var form = new Dictionary<string, string>
        {
            ["client_id"] = session.ClientId,
            ["scope"] = "https://graph.microsoft.com/.default",
            ["grant_type"] = "client_credentials",
        };
        if (session.Certificate is { } certificate)
        {
            form["client_assertion_type"] = "urn:ietf:params:oauth:client-assertion-type:jwt-bearer";
            form["client_assertion"] = M365Credentials.ClientAssertion(certificate, session.ClientId, tokenEndpoint, clock.GetUtcNow());
        }
        else form["client_secret"] = session.SecretForTokenRequest ?? throw new M365GraphException(0, "auth_failed", "Kết nối chưa có chứng chỉ hay client secret.");
        using var request = new HttpRequestMessage(HttpMethod.Post, tokenEndpoint) { Content = new FormUrlEncodedContent(form) };
        HttpResponseMessage response;
        try
        {
            response = await Client().SendAsync(request, ct);
        }
        catch (HttpRequestException e)
        {
            throw new M365GraphException(0, "auth_failed", $"Không kết nối được tới máy chủ đăng nhập Microsoft: {e.Message}");
        }
        using (response)
        {
            var body = await response.Content.ReadAsStringAsync(ct);
            if (!response.IsSuccessStatusCode)
            {
                var description = TryRead(body, "error_description") ?? TryRead(body, "error") ?? response.ReasonPhrase ?? "";
                // AADSTS… first line only: the rest is trace and correlation ids.
                throw new M365GraphException((int)response.StatusCode, "auth_failed", description.Split('\n')[0].Trim());
            }
            using var doc = JsonDocument.Parse(body);
            session.AccessToken = doc.RootElement.GetProperty("access_token").GetString();
            var seconds = doc.RootElement.TryGetProperty("expires_in", out var e) && e.TryGetInt32(out var s) ? s : 3600;
            session.TokenExpiresAt = clock.GetUtcNow().AddSeconds(seconds);
        }
    }

    public async Task<JsonElement> GetAsync(M365Session session, string pathOrUrl, CancellationToken ct)
    {
        using var response = await SendAsync(session, () => new HttpRequestMessage(HttpMethod.Get, Url(pathOrUrl)), authorize: true, ct);
        await using var stream = await response.Content.ReadAsStreamAsync(ct);
        using var doc = await JsonDocument.ParseAsync(stream, cancellationToken: ct);
        return doc.RootElement.Clone();
    }

    public async IAsyncEnumerable<JsonElement> PagesAsync(M365Session session, string pathOrUrl, [EnumeratorCancellation] CancellationToken ct)
    {
        string? next = pathOrUrl;
        while (next is not null)
        {
            var page = await GetAsync(session, next, ct);
            yield return page;
            next = page.TryGetProperty("@odata.nextLink", out var n) ? n.GetString() : null;
        }
    }

    public async Task<Uri> DownloadUrlAsync(M365Session session, string contentPath, CancellationToken ct)
    {
        using var response = await SendAsync(session, () => new HttpRequestMessage(HttpMethod.Get, Url(contentPath)), authorize: true, ct, redirectOk: true);
        return response.Headers.Location ?? throw new M365GraphException((int)response.StatusCode, "no_redirect", "Graph không trả địa chỉ tải tệp.");
    }

    public async Task<Stream> DownloadRangeAsync(M365Session session, Uri url, long from, long to, CancellationToken ct)
    {
        var response = await SendAsync(session, () =>
        {
            var r = new HttpRequestMessage(HttpMethod.Get, url);
            r.Headers.Range = new RangeHeaderValue(from, to);
            return r;
        }, authorize: false, ct, streaming: true);
        // 200 instead of 206: the server sent the whole file (allowed by the documentation); skip to the range asked.
        var stream = await response.Content.ReadAsStreamAsync(ct);
        if (response.StatusCode == HttpStatusCode.OK && from > 0) await SkipAsync(stream, from, ct);
        return new ResponseStream(stream, response);
    }

    private async Task<HttpResponseMessage> SendAsync(M365Session session, Func<HttpRequestMessage> build, bool authorize, CancellationToken ct,
        bool redirectOk = false, bool streaming = false)
    {
        for (var attempt = 1; ; attempt++)
        {
            if (authorize) await SignInAsync(session, ct);
            using var request = build();
            if (authorize) request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", session.AccessToken);
            HttpResponseMessage? response = null;
            TimeSpan? wait = null;
            try
            {
                response = await Client().SendAsync(request, streaming ? HttpCompletionOption.ResponseHeadersRead : HttpCompletionOption.ResponseContentRead, ct);
            }
            catch (HttpRequestException e) when (attempt < O.MaxAttempts)
            {
                logger.LogWarning("Graph: lỗi mạng ({Message}), thử lại lần {Attempt}", e.Message, attempt + 1);
            }
            catch (TaskCanceledException) when (!ct.IsCancellationRequested && attempt < O.MaxAttempts)
            {
                logger.LogWarning("Graph: hết thời gian chờ, thử lại lần {Attempt}", attempt + 1);
            }
            if (response is not null)
            {
                var status = (int)response.StatusCode;
                if (response.IsSuccessStatusCode || (redirectOk && status is 301 or 302 or 303 or 307)) return response;
                if (status == 401 && authorize && attempt == 1)
                {
                    // The token expired early or was revoked: sign in again once.
                    session.AccessToken = null;
                    response.Dispose();
                    continue;
                }
                if (status is 429 or 503 or 504 && attempt < O.MaxAttempts)
                {
                    session.CountThrottle();
                    wait = RetryAfter(response);
                    response.Dispose();
                }
                else
                {
                    var body = await response.Content.ReadAsStringAsync(ct);
                    var location = response.Headers.Location?.ToString();
                    response.Dispose();
                    var code = TryReadError(body, "code") ?? status.ToString();
                    var message = TryReadError(body, "message") ?? $"Graph trả {status}.";
                    throw new M365GraphException(status, code, message, location);
                }
            }
            if (attempt >= O.MaxAttempts) throw new M365GraphException(503, "throttled", "Microsoft Graph vẫn từ chối sau nhiều lần thử (điều tiết).");
            wait ??= Backoff(attempt);
            await Task.Delay(wait.Value, clock, ct);
        }
    }

    private TimeSpan? RetryAfter(HttpResponseMessage response)
    {
        var header = response.Headers.RetryAfter;
        if (header?.Delta is { } delta) return delta;
        if (header?.Date is { } date) return date - clock.GetUtcNow() is { } d && d > TimeSpan.Zero ? d : TimeSpan.Zero;
        return null;
    }

    private TimeSpan Backoff(int attempt)
    {
        var seconds = Math.Min(O.MaxBackoffSeconds, Math.Pow(2, attempt));
        return TimeSpan.FromSeconds(seconds * (0.5 + Random.Shared.NextDouble() / 2));
    }

    private string Url(string pathOrUrl) =>
        pathOrUrl.StartsWith("https://", StringComparison.OrdinalIgnoreCase) || pathOrUrl.StartsWith("http://", StringComparison.OrdinalIgnoreCase)
            ? pathOrUrl
            : $"{O.GraphBaseUrl.TrimEnd('/')}/{pathOrUrl.TrimStart('/')}";

    private static async Task SkipAsync(Stream stream, long count, CancellationToken ct)
    {
        var buffer = new byte[81920];
        while (count > 0)
        {
            var n = await stream.ReadAsync(buffer.AsMemory(0, (int)Math.Min(buffer.Length, count)), ct);
            if (n == 0) break;
            count -= n;
        }
    }

    private static string? TryRead(string body, string property)
    {
        try
        {
            using var doc = JsonDocument.Parse(body);
            return doc.RootElement.TryGetProperty(property, out var v) ? v.GetString() : null;
        }
        catch (JsonException) { return null; }
    }

    private static string? TryReadError(string body, string property)
    {
        try
        {
            using var doc = JsonDocument.Parse(body);
            return doc.RootElement.TryGetProperty("error", out var e) && e.ValueKind == JsonValueKind.Object && e.TryGetProperty(property, out var v) ? v.GetString() : null;
        }
        catch (JsonException) { return null; }
    }

    /// <summary>The body of a ranged download: disposing it releases the response.</summary>
    private sealed class ResponseStream(Stream inner, HttpResponseMessage response) : Stream
    {
        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
        public override void Flush() { }
        public override int Read(byte[] buffer, int offset, int count) => inner.Read(buffer, offset, count);
        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken ct = default) => inner.ReadAsync(buffer, ct);
        public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken ct) => inner.ReadAsync(buffer, offset, count, ct);
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                inner.Dispose();
                response.Dispose();
            }
            base.Dispose(disposing);
        }
    }
}
