using System.Net;
using System.Net.Sockets;
using System.Text;
using BlueDrive.Application.Features.Extensibility;

namespace BlueDrive.Infrastructure.Content;

/// <summary>
/// Outbound webhook requests (Phase 10). Receivers are third-party addresses: the connection is refused when the host resolves to an internal
/// address (checked when connecting, so DNS rebinding does not help), redirects are not followed and at most 64 KB of the answer is read.
/// </summary>
public sealed class WebhookTransport(IHttpClientFactory factory) : IWebhookTransport
{
    public const string ClientName = "bluesite-webhooks";
    private const int MaxBody = 64 * 1024;

    public static HttpMessageHandler GuardedHandler() => new SocketsHttpHandler
    {
        AllowAutoRedirect = false,
        ConnectTimeout = TimeSpan.FromSeconds(4),
        ConnectCallback = async (ctx, ct) =>
        {
            var addresses = await Dns.GetHostAddressesAsync(ctx.DnsEndPoint.Host, ct);
            if (addresses.Length == 0 || addresses.Any(LinkPreviewService.IsInternal)) throw new HttpRequestException("Địa chỉ nội bộ bị chặn.");
            var socket = new Socket(addresses[0].AddressFamily, SocketType.Stream, ProtocolType.Tcp) { NoDelay = true };
            try
            {
                await socket.ConnectAsync(new IPEndPoint(addresses[0], ctx.DnsEndPoint.Port), ct);
                return new NetworkStream(socket, ownsSocket: true);
            }
            catch
            {
                socket.Dispose();
                throw;
            }
        },
    };

    public async Task<(int Status, string Body)> PostAsync(string url, string json, IReadOnlyDictionary<string, string> headers, TimeSpan timeout, CancellationToken ct)
    {
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        cts.CancelAfter(timeout);
        var http = factory.CreateClient(ClientName);
        using var request = new HttpRequestMessage(HttpMethod.Post, url) { Content = new StringContent(json, Encoding.UTF8, "application/json") };
        request.Headers.UserAgent.ParseAdd("BlueSite-Webhooks/1.0");
        foreach (var (k, v) in headers) request.Headers.TryAddWithoutValidation(k, v);
        using var response = await http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cts.Token);
        await using var stream = await response.Content.ReadAsStreamAsync(cts.Token);
        var buffer = new byte[MaxBody];
        var read = 0;
        int n;
        while (read < MaxBody && (n = await stream.ReadAsync(buffer.AsMemory(read, MaxBody - read), cts.Token)) > 0) read += n;
        return ((int)response.StatusCode, Encoding.UTF8.GetString(buffer, 0, read));
    }
}
