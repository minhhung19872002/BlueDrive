using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using BlueDrive.Application.Abstractions;
using BlueDrive.Application.Features.Identity;
using BlueDrive.Domain.Entities;
using BlueDrive.Domain.Enums;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace BlueDrive.Api.BlueAdmin;

/// <summary>
/// Contract sections 10 (usage reports) and 7 (DNS records). Daily reports count BlueDrive's audit trail by UTC day (<c>to</c> = yesterday):
/// <c>activeUsers</c> = people who did something audited that day (open, upload, edit, share…), <c>fileActivity</c> = views, edits, uploads,
/// shares. Storage reports are the current figures.
/// </summary>
public sealed partial class BlueAdminReportsController(IAppDbContext db, BlueAdminLinks links, TimeProvider clock) : BlueAdminControllerBase
{
    private static readonly string[] Periods = ["D7", "D30", "D90", "D180"];

    private static readonly AuditAction[] Viewed = [AuditAction.View, AuditAction.Download, AuditAction.ShareLinkAccess, AuditAction.LinkUsed];
    private static readonly AuditAction[] Edited = [AuditAction.Edit, AuditAction.Rename, AuditAction.VersionRestore];
    private static readonly AuditAction[] Uploaded = [AuditAction.Upload, AuditAction.Create];
    private static readonly AuditAction[] Shared = [AuditAction.Share, AuditAction.LinkCreated, AuditAction.PermissionGranted, AuditAction.GuestInvited];

    private sealed record Column(string Key, string Type, bool Chart = false);

    private sealed record Report(string Name, string Kind, Column[] Columns, string[]? OnlyPeriods = null)
    {
        public string[] Periods => OnlyPeriods ?? BlueAdminReportsController.Periods;
    }

    /// <summary>Adoption (contract 10.3): share, edit or comment on a file or folder.</summary>
    private static readonly AuditAction[] Collaborated = [.. Shared, .. Edited, AuditAction.Comment];

    /// <summary>The User-Agent of BlueDrive's mobile app (mobile/src/api/client.ts).</summary>
    private const string MobileAgent = "BlueDriveMobile/";

    private static readonly Report[] Reports =
    [
        new("activeUsers", "DAILY", [new("date", "date"), new("activeUsers", "int", true)]),
        new("fileActivity", "DAILY", [new("date", "date"), new("viewed", "int", true), new("edited", "int", true), new("uploaded", "int", true), new("shared", "int", true)]),
        new("storagePerUser", "PER_USER", [new("user", "user"), new("storageUsed", "bytes", true), new("quota", "bytes"), new("files", "int")]),
        new("storagePerSite", "PER_SITE", [new("site", "site"), new("storageUsed", "bytes", true), new("quota", "bytes"), new("lastActivity", "date")]),
        // Contract 10.3: days in the period with that activity; only people with a value > 0 get a row.
        new("adoption", "PER_USER", [new("user", "user"), new("contentCollaboration", "int", true), new("teamwork", "int", true), new("mobility", "int", true),
            new("lastActivityDate", "date")], ["D7", "D30"]),
        // P-DRIVE-24 (contract 10.6): the sites of collaboration groups, also of idle ones.
        new("groupActivity", "PER_GROUP", [new("group", "group"), new("lastActivityDate", "date"), new("files", "int"), new("activeFiles", "int", true), new("storageUsed", "bytes", true)]),
        // P-DRIVE-25 (contract 10.5): the recommendation survey; days and parts nobody answered about have no row.
        new("nps", "DAILY", [new("date", "date"), new("topic", "string"), new("promoters", "int", true), new("passives", "int", true), new("detractors", "int", true)], ["D7", "D30", "D90"]),
    ];

    [HttpGet("reports")]
    public IActionResult List() => Envelope(new { items = Reports.Select(Describe).ToList() });

    [HttpGet("reports/{name}")]
    public async Task<IActionResult> Get(string name, [FromQuery] string? period, [FromQuery] int? top, [FromQuery] string? cursor, CancellationToken ct)
    {
        var report = Reports.FirstOrDefault(r => r.Name == name) ?? throw BlueAdminException.NotFound("report_not_found");
        // Reports are about files and sites: BlueDrive administrators, or BlueAdmin's reader application.
        if (!Caller.IsApp) Caller.DemandDriveAdmin();
        period ??= "D30";
        if (!report.Periods.Contains(period)) throw BlueAdminException.BadRequest("period_unsupported");
        var days = int.Parse(period[1..], CultureInfo.InvariantCulture);
        var today = clock.GetUtcNow().UtcDateTime.Date;
        var from = today.AddDays(-days);
        var to = today.AddDays(-1);
        var csv = Request.Headers.Accept.ToString().Contains("text/csv", StringComparison.OrdinalIgnoreCase);
        var take = csv ? 1_000_000 : Math.Clamp(top ?? 100, 1, 500);
        var skip = csv ? 0 : DecodeOffset(cursor);

        List<Dictionary<string, object?>> rows;
        var total = 0;
        switch (report.Name)
        {
            case "activeUsers":
                var people = (await db.AuditLogs.AsNoTracking().Where(a => a.OccurredAt >= from && a.OccurredAt < today && a.UserId != null)
                        .GroupBy(a => a.OccurredAt.Date).Select(g => new { Day = g.Key, People = g.Select(a => a.UserId).Distinct().Count() }).ToListAsync(ct))
                    .ToDictionary(d => d.Day, d => d.People);
                rows = EachDay(from, to).Select(d => Row(("date", Day(d)), ("activeUsers", people.GetValueOrDefault(d)))).ToList();
                break;
            case "fileActivity":
                var counted = Viewed.Concat(Edited).Concat(Uploaded).Concat(Shared).ToArray();
                var counts = await db.AuditLogs.AsNoTracking().Where(a => a.OccurredAt >= from && a.OccurredAt < today && counted.Contains(a.Action))
                    .GroupBy(a => new { Day = a.OccurredAt.Date, a.Action }).Select(g => new { g.Key.Day, g.Key.Action, Count = g.Count() }).ToListAsync(ct);
                rows = EachDay(from, to).Select(d => Row(("date", Day(d)),
                    ("viewed", Sum(d, Viewed)), ("edited", Sum(d, Edited)), ("uploaded", Sum(d, Uploaded)), ("shared", Sum(d, Shared)))).ToList();
                int Sum(DateTime day, AuditAction[] actions) => counts.Where(c => c.Day == day && actions.Contains(c.Action)).Sum(c => c.Count);
                break;
            case "storagePerUser":
                var personal = db.Workspaces.AsNoTracking().Where(w => w.Type == WorkspaceType.Personal)
                    .Join(db.Users.AsNoTracking().Where(u => !u.IsApp), w => w.OwnerId, u => u.Id, (w, u) => new { w.Id, w.UsedBytes, w.QuotaBytes, User = u });
                total = await personal.CountAsync(ct);
                rows = (await personal.OrderByDescending(p => p.UsedBytes).ThenBy(p => p.User.Id).Skip(skip).Take(take)
                        .Select(p => new { p.User.Id, p.User.FullName, p.User.Username, p.UsedBytes, p.QuotaBytes, Files = db.Files.Count(f => f.WorkspaceId == p.Id && !f.IsDeleted) })
                        .ToListAsync(ct))
                    .Select(p => Row(("user", new UserRef(p.Id.ToString(), p.FullName, p.Username)), ("storageUsed", p.UsedBytes), ("quota", p.QuotaBytes), ("files", p.Files)))
                    .ToList();
                break;
            case "adoption":
                var ranked = await AdoptionAsync(db, from, today, ct);
                total = ranked.Count;
                var pageOf = ranked.Skip(skip).Take(take).ToList();
                var ids = pageOf.Select(r => r.User).ToList();
                var names = await db.Users.AsNoTracking().Where(u => ids.Contains(u.Id)).ToDictionaryAsync(u => u.Id, u => new { u.FullName, u.Username }, ct);
                rows = pageOf.Select(r => Row(
                        ("user", new UserRef(r.User.ToString(), names.GetValueOrDefault(r.User)?.FullName, names.GetValueOrDefault(r.User)?.Username)),
                        ("contentCollaboration", r.ContentCollaboration), ("teamwork", r.Teamwork), ("mobility", r.Mobility),
                        ("lastActivityDate", Day(r.LastActivity))))
                    .ToList();
                break;
            case "nps":
                var (firstDay, endDay) = (DateOnly.FromDateTime(from), DateOnly.FromDateTime(today));
                rows = (await db.NpsAnswers.AsNoTracking().Where(a => a.AnsweredOn >= firstDay && a.AnsweredOn < endDay)
                        .GroupBy(a => new { a.AnsweredOn, a.Area })
                        .Select(g => new { g.Key.AnsweredOn, g.Key.Area, Promoters = g.Count(a => a.Score >= 9), Passives = g.Count(a => a.Score == 7 || a.Score == 8), Detractors = g.Count(a => a.Score <= 6) })
                        .OrderBy(g => g.AnsweredOn).ThenBy(g => g.Area).ToListAsync(ct))
                    .Select(g => Row(("date", Day(g.AnsweredOn.ToDateTime(TimeOnly.MinValue))), ("topic", g.Area is null ? null : T("drive.feedback.area." + g.Area)),
                        ("promoters", g.Promoters), ("passives", g.Passives), ("detractors", g.Detractors))).ToList();
                break;
            case "groupActivity":
                var groups = db.UserGroups.AsNoTracking().Where(g => g.Collaboration && g.RemovedAt == null && db.Sites.Any(s => s.GroupId == g.Id));
                total = await groups.CountAsync(ct);
                var groupPage = await groups.OrderBy(g => g.Name).ThenBy(g => g.Id).Skip(skip).Take(take).ToListAsync(ct);
                var groupIds = groupPage.Select(g => (Guid?)g.Id).ToList();
                var spaceOf = await db.Sites.AsNoTracking().Where(s => groupIds.Contains(s.GroupId))
                    .Join(db.Workspaces.AsNoTracking(), s => s.SpaceId, w => w.Id, (s, w) => new { Group = s.GroupId!.Value, s.SpaceId, w.UsedBytes }).ToDictionaryAsync(s => s.Group, ct);
                var spaceIds = spaceOf.Values.Select(s => s.SpaceId).ToList();
                var files = await db.Files.AsNoTracking().Where(f => spaceIds.Contains(f.WorkspaceId) && !f.IsDeleted)
                    .GroupBy(f => f.WorkspaceId).Select(g => new { g.Key, Count = g.Count() }).ToDictionaryAsync(g => g.Key, g => g.Count, ct);
                var activity = await SpaceActivityAsync(db, spaceIds, from, today, ct);
                rows = groupPage.Select(g =>
                {
                    var space = spaceOf.GetValueOrDefault(g.Id);
                    var key = space?.SpaceId ?? Guid.Empty;
                    return Row(("group", new GroupRef(g.Id.ToString(), BlueIdDirectory.TitleOf(g))), ("lastActivityDate", activity.TryGetValue(key, out var a) ? Day(a.Last) : null),
                        ("files", files.GetValueOrDefault(key)), ("activeFiles", activity.GetValueOrDefault(key).ActiveFiles), ("storageUsed", space?.UsedBytes ?? 0));
                }).ToList();
                break;
            default: // storagePerSite
                var sites = db.Sites.AsNoTracking().Where(s => s.DeletedAt == null && s.PersonalOwnerId == null)
                    .Join(db.Workspaces.AsNoTracking(), s => s.SpaceId, w => w.Id, (s, w) => new { s.Id, s.UrlAlias, s.LastActivityAt, w.Name, w.UsedBytes, w.QuotaBytes });
                total = await sites.CountAsync(ct);
                rows = (await sites.OrderByDescending(s => s.UsedBytes).ThenBy(s => s.Id).Skip(skip).Take(take).ToListAsync(ct))
                    .Select(s => Row(("site", new { id = s.Id.ToString(), displayName = s.Name, url = links.Web("/sites/" + s.UrlAlias) }),
                        ("storageUsed", s.UsedBytes), ("quota", s.QuotaBytes), ("lastActivity", s.LastActivityAt is { } a ? Day(a) : null)))
                    .ToList();
                break;
        }

        if (csv) return Csv(report, rows);
        var next = report.Kind is "PER_USER" or "PER_SITE" or "PER_GROUP" && skip + rows.Count < total ? EncodeOffset(skip + rows.Count) : null;
        return Envelope(new
        {
            name = report.Name, period, from = Day(from), to = Day(to), generatedAt = clock.GetUtcNow().UtcDateTime,
            columns = Columns(report), rows, nextCursor = next,
        });
    }

    /// <summary>
    /// Per Space, over [<paramref name="from"/>, <paramref name="toExclusive"/>): the last time a person did something audited there, and how many
    /// files were opened, edited, uploaded or shared (each once). Spaces nobody used are left out.
    /// </summary>
    public static async Task<Dictionary<Guid, (DateTime Last, int ActiveFiles)>> SpaceActivityAsync(IAppDbContext db, IReadOnlyCollection<Guid> spaces, DateTime from,
        DateTime toExclusive, CancellationToken ct)
    {
        var audited = db.AuditLogs.AsNoTracking()
            .Where(a => a.OccurredAt >= from && a.OccurredAt < toExclusive && a.UserId != null && a.WorkspaceId != null && spaces.Contains(a.WorkspaceId.Value));
        var last = await audited.GroupBy(a => a.WorkspaceId!.Value).Select(g => new { g.Key, Last = g.Max(a => a.OccurredAt) }).ToListAsync(ct);
        var used = Viewed.Concat(Edited).Concat(Uploaded).Concat(Shared).ToArray();
        var active = await audited.Where(a => a.ResourceType == ResourceType.File && a.ResourceId != null && used.Contains(a.Action))
            .GroupBy(a => a.WorkspaceId!.Value).Select(g => new { g.Key, Count = g.Select(a => a.ResourceId).Distinct().Count() }).ToDictionaryAsync(g => g.Key, g => g.Count, ct);
        return last.ToDictionary(l => l.Key, l => (l.Last, active.GetValueOrDefault(l.Key)));
    }

    private sealed record GroupRef(string Id, string DisplayName);

    public sealed record AdoptionRow(Guid User, int ContentCollaboration, int Teamwork, int Mobility, DateTime LastActivity);

    /// <summary>
    /// Contract 10.3, per person: the UTC days in [<paramref name="from"/>, <paramref name="toExclusive"/>) with content collaboration (share,
    /// edit or comment on a file or folder), teamwork (anything audited in a site's space) and mobility (anything from the mobile app). Only
    /// people with a value &gt; 0, most active first, with the last day they did any of these.
    /// </summary>
    public static async Task<List<AdoptionRow>> AdoptionAsync(IAppDbContext db, DateTime from, DateTime toExclusive, CancellationToken ct)
    {
        var audited = db.AuditLogs.AsNoTracking().Where(a => a.OccurredAt >= from && a.OccurredAt < toExclusive && a.UserId != null);
        var siteSpaces = db.Sites.Select(x => x.SpaceId);
        var collaboration = await DaysPerPerson(audited.Where(a => Collaborated.Contains(a.Action)
            && (a.ResourceType == ResourceType.File || a.ResourceType == ResourceType.Folder)));
        var teamwork = await DaysPerPerson(audited.Where(a => a.WorkspaceId != null && siteSpaces.Contains(a.WorkspaceId.Value)));
        var mobility = await DaysPerPerson(audited.Where(a => a.UserAgent != null && a.UserAgent.StartsWith(MobileAgent)));
        return collaboration.Keys.Union(teamwork.Keys).Union(mobility.Keys)
            .Select(u => new AdoptionRow(u, collaboration.GetValueOrDefault(u).Days, teamwork.GetValueOrDefault(u).Days, mobility.GetValueOrDefault(u).Days,
                new[] { collaboration.GetValueOrDefault(u).Last, teamwork.GetValueOrDefault(u).Last, mobility.GetValueOrDefault(u).Last }.Max().Date))
            .OrderByDescending(r => r.ContentCollaboration + r.Teamwork + r.Mobility).ThenBy(r => r.User).ToList();

        async Task<Dictionary<Guid, (int Days, DateTime Last)>> DaysPerPerson(IQueryable<AuditLog> q) =>
            (await q.GroupBy(a => a.UserId!.Value)
                .Select(g => new { User = g.Key, Days = g.Select(a => a.OccurredAt.Date).Distinct().Count(), Last = g.Max(a => a.OccurredAt) }).ToListAsync(ct))
            .ToDictionary(x => x.User, x => (x.Days, x.Last));
    }

    /// <summary>Section 7: BlueDrive needs no DNS record of the organization's domains (sites live under BlueDrive's own address).</summary>
    [HttpGet("domains/{domain}/records")]
    public IActionResult Records(string domain)
    {
        if (!DomainRegex().IsMatch(domain)) throw BlueAdminException.NotFound("domain_not_found");
        return Envelope(new { items = Array.Empty<object>() });
    }

    private object Describe(Report r) => new
    {
        name = r.Name, titleKey = $"drive.rep.{r.Name}", title = T($"drive.rep.{r.Name}"),
        descriptionKey = $"drive.rep.{r.Name}.help", description = T($"drive.rep.{r.Name}.help"),
        kind = r.Kind, periods = r.Periods, columns = Columns(r),
    };

    private List<object> Columns(Report r) =>
        r.Columns.Select(c => (object)new { key = c.Key, type = c.Type, labelKey = $"drive.rep.col.{c.Key}", label = T($"drive.rep.col.{c.Key}"), chart = c.Chart ? true : (bool?)null })
            .ToList();

    /// <summary>Section 10.2: UTF-8 with BOM, labels on the first line, the <c>user</c> column as userPrincipalName.</summary>
    private FileContentResult Csv(Report report, List<Dictionary<string, object?>> rows)
    {
        var sb = new StringBuilder();
        sb.AppendLine(string.Join(',', report.Columns.Select(c => Escape(T($"drive.rep.col.{c.Key}")))));
        foreach (var row in rows)
            sb.AppendLine(string.Join(',', report.Columns.Select(c => Escape(row[c.Key] switch
            {
                UserRef u => u.UserPrincipalName ?? u.Id,
                GroupRef g => g.DisplayName,
                null => "",
                IFormattable f => f.ToString(null, CultureInfo.InvariantCulture),
                var o when c.Type == "site" => o.GetType().GetProperty("url")?.GetValue(o)?.ToString() ?? "",
                var o => o.ToString() ?? "",
            }))));
        var bytes = Encoding.UTF8.GetPreamble().Concat(Encoding.UTF8.GetBytes(sb.ToString())).ToArray();
        return File(bytes, "text/csv; charset=utf-8", $"{report.Name}.csv");

        static string Escape(string s) => s.IndexOfAny([',', '"', '\n', '\r']) >= 0 ? "\"" + s.Replace("\"", "\"\"") + "\"" : s;
    }

    private static Dictionary<string, object?> Row(params (string Key, object? Value)[] cells) => cells.ToDictionary(c => c.Key, c => c.Value);

    private static IEnumerable<DateTime> EachDay(DateTime from, DateTime to)
    {
        for (var d = from; d <= to; d = d.AddDays(1)) yield return d;
    }

    private static string Day(DateTime d) => d.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    private static string EncodeOffset(int offset) => Convert.ToBase64String(Encoding.UTF8.GetBytes("o:" + offset)).TrimEnd('=');

    private static int DecodeOffset(string? cursor)
    {
        if (string.IsNullOrEmpty(cursor)) return 0;
        try
        {
            var text = Encoding.UTF8.GetString(Convert.FromBase64String(cursor.PadRight(cursor.Length + (4 - cursor.Length % 4) % 4, '=')));
            if (text.StartsWith("o:", StringComparison.Ordinal) && int.TryParse(text[2..], out var n) && n >= 0) return n;
        }
        catch (FormatException)
        {
        }
        throw BlueAdminException.BadRequest("cursor_invalid");
    }

    private string T(string key) => BlueAdminText.Get(key, Lang);

    /// <summary>A-label, lower case (contract 7).</summary>
    [GeneratedRegex("^(?=.{1,253}$)([a-z0-9]([a-z0-9-]{0,61}[a-z0-9])?\\.)+[a-z][a-z0-9-]{0,61}[a-z0-9]$")]
    private static partial Regex DomainRegex();
}
