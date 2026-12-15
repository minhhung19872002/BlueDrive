using System.Net;
using BlueDrive.Application.Abstractions;
using BlueDrive.Application.Common;
using BlueDrive.Application.Security;
using BlueDrive.Domain.Entities;
using BlueDrive.Domain.Enums;
using MediatR;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;

namespace BlueDrive.Application.Features.Storage;

// SharePoint's "Notify me" on a library or folder (SP-182; Microsoft retired the old Alerts, a library rule plays that part there): a person
// subscribes to the files under a folder (or a whole library / workspace) and hears about what others add, change, move or delete — at once
// or as a daily summary, in the app and by email. Built on the audit log, which records every change of a file with its workspace.

public sealed record FolderAlertDto(bool On, FolderAlertFrequency Frequency);

public sealed record GetFolderAlertQuery(Guid WorkspaceId, Guid? FolderId) : IRequest<FolderAlertDto>;

public sealed record SetFolderAlertCommand(Guid WorkspaceId, Guid? FolderId, bool On, FolderAlertFrequency Frequency) : IRequest<FolderAlertDto>;

public sealed class FolderAlertHandlers(IAppDbContext db, ICurrentUser me, IResourceAuthorizationService auth, TimeProvider clock)
    : IRequestHandler<GetFolderAlertQuery, FolderAlertDto>, IRequestHandler<SetFolderAlertCommand, FolderAlertDto>
{
    private async Task<Guid> EnsureCanSeeAsync(Guid workspaceId, Guid? folderId, CancellationToken ct)
    {
        var uid = me.RequireUserId();
        if (folderId is { } f && !await db.Folders.AnyAsync(x => x.Id == f && x.WorkspaceId == workspaceId && !x.IsDeleted, ct))
            throw new NotFoundException("Không tìm thấy thư mục.");
        var access = folderId is { } id ? await auth.GetAccessAsync(uid, ResourceType.Folder, id, ct) : await auth.GetAccessAsync(uid, ResourceType.Workspace, workspaceId, ct);
        if (!access.CanView) throw new NotFoundException("Không tìm thấy thư mục hoặc bạn không có quyền truy cập.");
        return uid;
    }

    public async Task<FolderAlertDto> Handle(GetFolderAlertQuery q, CancellationToken ct)
    {
        var uid = await EnsureCanSeeAsync(q.WorkspaceId, q.FolderId, ct);
        var a = await db.FolderAlerts.AsNoTracking().FirstOrDefaultAsync(x => x.UserId == uid && x.WorkspaceId == q.WorkspaceId && x.FolderId == q.FolderId, ct);
        return a is null ? new FolderAlertDto(false, FolderAlertFrequency.Immediate) : new FolderAlertDto(true, a.Frequency);
    }

    public async Task<FolderAlertDto> Handle(SetFolderAlertCommand cmd, CancellationToken ct)
    {
        var uid = await EnsureCanSeeAsync(cmd.WorkspaceId, cmd.FolderId, ct);
        var a = await db.FolderAlerts.FirstOrDefaultAsync(x => x.UserId == uid && x.WorkspaceId == cmd.WorkspaceId && x.FolderId == cmd.FolderId, ct);
        if (!cmd.On)
        {
            if (a is not null) db.FolderAlerts.Remove(a);
        }
        else if (a is null)
        {
            // Only what happens from now on.
            var last = await db.AuditLogs.MaxAsync(x => (long?)x.Id, ct) ?? 0;
            db.FolderAlerts.Add(new FolderAlert
            {
                UserId = uid, WorkspaceId = cmd.WorkspaceId, FolderId = cmd.FolderId, Frequency = cmd.Frequency,
                CreatedAt = clock.GetUtcNow().UtcDateTime, LastAuditId = last, LastSentAt = clock.GetUtcNow().UtcDateTime,
            });
        }
        else a.Frequency = cmd.Frequency;
        await db.SaveChangesAsync(ct);
        return new FolderAlertDto(cmd.On, cmd.Frequency);
    }
}

/// <summary>Run by the Worker every few minutes: one message per subscription that has news (daily ones at most once a day).</summary>
public sealed class FolderAlertRunner(IAppDbContext db, IResourceAuthorizationService auth, IUserNotifier notify, IUserEmailQueue email, IConfiguration config)
{
    private static readonly AuditAction[] Changes =
        [AuditAction.Create, AuditAction.Upload, AuditAction.Edit, AuditAction.Rename, AuditAction.Move, AuditAction.Delete, AuditAction.Restore, AuditAction.VersionRestore];

    /// <summary>At most this many changes are listed in one message (the rest are counted).</summary>
    private const int Listed = 10;

    public async Task<int> RunAsync(DateTime now, CancellationToken ct)
    {
        var sent = 0;
        var alerts = await db.FolderAlerts.ToListAsync(ct);
        if (alerts.Count == 0) return 0;
        var top = await db.AuditLogs.MaxAsync(x => (long?)x.Id, ct) ?? 0;
        foreach (var alert in alerts)
        {
            if (alert.Frequency == FolderAlertFrequency.Daily && alert.LastSentAt is { } last && now - last < TimeSpan.FromHours(23.5)) continue;
            var news = await ChangesAsync(alert, top, ct);
            alert.LastAuditId = top;
            if (news.Count > 0)
            {
                await SendAsync(alert, news, ct);
                alert.LastSentAt = now;
                sent++;
            }
            else if (alert.Frequency == FolderAlertFrequency.Daily) alert.LastSentAt = now;
        }
        await db.SaveChangesAsync(ct);
        return sent;
    }

    private sealed record Change(Guid FileId, string Name, AuditAction Action, string? By, DateTime At, bool Gone);

    private async Task<List<Change>> ChangesAsync(FolderAlert alert, long top, CancellationToken ct)
    {
        // The person must still see the folder; each file is then checked on its own (items may stop inheriting).
        var container = alert.FolderId is { } f ? await auth.GetAccessAsync(alert.UserId, ResourceType.Folder, f, ct) : await auth.GetAccessAsync(alert.UserId, ResourceType.Workspace, alert.WorkspaceId, ct);
        if (!container.CanView) return [];
        var entries = await db.AuditLogs.AsNoTracking()
            .Where(a => a.Id > alert.LastAuditId && a.Id <= top && a.WorkspaceId == alert.WorkspaceId && a.ResourceType == ResourceType.File
                && a.ResourceId != null && a.UserId != alert.UserId && Changes.Contains(a.Action))
            .OrderBy(a => a.Id).Take(500)
            .Select(a => new { FileId = a.ResourceId!.Value, a.ResourceName, a.Action, a.UserId, a.OccurredAt })
            .ToListAsync(ct);
        if (entries.Count == 0) return [];
        var ids = entries.Select(e => e.FileId).Distinct().ToList();
        var files = await db.Files.AsNoTracking().Where(x => ids.Contains(x.Id))
            .Select(x => new { x.Id, x.Name, x.IsDeleted, FolderPath = x.Folder != null ? x.Folder.Path : "/" }).ToDictionaryAsync(x => x.Id, ct);
        var scope = alert.FolderId is { } fid ? await db.Folders.AsNoTracking().Where(x => x.Id == fid).Select(x => x.Path).FirstOrDefaultAsync(ct) : "/";
        if (scope is null) return [];
        var people = entries.Where(e => e.UserId != null).Select(e => e.UserId!.Value).Distinct().ToList();
        var names = await db.Users.AsNoTracking().Where(u => people.Contains(u.Id)).ToDictionaryAsync(u => u.Id, u => u.FullName, ct);
        var visible = new Dictionary<Guid, bool>();
        var result = new List<Change>();
        foreach (var e in entries)
        {
            if (!files.TryGetValue(e.FileId, out var file) || !file.FolderPath.StartsWith(scope, StringComparison.Ordinal)) continue;
            // A deleted file is still named (the folder can be seen); a file still there only to who may open it.
            if (!visible.TryGetValue(e.FileId, out var ok))
                visible[e.FileId] = ok = file.IsDeleted || await auth.CanAsync(alert.UserId, ResourceType.File, e.FileId, AccessLevel.View, ct);
            if (ok) result.Add(new Change(e.FileId, e.ResourceName ?? file.Name, e.Action, e.UserId is { } u ? names.GetValueOrDefault(u) : null, e.OccurredAt, file.IsDeleted));
        }
        return result;
    }

    private static string Verb(AuditAction a) => a switch
    {
        AuditAction.Create or AuditAction.Upload => "added",
        AuditAction.Edit or AuditAction.VersionRestore => "changed",
        AuditAction.Rename => "renamed",
        AuditAction.Move => "moved",
        AuditAction.Delete => "deleted",
        AuditAction.Restore => "restored",
        _ => "changed",
    };

    /// <summary>In-app text (Vietnamese in code like every server message; the app shows it as written).</summary>
    private static string VerbVi(AuditAction a) => a switch
    {
        AuditAction.Create or AuditAction.Upload => "đã thêm",
        AuditAction.Edit or AuditAction.VersionRestore => "đã sửa",
        AuditAction.Rename => "đã đổi tên",
        AuditAction.Move => "đã chuyển",
        AuditAction.Delete => "đã xoá",
        AuditAction.Restore => "đã khôi phục",
        _ => "đã sửa",
    };

    private async Task SendAsync(FolderAlert alert, List<Change> news, CancellationToken ct)
    {
        var place = alert.FolderId is { } f
            ? await db.Folders.AsNoTracking().Where(x => x.Id == f).Select(x => x.Name).FirstAsync(ct)
            : await db.Workspaces.AsNoTracking().Where(w => w.Id == alert.WorkspaceId).Select(w => w.Name).FirstAsync(ct);
        var files = news.Select(n => n.FileId).Distinct().Count();
        var single = files == 1 && !news[^1].Gone ? news[^1].FileId : (Guid?)null;
        var personal = await db.Workspaces.AsNoTracking().AnyAsync(w => w.Id == alert.WorkspaceId && w.Type == WorkspaceType.Personal && w.OwnerId == alert.UserId, ct);
        var folderLink = (personal ? "/my-drive" : $"/workspaces/{alert.WorkspaceId}") + (alert.FolderId is { } id ? $"?folder={id}" : "");
        var link = single is { } one ? $"/files/{one}" : folderLink;

        var title = files == 1 ? $"\"{news[^1].Name}\" đã thay đổi trong \"{place}\"" : $"{files} tệp đã thay đổi trong \"{place}\"";
        var lines = news.TakeLast(Listed).Select(n => $"{n.Name}: {(n.By is null ? "" : n.By + " ")}{VerbVi(n.Action)}").ToList();
        await notify.NotifyUserAsync(alert.UserId, "folder_alert", title, string.Join(" · ", lines), link, ct);

        var baseUrl = (config["App:PublicBaseUrl"] ?? "http://localhost").TrimEnd('/');
        var subject = files == 1 ? $"\"{news[^1].Name}\" changed in \"{place}\"" : $"{files} files changed in \"{place}\"";
        var rows = string.Join("", news.TakeLast(Listed).Select(n =>
            $"<li><b>{WebUtility.HtmlEncode(n.Name)}</b> {Verb(n.Action)}{(n.By is null ? "" : $" by {WebUtility.HtmlEncode(n.By)}")}</li>"));
        var more = news.Count > Listed ? $"<p>…and {news.Count - Listed} more changes.</p>" : "";
        var body = $"""
            <p>Hello,</p>
            <p>Changes in <b>{WebUtility.HtmlEncode(place)}</b> on BlueDrive:</p>
            <ul>{rows}</ul>
            {more}
            <p><a href="{baseUrl}{link}">Open</a></p>
            <p style="color:#888;font-size:12px">You get this email because you chose "Notify me" for this {(alert.FolderId is null ? "library" : "folder")}. Turn it off there.</p>
            """;
        email.Enqueue(alert.UserId, subject, body);
    }
}
