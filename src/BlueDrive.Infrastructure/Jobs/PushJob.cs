using BlueDrive.Application.Abstractions;
using BlueDrive.Application.Features.Settings;
using BlueDrive.Application.Localization;
using BlueDrive.Infrastructure.Push;
using Hangfire;
using Microsoft.EntityFrameworkCore;

namespace BlueDrive.Infrastructure.Jobs;

public sealed class HangfirePushQueue(IBackgroundJobClient client) : IPushQueue
{
    public void Enqueue(Guid notificationId, Guid deviceId) =>
        client.Create<PushJob>(j => j.RunAsync(notificationId, deviceId, CancellationToken.None), new Hangfire.States.EnqueuedState());
}

/// <summary>Sends one stored notification to one phone (OD-172), in the language of the app there. Read meanwhile on the web: nothing to send.</summary>
public sealed class PushJob(IAppDbContext db, ISensitiveDataProtector pii, PushSender sender)
{
    [AutomaticRetry(Attempts = 3, DelaysInSeconds = [60, 900, 3600], OnAttemptsExceeded = AttemptsExceededAction.Delete)]
    public async Task RunAsync(Guid notificationId, Guid deviceId, CancellationToken ct)
    {
        var device = await db.PushDevices.AsNoTracking().FirstOrDefaultAsync(d => d.Id == deviceId, ct);
        if (device is null) return;
        // Queued while the change that made it was still being saved: the next attempt finds it.
        var n = await db.Notifications.AsNoTracking().FirstOrDefaultAsync(x => x.Id == notificationId, ct)
            ?? throw new InvalidOperationException($"Notification {notificationId} is not saved yet");
        // The phone may have passed to somebody else since: only the owner of the notification reads it.
        if (n.IsRead || n.UserId != device.UserId || !await db.Users.AnyAsync(u => u.Id == device.UserId && u.IsActive, ct)) return;
        var token = pii.Unprotect(device.Token);
        var (title, body) = device.Language == "vi" ? (n.Title, n.Body) : NotificationText.ToEnglish(n.Type, n.Title, n.Body);
        var unread = await db.Notifications.CountAsync(x => x.UserId == device.UserId && !x.IsRead, ct);
        if (token is null || await sender.SendAsync(device, token, new PushMessage(n.Id, n.Type, title, body, n.Link, unread), ct) == PushOutcome.Gone)
            await db.PushDevices.Where(d => d.Id == device.Id && d.LastSeenAt == device.LastSeenAt).ExecuteDeleteAsync(ct);
    }
}
