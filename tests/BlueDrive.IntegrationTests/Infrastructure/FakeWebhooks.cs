using System.Collections.Concurrent;
using System.Net;
using BlueDrive.Application.Features.Extensibility;

namespace BlueDrive.IntegrationTests.Infrastructure;

/// <summary>
/// Webhook receivers for the tests: answers the validation handshake (echoes <c>validationToken</c>) except for hosts named "silent…", and
/// records every notification with its headers. Plugged in as the primary handler of the "bluesite-webhooks" client.
/// </summary>
public sealed class FakeWebhookReceiver
{
    public sealed record Received(Uri Url, string Body, IReadOnlyDictionary<string, string> Headers);

    public ConcurrentQueue<Received> Requests { get; } = new();

    /// <summary>Hosts answering 500 to notifications (the handshake still succeeds).</summary>
    public ConcurrentDictionary<string, bool> Failing { get; } = new();

    public HttpMessageHandler CreateHandler() => new Handler(this);

    private sealed class Handler(FakeWebhookReceiver owner) : HttpMessageHandler
    {
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            var url = request.RequestUri!;
            var body = request.Content is null ? "" : await request.Content.ReadAsStringAsync(ct);
            var headers = request.Headers.ToDictionary(h => h.Key, h => string.Join(",", h.Value));
            owner.Requests.Enqueue(new Received(url, body, headers));
            var query = System.Web.HttpUtility.ParseQueryString(url.Query);
            if (query["validationToken"] is { } token)
                return url.Host.StartsWith("silent", StringComparison.Ordinal)
                    ? new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("ok") }
                    : new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(token) };
            return new HttpResponseMessage(owner.Failing.ContainsKey(url.Host) ? HttpStatusCode.InternalServerError : HttpStatusCode.Accepted);
        }
    }
}

/// <summary>Keeps queued notifications in memory so a test can deliver them itself (instead of the Worker).</summary>
public sealed class RecordingWebhookQueue : IWebhookQueue
{
    public ConcurrentQueue<(Guid SubscriptionId, string Payload)> Queued { get; } = new();

    public void Enqueue(Guid subscriptionId, string payload) => Queued.Enqueue((subscriptionId, payload));
}

/// <summary>Notifications queued for phones (OD-172), kept for the test to send.</summary>
public sealed class RecordingPushQueue : BlueDrive.Application.Features.Settings.IPushQueue
{
    public ConcurrentQueue<(Guid NotificationId, Guid DeviceId)> Queued { get; } = new();

    public void Enqueue(Guid notificationId, Guid deviceId) => Queued.Enqueue((notificationId, deviceId));

    public sealed class Availability : BlueDrive.Application.Features.Settings.IPushAvailability
    {
        public bool Android => true;
        public bool Ios => true;
    }
}

/// <summary>Emails queued for the Worker (<see cref="BlueDrive.Application.Abstractions.IUserEmailQueue"/>), kept for the test to read.</summary>
public sealed class RecordingUserEmailQueue(FakeEmailSender sender) : BlueDrive.Application.Abstractions.IUserEmailQueue
{
    public ConcurrentQueue<(Guid UserId, string Subject, string Body)> Queued { get; } = new();

    public void Enqueue(Guid userId, string subject, string htmlBody) => Queued.Enqueue((userId, subject, htmlBody));

    public void EnqueueOutside(string address, string subject, string htmlBody) => sender.Sent.Enqueue((address, subject, htmlBody));
}
