using BlueDrive.Application.Features.Analytics;
using BlueDrive.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Npgsql;

namespace BlueDrive.Infrastructure.Analytics;

/// <summary>
/// analytics.* (spec 6.9). Raw views: page_views / file_views (partitioned by month). Daily rows — daily_site_stats, daily_site_hours,
/// daily_page_stats, daily_file_stats — are deleted and rebuilt from the raw views for a range of days in the site's time zone, never
/// incremented. Unique viewers of a period are counted on the raw views (daily uniques do not add up).
/// </summary>
public sealed class SiteAnalyticsStore(AppDbContext db, ILogger<SiteAnalyticsStore> log) : ISiteAnalyticsStore
{
    /// <summary>The UTC bounds of local days [from, to] of a zone: {lo} ≤ viewed_at &lt; {hi}.</summary>
    private const string Bounds = "viewed_at >= ({1}::date::timestamp AT TIME ZONE {0}) AND viewed_at < (({2}::date + 1)::timestamp AT TIME ZONE {0})";

    private const string Day = "(viewed_at AT TIME ZONE {0})::date";

    public async Task<int> RecomputeAsync(Guid siteId, string zone, DateOnly from, DateOnly to, CancellationToken ct)
    {
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        object[] p = [zone, from, to, siteId, db.CurrentTenantId];
        var written = 0;
        await db.Database.ExecuteSqlRawAsync(
            """
            DELETE FROM analytics.daily_site_stats WHERE tenant_id = {4} AND site_id = {3} AND day BETWEEN {1} AND {2};
            DELETE FROM analytics.daily_site_hours WHERE tenant_id = {4} AND site_id = {3} AND day BETWEEN {1} AND {2};
            DELETE FROM analytics.daily_page_stats WHERE tenant_id = {4} AND site_id = {3} AND day BETWEEN {1} AND {2};
            DELETE FROM analytics.daily_file_stats WHERE tenant_id = {4} AND site_id = {3} AND day BETWEEN {1} AND {2};
            """, p, ct);
        written += await db.Database.ExecuteSqlRawAsync(
            $"""
             INSERT INTO analytics.daily_site_stats (tenant_id, site_id, day, views, viewers, mobile_views, read_sum, read_count)
             SELECT {"{4}"}, {"{3}"}, {Day}, count(*), count(DISTINCT user_id), count(*) FILTER (WHERE device = 'mobile'), coalesce(sum(duration_bucket), 0), count(duration_bucket)
             FROM analytics.page_views WHERE tenant_id = {"{4}"} AND site_id = {"{3}"} AND {Bounds} GROUP BY 3
             """, p, ct);
        written += await db.Database.ExecuteSqlRawAsync(
            $"""
             INSERT INTO analytics.daily_site_hours (tenant_id, site_id, day, hour, views)
             SELECT {"{4}"}, {"{3}"}, {Day}, extract(hour FROM viewed_at AT TIME ZONE {"{0}"})::int, count(*)
             FROM analytics.page_views WHERE tenant_id = {"{4}"} AND site_id = {"{3}"} AND {Bounds} GROUP BY 3, 4
             """, p, ct);
        written += await db.Database.ExecuteSqlRawAsync(
            $"""
             INSERT INTO analytics.daily_page_stats (tenant_id, page_id, day, site_id, views, viewers, mobile_views, read_sum, read_count)
             SELECT {"{4}"}, page_id, {Day}, {"{3}"}, count(*), count(DISTINCT user_id), count(*) FILTER (WHERE device = 'mobile'), coalesce(sum(duration_bucket), 0), count(duration_bucket)
             FROM analytics.page_views WHERE tenant_id = {"{4}"} AND site_id = {"{3}"} AND {Bounds} GROUP BY 2, 3
             """, p, ct);
        written += await db.Database.ExecuteSqlRawAsync(
            $"""
             INSERT INTO analytics.daily_file_stats (tenant_id, file_id, day, site_id, views, viewers)
             SELECT {"{4}"}, file_id, {Day}, {"{3}"}, count(*), count(DISTINCT user_id)
             FROM analytics.file_views WHERE tenant_id = {"{4}"} AND site_id = {"{3}"} AND {Bounds} GROUP BY 2, 3
             """, p, ct);
        await tx.CommitAsync(ct);
        return written;
    }

    public async Task<IReadOnlyList<Guid>> SitesWithViewsAsync(DateTime sinceUtc, CancellationToken ct)
    {
        var since = DateTime.SpecifyKind(sinceUtc, DateTimeKind.Utc);
        return await db.Database.SqlQueryRaw<Guid>(
            """
            SELECT DISTINCT site_id AS "Value" FROM analytics.page_views WHERE tenant_id = {1} AND viewed_at >= {0}
            UNION SELECT DISTINCT site_id FROM analytics.file_views WHERE tenant_id = {1} AND viewed_at >= {0}
            """, since, db.CurrentTenantId).ToListAsync(ct);
    }

    public async Task EnsurePartitionsAsync(DateOnly month, int monthsAhead, CancellationToken ct)
    {
        // Only months still ahead: the current month's rows may already sit in the default partition, which would block its partition.
        for (var i = 1; i <= monthsAhead; i++)
        {
            var start = month.AddMonths(i);
            var end = start.AddMonths(1);
            foreach (var table in new[] { "page_views", "file_views" })
            {
                var name = $"{table}_{start:yyyy_MM}";
                try
                {
                    await db.Database.ExecuteSqlRawAsync(
                        $"CREATE TABLE IF NOT EXISTS analytics.{name} PARTITION OF analytics.{table} FOR VALUES FROM ('{start:yyyy-MM-dd}') TO ('{end:yyyy-MM-dd}')", ct);
                }
                catch (PostgresException e) when (e.SqlState == PostgresErrorCodes.CheckViolation)
                {
                    log.LogWarning("Phân vùng {Name} chưa tạo được: phân vùng mặc định đã có dữ liệu của tháng này", name);
                }
            }
        }
    }

    public sealed class TotalsRow
    {
        public long Views { get; set; }
        public long Mobile { get; set; }
        public long ReadSum { get; set; }
        public long ReadCount { get; set; }
    }

    public sealed class DayRow
    {
        public DateOnly Day { get; set; }
        public long Views { get; set; }
        public long Viewers { get; set; }
    }

    public sealed class HourRow
    {
        public int Weekday { get; set; }
        public int Hour { get; set; }
        public long Views { get; set; }
    }

    public sealed class PopularRow
    {
        public Guid Id { get; set; }
        public long Views { get; set; }
    }

    public sealed class ViewersRow
    {
        public Guid Id { get; set; }
        public long Viewers { get; set; }
    }

    private static double? Average(long sum, long count) => count == 0 ? null : Math.Round((sum * 10.0 + count * 5.0) / count, 1);

    public async Task<(UsageTotals Totals, IReadOnlyList<UsageDay> Trend)> UsageAsync(Guid siteId, Guid? pageId, string zone, DateOnly from, DateOnly today, CancellationToken ct)
    {
        // Past days from the daily rows, today from the raw views (the nightly job has not run yet).
        var daily = pageId is null ? "analytics.daily_site_stats WHERE tenant_id = {5} AND site_id = {3}" : "analytics.daily_page_stats WHERE tenant_id = {5} AND page_id = {4}";
        var raw = pageId is null ? "site_id = {3}" : "page_id = {4}";
        object[] p = [zone, from, today, siteId, pageId ?? Guid.Empty, db.CurrentTenantId];
        var days = await db.Database.SqlQueryRaw<DayRow>(
            $"""
             SELECT day, views, viewers FROM {daily} AND day >= {"{1}"} AND day < {"{2}"}
             UNION ALL
             SELECT {"{2}"}::date AS day, count(*) AS views, count(DISTINCT user_id) AS viewers
             FROM analytics.page_views WHERE tenant_id = {"{5}"} AND {raw} AND viewed_at >= ({"{2}"}::date::timestamp AT TIME ZONE {"{0}"}) HAVING count(*) > 0
             """, p).ToListAsync(ct);
        var totals = (await db.Database.SqlQueryRaw<TotalsRow>(
            $"""
             SELECT coalesce(sum(views), 0)::bigint AS views, coalesce(sum(mobile), 0)::bigint AS mobile, coalesce(sum(read_sum), 0)::bigint AS read_sum,
                    coalesce(sum(read_count), 0)::bigint AS read_count FROM (
               SELECT views, mobile_views AS mobile, read_sum, read_count FROM {daily} AND day >= {"{1}"} AND day < {"{2}"}
               UNION ALL
               SELECT count(*), count(*) FILTER (WHERE device = 'mobile'), coalesce(sum(duration_bucket), 0), count(duration_bucket)
               FROM analytics.page_views WHERE tenant_id = {"{5}"} AND {raw} AND viewed_at >= ({"{2}"}::date::timestamp AT TIME ZONE {"{0}"})) x
             """, p).ToListAsync(ct))[0];
        var viewers = (await db.Database.SqlQueryRaw<long>(
            $"""SELECT count(DISTINCT user_id) AS "Value" FROM analytics.page_views WHERE tenant_id = {"{5}"} AND {raw} AND {Bounds}""", p).ToListAsync(ct))[0];
        // Counts only (privacy setting): no viewer is known, so unique viewers are unknown rather than zero.
        long? Unique(long views, long v) => views > 0 && v == 0 ? null : v;
        var byDay = days.ToDictionary(d => d.Day);
        var trend = new List<UsageDay>();
        for (var d = from; d <= today; d = d.AddDays(1))
            trend.Add(byDay.TryGetValue(d, out var r) ? new UsageDay(d, r.Views, Unique(r.Views, r.Viewers)) : new UsageDay(d, 0, 0));
        return (new UsageTotals(totals.Views, Unique(totals.Views, viewers), Average(totals.ReadSum, totals.ReadCount), totals.Views - totals.Mobile, totals.Mobile), trend);
    }

    public async Task<IReadOnlyList<UsageHour>> HoursAsync(Guid siteId, string zone, DateOnly from, DateOnly today, CancellationToken ct)
    {
        var rows = await db.Database.SqlQueryRaw<HourRow>(
            """
            SELECT weekday, hour, sum(views)::bigint AS views FROM (
              SELECT extract(dow FROM day)::int AS weekday, hour, views FROM analytics.daily_site_hours WHERE tenant_id = {4} AND site_id = {3} AND day >= {1} AND day < {2}
              UNION ALL
              SELECT extract(dow FROM viewed_at AT TIME ZONE {0})::int, extract(hour FROM viewed_at AT TIME ZONE {0})::int, 1
              FROM analytics.page_views WHERE tenant_id = {4} AND site_id = {3} AND viewed_at >= ({2}::date::timestamp AT TIME ZONE {0})) x
            GROUP BY 1, 2 ORDER BY 1, 2
            """, zone, from, today, siteId, db.CurrentTenantId).ToListAsync(ct);
        return rows.Select(r => new UsageHour(r.Weekday, r.Hour, r.Views)).ToList();
    }

    public async Task<IReadOnlyList<RawPopular>> TopPagesAsync(Guid siteId, string zone, DateOnly from, DateOnly today, bool news, int take, CancellationToken ct)
    {
        object[] p = [zone, from, today, siteId, news, db.CurrentTenantId];
        var rows = await db.Database.SqlQueryRaw<PopularRow>(
            $"""
             SELECT x.id, sum(x.views)::bigint AS views FROM (
               SELECT page_id AS id, views FROM analytics.daily_page_stats WHERE tenant_id = {"{5}"} AND site_id = {"{3}"} AND day >= {"{1}"} AND day < {"{2}"}
               UNION ALL
               SELECT page_id, 1 FROM analytics.page_views WHERE tenant_id = {"{5}"} AND site_id = {"{3}"} AND viewed_at >= ({"{2}"}::date::timestamp AT TIME ZONE {"{0}"})) x
             JOIN pages.pages pg ON pg.tenant_id = {"{5}"} AND pg.id = x.id AND pg.deleted_at IS NULL AND pg.is_news = {"{4}"}
             GROUP BY x.id ORDER BY 2 DESC, x.id LIMIT {Math.Clamp(take, 1, 100)}
             """, p).ToListAsync(ct);
        var viewers = await ViewersAsync("page_views", "page_id", rows.Select(r => r.Id).ToArray(), zone, from, today, ct);
        return rows.Select(r => new RawPopular(r.Id, r.Views, viewers.TryGetValue(r.Id, out var v) && v > 0 ? v : null)).ToList();
    }

    public async Task<IReadOnlyList<RawPopular>> TopFilesAsync(Guid siteId, string zone, DateOnly from, DateOnly today, int take, CancellationToken ct)
    {
        object[] p = [zone, from, today, siteId, db.CurrentTenantId];
        var rows = await db.Database.SqlQueryRaw<PopularRow>(
            $"""
             SELECT id, sum(views)::bigint AS views FROM (
               SELECT file_id AS id, views FROM analytics.daily_file_stats WHERE tenant_id = {"{4}"} AND site_id = {"{3}"} AND day >= {"{1}"} AND day < {"{2}"}
               UNION ALL
               SELECT file_id, 1 FROM analytics.file_views WHERE tenant_id = {"{4}"} AND site_id = {"{3}"} AND viewed_at >= ({"{2}"}::date::timestamp AT TIME ZONE {"{0}"})) x
             GROUP BY id ORDER BY 2 DESC, id LIMIT {Math.Clamp(take, 1, 100)}
             """, p).ToListAsync(ct);
        var viewers = await ViewersAsync("file_views", "file_id", rows.Select(r => r.Id).ToArray(), zone, from, today, ct);
        return rows.Select(r => new RawPopular(r.Id, r.Views, viewers.TryGetValue(r.Id, out var v) && v > 0 ? v : null)).ToList();
    }

    private async Task<Dictionary<Guid, long>> ViewersAsync(string table, string column, Guid[] ids, string zone, DateOnly from, DateOnly today, CancellationToken ct)
    {
        if (ids.Length == 0) return [];
        var rows = await db.Database.SqlQueryRaw<ViewersRow>(
            $"SELECT {column} AS id, count(DISTINCT user_id) AS viewers FROM analytics.{table} WHERE tenant_id = {{4}} AND {column} = ANY({{3}}) AND {Bounds} GROUP BY 1",
            zone, from, today, ids, db.CurrentTenantId).ToListAsync(ct);
        return rows.ToDictionary(r => r.Id, r => r.Viewers);
    }

    public async Task<bool> SetReadTimeAsync(Guid viewId, Guid userId, int bucket, CancellationToken ct) =>
        await db.Database.ExecuteSqlRawAsync(
            """
            UPDATE analytics.page_views SET duration_bucket = {1}
            WHERE tenant_id = {3} AND id = {0} AND viewed_at > now() - interval '2 hours' AND duration_bucket IS NULL AND (user_id IS NULL OR user_id = {2})
            """, [viewId, bucket, userId, db.CurrentTenantId], ct) > 0;
}
