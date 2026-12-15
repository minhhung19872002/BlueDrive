using BlueDrive.Application.Abstractions;
using BlueDrive.Application.Features.Settings;
using BlueDrive.Domain.Enums;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;

namespace BlueDrive.Application.Features.Storage;

/// <summary>
/// OneDrive's "many files were deleted" notice (OD-178): when a lot of items leave someone's own files within an hour (by them, by a synced
/// computer or by someone they shared with), the owner hears about it — in the app and by email (which they may turn off) — with the way
/// back through the trash. At most one notice a day per person. Run by the Worker every 15 minutes.
/// </summary>
public sealed class MassDeleteNoticeRunner(IAppDbContext db, IUserNotifier notify, IUserEmailQueue email, IConfiguration config)
{
    public const string NotificationType = "mass_delete";

    /// <summary>Items deleted within the window that make a notice (setting <c>Notifications:MassDeleteThreshold</c>).</summary>
    private int Threshold => Math.Max(1, config.GetValue("Notifications:MassDeleteThreshold", 50));

    private static readonly TimeSpan Window = TimeSpan.FromHours(1);

    public async Task<int> RunAsync(DateTime now, CancellationToken ct)
    {
        var since = now - Window;
        var counts = await (from a in db.AuditLogs.AsNoTracking()
                            join w in db.Workspaces.AsNoTracking() on a.WorkspaceId equals w.Id
                            where a.Action == AuditAction.Delete && a.OccurredAt >= since && a.OccurredAt <= now
                                && (a.ResourceType == ResourceType.File || a.ResourceType == ResourceType.Folder) && w.Type == WorkspaceType.Personal
                            group a by w.OwnerId into g
                            select new { Owner = g.Key, Count = g.Count() }).ToListAsync(ct);
        var sent = 0;
        foreach (var c in counts.Where(c => c.Count >= Threshold))
        {
            var dayAgo = now.AddDays(-1);
            if (await db.Notifications.AnyAsync(n => n.UserId == c.Owner && n.Type == NotificationType && n.CreatedAt > dayAgo, ct)) continue;
            var optedOut = await db.Users.AsNoTracking().Where(u => u.Id == c.Owner).Select(u => u.EmailOptOuts.Contains(EmailKinds.MassDelete)).FirstOrDefaultAsync(ct);
            await notify.NotifyUserAsync(c.Owner, NotificationType, $"{c.Count} mục vừa bị xoá khỏi Tệp của tôi",
                "Nếu không phải bạn muốn xoá, hãy khôi phục chúng từ Thùng rác.", "/trash", ct);
            if (!optedOut)
            {
                var baseUrl = (config["App:PublicBaseUrl"] ?? "http://localhost").TrimEnd('/');
                email.Enqueue(c.Owner, $"{c.Count} items were deleted from your files", $"""
                    <p>Hello,</p>
                    <p>{c.Count} files and folders were deleted from your files on BlueDrive in the last hour.</p>
                    <p>If you meant to delete them, there is nothing to do. Otherwise you can restore them from the trash for as long as they stay there.</p>
                    <p><a href="{baseUrl}/trash">Open the trash</a></p>
                    <p style="color:#888;font-size:12px">You can turn these emails off in your profile, under Notifications.</p>
                    """);
            }
            sent++;
        }
        return sent;
    }
}
