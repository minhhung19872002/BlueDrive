using System.Net;
using BlueDrive.Application.Abstractions;
using BlueDrive.Application.Features.Settings;
using BlueDrive.Domain.Enums;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;

namespace BlueDrive.Application.Features.Storage;

/// <summary>
/// OneDrive's "someone edited a file you shared" (OD-170): when another person changes the content of a file in my files (a new version
/// uploaded, or an Office edit saved), I hear about it in the app and by email (which I may turn off). Once a day per file at most; the
/// Worker looks at the last two hours every hour, and the daily notice of a file keeps a run from repeating what the previous run sent.
/// </summary>
public sealed class SharedEditNoticeRunner(IAppDbContext db, IUserNotifier notify, IUserEmailQueue email, IConfiguration config)
{
    public const string NotificationType = "shared_edit";

    /// <summary>Files listed in one email.</summary>
    private const int Listed = 10;

    private static bool Flag(string? detail, string name)
    {
        if (string.IsNullOrEmpty(detail)) return false;
        try
        {
            using var doc = System.Text.Json.JsonDocument.Parse(detail);
            return doc.RootElement.ValueKind == System.Text.Json.JsonValueKind.Object
                && doc.RootElement.EnumerateObject().Any(p => string.Equals(p.Name, name, StringComparison.OrdinalIgnoreCase) && p.Value.ValueKind == System.Text.Json.JsonValueKind.True);
        }
        catch (System.Text.Json.JsonException)
        {
            return false;
        }
    }

    public async Task<int> RunAsync(DateTime now, CancellationToken ct)
    {
        var since = now.AddHours(-2);
        var edits = await (from a in db.AuditLogs.AsNoTracking()
                           join f in db.Files.AsNoTracking() on a.ResourceId equals f.Id
                           join w in db.Workspaces.AsNoTracking() on f.WorkspaceId equals w.Id
                           where a.ResourceType == ResourceType.File && a.OccurredAt >= since && a.OccurredAt <= now && a.UserId != null
                               && a.Detail != null && (a.Action == AuditAction.Edit || a.Action == AuditAction.Upload)
                               && w.Type == WorkspaceType.Personal && a.UserId != w.OwnerId && !f.IsDeleted
                           select new { Owner = w.OwnerId, FileId = f.Id, f.Name, Editor = a.UserId!.Value, a.OccurredAt, a.Action, a.Detail }).ToListAsync(ct);
        // Only content: an Office edit saved (online) or a new version uploaded — not a first upload, tags or columns.
        edits = edits.Where(e => e.Action == AuditAction.Edit ? Flag(e.Detail, "online") : Flag(e.Detail, "newVersion")).ToList();
        if (edits.Count == 0) return 0;
        var dayAgo = now.AddDays(-1);
        var people = edits.Select(e => e.Editor).Distinct().ToList();
        var names = await db.Users.AsNoTracking().Where(u => people.Contains(u.Id)).ToDictionaryAsync(u => u.Id, u => u.FullName, ct);
        var baseUrl = (config["App:PublicBaseUrl"] ?? "http://localhost").TrimEnd('/');
        var sent = 0;
        foreach (var owner in edits.GroupBy(e => e.Owner))
        {
            var news = new List<(Guid FileId, string Name, string Editors)>();
            foreach (var file in owner.GroupBy(e => e.FileId))
            {
                var link = $"/files/{file.Key}";
                if (await db.Notifications.AnyAsync(n => n.UserId == owner.Key && n.Type == NotificationType && n.Link == link && n.CreatedAt > dayAgo, ct)) continue;
                var editors = string.Join(", ", file.Select(e => e.Editor).Distinct().Select(id => names.GetValueOrDefault(id) ?? "?"));
                var name = file.OrderBy(e => e.OccurredAt).Last().Name;
                await notify.NotifyUserAsync(owner.Key, NotificationType, $"{editors} đã sửa \"{name}\"", null, link, ct);
                news.Add((file.Key, name, editors));
            }
            if (news.Count == 0) continue;
            sent++;
            var optedOut = await db.Users.AsNoTracking().Where(u => u.Id == owner.Key).Select(u => u.EmailOptOuts.Contains(EmailKinds.SharedEdit)).FirstOrDefaultAsync(ct);
            if (optedOut) continue;
            var subject = news.Count == 1 ? $"{news[0].Editors} edited \"{news[0].Name}\"" : $"{news.Count} of your files were edited";
            var rows = string.Join("", news.Take(Listed).Select(n =>
                $"<li><a href=\"{baseUrl}/files/{n.FileId}\">{WebUtility.HtmlEncode(n.Name)}</a> — edited by {WebUtility.HtmlEncode(n.Editors)}</li>"));
            var more = news.Count > Listed ? $"<p>…and {news.Count - Listed} more files.</p>" : "";
            email.Enqueue(owner.Key, subject, $"""
                <p>Hello,</p>
                <p>People you shared with edited your files on BlueDrive:</p>
                <ul>{rows}</ul>
                {more}
                <p style="color:#888;font-size:12px">You can turn these emails off in your profile, under Notifications.</p>
                """);
        }
        return sent;
    }
}
