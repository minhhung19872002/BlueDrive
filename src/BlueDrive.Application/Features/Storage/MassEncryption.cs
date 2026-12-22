using BlueDrive.Application.Abstractions;
using BlueDrive.Application.Common;
using BlueDrive.Application.Features.Monitoring;
using BlueDrive.Application.Security;
using BlueDrive.Domain.Entities;
using BlueDrive.Domain.Enums;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;

namespace BlueDrive.Application.Features.Storage;

/// <summary>
/// OD-184: what ransomware on a synced computer looks like from here. One such change means nothing (a damaged file, a wrong extension);
/// many within an hour do — see <see cref="MassEncryptionRunner"/>. Kept also when the upload itself is refused: encrypted documents mostly are.
/// </summary>
public static class SuspiciousChanges
{
    /// <summary>The new content of an existing file is not of the file's type any more.</summary>
    public static async Task ContentAsync(IAppDbContext db, Guid uid, Guid fileId, DateTime now, CancellationToken ct)
    {
        var f = await db.Files.AsNoTracking().Where(x => x.Id == fileId).Select(x => new { x.WorkspaceId, x.Name }).FirstAsync(ct);
        await SaveAsync(db, f.WorkspaceId, $"file:{fileId:N}", f.Name, uid, now, ct);
    }

    /// <summary>"report.docx.locked" next to "report.docx" (there now, or deleted within the hour).</summary>
    public static async Task NewFileAsync(IAppDbContext db, IResourceAuthorizationService auth, IFileTypeInspector types, Guid uid, UploadMetadata meta, DateTime now, CancellationToken ct)
    {
        if (meta.TargetFileId is not null) return;
        var name = FileNameSanitizer.Sanitize(meta.FileName);
        var original = Path.GetFileNameWithoutExtension(name).ToLower();
        if (Path.GetExtension(original).Length < 2 || Path.GetExtension(name).Length < 2 || types.FromName(name).MediaType != MediaType.Other) return;
        var hourAgo = now.AddHours(-1);
        if (!await db.Files.AnyAsync(f => f.WorkspaceId == meta.WorkspaceId && (f.FolderId == meta.FolderId || f.OriginalFolderId == meta.FolderId) && f.Name.ToLower() == original
                && (!f.IsDeleted || f.DeletedAt > hourAgo), ct)) return;
        // Someone without rights there cannot raise an alarm about another person's files.
        try { await auth.EnsureCanUploadAsync(uid, meta.WorkspaceId, meta.FolderId, ct); }
        catch (AppException) { return; }
        await SaveAsync(db, meta.WorkspaceId, $"new:{meta.FolderId:N}:{original}", name, uid, now, ct);
    }

    /// <summary>Text files have no signature: control characters in the first bytes tell encrypted content from text of any language.</summary>
    public static bool TextTurnedBinary(string fileName, ReadOnlySpan<byte> header)
    {
        if (Path.GetExtension(fileName).ToLowerInvariant() is not (".txt" or ".csv" or ".md" or ".json" or ".xml" or ".html" or ".htm" or ".svg")) return false;
        var control = 0;
        foreach (var b in header) if (b < 0x20 && b is not (0x09 or 0x0A or 0x0C or 0x0D or 0x1B)) control++;
        return control >= 3;
    }

    /// <summary>One row per item (a computer tries again and again), told anew after a day.</summary>
    private static Task SaveAsync(IAppDbContext db, Guid workspaceId, string key, string name, Guid uid, DateTime now, CancellationToken ct)
        => db.Database.ExecuteSqlInterpolatedAsync($"""
            INSERT INTO suspicious_changes (id, tenant_id, workspace_id, item_key, name, user_id, occurred_at)
            VALUES ({Guid.NewGuid()}, {db.TenantId}, {workspaceId}, {key}, {name}, {uid}, {now})
            ON CONFLICT (tenant_id, workspace_id, item_key) DO UPDATE SET occurred_at = excluded.occurred_at, name = excluded.name, user_id = excluded.user_id
            WHERE suspicious_changes.occurred_at < {now.AddDays(-1)}
            """, ct);
}

/// <summary>
/// OD-184 (OneDrive's "Signs of ransomware detected"): many files of a drive or a Space turned unreadable, or got a second extension, within
/// an hour. The owner (a Space: who manages it) is told in the app and by email — not a mail one can turn off — with the way to the restore
/// page set to the moment before the first of them; administrators get an alert. At most once a day per drive. Run by the Worker.
/// </summary>
public sealed class MassEncryptionRunner(IAppDbContext db, IUserNotifier notify, IUserEmailQueue email, IAlertService alerts, IConfiguration config)
{
    public const string NotificationType = "mass_encryption";
    private static readonly TimeSpan Window = TimeSpan.FromHours(1);
    private static readonly TimeSpan Keep = TimeSpan.FromDays(7);

    /// <summary>Files within the window that make an alarm (setting <c>Notifications:MassEncryptionThreshold</c>).</summary>
    private int Threshold => Math.Max(1, config.GetValue("Notifications:MassEncryptionThreshold", 20));

    public async Task<int> RunAsync(DateTime now, CancellationToken ct)
    {
        var since = now - Window;
        await db.SuspiciousChanges.Where(s => s.OccurredAt < now - Keep).ExecuteDeleteAsync(ct);
        var signs = await db.SuspiciousChanges.AsNoTracking().Where(s => s.OccurredAt >= since && s.OccurredAt <= now)
            .GroupBy(s => s.WorkspaceId).Select(g => new { Ws = g.Key, Count = g.Count(), First = g.Min(s => s.OccurredAt) }).ToListAsync(ct);
        // Files renamed on the server's side: "report.docx" → "report.docx.locked".
        var renamed = await db.ChangeJournal.AsNoTracking()
            .Where(c => c.OccurredAt >= since && c.OccurredAt <= now && c.Op == ChangeOp.Rename && c.ItemType == ChangeItemType.File && c.PreviousName != null && c.Name!.StartsWith(c.PreviousName + "."))
            .GroupBy(c => c.WorkspaceId).Select(g => new { Ws = g.Key, Count = g.Select(c => c.ItemId).Distinct().Count(), First = g.Min(c => c.OccurredAt) }).ToListAsync(ct);
        var raised = 0;
        foreach (var hit in signs.Concat(renamed).GroupBy(x => x.Ws).Select(g => new { Ws = g.Key, Count = g.Sum(x => x.Count), First = g.Min(x => x.First) }).Where(x => x.Count >= Threshold))
        {
            var link = $"/restore?workspace={hit.Ws}";
            var dayAgo = now.AddDays(-1);
            if (await db.Notifications.AnyAsync(n => n.Type == NotificationType && n.CreatedAt > dayAgo && n.Link != null && n.Link.StartsWith(link), ct)) continue;
            var ws = await db.Workspaces.AsNoTracking().Where(w => w.Id == hit.Ws).Select(w => new { w.Name, w.Type, w.OwnerId }).FirstOrDefaultAsync(ct);
            if (ws is null) continue;
            var personal = ws.Type == WorkspaceType.Personal;
            var people = personal ? [ws.OwnerId] : await db.WorkspaceMembers.Where(m => m.WorkspaceId == hit.Ws && (m.MemberRole == WorkspaceMemberRole.Owner || m.MemberRole == WorkspaceMemberRole.Manager))
                .Select(m => m.UserId).Distinct().ToListAsync(ct);
            link += $"&reason=ransomware&at={hit.First.AddSeconds(-1):yyyy-MM-dd'T'HH:mm:ss'Z'}";
            var baseUrl = (config["App:PublicBaseUrl"] ?? "http://localhost").TrimEnd('/');
            var place = personal ? "your files" : $"the files of {ws.Name}";
            foreach (var id in people)
            {
                await notify.NotifyUserAsync(id, NotificationType, $"Dấu hiệu mã độc tống tiền: {hit.Count} tệp có thể đã bị mã hoá",
                    "Ngắt mạng máy tính đang đồng bộ, quét mã độc, rồi khôi phục tệp về trước lúc bị mã hoá.", link, ct);
                email.Enqueue(id, "Signs of ransomware in your files", $"""
                    <p>Hello,</p>
                    <p>In the last hour, {hit.Count} files in {System.Net.WebUtility.HtmlEncode(place)} on BlueDrive became unreadable or got an unknown extension. This is what ransomware does.</p>
                    <p>If you did not change these files yourself:</p>
                    <ol>
                    <li>Disconnect the computers that sync these files from the network, and clean them.</li>
                    <li>Then restore the files to the moment before it began.</li>
                    </ol>
                    <p><a href="{baseUrl}{System.Net.WebUtility.HtmlEncode(link)}">Review and restore the files</a></p>
                    """);
            }
            await alerts.RaiseAsync(AlertType.MassEncryption, AlertSeverity.Critical, $"{hit.Count} tệp trong \"{ws.Name}\" có thể đã bị mã độc tống tiền mã hoá trong một giờ qua.",
                personal ? ws.OwnerId : null, hit.Ws, ct: ct);
            raised++;
        }
        return raised;
    }
}
