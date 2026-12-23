using System.Net;
using BlueDrive.Application.Abstractions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;

namespace BlueDrive.Application.Features.Settings;

/// <summary>
/// OD-171: the daily summary email of OneDrive's notification settings. Every morning, a person who turned it on gets one email listing
/// the notifications of the last day they have not read yet (nothing to list, no email). <see cref="Domain.Entities.User.EmailDigestSentAt"/>
/// keeps a second run on the same day from sending it again.
/// </summary>
public sealed class NotificationDigestRunner(IAppDbContext db, IUserEmailQueue email, IConfiguration config)
{
    /// <summary>Notifications listed in one email.</summary>
    public const int Listed = 20;

    public async Task<int> RunAsync(DateTime now, CancellationToken ct)
    {
        var since = now.AddDays(-1);
        var recentlySent = now.AddHours(-20);
        var people = await db.Users.Where(u => u.EmailDailyDigest && u.IsActive
                                               && (u.EmailDigestSentAt == null || u.EmailDigestSentAt < recentlySent)).ToListAsync(ct);
        if (people.Count == 0) return 0;
        var ids = people.Select(u => u.Id).ToList();
        var unread = await db.Notifications.AsNoTracking().Where(n => ids.Contains(n.UserId) && !n.IsRead && n.CreatedAt > since && n.CreatedAt <= now)
            .OrderByDescending(n => n.CreatedAt).Select(n => new { n.UserId, n.Type, n.Title, n.Link, n.CreatedAt }).ToListAsync(ct);
        var baseUrl = (config["App:PublicBaseUrl"] ?? "http://localhost").TrimEnd('/');
        var sent = 0;
        foreach (var person in people)
        {
            var mine = unread.Where(n => n.UserId == person.Id).ToList();
            if (mine.Count == 0) continue;
            var rows = string.Join("", mine.Take(Listed).Select(n =>
            {
                var title = WebUtility.HtmlEncode(Localization.NotificationText.ToEnglish(n.Type, n.Title, null).Title);
                return n.Link is { Length: > 0 } link && link.StartsWith('/')
                    ? $"<li><a href=\"{baseUrl}{WebUtility.HtmlEncode(link)}\">{title}</a></li>"
                    : $"<li>{title}</li>";
            }));
            var more = mine.Count > Listed ? $"<p>…and {mine.Count - Listed} more.</p>" : "";
            var subject = mine.Count == 1 ? "Your BlueDrive summary: 1 new notification" : $"Your BlueDrive summary: {mine.Count} new notifications";
            email.Enqueue(person.Id, subject, $"""
                <p>Hello,</p>
                <p>Here is what happened on BlueDrive in the last day that you have not seen yet:</p>
                <ul>{rows}</ul>
                {more}
                <p><a href="{baseUrl}/">Open BlueDrive</a> to see all your notifications.</p>
                <p style="color:#888;font-size:12px">You asked for this daily summary. You can turn it off in your profile, under Notifications.</p>
                """);
            person.EmailDigestSentAt = now;
            sent++;
        }
        await db.SaveChangesAsync(ct);
        return sent;
    }
}
