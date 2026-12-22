using BlueDrive.Application.Abstractions;
using BlueDrive.Application.Common;
using BlueDrive.Application.Features.Access;
using BlueDrive.Application.Features.Sites;
using BlueDrive.Application.Security;
using BlueDrive.Domain.Entities;
using BlueDrive.Domain.Enums;
using MediatR;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.EntityFrameworkCore;

namespace BlueDrive.Application.Features.Search;

// Spec 6.8: one search box over pages, news, files, list items, sites and people; scopes site / hub / organisation; verticals, refiners,
// suggestions, highlighted snippets, bookmarks — always trimmed in SQL before paging and counting.

/// <summary>The search index of pages, news and list items (search.documents), written by their stores.</summary>
public interface ISearchIndexer
{
    Task IndexPageAsync(Guid pageId, CancellationToken ct);
    Task IndexListItemAsync(Guid itemId, CancellationToken ct);
    Task RemoveAsync(Guid id, CancellationToken ct);
    /// <summary>Rebuilds everything (a nightly job and an administrator's button); returns the rows written.</summary>
    Task<int> ReindexAllAsync(CancellationToken ct);
}

public sealed record SearchDocFilter(IReadOnlyList<string> Tokens, IReadOnlyList<string> Kinds, IReadOnlyList<Guid>? SiteIds, Guid? AuthorId, DateTime? ModifiedFrom, DateTime? ModifiedTo,
    IReadOnlyList<Guid>? TermIds, string Sort, int Skip, int Take);

public sealed record SearchDocRow(Guid Id, string Kind, Guid SiteId, string Title, string? Body, string Url, Guid? AuthorId, DateTime ModifiedAt, double Rank);

public sealed record SearchRefiner(string Value, string Label, long Count);

/// <summary>Raw-SQL search over search.documents, trimmed by the viewer's principals in the same statement.</summary>
public interface IDocumentSearch
{
    Task<(IReadOnlyList<SearchDocRow> Rows, long Total)> SearchAsync(Guid userId, IReadOnlyList<Guid> principals, SearchDocFilter f, CancellationToken ct);
    Task<IReadOnlyDictionary<string, IReadOnlyList<(string Value, long Count)>>> RefinersAsync(Guid userId, IReadOnlyList<Guid> principals, SearchDocFilter f, CancellationToken ct);
    Task<IReadOnlyList<(Guid Id, string Title, string Url)>> SuggestAsync(Guid userId, IReadOnlyList<Guid> principals, string prefix, IReadOnlyList<Guid>? siteIds, CancellationToken ct);
}

public sealed record SearchResultDto(string Kind, Guid Id, string Title, string? TitleHtml, string? Snippet, string Url, Guid? SiteId, string? SiteTitle, string? AuthorName,
    DateTime? ModifiedAt, string? Extension);

public sealed record SearchBookmarkDto(Guid Id, string Title, string Url, string? Description, IReadOnlyList<string> Keywords, IReadOnlyList<Guid> Audiences, DateTime? ValidFrom,
    DateTime? ValidTo, SearchAnswerKind Kind, string? StandsFor);

public sealed record SearchVerticalDto(Guid? Id, string Key, string Name, IReadOnlyList<string> Kinds, string? QueryTemplate, bool BuiltIn);

public sealed record UnifiedSearchResult(IReadOnlyList<SearchResultDto> Results, long Total, IReadOnlyList<SearchBookmarkDto> Bookmarks,
    IReadOnlyDictionary<string, IReadOnlyList<SearchRefiner>> Refiners, IReadOnlyList<SearchVerticalDto> Verticals, int Page, int PageSize);

/// <param name="Scope">"site", "hub" (from SiteId) or "all".</param>
/// <param name="Vertical">all, pages, news, files, images, listItems, sites, people, or a custom vertical's id.</param>
public sealed record UnifiedSearchQuery(string Q, string Scope = "all", Guid? SiteId = null, string Vertical = "all", IReadOnlyList<string>? Kinds = null,
    IReadOnlyList<Guid>? SiteFilter = null, Guid? AuthorId = null, DateTime? ModifiedFrom = null, DateTime? ModifiedTo = null, IReadOnlyList<Guid>? TermIds = null,
    string Sort = "relevance", int Page = 1, int PageSize = 20) : IRequest<UnifiedSearchResult>;

public sealed record SearchSuggestion(string Kind, Guid Id, string Title, string Url);

public sealed record SuggestQuery(string Q) : IRequest<IReadOnlyList<SearchSuggestion>>;

public sealed record ListBookmarksQuery : IRequest<IReadOnlyList<SearchBookmarkDto>>;

public sealed record SaveBookmarkCommand(Guid? Id, string Title, string? Url, string? Description, IReadOnlyList<string>? Keywords, IReadOnlyList<Guid>? Audiences, DateTime? ValidFrom,
    DateTime? ValidTo, SearchAnswerKind Kind = SearchAnswerKind.Bookmark, string? StandsFor = null) : IRequest<Guid>;

public sealed record DeleteBookmarkCommand(Guid Id) : IRequest<Unit>;

public sealed record SaveVerticalCommand(Guid? Id, Guid? SiteId, string Name, IReadOnlyList<string> Kinds, string? QueryTemplate, int SortOrder) : IRequest<Guid>;

public sealed record DeleteVerticalCommand(Guid Id) : IRequest<Unit>;

public sealed record ListVerticalsQuery(Guid? SiteId) : IRequest<IReadOnlyList<SearchVerticalDto>>;

public sealed record ReindexSearchCommand : IRequest<int>;

public sealed class UnifiedSearchHandlers(IAppDbContext db, ICurrentUser me, AccessFilter filter, SiteAccess sites, IDocumentSearch documents, IFileSearchService files,
    IResourceAuthorizationService authz, ISearchIndexer indexer, Microsoft.Extensions.Caching.Memory.IMemoryCache cache, TimeProvider clock)
    : IRequestHandler<UnifiedSearchQuery, UnifiedSearchResult>, IRequestHandler<SuggestQuery, IReadOnlyList<SearchSuggestion>>,
      IRequestHandler<ListBookmarksQuery, IReadOnlyList<SearchBookmarkDto>>, IRequestHandler<SaveBookmarkCommand, Guid>, IRequestHandler<DeleteBookmarkCommand, Unit>,
      IRequestHandler<SaveVerticalCommand, Guid>, IRequestHandler<DeleteVerticalCommand, Unit>, IRequestHandler<ListVerticalsQuery, IReadOnlyList<SearchVerticalDto>>,
      IRequestHandler<ReindexSearchCommand, int>
{
    public static readonly IReadOnlyList<SearchVerticalDto> BuiltIn =
    [
        new(null, "all", "all", ["page", "news", "list_item", "file", "site", "person"], null, true),
        new(null, "files", "files", ["file"], null, true),
        new(null, "sites", "sites", ["site"], null, true),
        new(null, "news", "news", ["news"], null, true),
        new(null, "people", "people", ["person"], null, true),
        new(null, "images", "images", ["image"], null, true),
    ];

    private static readonly string[] DocKinds = ["page", "news", "list_item"];

    private DateTime Now => clock.GetUtcNow().UtcDateTime;

    private async Task<List<SearchVerticalDto>> VerticalsAsync(Guid? siteId, CancellationToken ct)
    {
        var custom = await db.SearchVerticals.AsNoTracking().Where(v => v.DeletedAt == null && (v.SiteId == null || v.SiteId == siteId)).OrderBy(v => v.SortOrder).ToListAsync(ct);
        return [.. BuiltIn, .. custom.Select(v => new SearchVerticalDto(v.Id, v.Id.ToString(), v.Name, v.Kinds, v.QueryTemplate, false))];
    }

    /// <summary>Site ids of the scope (null = every site).</summary>
    private async Task<List<Guid>?> ScopeSitesAsync(UnifiedSearchQuery q, CancellationToken ct)
    {
        if (q.Scope == "all" || q.SiteId is null) return null;
        var (site, _) = await sites.LoadAsync(q.SiteId.Value, ct);
        await sites.DemandReadAsync(site, ct);
        if (q.Scope == "site") return [site.Id];
        var hub = site.IsHub ? site.Id : site.HubId ?? site.Id;
        return await HubHandlers.HubSitesAsync(db, hub, ct);
    }

    public async Task<UnifiedSearchResult> Handle(UnifiedSearchQuery q, CancellationToken ct)
    {
        var uid = me.RequireUserId();
        var viewer = await filter.ForAsync(uid, ct);
        var verticals = await VerticalsAsync(q.SiteId, ct);
        var vertical = verticals.FirstOrDefault(v => v.Key == q.Vertical) ?? throw new AppException("Dọc tìm kiếm không hợp lệ.");
        var text = string.Join(' ', new[] { q.Q, vertical.QueryTemplate }.Where(s => !string.IsNullOrWhiteSpace(s)));
        var tokens = SearchText.Tokens(text, 12);
        if (tokens.Count == 0) throw new AppException("Nhập từ khoá tìm kiếm.");
        var kinds = (q.Kinds is { Count: > 0 } k ? vertical.Kinds.Intersect(k) : vertical.Kinds).ToHashSet();
        var scope = await ScopeSitesAsync(q, ct);
        var siteIds = q.SiteFilter is { Count: > 0 } sf ? (scope is null ? sf.ToList() : scope.Intersect(sf).ToList()) : scope;
        var size = Math.Clamp(q.PageSize, 1, 50);
        var page = Math.Max(1, q.Page);
        var take = page * size;
        var results = new List<(double Score, SearchResultDto Dto)>();
        long total = 0;
        var refiners = new Dictionary<string, IReadOnlyList<SearchRefiner>>();

        var docKinds = DocKinds.Where(kinds.Contains).ToList();
        // Organisation scope of the document index: only the sites the viewer can reach (k6: a common word over a million hidden items otherwise
        // reads them all). Files, sites and people keep their own trimming.
        var hidden = siteIds is null ? (await SiteVisits.UndiscoverableAsync(db, uid, Now, ct)).Select(s => s.SiteId).ToHashSet() : [];
        var docSites = siteIds ?? (docKinds.Count > 0 ? (await ReachableSitesAsync(viewer, ct)).Where(s => !hidden.Contains(s)).ToList() : null);
        var docFilter = new SearchDocFilter(tokens, docKinds, docSites, q.AuthorId, q.ModifiedFrom, q.ModifiedTo, q.TermIds, q.Sort, 0, take);
        if (docKinds.Count > 0 && viewer.CanViewDocs)
        {
            var (rows, n) = await documents.SearchAsync(uid, viewer.Principals, docFilter, ct);
            total += n;
            var siteTitles = await SiteTitlesAsync(rows.Select(r => r.SiteId), ct);
            var authors = await NamesAsync(rows.Where(r => r.AuthorId.HasValue).Select(r => r.AuthorId!.Value), ct);
            results.AddRange(rows.Select(r => (r.Rank, new SearchResultDto(r.Kind, r.Id, r.Title, SearchText.Highlight(r.Title, tokens), Snippet(r.Body, tokens), r.Url, r.SiteId,
                siteTitles.GetValueOrDefault(r.SiteId), r.AuthorId is { } a ? authors.GetValueOrDefault(a) : null, r.ModifiedAt, null))));
            var raw = await documents.RefinersAsync(uid, viewer.Principals, docFilter with { Take = 0 }, ct);
            var refinerSites = await SiteTitlesAsync(raw.GetValueOrDefault("site", []).Select(x => Guid.Parse(x.Value)), ct);
            var refinerAuthors = await NamesAsync(raw.GetValueOrDefault("author", []).Select(x => Guid.Parse(x.Value)), ct);
            refiners["kind"] = raw.GetValueOrDefault("kind", []).Select(x => new SearchRefiner(x.Value, x.Value, x.Count)).ToList();
            refiners["site"] = raw.GetValueOrDefault("site", []).Select(x => new SearchRefiner(x.Value, refinerSites.GetValueOrDefault(Guid.Parse(x.Value), ""), x.Count)).ToList();
            refiners["author"] = raw.GetValueOrDefault("author", []).Select(x => new SearchRefiner(x.Value, refinerAuthors.GetValueOrDefault(Guid.Parse(x.Value), ""), x.Count)).ToList();
        }
        if ((kinds.Contains("file") || kinds.Contains("image")) && viewer.CanViewDocs && q.TermIds is not { Count: > 0 })
        {
            // Files: the existing full-text search (security-trimmed in SQL); a hub scope keeps the hub's Spaces.
            var spaces = siteIds is null ? null : await db.Sites.AsNoTracking().Where(s => siteIds.Contains(s.Id)).Select(s => s.SpaceId).ToListAsync(ct);
            var criteria = new SearchCriteria
            {
                Q = q.Q, WorkspaceId = spaces is { Count: 1 } ? spaces[0] : null, CreatedBy = q.AuthorId, From = q.ModifiedFrom, To = q.ModifiedTo,
                MediaTypes = kinds.Contains("file") ? null : [MediaType.Image], Page = 1, PageSize = Math.Min(100, take),
                KeepUndiscoverable = siteIds is not null,
            };
            var principals = await authz.GetPrincipalsAsync(uid, ct);
            var (hits, n, _) = await files.SearchAsync(criteria, principals, ct);
            var ids = hits.Select(h => h.FileId).ToList();
            var rows = await db.Files.AsNoTracking().Where(f => ids.Contains(f.Id)).Select(f => new { f.Id, f.Name, f.Extension, f.WorkspaceId, f.UpdatedAt, f.CreatedAt, f.CreatedBy, f.Description })
                .ToListAsync(ct);
            if (spaces is { Count: > 1 }) rows = rows.Where(r => spaces.Contains(r.WorkspaceId)).ToList();
            var siteBySpace = await db.Sites.AsNoTracking().Where(s => rows.Select(r => r.WorkspaceId).Contains(s.SpaceId)).ToDictionaryAsync(s => s.SpaceId, s => s.Id, ct);
            var titles = await SiteTitlesAsync(siteBySpace.Values, ct);
            total += spaces is { Count: > 1 } ? rows.Count : n;
            foreach (var h in hits)
                if (rows.FirstOrDefault(r => r.Id == h.FileId) is { } f)
                {
                    var site = siteBySpace.TryGetValue(f.WorkspaceId, out var sid) ? sid : (Guid?)null;
                    results.Add((h.Rank, new SearchResultDto(kinds.Contains("file") ? "file" : "image", f.Id, f.Name, SearchText.Highlight(f.Name, tokens), Snippet(f.Description, tokens),
                        $"/files/{f.Id}", site, site is { } s ? titles.GetValueOrDefault(s) : null, null, f.UpdatedAt ?? f.CreatedAt, f.Extension)));
                }
        }
        if (kinds.Contains("site"))
        {
            var roots = filter.Roots(viewer);
            var found = db.Sites.AsNoTracking().Where(s => s.DeletedAt == null && s.PersonalOwnerId == null && s.LockState != SiteLockState.NoAccess && roots.Contains(s.SpaceId))
                .Join(db.Workspaces, s => s.SpaceId, w => w.Id, (s, w) => new { s, w.Name, w.Description });
            if (siteIds is not null) found = found.Where(x => siteIds.Contains(x.s.Id));
            else if (hidden.Count > 0) found = found.Where(x => !hidden.Contains(x.s.Id));
            foreach (var t in tokens) { var term = t; found = found.Where(x => DbFn.Unaccent(x.Name.ToLower()).Contains(term) || (x.Description != null && DbFn.Unaccent(x.Description.ToLower()).Contains(term)) || x.s.UrlAlias.Contains(term)); }
            var rows = await found.OrderBy(x => x.Name).Take(take).ToListAsync(ct);
            total += rows.Count;
            results.AddRange(rows.Select(x => (1.0, new SearchResultDto("site", x.s.Id, x.Name, SearchText.Highlight(x.Name, tokens), Snippet(x.Description, tokens), $"/sites/{x.s.UrlAlias}",
                x.s.Id, x.Name, null, x.s.UpdatedAt ?? x.s.CreatedAt, null))));
        }
        if (kinds.Contains("person") && siteIds is null)
        {
            var people = db.Users.AsNoTracking().Where(u => u.IsActive && !u.IsGuest);
            foreach (var t in tokens) { var term = t; people = people.Where(u => u.SearchText!.Contains(term)); }
            var rows = await people.OrderBy(u => u.FullName).Take(take).Select(u => new { u.Id, u.FullName, u.Position, Unit = u.Organization != null ? u.Organization.Name : null }).ToListAsync(ct);
            total += rows.Count;
            results.AddRange(rows.Select(u => (1.0, new SearchResultDto("person", u.Id, u.FullName, SearchText.Highlight(u.FullName, tokens), string.Join(" · ", new[] { u.Position, u.Unit }.Where(x => x is not null)),
                $"/people/{u.Id}", null, null, null, null, null))));
        }
        // One list across sources: by relevance (each source's rank, people and sites in the middle), or by date.
        var ordered = q.Sort == "modified" ? results.OrderByDescending(r => r.Dto.ModifiedAt ?? DateTime.MinValue) : results.OrderByDescending(r => r.Score);
        var pageRows = ordered.Select(r => r.Dto).Skip((page - 1) * size).Take(size).ToList();
        var bookmarks = page == 1 ? await MatchingBookmarksAsync(q.Q, viewer.Principals, ct) : [];
        await SearchLog.RecordAsync(db, q.Q, "sites", total + bookmarks.Count, page, clock.GetUtcNow().UtcDateTime, ct);
        return new UnifiedSearchResult(pageRows, total, bookmarks, refiners, verticals, page, size);
    }

    /// <summary>
    /// Sites holding something the viewer may see: the Spaces they can open, plus Spaces where an item has its own permissions granting them
    /// access (partial index on unique-ACL nodes, so this stays cheap on big lists). The SQL trimming still decides per item.
    /// </summary>
    private async Task<List<Guid>> ReachableSitesAsync(AccessFilter.Viewer viewer, CancellationToken ct)
    {
        // A minute per person and membership set: a newly opened site joins the organisation search within a minute (items are trimmed exactly anyway).
        var key = $"search-sites:{viewer.UserId}:{string.Join(',', viewer.Principals.Order())}";
        // The requests that miss together share one load (a cold cache under 500 users ran it 75 times at once, 17 s each). The load
        // runs on the first request's context, which awaits it before doing anything else.
        var load = cache.GetOrCreate(key, e =>
        {
            // 50–70 s: people who signed in together do not all reload at the same second.
            e.AbsoluteExpirationRelativeToNow = TimeSpan.FromSeconds(50 + Random.Shared.Next(21));
            return LoadReachableSitesAsync(viewer, CancellationToken.None);
        })!;
        try
        {
            return await load;
        }
        catch
        {
            cache.Remove(key);
            throw;
        }
    }

    /// <summary>
    /// Sites whose Space root the user may see, or that hold a node with its own ACL the user may see (something shared from inside).
    /// Visibility is checked on those nodes only — the Space roots by id, then what is shared with the user inside the other Spaces
    /// (AccessFilter.SpacesSharedWithAsync) — never on the set of every visible node (5 million list items: 17 s → milliseconds).
    /// </summary>
    private async Task<List<Guid>> LoadReachableSitesAsync(AccessFilter.Viewer viewer, CancellationToken ct)
    {
        var sitesBySpace = await db.Sites.AsNoTracking().Where(s => s.DeletedAt == null).Select(s => new { s.Id, s.SpaceId }).ToListAsync(ct);
        var spaceIds = sitesBySpace.Select(s => s.SpaceId).Distinct().ToList();
        var reachable = (await filter.WhereVisible(db.Securables.Where(s => spaceIds.Contains(s.Id)), viewer).Select(s => s.Id).ToListAsync(ct)).ToHashSet();
        var closed = spaceIds.Where(id => !reachable.Contains(id)).ToList();
        reachable.UnionWith(await filter.SpacesSharedWithAsync(viewer, closed, ct));
        return sitesBySpace.Where(s => reachable.Contains(s.SpaceId)).Select(s => s.Id).ToList();
    }

    private async Task<Dictionary<Guid, string>> SiteTitlesAsync(IEnumerable<Guid> ids, CancellationToken ct)
    {
        var list = ids.Distinct().ToList();
        return await db.Sites.AsNoTracking().Where(s => list.Contains(s.Id)).Join(db.Workspaces, s => s.SpaceId, w => w.Id, (s, w) => new { s.Id, w.Name })
            .ToDictionaryAsync(x => x.Id, x => x.Name, ct);
    }

    private async Task<Dictionary<Guid, string>> NamesAsync(IEnumerable<Guid> ids, CancellationToken ct)
    {
        var list = ids.Distinct().ToList();
        return await db.Users.AsNoTracking().Where(u => list.Contains(u.Id)).ToDictionaryAsync(u => u.Id, u => u.FullName, ct);
    }

    /// <summary>~240 characters around the first match, with the matches marked (HTML-encoded).</summary>
    public static string? Snippet(string? body, IReadOnlyList<string> tokens)
    {
        if (string.IsNullOrWhiteSpace(body)) return null;
        var text = body.Length > 20_000 ? body[..20_000] : body;
        var plain = TextUtil.Unaccent(text).ToLowerInvariant();
        var at = tokens.Select(t => plain.IndexOf(t, StringComparison.Ordinal)).Where(i => i >= 0).DefaultIfEmpty(0).Min();
        var start = Math.Max(0, at - 80);
        var window = text.Substring(start, Math.Min(240, text.Length - start));
        return (start > 0 ? "…" : "") + (SearchText.Highlight(window, tokens) ?? System.Net.WebUtility.HtmlEncode(window)) + (start + 240 < text.Length ? "…" : "");
    }

    private async Task<List<SearchBookmarkDto>> MatchingBookmarksAsync(string q, IReadOnlyList<Guid> principals, CancellationToken ct)
    {
        var now = Now;
        var query = TextUtil.Unaccent(q).ToLowerInvariant().Trim();
        var rows = await db.SearchBookmarks.AsNoTracking().Where(b => b.DeletedAt == null && (b.ValidFrom == null || b.ValidFrom <= now) && (b.ValidTo == null || b.ValidTo > now)).ToListAsync(ct);
        var asked = AskedAcronym(query);
        bool Matches(SearchBookmark b)
        {
            if (b.Keywords.Any(k => { var key = TextUtil.Unaccent(k).ToLowerInvariant(); return b.Kind == SearchAnswerKind.Acronym ? asked == key : query == key || query.Contains(key); })) return true;
            // An acronym is a word of its own ("IT" is not in "submit"); a question also answers to itself.
            var title = TextUtil.Unaccent(b.Title).ToLowerInvariant().Trim();
            return b.Kind switch { SearchAnswerKind.Acronym => asked == title, SearchAnswerKind.Qna => query.TrimEnd('?', ' ') == title.TrimEnd('?', ' '), _ => false };
        }
        return rows.Where(b => Matches(b) && (b.Audiences.Count == 0 || b.Audiences.Any(principals.Contains)))
            .OrderByDescending(b => b.Kind).ThenBy(b => b.Title).Take(5).Select(ToDto).ToList();
    }

    /// <summary>"What does SLA stand for?", "SLA là gì" → "sla"; anything else is taken as it is.</summary>
    internal static string AskedAcronym(string query)
    {
        var q = query.Trim().TrimEnd('?', '.', ' ');
        foreach (var lead in (string[])["what is the meaning of ", "what is ", "what's ", "what does ", "meaning of ", "define "])
            if (q.StartsWith(lead, StringComparison.Ordinal)) { q = q[lead.Length..]; break; }
        foreach (var tail in (string[])[" stand for", " mean", " meaning", " viet tat cua tu gi", " viet tat la gi", " la viet tat cua gi", " nghia la gi", " co nghia la gi", " la gi"])
            if (q.EndsWith(tail, StringComparison.Ordinal)) { q = q[..^tail.Length]; break; }
        return q.Trim();
    }

    private static SearchBookmarkDto ToDto(SearchBookmark b) => new(b.Id, b.Title, b.Url, b.Description, b.Keywords, b.Audiences, b.ValidFrom, b.ValidTo, b.Kind, b.StandsFor);

    public async Task<IReadOnlyList<SearchSuggestion>> Handle(SuggestQuery q, CancellationToken ct)
    {
        var uid = me.RequireUserId();
        var viewer = await filter.ForAsync(uid, ct);
        var prefix = SearchText.Tokens(q.Q, 5);
        if (prefix.Count == 0) return [];
        var hidden = (await SiteVisits.UndiscoverableAsync(db, uid, Now, ct)).Select(s => s.SiteId).ToList();
        var docs = viewer.CanViewDocs
            ? await documents.SuggestAsync(uid, viewer.Principals, string.Join(' ', prefix), (await ReachableSitesAsync(viewer, ct)).Except(hidden).ToList(), ct)
            : [];
        var result = docs.Select(d => new SearchSuggestion("page", d.Id, d.Title, d.Url)).ToList();
        var roots = filter.Roots(viewer);
        var first = prefix[0];
        var siteRows = await db.Sites.AsNoTracking().Where(s => s.DeletedAt == null && s.PersonalOwnerId == null && roots.Contains(s.SpaceId) && !hidden.Contains(s.Id)).Join(db.Workspaces, s => s.SpaceId, w => w.Id, (s, w) => new { s.Id, s.UrlAlias, w.Name })
            .Where(x => DbFn.Unaccent(x.Name.ToLower()).StartsWith(first)).Take(3).ToListAsync(ct);
        result.AddRange(siteRows.Select(s => new SearchSuggestion("site", s.Id, s.Name, $"/sites/{s.UrlAlias}")));
        var people = await db.Users.AsNoTracking().Where(u => u.IsActive && !u.IsGuest && u.SearchText!.Contains(first)).Take(3).Select(u => new { u.Id, u.FullName }).ToListAsync(ct);
        result.AddRange(people.Select(p => new SearchSuggestion("person", p.Id, p.FullName, $"/people/{p.Id}")));
        return result.Take(10).ToList();
    }

    public async Task<IReadOnlyList<SearchBookmarkDto>> Handle(ListBookmarksQuery q, CancellationToken ct)
    {
        await sites.DemandAdminAsync(ct);
        return (await db.SearchBookmarks.AsNoTracking().Where(b => b.DeletedAt == null).OrderBy(b => b.Title).ToListAsync(ct)).Select(ToDto).ToList();
    }

    public async Task<Guid> Handle(SaveBookmarkCommand cmd, CancellationToken ct)
    {
        await sites.DemandAdminAsync(ct);
        if (string.IsNullOrWhiteSpace(cmd.Title) || cmd.Title.Length > 255) throw new AppException("Tiêu đề từ 1 đến 255 ký tự.");
        // Only a bookmark is nothing without its address.
        Uri? u = null;
        if ((cmd.Kind == SearchAnswerKind.Bookmark || !string.IsNullOrWhiteSpace(cmd.Url)) && (!Uri.TryCreate(cmd.Url, UriKind.Absolute, out u) || u.Scheme is not ("http" or "https")))
            throw new AppException("Địa chỉ phải là http(s).");
        if (cmd.Kind == SearchAnswerKind.Qna && string.IsNullOrWhiteSpace(cmd.Description)) throw new AppException("Nhập câu trả lời.");
        if (cmd.Kind == SearchAnswerKind.Acronym && string.IsNullOrWhiteSpace(cmd.StandsFor)) throw new AppException("Nhập nghĩa đầy đủ của từ viết tắt.");
        if (cmd.Description?.Length > 4000 || cmd.StandsFor?.Length > 255) throw new AppException("Nội dung quá dài.");
        var keywords = (cmd.Keywords ?? []).Select(k => k.Trim()).Where(k => k.Length is > 0 and <= 100).Distinct(StringComparer.OrdinalIgnoreCase).Take(50).ToList();
        if (keywords.Count == 0 && cmd.Kind == SearchAnswerKind.Bookmark) throw new AppException("Nhập ít nhất một từ khoá.");
        if (cmd.ValidFrom is { } f && cmd.ValidTo is { } t && t <= f) throw new AppException("Ngày hết hạn phải sau ngày bắt đầu.");
        var b = cmd.Id is { } id ? await db.SearchBookmarks.FirstOrDefaultAsync(x => x.Id == id && x.DeletedAt == null, ct) ?? throw new NotFoundException("Không tìm thấy đánh dấu.") : null;
        if (b is null) db.SearchBookmarks.Add(b = new SearchBookmark());
        b.Title = cmd.Title.Trim();
        b.Kind = cmd.Kind;
        b.StandsFor = cmd.Kind == SearchAnswerKind.Acronym ? cmd.StandsFor!.Trim() : null;
        b.Url = u?.ToString() ?? "";
        b.Description = string.IsNullOrWhiteSpace(cmd.Description) ? null : cmd.Description.Trim();
        b.Keywords = keywords;
        b.Audiences = (cmd.Audiences ?? []).Distinct().Take(50).ToList();
        b.ValidFrom = cmd.ValidFrom;
        b.ValidTo = cmd.ValidTo;
        await db.SaveChangesAsync(ct);
        return b.Id;
    }

    public async Task<Unit> Handle(DeleteBookmarkCommand cmd, CancellationToken ct)
    {
        await sites.DemandAdminAsync(ct);
        var b = await db.SearchBookmarks.FirstOrDefaultAsync(x => x.Id == cmd.Id && x.DeletedAt == null, ct) ?? throw new NotFoundException("Không tìm thấy đánh dấu.");
        b.DeletedAt = Now;
        await db.SaveChangesAsync(ct);
        return Unit.Value;
    }

    public async Task<IReadOnlyList<SearchVerticalDto>> Handle(ListVerticalsQuery q, CancellationToken ct) => await VerticalsAsync(q.SiteId, ct);

    public async Task<Guid> Handle(SaveVerticalCommand cmd, CancellationToken ct)
    {
        if (cmd.SiteId is { } sid)
        {
            var (site, _) = await sites.LoadAsync(sid, ct);
            await sites.DemandWriteAsync(site, Domain.Permissions.AccessRight.ManageSiteDesign, "Bạn không có quyền sửa dọc tìm kiếm của site.", ct);
        }
        else await sites.DemandAdminAsync(ct);
        var allowed = new HashSet<string> { "page", "news", "list_item", "file", "image", "site", "person" };
        var kinds = cmd.Kinds.Where(allowed.Contains).Distinct().ToList();
        if (kinds.Count == 0) throw new AppException("Chọn ít nhất một loại kết quả.");
        if (string.IsNullOrWhiteSpace(cmd.Name) || cmd.Name.Length > 100) throw new AppException("Tên dọc từ 1 đến 100 ký tự.");
        var v = cmd.Id is { } id ? await db.SearchVerticals.FirstOrDefaultAsync(x => x.Id == id && x.DeletedAt == null, ct) ?? throw new NotFoundException("Không tìm thấy dọc.") : null;
        if (v is null) db.SearchVerticals.Add(v = new SearchVertical { SiteId = cmd.SiteId });
        v.Name = cmd.Name.Trim();
        v.Kinds = kinds;
        v.QueryTemplate = string.IsNullOrWhiteSpace(cmd.QueryTemplate) ? null : cmd.QueryTemplate.Trim()[..Math.Min(200, cmd.QueryTemplate.Trim().Length)];
        v.SortOrder = cmd.SortOrder;
        await db.SaveChangesAsync(ct);
        return v.Id;
    }

    public async Task<Unit> Handle(DeleteVerticalCommand cmd, CancellationToken ct)
    {
        var v = await db.SearchVerticals.FirstOrDefaultAsync(x => x.Id == cmd.Id && x.DeletedAt == null, ct) ?? throw new NotFoundException("Không tìm thấy dọc.");
        if (v.SiteId is { } sid)
        {
            var (site, _) = await sites.LoadAsync(sid, ct);
            await sites.DemandWriteAsync(site, Domain.Permissions.AccessRight.ManageSiteDesign, "Bạn không có quyền sửa dọc tìm kiếm của site.", ct);
        }
        else await sites.DemandAdminAsync(ct);
        v.DeletedAt = Now;
        await db.SaveChangesAsync(ct);
        return Unit.Value;
    }

    public async Task<int> Handle(ReindexSearchCommand cmd, CancellationToken ct)
    {
        await sites.DemandAdminAsync(ct);
        return await indexer.ReindexAllAsync(ct);
    }
}
