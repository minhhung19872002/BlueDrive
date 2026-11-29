using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.RegularExpressions;
using BlueDrive.Application.Features.Pages;
using Microsoft.Extensions.Logging;

namespace BlueDrive.Infrastructure.Content;

/// <summary>
/// Reads the title and description of a web page for a news link (spec 6.5.1). Server-side fetches are an SSRF risk: the connection is
/// opened by our own callback that resolves the host and refuses private, loopback, link-local and multicast addresses (so a DNS name
/// pointing inside the network fails too), redirects are not followed, 5 s and 512 KB at most, HTML only.
/// </summary>
public sealed partial class LinkPreviewService(ILogger<LinkPreviewService> log) : ILinkPreviewService
{
    private const int MaxBytes = 512 * 1024;

    private static readonly HttpClient Http = new(new SocketsHttpHandler
    {
        AllowAutoRedirect = false,
        ConnectTimeout = TimeSpan.FromSeconds(4),
        ConnectCallback = async (ctx, ct) =>
        {
            var addresses = await Dns.GetHostAddressesAsync(ctx.DnsEndPoint.Host, ct);
            var target = addresses.FirstOrDefault(a => !IsInternal(a)) ?? throw new HttpRequestException("Địa chỉ nội bộ bị chặn.");
            if (addresses.Any(IsInternal)) throw new HttpRequestException("Địa chỉ nội bộ bị chặn.");
            var socket = new Socket(target.AddressFamily, SocketType.Stream, ProtocolType.Tcp) { NoDelay = true };
            try
            {
                await socket.ConnectAsync(new IPEndPoint(target, ctx.DnsEndPoint.Port), ct);
                return new NetworkStream(socket, ownsSocket: true);
            }
            catch
            {
                socket.Dispose();
                throw;
            }
        },
    })
    {
        Timeout = TimeSpan.FromSeconds(5),
        DefaultRequestHeaders = { { "User-Agent", "BlueSite-LinkPreview/1.0" }, { "Accept", "text/html" } },
    };

    public static bool IsInternal(IPAddress a)
    {
        if (a.IsIPv4MappedToIPv6) a = a.MapToIPv4();
        if (IPAddress.IsLoopback(a) || a.IsIPv6LinkLocal || a.IsIPv6SiteLocal || a.IsIPv6Multicast || a.Equals(IPAddress.Any) || a.Equals(IPAddress.IPv6Any)) return true;
        var b = a.GetAddressBytes();
        if (a.AddressFamily == AddressFamily.InterNetworkV6) return (b[0] & 0xfe) == 0xfc; // unique local fc00::/7
        return b[0] == 10 || b[0] == 127 || b[0] == 0 || (b[0] == 172 && b[1] is >= 16 and <= 31) || (b[0] == 192 && b[1] == 168) || (b[0] == 169 && b[1] == 254)
               || (b[0] == 100 && b[1] is >= 64 and <= 127) || b[0] >= 224;
    }

    public async Task<LinkPreview?> PreviewAsync(string url, CancellationToken ct)
    {
        try
        {
            using var response = await Http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, ct);
            if (!response.IsSuccessStatusCode || response.Content.Headers.ContentType?.MediaType is not ("text/html" or "application/xhtml+xml")) return null;
            await using var stream = await response.Content.ReadAsStreamAsync(ct);
            var buffer = new byte[MaxBytes];
            var read = 0;
            int n;
            while (read < MaxBytes && (n = await stream.ReadAsync(buffer.AsMemory(read, MaxBytes - read), ct)) > 0) read += n;
            var html = Encoding.UTF8.GetString(buffer, 0, read);
            var uri = new Uri(url);
            return new LinkPreview(url, Clean(Meta(html, "og:title") ?? Title().Match(html).Groups[1].Value), Clean(Meta(html, "og:description") ?? Meta(html, "description")),
                Clean(Meta(html, "og:site_name")) ?? uri.Host);
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException or IOException or SocketException)
        {
            log.LogInformation("Link preview of {Host} failed: {Message}", new Uri(url).Host, e.Message);
            return null;
        }
    }

    private static string? Meta(string html, string name)
    {
        foreach (Match m in MetaTag().Matches(html))
        {
            var tag = m.Value;
            var key = Attr().Matches(tag).Where(a => a.Groups[1].Value.ToLowerInvariant() is "property" or "name").Select(a => a.Groups[2].Value).FirstOrDefault();
            if (!string.Equals(key, name, StringComparison.OrdinalIgnoreCase)) continue;
            return Attr().Matches(tag).Where(a => a.Groups[1].Value.Equals("content", StringComparison.OrdinalIgnoreCase)).Select(a => a.Groups[2].Value).FirstOrDefault();
        }
        return null;
    }

    private static string? Clean(string? s)
    {
        if (string.IsNullOrWhiteSpace(s)) return null;
        var text = WebUtility.HtmlDecode(Tags().Replace(s, "")).Trim();
        text = Spaces().Replace(text, " ");
        return text.Length > 500 ? text[..500] : text;
    }

    [GeneratedRegex("<title[^>]*>([^<]{0,1000})</title>", RegexOptions.IgnoreCase)]
    private static partial Regex Title();

    [GeneratedRegex("<meta\\s[^>]{0,2000}>", RegexOptions.IgnoreCase)]
    private static partial Regex MetaTag();

    [GeneratedRegex("([a-zA-Z:_-]+)\\s*=\\s*[\"']([^\"']{0,2000})[\"']")]
    private static partial Regex Attr();

    [GeneratedRegex("<[^>]*>")]
    private static partial Regex Tags();

    [GeneratedRegex("\\s+")]
    private static partial Regex Spaces();
}
