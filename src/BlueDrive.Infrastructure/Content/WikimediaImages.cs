using System.Net;
using System.Text.Json;
using System.Text.RegularExpressions;
using BlueDrive.Application.Features.Pages;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Logging;

namespace BlueDrive.Infrastructure.Content;

/// <summary>
/// Pictures of Wikimedia Commons for the image picker (SP-092). "haslicense:unrestricted" = public domain and CC0; pictures with other
/// restrictions (a person's likeness, a trade mark) are left out. The browser never calls Wikimedia: thumbnails come through this server,
/// from Wikimedia's two picture hosts only, no redirects, with a size limit.
/// </summary>
public sealed partial class WikimediaImages(IHttpClientFactory http, IMemoryCache cache, ILogger<WikimediaImages> log) : IWebImageSource
{
    public const string ClientName = "web-images";
    public const int PageSize = 24;
    private const int MaxBytes = 20 * 1024 * 1024;
    // Widths Wikimedia keeps ready.
    private const int ThumbnailWidth = 330;
    private const int ImageWidth = 1920;
    private const string Api = "https://commons.wikimedia.org/w/api.php?action=query&format=json&formatversion=2&prop=imageinfo"
        + "&iiprop=url%7Cextmetadata%7Csize%7Cmime&iiextmetadatafilter=LicenseShortName%7CRestrictions%7CArtist%7CAttributionRequired";
    private static readonly string[] Hosts = ["upload.wikimedia.org", "thumb.wikimedia.org"];
    private static readonly string[] Types = ["image/jpeg", "image/png", "image/webp"];

    public async Task<WebImageResults?> SearchAsync(string text, int offset, CancellationToken ct)
    {
        var key = $"web-images:{offset}:{text.ToLowerInvariant()}";
        if (cache.TryGetValue(key, out WebImageResults? known)) return known;
        // The typed words are plain words: the search's own operators ("incategory:", quotes, "-") are taken out.
        var words = Operators().Replace(text, " ").Trim();
        if (words.Length == 0) return new WebImageResults([], null);
        var url = $"{Api}&iiurlwidth={ThumbnailWidth}&generator=search&gsrnamespace=6&gsrlimit={PageSize}&gsroffset={offset}"
                  + $"&gsrsearch={Uri.EscapeDataString($"filetype:bitmap haslicense:unrestricted filew:>1200 {words}")}";
        using var doc = await QueryAsync(url, ct);
        if (doc is null) return null;
        var pages = Pages(doc).OrderBy(p => p.TryGetProperty("index", out var i) ? i.GetInt32() : 0);
        var items = pages.Select(Read).OfType<WebImage>().ToList();
        int? next = doc.RootElement.TryGetProperty("continue", out var c) && c.TryGetProperty("gsroffset", out var o) ? o.GetInt32() : null;
        var result = new WebImageResults(items, next);
        cache.Set(key, result, TimeSpan.FromMinutes(30));
        return result;
    }

    public async Task<WebImageContent?> ThumbnailAsync(string url, CancellationToken ct) =>
        Uri.TryCreate(url, UriKind.Absolute, out var uri) ? await DownloadAsync(uri, ct) : null;

    public async Task<WebImageContent?> ImageAsync(long id, CancellationToken ct)
    {
        using var doc = await QueryAsync($"{Api}&iiurlwidth={ImageWidth}&pageids={id}", ct);
        // Asked again, not trusted from the browser: the picture must still be free to use.
        var found = doc is null ? null : Pages(doc).Select(Read).FirstOrDefault(x => x is not null);
        return found is not null && Uri.TryCreate(found.ThumbnailUrl, UriKind.Absolute, out var uri) ? await DownloadAsync(uri, ct) : null;
    }

    private static IEnumerable<JsonElement> Pages(JsonDocument doc) =>
        doc.RootElement.TryGetProperty("query", out var q) && q.TryGetProperty("pages", out var p) ? p.EnumerateArray() : [];

    private static WebImage? Read(JsonElement page)
    {
        if (!page.TryGetProperty("imageinfo", out var infos) || infos.GetArrayLength() == 0) return null;
        var info = infos[0];
        var meta = info.TryGetProperty("extmetadata", out var m) ? m : default;
        string? Meta(string name) => meta.ValueKind == JsonValueKind.Object && meta.TryGetProperty(name, out var v) && v.TryGetProperty("value", out var s) ? Plain(s.ToString()) : null;
        if (!Types.Contains(info.GetProperty("mime").GetString()) || !string.IsNullOrEmpty(Meta("Restrictions"))) return null;
        var license = Meta("LicenseShortName");
        if (license is null || Meta("AttributionRequired") is "true" || !Free().IsMatch(license)) return null;
        if (!info.TryGetProperty("thumburl", out var thumb) || thumb.GetString() is not { } thumbnail) return null;
        var title = page.GetProperty("title").GetString() ?? "";
        title = Path.GetFileNameWithoutExtension(title.StartsWith("File:", StringComparison.Ordinal) ? title[5..] : title);
        return new WebImage(page.GetProperty("pageid").GetInt64(), title, Meta("Artist"), license, info.GetProperty("descriptionurl").GetString() ?? "",
            info.GetProperty("width").GetInt32(), info.GetProperty("height").GetInt32(), thumbnail);
    }

    private async Task<JsonDocument?> QueryAsync(string url, CancellationToken ct)
    {
        // Wikimedia's search often answers "too busy" and works a moment later.
        for (var attempt = 0; attempt < 3; attempt++)
        {
            if (attempt > 0) await Task.Delay(TimeSpan.FromSeconds(attempt), ct);
            try
            {
                using var response = await http.CreateClient(ClientName).GetAsync(url, ct);
                if (!response.IsSuccessStatusCode)
                {
                    log.LogInformation("Web image search answered {Status}", (int)response.StatusCode);
                    if (response.StatusCode == HttpStatusCode.TooManyRequests) return null;
                    continue;
                }
                var doc = JsonDocument.Parse(await response.Content.ReadAsByteArrayAsync(ct));
                if (!doc.RootElement.TryGetProperty("error", out var error)) return doc;
                log.LogInformation("Web image search refused: {Code}", error.TryGetProperty("code", out var code) ? code.GetString() : "");
                doc.Dispose();
            }
            catch (Exception e) when (e is HttpRequestException or JsonException or IOException || e is TaskCanceledException && !ct.IsCancellationRequested)
            {
                log.LogInformation("Web image search failed: {Message}", e.Message);
            }
        }
        return null;
    }

    private async Task<WebImageContent?> DownloadAsync(Uri uri, CancellationToken ct)
    {
        if (uri.Scheme != Uri.UriSchemeHttps || !uri.IsDefaultPort || !Hosts.Contains(uri.Host)) return null;
        try
        {
            using var response = await http.CreateClient(ClientName).GetAsync(uri, HttpCompletionOption.ResponseHeadersRead, ct);
            var type = response.Content.Headers.ContentType?.MediaType;
            if (!response.IsSuccessStatusCode || !Types.Contains(type) || response.Content.Headers.ContentLength > MaxBytes) return null;
            await using var stream = await response.Content.ReadAsStreamAsync(ct);
            using var copy = new MemoryStream();
            var buffer = new byte[81920];
            int n;
            while ((n = await stream.ReadAsync(buffer, ct)) > 0)
            {
                if (copy.Length + n > MaxBytes) return null;
                copy.Write(buffer, 0, n);
            }
            return new WebImageContent(copy.ToArray(), type!);
        }
        catch (Exception e) when (e is HttpRequestException or IOException || e is TaskCanceledException && !ct.IsCancellationRequested)
        {
            log.LogInformation("Web image download failed: {Message}", e.Message);
            return null;
        }
    }

    private static string? Plain(string html)
    {
        var text = Spaces().Replace(WebUtility.HtmlDecode(Tags().Replace(html, "")), " ").Trim();
        return text.Length == 0 ? null : text.Length > 200 ? text[..200] : text;
    }

    [GeneratedRegex("^(public domain|cc0|pd\\b|no restrictions)", RegexOptions.IgnoreCase)]
    private static partial Regex Free();

    [GeneratedRegex("[^\\p{L}\\p{M}\\p{N}\\s]+")]
    private static partial Regex Operators();

    [GeneratedRegex("<[^>]*>")]
    private static partial Regex Tags();

    [GeneratedRegex("\\s+")]
    private static partial Regex Spaces();
}
