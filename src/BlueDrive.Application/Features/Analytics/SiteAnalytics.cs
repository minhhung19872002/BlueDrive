using BlueDrive.Application.Abstractions;
using BlueDrive.Application.Common;
using BlueDrive.Application.Features.Access;
using BlueDrive.Application.Features.Lists;
using BlueDrive.Application.Features.Pages;
using BlueDrive.Application.Features.Sites;
using BlueDrive.Application.Settings;
using BlueDrive.Domain.Entities;
using BlueDrive.Domain.Enums;
using BlueDrive.Domain.Permissions;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace BlueDrive.Application.Features.Analytics;

// Spec 6.9 / 6.2.11: site usage (views, unique viewers, popular pages and files, traffic by hour and weekday, devices), news reads and page
// analytics. Daily figures are recomputed from the raw views (never added up), in the site's time zone; the tenant may keep counts only.

public sealed record UsageTotals(long Views, long? UniqueViewers, double? AverageReadSeconds, long DesktopViews, long MobileViews);

public sealed record UsageDay(DateOnly Day, long Views, long? UniqueViewers);

/// <summary>Weekday 0 = Sunday … 6 = Saturday, hour 0–23, in the site's time zone.</summary>
public sealed record UsageHour(int Weekday, int Hour, long Views);

public sealed record PopularItem(Guid Id, string Title, string Kind, string Url, long Views, long? UniqueViewers);

public sealed record SiteAnalyticsDto(int Days, bool ViewersTracked, string TimeZone, UsageTotals Totals, IReadOnlyList<UsageDay> Trend, IReadOnlyList<UsageHour> Hours,
    IReadOnlyList<PopularItem> TopPages, IReadOnlyList<PopularItem> TopNews, IReadOnlyList<PopularItem> TopFiles,
    IReadOnlyList<SharedExternallyItem>? SharedExternally = null);

/// <summary>
/// "Shared with external users" of SharePoint's site usage: items of the site with a live "anyone" link or granted to guests. Only for who
/// manages the site's permissions (null for the others).
/// </summary>
public sealed record SharedExternallyItem(Guid Id, string Name, string Kind, string? Url, int AnyoneLinks, int Guests);

public sealed record PageAnalyticsDto(int Days, bool ViewersTracked, UsageTotals Totals, IReadOnlyList<UsageDay> Trend);

public sealed record RawPopular(Guid Id, long Views, long? UniqueViewers);

/// <summary>Raw-SQL aggregation over analytics.* (Infrastructure). <c>zone</c> is an IANA time zone name.</summary>
public interface ISiteAnalyticsStore
{
    /// <summary>Deletes and rebuilds the site's daily rows of [from, to] from analytics.page_views / file_views; returns the rows written.</summary>
    Task<int> RecomputeAsync(Guid siteId, string zone, DateOnly from, DateOnly to, CancellationToken ct);

    /// <summary>Sites with a raw view since the instant (the nightly job recomputes only those).</summary>
    Task<IReadOnlyList<Guid>> SitesWithViewsAsync(DateTime sinceUtc, CancellationToken ct);

    /// <summary>Monthly partitions of the view tables, created ahead (rows of a month without its partition go to the default one).</summary>
    Task EnsurePartitionsAsync(DateOnly month, int monthsAhead, CancellationToken ct);

    /// <summary>Days before <paramref name="today"/> come from the daily rows, today from the raw views.</summary>
    Task<(UsageTotals Totals, IReadOnlyList<UsageDay> Trend)> UsageAsync(Guid siteId, Guid? pageId, string zone, DateOnly from, DateOnly today, CancellationToken ct);
    Task<IReadOnlyList<UsageHour>> HoursAsync(Guid siteId, string zone, DateOnly from, DateOnly today, CancellationToken ct);
    Task<IReadOnlyList<RawPopular>> TopPagesAsync(Guid siteId, string zone, DateOnly from, DateOnly today, bool news, int take, CancellationToken ct);
    Task<IReadOnlyList<RawPopular>> TopFilesAsync(Guid siteId, string zone, DateOnly from, DateOnly today, int take, CancellationToken ct);

    /// <summary>Sets the reading time of a view of the last two hours, once; a named view only by its viewer.</summary>
    Task<bool> SetReadTimeAsync(Guid viewId, Guid userId, int bucket, CancellationToken ct);
}

public sealed record GetSiteAnalyticsQuery(Guid SiteId, int Days = 30) : IRequest<SiteAnalyticsDto>;

public sealed record GetPageAnalyticsQuery(Guid PageId, int Days = 30) : IRequest<PageAnalyticsDto>;

public sealed record RecordReadTimeCommand(Guid ViewId, int Seconds) : IRequest<Unit>;

/// <summary>Administrators: recompute the daily figures of every site for the last N days (the nightly job does the last 3).</summary>
public sealed record RecomputeAnalyticsCommand(int Days = 30) : IRequest<int>;

public static class AnalyticsPeriod
{
    public static readonly int[] Allowed = [7, 30, 90];

    /// <summary>Reading time is stored in 10-second buckets (0 = under 10 s … 100 = 1,000 s or more).</summary>
    public static int Bucket(int seconds) => Math.Clamp(seconds / 10, 0, 100);

    /// <summary>The IANA name PostgreSQL understands (a Windows id is converted; unknown → UTC).</summary>
    public static string Iana(TimeZoneInfo zone) =>
        zone.HasIanaId ? zone.Id : TimeZoneInfo.TryConvertWindowsIdToIanaId(zone.Id, out var iana) ? iana : "UTC";

    public static TimeZoneInfo ZoneOf(Site site) => ListValues.Clock.ZoneOf(SiteJson.Read<SiteRegional>(site.Regional).TimeZone);

    public static DateOnly Today(DateTime utcNow, TimeZoneInfo zone) => DateOnly.FromDateTime(TimeZoneInfo.ConvertTimeFromUtc(utcNow, zone));
}

/// <summary>Recomputes daily figures (shared by the nightly job and the administrators' command).</summary>
public sealed class AnalyticsRecompute(IAppDbContext db, ISiteAnalyticsStore store, TimeProvider clock)
{
    public async Task<int> RunAsync(int days, bool onlyActive, CancellationToken ct)
    {
        var now = clock.GetUtcNow().UtcDateTime;
        var ids = onlyActive
            ? await store.SitesWithViewsAsync(now.AddDays(-days - 1), ct)
            : await db.Sites.AsNoTracking().Where(s => s.DeletedAt == null).Select(s => s.Id).ToListAsync(ct);
        var written = 0;
        foreach (var chunk in ids.Chunk(200))
        {
            var sites = await db.Sites.AsNoTracking().Where(s => chunk.Contains(s.Id)).ToListAsync(ct);
            foreach (var site in sites)
            {
                var zone = AnalyticsPeriod.ZoneOf(site);
                var today = AnalyticsPeriod.Today(now, zone);
                written += await store.RecomputeAsync(site.Id, AnalyticsPeriod.Iana(zone), today.AddDays(-(days - 1)), today, ct);
            }
        }
        var month = DateOnly.FromDateTime(now);
        await store.EnsurePartitionsAsync(new DateOnly(month.Year, month.Month, 1), 2, ct);
        return written;
    }
}

public sealed class SiteAnalyticsHandlers(IAppDbContext db, ICurrentUser me, SiteAccess sites, PageAccess pages, IItemPermissionService engine, ISiteAnalyticsStore store,
    AnalyticsRecompute recompute, ISettingsService settings, TimeProvider clock)
    : IRequestHandler<GetSiteAnalyticsQuery, SiteAnalyticsDto>, IRequestHandler<GetPageAnalyticsQuery, PageAnalyticsDto>, IRequestHandler<RecordReadTimeCommand, Unit>,
      IRequestHandler<RecomputeAnalyticsCommand, int>
{
    private static int Days(int days) => AnalyticsPeriod.Allowed.Contains(days) ? days : throw new AppException("Khoảng thời gian là 7, 30 hoặc 90 ngày.");

    public async Task<SiteAnalyticsDto> Handle(GetSiteAnalyticsQuery q, CancellationToken ct)
    {
        var days = Days(q.Days);
        var (site, _) = await sites.LoadAsync(q.SiteId, ct);
        var (rights, _) = await sites.RightsAsync(site, ct);
        if (!rights.Has(AccessRight.ViewPageAnalytics)) throw new ForbiddenException("Bạn không có quyền xem phân tích của site.");
        var zone = AnalyticsPeriod.Iana(AnalyticsPeriod.ZoneOf(site));
        var today = AnalyticsPeriod.Today(clock.GetUtcNow().UtcDateTime, AnalyticsPeriod.ZoneOf(site));
        var from = today.AddDays(-(days - 1));
        var (totals, trend) = await store.UsageAsync(site.Id, null, zone, from, today, ct);
        var hours = await store.HoursAsync(site.Id, zone, from, today, ct);
        var topPages = await PagesAsync(await store.TopPagesAsync(site.Id, zone, from, today, false, 30, ct), site.UrlAlias, ct);
        var topNews = await PagesAsync(await store.TopPagesAsync(site.Id, zone, from, today, true, 30, ct), site.UrlAlias, ct);
        var topFiles = await FilesAsync(await store.TopFilesAsync(site.Id, zone, from, today, 30, ct), ct);
        var tracked = await settings.GetAsync(SettingKeys.SitesTrackViewers, true, ct);
        var shared = rights.Has(AccessRight.ManagePermissions) ? await SharedExternallyAsync(site, ct) : null;
        return new SiteAnalyticsDto(days, tracked, zone, totals, trend, hours, topPages, topNews, topFiles, shared);
    }

    public const int MaxSharedExternally = 50;

    private async Task<List<SharedExternallyItem>> SharedExternallyAsync(Site site, CancellationToken ct)
    {
        var now = clock.GetUtcNow().UtcDateTime;
        var nodes = db.Securables.AsNoTracking().Where(s => s.SpaceId == site.SpaceId && !s.IsDeleted);
        var anyone = await db.ShareLinks.AsNoTracking()
            .Where(l => l.Scope == ShareLinkScope.Anyone && !l.IsRevoked && (l.ExpiresAt == null || l.ExpiresAt > now))
            .Join(nodes, l => l.ResourceId, s => s.Id, (l, s) => s.Id)
            .GroupBy(id => id).Select(g => new { Id = g.Key, Count = g.Count() }).ToDictionaryAsync(x => x.Id, x => x.Count, ct);
        var guests = await db.AclEntries.AsNoTracking()
            .Where(e => (e.ExpiresAt == null || e.ExpiresAt > now) && (e.PrincipalKind == PrincipalKind.Guest || db.Users.Any(u => u.Id == e.PrincipalId && u.IsGuest)))
            .Join(nodes, e => e.ScopeId, s => s.Id, (e, s) => new { s.Id, e.PrincipalId }).Distinct()
            .GroupBy(x => x.Id).Select(g => new { Id = g.Key, Count = g.Count() }).ToDictionaryAsync(x => x.Id, x => x.Count, ct);
        var ids = anyone.Keys.Union(guests.Keys)
            .OrderByDescending(id => anyone.GetValueOrDefault(id) + guests.GetValueOrDefault(id)).ThenBy(id => id).Take(MaxSharedExternally).ToList();
        var names = await nodes.Where(s => ids.Contains(s.Id)).Select(s => new { s.Id, s.Name, s.Kind }).ToDictionaryAsync(s => s.Id, ct);
        return ids.Where(names.ContainsKey).Select(id =>
        {
            var n = names[id];
            (string Kind, string? Url) link = n.Kind switch
            {
                SecurableKind.File => ("file", $"/files/{id}"),
                SecurableKind.Page => ("page", $"/sites/{site.UrlAlias}/pages/{id}"),
                SecurableKind.Space => ("site", $"/sites/{site.UrlAlias}"),
                SecurableKind.Folder => ("folder", (string?)null),
                _ => (n.Kind.ToString().ToLowerInvariant(), null),
            };
            return new SharedExternallyItem(id, n.Name, link.Kind, link.Url, anyone.GetValueOrDefault(id), guests.GetValueOrDefault(id));
        }).ToList();
    }

    /// <summary>Popular content is trimmed: only what the reader of the report can open is named (at most 10).</summary>
    private async Task<List<PopularItem>> PagesAsync(IReadOnlyList<RawPopular> raw, string alias, CancellationToken ct)
    {
        var uid = me.RequireUserId();
        var ids = raw.Select(r => r.Id).ToList();
        var rows = await db.Pages.AsNoTracking().Where(p => ids.Contains(p.Id) && p.DeletedAt == null).Select(p => new { p.Id, p.Title, p.IsNews }).ToDictionaryAsync(p => p.Id, ct);
        var result = new List<PopularItem>();
        foreach (var r in raw)
        {
            if (result.Count == 10) break;
            if (!rows.TryGetValue(r.Id, out var p) || !await engine.HasAsync(uid, p.Id, AccessRight.ViewItems, ct)) continue;
            result.Add(new PopularItem(p.Id, p.Title, p.IsNews ? "news" : "page", $"/sites/{alias}/pages/{p.Id}", r.Views, r.UniqueViewers));
        }
        return result;
    }

    private async Task<List<PopularItem>> FilesAsync(IReadOnlyList<RawPopular> raw, CancellationToken ct)
    {
        var uid = me.RequireUserId();
        var ids = raw.Select(r => r.Id).ToList();
        var rows = await db.Files.AsNoTracking().Where(f => ids.Contains(f.Id) && f.DeletedAt == null).Select(f => new { f.Id, f.Name }).ToDictionaryAsync(f => f.Id, ct);
        var result = new List<PopularItem>();
        foreach (var r in raw)
        {
            if (result.Count == 10) break;
            if (!rows.TryGetValue(r.Id, out var f) || !await engine.HasAsync(uid, f.Id, AccessRight.ViewItems, ct)) continue;
            result.Add(new PopularItem(f.Id, f.Name, "file", $"/files/{f.Id}", r.Views, r.UniqueViewers));
        }
        return result;
    }

    public async Task<PageAnalyticsDto> Handle(GetPageAnalyticsQuery q, CancellationToken ct)
    {
        var days = Days(q.Days);
        var (page, site) = await pages.LoadAsync(q.PageId, ct);
        await pages.DemandAsync(page, AccessRight.ViewPageAnalytics, "Bạn không có quyền xem phân tích của trang.", ct);
        var zone = AnalyticsPeriod.ZoneOf(site);
        var today = AnalyticsPeriod.Today(clock.GetUtcNow().UtcDateTime, zone);
        var (totals, trend) = await store.UsageAsync(site.Id, page.Id, AnalyticsPeriod.Iana(zone), today.AddDays(-(days - 1)), today, ct);
        return new PageAnalyticsDto(days, await settings.GetAsync(SettingKeys.SitesTrackViewers, true, ct), totals, trend);
    }

    public async Task<Unit> Handle(RecordReadTimeCommand cmd, CancellationToken ct)
    {
        if (cmd.Seconds < 0) throw new AppException("Thời gian đọc không hợp lệ.");
        if (!await store.SetReadTimeAsync(cmd.ViewId, me.RequireUserId(), AnalyticsPeriod.Bucket(cmd.Seconds), ct)) throw new NotFoundException("Không tìm thấy lượt xem.");
        return Unit.Value;
    }

    public async Task<int> Handle(RecomputeAnalyticsCommand cmd, CancellationToken ct)
    {
        await sites.DemandAdminAsync(ct);
        return await recompute.RunAsync(Math.Clamp(cmd.Days, 1, 400), false, ct);
    }
}
