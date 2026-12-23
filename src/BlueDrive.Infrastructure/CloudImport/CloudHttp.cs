using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using BlueDrive.Application.Features.CloudImport;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace BlueDrive.Infrastructure.CloudImport;

public sealed class CloudMigrationOptions
{
    public const string Section = "Migration:Cloud";
    public string GoogleTokenUrl { get; set; } = "https://oauth2.googleapis.com/token";
    public string GoogleDriveUrl { get; set; } = "https://www.googleapis.com/drive/v3";
    public string DropboxTokenUrl { get; set; } = "https://api.dropboxapi.com/oauth2/token";
    public string DropboxApiUrl { get; set; } = "https://api.dropboxapi.com/2";
    public string DropboxContentUrl { get; set; } = "https://content.dropboxapi.com/2";
    public string BoxTokenUrl { get; set; } = "https://api.box.com/oauth2/token";
    public string BoxApiUrl { get; set; } = "https://api.box.com/2.0";
    /// <summary>Attempts of one call through throttling and transient failures.</summary>
    public int MaxAttempts { get; set; } = 8;
    public int MaxBackoffSeconds { get; set; } = 120;
}

public sealed class CloudStorage(IHttpClientFactory http, IOptions<CloudMigrationOptions> options, TimeProvider clock, ILogger<CloudStorage> logger) : ICloudStorage
{
    public const string ClientName = "cloudmigration";

    public ICloudReader Open(string provider, CloudCredential credential)
    {
        var calls = new CloudHttp(http.CreateClient(ClientName), options.Value, clock, logger);
        return provider switch
        {
            "google" => new GoogleReader(calls, credential, options.Value, clock),
            "dropbox" => new DropboxReader(calls, credential, options.Value),
            "box" => new BoxReader(calls, credential, options.Value),
            _ => throw new ArgumentOutOfRangeException(nameof(provider)),
        };
    }
}

/// <summary>Calls with tokens kept while they last; "too many requests" and passing failures are waited out (<c>Retry-After</c>, else growing pauses).</summary>
internal sealed class CloudHttp(HttpClient client, CloudMigrationOptions options, TimeProvider clock, ILogger logger) : IDisposable
{
    private readonly Dictionary<string, (string Token, DateTimeOffset Until)> _tokens = [];

    /// <summary>The access token for <paramref name="key"/>, asked again five minutes before it ends.</summary>
    public async Task<string> TokenAsync(string key, string url, Func<Dictionary<string, string>> form, CancellationToken ct)
    {
        if (_tokens.TryGetValue(key, out var kept) && kept.Until > clock.GetUtcNow().AddMinutes(5)) return kept.Token;
        using var response = await SendAsync(() => new HttpRequestMessage(HttpMethod.Post, url) { Content = new FormUrlEncodedContent(form()) }, ct, signIn: true);
        using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync(ct));
        var token = doc.RootElement.GetProperty("access_token").GetString()!;
        var seconds = doc.RootElement.TryGetProperty("expires_in", out var e) && e.TryGetInt32(out var s) ? s : 3600;
        _tokens[key] = (token, clock.GetUtcNow().AddSeconds(seconds));
        return token;
    }

    public async Task<JsonElement> JsonAsync(Func<Task<HttpRequestMessage>> build, CancellationToken ct)
    {
        using var response = await SendAsync(build, ct);
        await using var stream = await response.Content.ReadAsStreamAsync(ct);
        using var doc = await JsonDocument.ParseAsync(stream, cancellationToken: ct);
        return doc.RootElement.Clone();
    }

    /// <summary>The content from byte <paramref name="from"/> on; a server that sends the whole file is read up to there.</summary>
    public async Task<Stream> ContentAsync(Func<Task<HttpRequestMessage>> build, long from, CancellationToken ct)
    {
        var response = await SendAsync(async () =>
        {
            var r = await build();
            if (from > 0) r.Headers.Range = new RangeHeaderValue(from, null);
            return r;
        }, ct, streaming: true);
        var stream = new ResponseStream(await response.Content.ReadAsStreamAsync(ct), response);
        if (from > 0 && response.StatusCode != HttpStatusCode.PartialContent)
        {
            var buffer = new byte[81920];
            for (var left = from; left > 0;)
            {
                var n = await stream.ReadAsync(buffer.AsMemory(0, (int)Math.Min(buffer.Length, left)), ct);
                if (n == 0) throw new IOException("Tệp ở nguồn ngắn hơn phần đã tải.");
                left -= n;
            }
        }
        return stream;
    }

    private Task<HttpResponseMessage> SendAsync(Func<HttpRequestMessage> build, CancellationToken ct, bool signIn) => SendAsync(() => Task.FromResult(build()), ct, signIn: signIn);

    private async Task<HttpResponseMessage> SendAsync(Func<Task<HttpRequestMessage>> build, CancellationToken ct, bool streaming = false, bool signIn = false)
    {
        for (var attempt = 1; ; attempt++)
        {
            HttpResponseMessage? response = null;
            using var request = await build();
            try
            {
                response = await client.SendAsync(request, streaming ? HttpCompletionOption.ResponseHeadersRead : HttpCompletionOption.ResponseContentRead, ct);
            }
            catch (Exception e) when (e is HttpRequestException or TaskCanceledException && !ct.IsCancellationRequested)
            {
                if (attempt >= options.MaxAttempts) throw new CloudStorageException(0, "network", $"Không kết nối được tới {request.RequestUri!.Host}: {e.Message}");
                logger.LogWarning("{Host}: lỗi mạng ({Message}), thử lại lần {Attempt}", request.RequestUri!.Host, e.Message, attempt + 1);
            }
            TimeSpan? wait = null;
            if (response is not null)
            {
                // Box answers 202 while it prepares a file.
                if (response.IsSuccessStatusCode && response.StatusCode != HttpStatusCode.Accepted) return response;
                using (response)
                {
                    var status = (int)response.StatusCode;
                    var (code, message) = Read(await response.Content.ReadAsStringAsync(ct));
                    var busy = status is 202 or 408 or 429 or >= 500 || status == 403 && code is "rateLimitExceeded" or "userRateLimitExceeded";
                    if (!busy || attempt >= options.MaxAttempts)
                        throw new CloudStorageException(signIn && status is 400 or 403 ? 401 : status, code,
                            signIn ? $"Không đăng nhập được: {message}" : status is 401 ? $"Nguồn từ chối khoá đăng nhập: {message}" : $"Nguồn trả lỗi {status}: {message}");
                    wait = response.Headers.RetryAfter?.Delta ?? (response.Headers.RetryAfter?.Date is { } date ? date - clock.GetUtcNow() : null);
                }
            }
            var pause = wait ?? TimeSpan.FromSeconds(Math.Min(options.MaxBackoffSeconds, Math.Pow(2, attempt - 1)) * (0.5 + Random.Shared.NextDouble() / 2));
            if (pause > TimeSpan.Zero) await Task.Delay(pause, clock, ct);
        }
    }

    /// <summary>Code and message of the providers' error shapes: Google <c>error.errors[].reason</c>, OAuth <c>error_description</c>, Dropbox <c>error_summary</c>, Box <c>code</c>.</summary>
    private static (string Code, string Message) Read(string body)
    {
        try
        {
            using var doc = JsonDocument.Parse(body);
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object) return ("", Short(body));
            if (root.TryGetProperty("error", out var error) && error.ValueKind == JsonValueKind.Object && error.TryGetProperty("message", out var m))
            {
                var reason = error.TryGetProperty("errors", out var list) && list.ValueKind == JsonValueKind.Array && list.GetArrayLength() > 0 ? Str(list[0], "reason") : "";
                return (reason, Short(m.GetString() ?? ""));
            }
            if (Str(root, "error_description") is { Length: > 0 } description) return (Str(root, "error"), Short(description));
            if (Str(root, "error_summary") is { Length: > 0 } summary) return (summary.TrimEnd('.', '/'), Short(summary));
            return (Str(root, "code") is { Length: > 0 } code ? code : Str(root, "error"), Short(Str(root, "message") is { Length: > 0 } text ? text : body));
        }
        catch (JsonException)
        {
            return ("", Short(body));
        }
    }

    private static string Short(string text) => (text = text.Trim()).Length > 300 ? text[..300] : text;

    public static string Str(JsonElement e, string property) => e.ValueKind == JsonValueKind.Object && e.TryGetProperty(property, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString()! : "";
    public static DateTime? Date(JsonElement e, string property) =>
        DateTimeOffset.TryParse(Str(e, property), System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.AssumeUniversal, out var d) ? d.UtcDateTime : null;
    public static IEnumerable<JsonElement> Items(JsonElement e, string property) => e.TryGetProperty(property, out var v) && v.ValueKind == JsonValueKind.Array ? v.EnumerateArray() : [];

    public void Dispose() => client.Dispose();

    /// <summary>Closes the answer with its content.</summary>
    private sealed class ResponseStream(Stream inner, HttpResponseMessage response) : Stream
    {
        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
        public override int Read(byte[] buffer, int offset, int count) => inner.Read(buffer, offset, count);
        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken ct = default) => inner.ReadAsync(buffer, ct);
        public override void Flush() { }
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
