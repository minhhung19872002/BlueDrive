using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using BlueDrive.Application.Features.Lists;
using BlueDrive.Application.Features.Pages;
using BlueDrive.Application.Features.Search;
using BlueDrive.Domain.Entities;
using BlueDrive.Domain.Enums;
using BlueDrive.Domain.Permissions;
using BlueDrive.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Npgsql;
using NpgsqlTypes;

namespace BlueDrive.Infrastructure.Search;

/// <summary>
/// search.documents (spec 6.8): one row per published page/news post and per list item, with its tokens (title weight A, text weight D) from
/// <see cref="SearchText.Tokens"/> (unaccented, bigrams for unspaced scripts). Rows are written by the page and item stores; the search trims
/// by the same scope rule as the permission engine in the same statement, before counting.
/// </summary>
public sealed class DocumentSearchIndex(AppDbContext db, BlueDrive.Application.Abstractions.IContentSanitizer sanitizer, ILogger<DocumentSearchIndex> log) : ISearchIndexer, IDocumentSearch
{
    private const int MaxBody = 20_000;

    private static string Join(IEnumerable<string> tokens) => string.Join(' ', tokens);

    private async Task UpsertAsync(Guid id, string kind, Guid siteId, Guid? listId, string title, string body, string url, Guid? author, Guid? createdBy, DateTime modified,
        string? language, IReadOnlyList<Guid> audiences, bool ownerOnly, IReadOnlyList<Guid> terms, CancellationToken ct)
    {
        if (body.Length > MaxBody) body = body[..MaxBody];
        await db.Database.ExecuteSqlRawAsync(
            """
            INSERT INTO search.documents (id, tenant_id, kind, site_id, list_id, title, body, url, author_id, created_by, modified_at, language, audiences, owner_only, term_ids, tokens)
            VALUES ({0}, {16}, {1}, {2}, {3}, {4}, {5}, {6}, {7}, {8}, {9}, {10}, {11}, {12}, {13},
                    setweight(to_tsvector('simple', {14}), 'A') || setweight(to_tsvector('simple', {15}), 'D'))
            ON CONFLICT (id) DO UPDATE SET kind = EXCLUDED.kind, site_id = EXCLUDED.site_id, list_id = EXCLUDED.list_id, title = EXCLUDED.title, body = EXCLUDED.body,
                url = EXCLUDED.url, author_id = EXCLUDED.author_id, created_by = EXCLUDED.created_by, modified_at = EXCLUDED.modified_at, language = EXCLUDED.language,
                audiences = EXCLUDED.audiences, owner_only = EXCLUDED.owner_only, term_ids = EXCLUDED.term_ids, tokens = EXCLUDED.tokens
            WHERE search.documents.tenant_id = EXCLUDED.tenant_id
            """,
            [id, kind, siteId, Nullable(listId, NpgsqlDbType.Uuid), title, body, url, Nullable(author, NpgsqlDbType.Uuid), Nullable(createdBy, NpgsqlDbType.Uuid),
                DateTime.SpecifyKind(modified, DateTimeKind.Utc), Nullable(language, NpgsqlDbType.Varchar), audiences.ToArray(), ownerOnly, terms.ToArray(),
                Join(SearchText.Tokens(title)), Join(SearchText.Tokens(body, 5000)), db.CurrentTenantId], ct);
    }

    /// <summary>A typed NULL-able parameter (EF cannot map a bare DBNull in raw SQL).</summary>
    private static NpgsqlParameter Nullable(object? value, NpgsqlDbType type) => new() { NpgsqlDbType = type, Value = value ?? DBNull.Value };

    public async Task IndexPageAsync(Guid pageId, CancellationToken ct)
    {
        var page = await db.Pages.AsNoTracking().FirstOrDefaultAsync(p => p.Id == pageId, ct);
        // Only what readers see: the published version of a live page (drafts are never indexed).
        if (page is null || page.DeletedAt is not null || page.IsTemplate || page.PublishedVersionId is null)
        {
            await RemoveAsync(pageId, ct);
            return;
        }
        var version = await db.PageVersions.AsNoTracking().FirstOrDefaultAsync(v => v.Id == page.PublishedVersionId, ct);
        var site = await db.Sites.AsNoTracking().FirstOrDefaultAsync(s => s.Id == page.SiteId, ct);
        if (version is null || site is null) return;
        var sb = new StringBuilder();
        if (!string.IsNullOrWhiteSpace(version.Description)) sb.AppendLine(version.Description);
        try
        {
            foreach (var t in PageContent.Texts(PageContent.Parse(version.Content), sanitizer)) sb.AppendLine(t.Text);
        }
        catch (Exception e) when (e is JsonException or InvalidOperationException)
        {
            log.LogWarning("Page {PageId} content could not be read for search", pageId);
        }
        if (page.NewsKind == NewsKind.Link && page.NewsLinkUrl is not null) sb.AppendLine(page.NewsLinkUrl);
        var url = page.NewsKind == NewsKind.Link && page.NewsLinkUrl is not null ? page.NewsLinkUrl : $"/sites/{site.UrlAlias}/pages/{page.Id}";
        await UpsertAsync(page.Id, page.IsNews ? "news" : "page", site.Id, null, version.Title, sb.ToString(), url, page.CreatedBy, page.CreatedBy,
            page.PublishedAt ?? page.UpdatedAt ?? page.CreatedAt, page.Language, page.Audiences, false, [], ct);
    }

    public async Task IndexListItemAsync(Guid itemId, CancellationToken ct)
    {
        var item = await db.ListItems.AsNoTracking().FirstOrDefaultAsync(i => i.Id == itemId, ct);
        if (item is null || item.DeletedAt is not null)
        {
            await RemoveAsync(itemId, ct);
            return;
        }
        // Readers see the approved values: a pending first version is not searchable yet, a pending edit is found by its approved values.
        var json = item.ApprovalStatus == ItemApprovalStatus.Approved ? item.Values : item.PublishedValues;
        if (json is null)
        {
            await RemoveAsync(itemId, ct);
            return;
        }
        var list = await db.Lists.AsNoTracking().FirstOrDefaultAsync(l => l.Id == item.ListId, ct);
        var site = list is null ? null : await db.Sites.AsNoTracking().FirstOrDefaultAsync(s => s.Id == list.SiteId, ct);
        if (list is null || site is null) return;
        var columns = await db.LibraryColumns.AsNoTracking().Where(c => c.LibraryId == list.Id && c.OwnerKind == ColumnOwnerKind.List).ToListAsync(ct);
        var values = JsonNode.Parse(json) as JsonObject ?? [];
        var title = ListRuleEngine.Title(values, item);
        var sb = new StringBuilder();
        var terms = new List<Guid>();
        foreach (var c in columns)
        {
            if (values[c.Key] is not { } v) continue;
            var raw = v is JsonArray a ? a.Select(x => x?.ToString() ?? "").ToList() : [v.ToString()];
            if (c.Type is ColumnType.Term or ColumnType.Catalog) { terms.AddRange(raw.Select(x => Guid.TryParse(x, out var g) ? g : Guid.Empty).Where(g => g != Guid.Empty)); continue; }
            if (c.Type is ColumnType.Person or ColumnType.Lookup or ColumnType.Image) continue; // ids, not words
            sb.AppendLine(string.Join(' ', raw));
        }
        if (terms.Count > 0)
        {
            // Terms are found by their names and synonyms too.
            var names = await db.CatalogItems.AsNoTracking().Where(t => terms.Contains(t.Id)).Select(t => new { t.Name, t.Synonyms }).ToListAsync(ct);
            foreach (var n in names) sb.AppendLine(n.Name + " " + string.Join(' ', n.Synonyms));
        }
        var (readOwn, _) = ListSettings.OwnOnly(list.Settings);
        await UpsertAsync(item.Id, "list_item", site.Id, list.Id, title, sb.ToString(), $"/sites/{site.UrlAlias}/lists/{list.Id}?item={item.Id}", item.UpdatedBy ?? item.CreatedBy,
            item.CreatedBy, item.UpdatedAt ?? item.CreatedAt, null, [], readOwn, terms, ct);
    }

    public Task RemoveAsync(Guid id, CancellationToken ct) => db.Database.ExecuteSqlRawAsync("DELETE FROM search.documents WHERE tenant_id = {1} AND id = {0}", [id, db.CurrentTenantId], ct);

    public async Task<int> ReindexAllAsync(CancellationToken ct)
    {
        await db.Database.ExecuteSqlRawAsync(
            "DELETE FROM search.documents d WHERE d.tenant_id = {0} AND NOT EXISTS (SELECT 1 FROM pages.pages p WHERE p.tenant_id = {0} AND p.id = d.id AND p.deleted_at IS NULL) AND NOT EXISTS (SELECT 1 FROM lists.list_items i WHERE i.tenant_id = {0} AND i.id = d.id AND i.deleted_at IS NULL)", [db.CurrentTenantId], ct);
        var count = 0;
        foreach (var id in await db.Pages.AsNoTracking().Where(p => p.DeletedAt == null && p.PublishedVersionId != null && !p.IsTemplate).Select(p => p.Id).ToListAsync(ct))
        {
            await IndexPageAsync(id, ct);
            count++;
        }
        var after = Guid.Empty;
        while (true)
        {
            var batch = await db.ListItems.AsNoTracking().Where(i => i.DeletedAt == null && i.Id.CompareTo(after) > 0).OrderBy(i => i.Id).Select(i => i.Id).Take(1000).ToListAsync(ct);
            if (batch.Count == 0) break;
            foreach (var id in batch) await IndexListItemAsync(id, ct);
            count += batch.Count;
            after = batch[^1];
            db.ChangeTracker.Clear();
        }
        return count;
    }

    // ------------------------------------------------------------------ search

    private sealed class Builder
    {
        public readonly List<object> Params = [];
        public readonly StringBuilder Where = new();

        public string P(object v)
        {
            Params.Add(v);
            return $"{{{Params.Count - 1}}}";
        }
    }

    /// <summary>The query: every token, the last one as a prefix (search as you type).</summary>
    private static string TsQuery(IReadOnlyList<string> tokens) => string.Join(" & ", tokens.Select((t, i) => i == tokens.Count - 1 ? t + ":*" : t));

    private Builder Build(Guid userId, IReadOnlyList<Guid> principals, SearchDocFilter f)
    {
        var b = new Builder();
        var principalsP = b.P(principals.ToArray());
        var view = b.P((long)AccessRight.ViewItems);
        var user = b.P(userId);
        var ts = b.P(TsQuery(f.Tokens)); // {3}: the rank expressions below name it
        var tenant = b.P(db.CurrentTenantId);
        b.Where.Append($"d.tenant_id = {tenant} AND d.tokens @@ to_tsquery('simple', {ts})");
        b.Where.Append(" AND st.deleted_at IS NULL AND st.lock_state <> 'no_access' AND (d.list_id IS NULL OR l.deleted_at IS NULL)");
        b.Where.Append($" AND (cardinality(st.access_group_ids) = 0 OR st.access_group_ids && {principalsP})"); // restricted access (SP-310)
        // Security trimming (spec 6.8): the item's scope among the viewer's grants, a self-only grant, or ownership — as AccessFilter.Visible.
        b.Where.Append($" AND EXISTS (SELECT 1 FROM securables s WHERE s.tenant_id = {tenant} AND s.id = d.id AND NOT s.is_deleted AND (s.owner_user_id = {user}"
                       + $" OR s.acl_scope_id IN (SELECT g.scope_id FROM scope_grants g WHERE g.tenant_id = {tenant} AND g.principal_id = ANY({principalsP}) AND (g.permissions & {view}) <> 0)"
                       + $" OR s.id IN (SELECT e.scope_id FROM acl_entries e JOIN permission_levels pl ON pl.tenant_id = e.tenant_id AND pl.id = e.permission_level_id WHERE e.tenant_id = {tenant} AND NOT e.applies_to_children"
                       + $" AND e.principal_id = ANY({principalsP}) AND (e.expires_at IS NULL OR e.expires_at > now()) AND (pl.permissions & {view}) <> 0)))");
        b.Where.Append($" AND (cardinality(d.audiences) = 0 OR d.created_by = {user} OR d.audiences && {principalsP})");
        b.Where.Append($" AND (NOT d.owner_only OR d.created_by = {user})");
        if (f.Kinds.Count > 0) b.Where.Append($" AND d.kind = ANY({b.P(f.Kinds.ToArray())})");
        if (f.SiteIds is { } sites) b.Where.Append($" AND d.site_id = ANY({b.P(sites.ToArray())})");
        if (f.AuthorId is { } a) b.Where.Append($" AND d.author_id = {b.P(a)}");
        if (f.ModifiedFrom is { } from) b.Where.Append($" AND d.modified_at >= {b.P(DateTime.SpecifyKind(from, DateTimeKind.Utc))}");
        if (f.ModifiedTo is { } to) b.Where.Append($" AND d.modified_at < {b.P(DateTime.SpecifyKind(to.Date.AddDays(1), DateTimeKind.Utc))}");
        if (f.TermIds is { Count: > 0 } terms) b.Where.Append($" AND d.term_ids && {b.P(terms.ToArray())}");
        return b;
    }

    private const string From = "search.documents d JOIN site.sites st ON st.tenant_id = d.tenant_id AND st.id = d.site_id LEFT JOIN lists.lists l ON l.tenant_id = d.tenant_id AND l.id = d.list_id";

    public sealed class Row
    {
        public Guid Id { get; set; }
        public string Kind { get; set; } = "";
        public Guid SiteId { get; set; }
        public string Title { get; set; } = "";
        public string? Body { get; set; }
        public string Url { get; set; } = "";
        public Guid? AuthorId { get; set; }
        public DateTime ModifiedAt { get; set; }
        public double Rank { get; set; }
    }

    public sealed class Bucket
    {
        public string? Value { get; set; }
        public long Count { get; set; }
    }

    /// <summary>
    /// Relevance is ranked among a bounded set of trimmed candidates: up to 1,000 documents matching in their title (weight A) and up to 2,000
    /// matching anywhere. A common word ("báo cáo" in a million items) then costs two index range reads, not a rank of every match
    /// (k6: 8 s → see docs/00 section 18). Refiners count the same candidates (lower bounds, like the capped total).
    /// </summary>
    private const int TitleCandidates = 1000, Candidates = 2000;

    private static string TitleQuery(IReadOnlyList<string> tokens) => string.Join(" & ", tokens.Select((t, i) => i == tokens.Count - 1 ? t + ":*A" : t + ":A"));

    /// <summary>Counts stop here: the page says "1,000+" (a count is trimmed row by row, so it must stay bounded).</summary>
    public const int CountCap = 1000;

    // The trimmed candidates of this request: computed once, then ranked and counted for the refiners without trimming again.
    private (string Key, Guid[] Ids)? _candidates;

    private async Task<Guid[]> CandidatesAsync(Guid userId, IReadOnlyList<Guid> principals, SearchDocFilter f, CancellationToken ct)
    {
        var key = JsonSerializer.Serialize(f with { Skip = 0, Take = 0, Sort = "" }) + userId;
        if (_candidates is { } c && c.Key == key) return c.Ids;
        var b = Build(userId, principals, f);
        var title = b.P(TitleQuery(f.Tokens));
        var ids = await db.Database.SqlQueryRaw<Guid>(
            $"(SELECT d.id AS \"Value\" FROM {From} WHERE {b.Where} AND d.tokens @@ to_tsquery('simple', {title}) LIMIT {TitleCandidates})"
            + $" UNION (SELECT d.id FROM {From} WHERE {b.Where} LIMIT {Candidates})", [.. b.Params]).ToListAsync(ct);
        _candidates = (key, ids.ToArray());
        return _candidates.Value.Ids;
    }

    public async Task<(IReadOnlyList<SearchDocRow> Rows, long Total)> SearchAsync(Guid userId, IReadOnlyList<Guid> principals, SearchDocFilter f, CancellationToken ct)
    {
        var b = Build(userId, principals, f);
        var take = Math.Clamp(f.Take, 1, 1000);
        var skip = Math.Max(0, f.Skip);
        string sql;
        if (f.Sort == "modified")
            sql = $"SELECT d.id, d.kind, d.site_id, d.title, left(d.body, 4000) AS body, d.url, d.author_id, d.modified_at, 0::float8 AS rank"
                  + $" FROM {From} WHERE {b.Where} ORDER BY d.modified_at DESC LIMIT {take} OFFSET {skip}";
        else
        {
            var ids = await CandidatesAsync(userId, principals, f, ct);
            sql = $"SELECT d.id, d.kind, d.site_id, d.title, left(d.body, 4000) AS body, d.url, d.author_id, d.modified_at,"
                  + $" ts_rank(d.tokens, to_tsquery('simple', {{3}}))::float8 AS rank"
                  + $" FROM search.documents d WHERE d.tenant_id = {{4}} AND d.id = ANY({b.P(ids)}) ORDER BY rank DESC, d.modified_at DESC LIMIT {take} OFFSET {skip}";
        }
        var rows = await db.Database.SqlQueryRaw<Row>(sql, [.. b.Params]).ToListAsync(ct);
        // Counting after trimming (spec 6.8): the trimmed candidates are every match unless their cap was reached (then "more than 1,000").
        var candidates = await CandidatesAsync(userId, principals, f, ct);
        long total = candidates.Length >= Candidates ? CountCap + 1 : candidates.Length;
        return (rows.Select(r => new SearchDocRow(r.Id, r.Kind, r.SiteId, r.Title, r.Body, r.Url, r.AuthorId, r.ModifiedAt, r.Rank)).ToList(), total);
    }

    public async Task<IReadOnlyDictionary<string, IReadOnlyList<(string Value, long Count)>>> RefinersAsync(Guid userId, IReadOnlyList<Guid> principals, SearchDocFilter f, CancellationToken ct)
    {
        var ids = await CandidatesAsync(userId, principals, f, ct);
        var rows = await db.Database.SqlQueryRaw<Facet>(
            "WITH c AS MATERIALIZED (SELECT d.kind, d.site_id, d.author_id FROM search.documents d WHERE d.tenant_id = {1} AND d.id = ANY({0}))"
            + " SELECT 'kind' AS name, kind AS value, count(*) AS count FROM c GROUP BY kind"
            + " UNION ALL SELECT 'site', site_id::text, count(*) FROM c GROUP BY site_id"
            + " UNION ALL SELECT 'author', author_id::text, count(*) FROM c WHERE author_id IS NOT NULL GROUP BY author_id", ids, db.CurrentTenantId).ToListAsync(ct);
        return rows.Where(r => r.Value is not null).GroupBy(r => r.Name)
            .ToDictionary(g => g.Key, g => (IReadOnlyList<(string, long)>)g.OrderByDescending(r => r.Count).Take(10).Select(r => (r.Value!, r.Count)).ToList());
    }

    public sealed class Facet
    {
        public string Name { get; set; } = "";
        public string? Value { get; set; }
        public long Count { get; set; }
    }

    public async Task<IReadOnlyList<(Guid Id, string Title, string Url)>> SuggestAsync(Guid userId, IReadOnlyList<Guid> principals, string prefix, IReadOnlyList<Guid>? siteIds, CancellationToken ct)
    {
        var tokens = SearchText.Tokens(prefix, 5);
        if (tokens.Count == 0) return [];
        var b = Build(userId, principals, new SearchDocFilter(tokens, ["page", "news", "list_item"], siteIds, null, null, null, null, "relevance", 0, 5));
        var rows = await db.Database.SqlQueryRaw<Row>(
            $"SELECT d.id, d.kind, d.site_id, d.title, NULL::text AS body, d.url, d.author_id, d.modified_at, ts_rank(d.tokens, to_tsquery('simple', {{3}}))::float8 AS rank"
            + $" FROM {From} WHERE {b.Where} ORDER BY rank DESC LIMIT 5", [.. b.Params]).ToListAsync(ct);
        return rows.Select(r => (r.Id, r.Title, r.Url)).ToList();
    }
}
