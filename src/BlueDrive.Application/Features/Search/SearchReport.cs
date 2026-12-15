using System.Text.RegularExpressions;
using BlueDrive.Application.Abstractions;
using BlueDrive.Domain.Entities;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace BlueDrive.Application.Features.Search;

// Microsoft Search's usage reports (SP-263): which words people search for most, and which find nothing (content to add, or a bookmark
// to create). Each first page of a search with words is counted, without who searched; rows are kept 90 days.

public static partial class SearchLog
{
    public const int KeepDays = 90;

    [GeneratedRegex(@"\s+")]
    private static partial Regex Spaces();

    public static string Normalise(string? q)
    {
        var s = Spaces().Replace((q ?? "").Trim(), " ").ToLowerInvariant();
        return s.Length > 200 ? s[..200] : s;
    }

    /// <summary>Counts a search (first page only, so turning pages is not a new search).</summary>
    public static async Task RecordAsync(IAppDbContext db, string? q, string scope, long results, int page, DateTime now, CancellationToken ct)
    {
        var query = Normalise(q);
        if (query.Length == 0 || page > 1) return;
        db.SearchQueryLogs.Add(new SearchQueryLog { Query = query, Scope = scope, Results = (int)Math.Min(results, int.MaxValue), At = now });
        await db.SaveChangesAsync(ct);
    }
}

public sealed record SearchQueryStat(string Query, int Count, double AverageResults);

public sealed record SearchReportDto(int Days, int Searches, int DistinctQueries, int WithoutResults, IReadOnlyList<SearchQueryStat> Top, IReadOnlyList<SearchQueryStat> NoResults,
    IReadOnlyDictionary<string, int> ByScope);

public sealed record GetSearchReportQuery(int Days = 30) : IRequest<SearchReportDto>;

/// <summary>Deletes searches older than <see cref="SearchLog.KeepDays"/> days (daily).</summary>
public sealed record PurgeSearchLogCommand : IRequest<int>;

public sealed class SearchReportHandlers(IAppDbContext db, TimeProvider clock)
    : IRequestHandler<GetSearchReportQuery, SearchReportDto>, IRequestHandler<PurgeSearchLogCommand, int>
{
    public async Task<SearchReportDto> Handle(GetSearchReportQuery q, CancellationToken ct)
    {
        var days = Math.Clamp(q.Days, 1, SearchLog.KeepDays);
        var since = clock.GetUtcNow().UtcDateTime.AddDays(-days);
        var rows = db.SearchQueryLogs.AsNoTracking().Where(x => x.At >= since);
        var searches = await rows.CountAsync(ct);
        var distinct = await rows.Select(x => x.Query).Distinct().CountAsync(ct);
        var none = await rows.CountAsync(x => x.Results == 0, ct);
        var top = (await rows.GroupBy(x => x.Query).Select(g => new { Query = g.Key, Count = g.Count(), Average = g.Average(x => (double)x.Results) })
            .OrderByDescending(x => x.Count).ThenBy(x => x.Query).Take(20).ToListAsync(ct)).Select(x => new SearchQueryStat(x.Query, x.Count, Math.Round(x.Average, 1))).ToList();
        var noResults = (await rows.Where(x => x.Results == 0).GroupBy(x => x.Query).Select(g => new { Query = g.Key, Count = g.Count() })
            .OrderByDescending(x => x.Count).ThenBy(x => x.Query).Take(20).ToListAsync(ct)).Select(x => new SearchQueryStat(x.Query, x.Count, 0)).ToList();
        var byScope = await rows.GroupBy(x => x.Scope).Select(g => new { g.Key, Count = g.Count() }).ToDictionaryAsync(x => x.Key, x => x.Count, ct);
        return new SearchReportDto(days, searches, distinct, none, top, noResults, byScope);
    }

    public async Task<int> Handle(PurgeSearchLogCommand cmd, CancellationToken ct)
    {
        var before = clock.GetUtcNow().UtcDateTime.AddDays(-SearchLog.KeepDays);
        return await db.SearchQueryLogs.Where(x => x.At < before).ExecuteDeleteAsync(ct);
    }
}
