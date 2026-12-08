using System.Globalization;
using System.Text;
using System.Text.Json;
using BlueDrive.Application.Abstractions;
using BlueDrive.Application.Common;
using BlueDrive.Application.Features.Access;
using BlueDrive.Application.Features.Lists;
using BlueDrive.Application.Features.Sites;
using BlueDrive.Application.Security;
using BlueDrive.Domain.Entities;
using BlueDrive.Domain.Enums;
using BlueDrive.Domain.Permissions;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace BlueDrive.Application.Features.Pages;

// Spec 6.3 / 6.5 (Phase 4): highlighted content, quick stats, events, people, org chart, site activity — data of the web parts,
// always trimmed to what the viewer may open.

public sealed record HighlightedItemDto(string Kind, Guid Id, string Title, string? Description, Guid SiteId, string SiteAlias, string Url, DateTime ModifiedAt,
    string? AuthorName, Guid? ThumbnailFileId, string? Extension, int? Views = null, int? Trend = null);

/// <param name="Scope">"site" (SiteId) or "all" (every site the person can read).</param>
/// <param name="Kinds">page, news, file, video, listItem.</param>
/// <param name="Sort">"modified" (default), "created", "title".</param>
public sealed record HighlightedContentQuery(string Scope, Guid? SiteId, IReadOnlyList<string> Kinds, Guid? AuthorId, int? WithinDays, string? Search, string Sort = "modified",
    int Take = 12) : IRequest<IReadOnlyList<HighlightedItemDto>>;

public sealed record ListStatsDto(long Count, IReadOnlyList<ListGroupDto> Groups);

/// <summary>"Bảng số liệu nhanh": exact count (and counts per value) of a list's items matching filters, trimmed.</summary>
public sealed record ListStatsQuery(Guid ListId, IReadOnlyList<ListFilter>? Filters, string? GroupBy) : IRequest<ListStatsDto>;

public sealed record EventDto(Guid Id, Guid ListId, string Title, DateTime? Start, DateTime? End, bool AllDay, string? Location, string? Category, string? OnlineLink,
    int Registrations, bool Registered, string? SiteAlias = null);

public sealed record EventsQuery(Guid ListId, DateTime? From, int Take = 10) : IRequest<IReadOnlyList<EventDto>>;

/// <summary>Upcoming events of every Events list the reader may see in a hub's sites (nested hubs included), like the hub's news (spec 6.7.1).</summary>
public sealed record HubEventsQuery(Guid HubId, DateTime? From, int Take = 10) : IRequest<IReadOnlyList<EventDto>>;

public sealed record RegisterEventCommand(Guid ItemId, bool Register) : IRequest<int>;

public sealed record EventIcsQuery(Guid ItemId) : IRequest<(string FileName, byte[] Content)>;

public sealed record PersonCardDto(Guid Id, string Name, string? Position, string? Unit, string? Email, string? Phone, Guid? ManagerId, Guid? AvatarFileId);

public sealed record PeopleQuery(IReadOnlyList<Guid> UserIds) : IRequest<IReadOnlyList<PersonCardDto>>;

public sealed record OrgChartDto(IReadOnlyList<PersonCardDto> Managers, PersonCardDto Person, IReadOnlyList<PersonCardDto> Reports);

public sealed record OrgChartQuery(Guid UserId) : IRequest<OrgChartDto>;

public sealed record SetManagerCommand(Guid UserId, Guid? ManagerId) : IRequest<Unit>;

public sealed record SiteActivityDto(string Action, string Kind, Guid ResourceId, string? Name, string? Who, DateTime At, string? Url);

public sealed record SiteActivityQuery(Guid SiteId, int Take = 20) : IRequest<IReadOnlyList<SiteActivityDto>>;

public sealed class SiteContentHandlers(IAppDbContext db, ICurrentUser me, SiteAccess sites, AccessFilter filter, IItemPermissionService engine, ListAccess lists,
    IPermissionService rbac, ISensitiveDataProtector pii, ISender mediator, TimeProvider clock)
    : IRequestHandler<HighlightedContentQuery, IReadOnlyList<HighlightedItemDto>>, IRequestHandler<ListStatsQuery, ListStatsDto>,
      IRequestHandler<EventsQuery, IReadOnlyList<EventDto>>, IRequestHandler<HubEventsQuery, IReadOnlyList<EventDto>>, IRequestHandler<RegisterEventCommand, int>, IRequestHandler<EventIcsQuery, (string, byte[])>,
      IRequestHandler<PeopleQuery, IReadOnlyList<PersonCardDto>>, IRequestHandler<OrgChartQuery, OrgChartDto>, IRequestHandler<SetManagerCommand, Unit>,
      IRequestHandler<SiteActivityQuery, IReadOnlyList<SiteActivityDto>>
{
    private DateTime Now => clock.GetUtcNow().UtcDateTime;

    // ------------------------------------------------------------------ highlighted content

    public async Task<IReadOnlyList<HighlightedItemDto>> Handle(HighlightedContentQuery q, CancellationToken ct)
    {
        var uid = me.RequireUserId();
        var take = Math.Clamp(q.Take, 1, MaxHighlighted);
        var kinds = q.Kinds.Select(k => k.ToLowerInvariant()).ToHashSet();
        Guid? spaceId = null;
        if (q.Scope == "site")
        {
            var (site, _) = await sites.LoadAsync(q.SiteId ?? Guid.Empty, ct);
            await sites.DemandReadAsync(site, ct);
            spaceId = site.SpaceId;
        }
        List<Guid>? hubSpaces = null;
        if (q.Scope == "hub")
        {
            var (site, _) = await sites.LoadAsync(q.SiteId ?? Guid.Empty, ct);
            await sites.DemandReadAsync(site, ct);
            var hubId = site.IsHub ? site.Id : site.HubId ?? site.Id;
            var hubSites = await HubHandlers.HubSitesAsync(db, hubId, ct);
            hubSpaces = await db.Sites.AsNoTracking().Where(s => hubSites.Contains(s.Id)).Select(s => s.SpaceId).ToListAsync(ct);
        }
        else if (q.Scope != "site" && q.Scope != "all") throw new AppException("Phạm vi không hợp lệ.");
        var viewer = await filter.ForAsync(uid, ct);
        var since = q.WithinDays is > 0 ? Now.AddDays(-q.WithinDays.Value) : (DateTime?)null;
        var term = string.IsNullOrWhiteSpace(q.Search) ? null : q.Search.Trim().ToLower();
        var liveSites = db.Sites.Where(s => s.DeletedAt == null && s.LockState != SiteLockState.NoAccess);
        var result = new List<HighlightedItemDto>();
        // "Most viewed" (SharePoint): views of the last 30 days, counted from the analytics' raw views (pages and files only).
        // "Trending": views of the last 7 days minus those of the 7 days before (rising first), then the recent views.
        var trending = q.Sort == "trending";
        var byViews = q.Sort == "views" || trending;
        var viewsSince = Now.AddDays(trending ? -TrendingDays : -MostViewedDays);
        var priorSince = Now.AddDays(-2 * TrendingDays);

        if (kinds.Contains("page") || kinds.Contains("news"))
        {
            var visible = filter.Visible(viewer);
            var pages = db.Pages.AsNoTracking().Where(p => p.DeletedAt == null && !p.IsTemplate && p.PublishedVersionId != null && visible.Contains(p.Id))
                .Join(liveSites, p => p.SiteId, s => s.Id, (p, s) => new { p, s });
            var principals = viewer.Principals;
            pages = pages.Where(x => x.p.Audiences.Count == 0 || x.p.CreatedBy == uid || x.p.Audiences.Any(a => principals.Contains(a)));
            if (!kinds.Contains("page")) pages = pages.Where(x => x.p.IsNews);
            if (!kinds.Contains("news")) pages = pages.Where(x => !x.p.IsNews);
            if (spaceId is { } sp) pages = pages.Where(x => x.s.SpaceId == sp);
            if (hubSpaces is not null) pages = pages.Where(x => hubSpaces.Contains(x.s.SpaceId));
            if (q.AuthorId is { } a) pages = pages.Where(x => x.p.CreatedBy == a);
            if (since is { } d) pages = pages.Where(x => (x.p.UpdatedAt ?? x.p.CreatedAt) >= d);
            if (term is not null) pages = pages.Where(x => DbFn.Unaccent(x.p.Title.ToLower()).Contains(DbFn.Unaccent(term)));
            var counted = pages.Select(x => new
            {
                x.p, x.s,
                Views = byViews ? db.PageViews.Count(v => v.PageId == x.p.Id && v.ViewedAt >= viewsSince) : 0,
                Prior = trending ? db.PageViews.Count(v => v.PageId == x.p.Id && v.ViewedAt >= priorSince && v.ViewedAt < viewsSince) : 0,
            });
            var rows = await (byViews ? counted.OrderByDescending(x => x.Views - x.Prior).ThenByDescending(x => x.Views).ThenByDescending(x => x.p.UpdatedAt ?? x.p.CreatedAt)
                    : q.Sort == "title" ? counted.OrderBy(x => x.p.Title) : q.Sort == "created" ? counted.OrderByDescending(x => x.p.CreatedAt)
                    : counted.OrderByDescending(x => x.p.UpdatedAt ?? x.p.CreatedAt))
                .Take(take).ToListAsync(ct);
            result.AddRange(rows.Select(x => new HighlightedItemDto(x.p.IsNews ? "news" : "page", x.p.Id, x.p.Title, x.p.Description, x.s.Id, x.s.UrlAlias,
                $"/sites/{x.s.UrlAlias}/pages/{x.p.Id}", x.p.UpdatedAt ?? x.p.CreatedAt, null, x.p.ThumbnailFileId, null, byViews ? x.Views : null, trending ? x.Views - x.Prior : null)));
        }
        if (kinds.Contains("file") || kinds.Contains("video"))
        {
            var files = filter.Files(db.Files.AsNoTracking().Where(f => !f.IsDeleted), viewer)
                .Join(liveSites, f => f.WorkspaceId, s => s.SpaceId, (f, s) => new { f, s });
            if (!kinds.Contains("file")) files = files.Where(x => x.f.MediaType == MediaType.Video);
            if (spaceId is { } sp) files = files.Where(x => x.f.WorkspaceId == sp);
            if (hubSpaces is not null) files = files.Where(x => hubSpaces.Contains(x.f.WorkspaceId));
            if (q.AuthorId is { } a) files = files.Where(x => x.f.CreatedBy == a);
            if (since is { } d) files = files.Where(x => (x.f.UpdatedAt ?? x.f.CreatedAt) >= d);
            if (term is not null) files = files.Where(x => DbFn.Unaccent(x.f.Name.ToLower()).Contains(DbFn.Unaccent(term)));
            var counted = files.Select(x => new
            {
                x.f, x.s,
                Views = byViews ? db.FileViews.Count(v => v.FileId == x.f.Id && v.ViewedAt >= viewsSince) : 0,
                Prior = trending ? db.FileViews.Count(v => v.FileId == x.f.Id && v.ViewedAt >= priorSince && v.ViewedAt < viewsSince) : 0,
            });
            var rows = await (byViews ? counted.OrderByDescending(x => x.Views - x.Prior).ThenByDescending(x => x.Views).ThenByDescending(x => x.f.UpdatedAt ?? x.f.CreatedAt)
                    : q.Sort == "title" ? counted.OrderBy(x => x.f.Name) : q.Sort == "created" ? counted.OrderByDescending(x => x.f.CreatedAt)
                    : counted.OrderByDescending(x => x.f.UpdatedAt ?? x.f.CreatedAt))
                .Take(take).ToListAsync(ct);
            result.AddRange(rows.Select(x => new HighlightedItemDto(x.f.MediaType == MediaType.Video ? "video" : "file", x.f.Id, x.f.Title ?? x.f.Name, x.f.Description, x.s.Id,
                x.s.UrlAlias, $"/files/{x.f.Id}", x.f.UpdatedAt ?? x.f.CreatedAt, null, x.f.ThumbnailKey is null ? null : x.f.Id, x.f.Extension, byViews ? x.Views : null,
                trending ? x.Views - x.Prior : null)));
        }
        if (kinds.Contains("listitem"))
        {
            var visible = filter.Visible(viewer);
            var items = db.ListItems.AsNoTracking().Where(i => i.DeletedAt == null && i.ApprovalStatus == ItemApprovalStatus.Approved && visible.Contains(i.Id))
                .Join(db.Lists.Where(l => l.DeletedAt == null), i => i.ListId, l => l.Id, (i, l) => new { i, l })
                .Join(liveSites, x => x.l.SiteId, s => s.Id, (x, s) => new { x.i, x.l, s });
            if (spaceId is { } sp) items = items.Where(x => x.s.SpaceId == sp);
            if (hubSpaces is not null) items = items.Where(x => hubSpaces.Contains(x.s.SpaceId));
            if (q.AuthorId is { } a) items = items.Where(x => x.i.CreatedBy == a);
            if (since is { } d) items = items.Where(x => (x.i.UpdatedAt ?? x.i.CreatedAt) >= d);
            var rows = await items.OrderByDescending(x => x.i.UpdatedAt ?? x.i.CreatedAt).Take(take * 3).ToListAsync(ct);
            foreach (var x in rows)
            {
                // "Chỉ đọc mục của mình" lists are skipped unless the item is the viewer's (the engine has the same rule).
                if (ListSettings.Parse(x.l.Settings).ItemRead == "own" && x.i.CreatedBy != uid) continue;
                using var doc = JsonDocument.Parse(x.i.Values);
                var title = doc.RootElement.TryGetProperty(ListTemplates.TitleKey, out var t) ? t.GetString() ?? $"#{x.i.Number}" : $"#{x.i.Number}";
                if (term is not null && !TextUtil.Unaccent(title).Contains(TextUtil.Unaccent(term), StringComparison.OrdinalIgnoreCase)) continue;
                result.Add(new HighlightedItemDto("listItem", x.i.Id, title, x.l.Title, x.s.Id, x.s.UrlAlias, $"/sites/{x.s.UrlAlias}/lists/{x.l.Id}?item={x.i.Id}",
                    x.i.UpdatedAt ?? x.i.CreatedAt, null, null, null));
            }
        }
        IEnumerable<HighlightedItemDto> ordered = q.Sort == "title" ? result.OrderBy(r => r.Title, StringComparer.CurrentCultureIgnoreCase)
            : byViews ? result.OrderByDescending(r => r.Trend ?? r.Views ?? 0).ThenByDescending(r => r.Views ?? 0).ThenByDescending(r => r.ModifiedAt)
            : result.OrderByDescending(r => r.ModifiedAt);
        return ordered.Take(take).ToList();
    }

    public const int MostViewedDays = 30, TrendingDays = 7;
    /// <summary>Items of a Highlighted content part, like SharePoint (the part shows them a dozen at a time).</summary>
    public const int MaxHighlighted = 200;

    // ------------------------------------------------------------------ quick stats

    public async Task<ListStatsDto> Handle(ListStatsQuery q, CancellationToken ct)
    {
        var (list, site) = await lists.LoadAsync(q.ListId, ct);
        var (rights, _) = await lists.RightsAsync(list, ct);
        var reader = await lists.ReaderAsync(list, rights, ct);
        var query = new ListQuery(list, await lists.ColumnsAsync(list.Id, ct), reader, await lists.ClockAsync(site, ct));
        foreach (var f in q.Filters ?? []) query.Filter(f);
        var count = (await db.Database.SqlQueryRaw<long>($"SELECT count(*) AS \"Value\" FROM lists.list_items i WHERE {query.Where}", [.. query.Parameters]).ToListAsync(ct))[0];
        var groups = new List<ListGroupDto>();
        if (!string.IsNullOrWhiteSpace(q.GroupBy))
        {
            var g = query.GroupExpr(q.GroupBy);
            var rows = await db.Database.SqlQueryRaw<ListGroupRow>(
                $"SELECT ({g})::text AS g1, NULL::text AS g2, count(*)::int AS count FROM lists.list_items i WHERE {query.Where} GROUP BY 1 ORDER BY 3 DESC LIMIT {ListQuery.MaxGroups}",
                [.. query.Parameters]).ToListAsync(ct);
            groups = rows.Select(r => new ListGroupDto(r.G1 is null ? null : JsonSerializer.SerializeToElement(r.G1), r.Count, null)).ToList();
        }
        return new ListStatsDto(count, groups);
    }

    // ------------------------------------------------------------------ events

    private static DateTime? Date(JsonElement v, string key) =>
        v.TryGetProperty(key, out var d) && d.ValueKind == JsonValueKind.String && DateTime.TryParse(d.GetString(), CultureInfo.InvariantCulture,
            DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out var x) ? DateTime.SpecifyKind(x, DateTimeKind.Utc) : null;

    private static string? Text(JsonElement v, string key) => v.TryGetProperty(key, out var d) && d.ValueKind == JsonValueKind.String ? d.GetString() : null;

    public async Task<IReadOnlyList<EventDto>> Handle(EventsQuery q, CancellationToken ct)
    {
        var (list, _) = await lists.LoadAsync(q.ListId, ct);
        if (list.Template != ListTemplate.Events) throw new AppException("Khối Sự kiện cần một danh sách Sự kiện.");
        var from = q.From ?? Now.Date;
        // The list's own query: same trimming, approval and own-items rules as the list itself.
        var page = await mediator.Send(new ListItemsQuery(list.Id, null, [new ListFilter("end", "ge", JsonSerializer.SerializeToElement(from.ToString("O")))], "start", false, null, null,
            1, Math.Clamp(q.Take, 1, 50), IncludeTotal: false, IgnoreViewFilters: true, NoGroups: true), ct);
        var ids = page.Items.Select(i => i.Id).ToList();
        var uid = me.RequireUserId();
        var counts = await db.EventRegistrations.AsNoTracking().Where(r => ids.Contains(r.ItemId)).GroupBy(r => r.ItemId).Select(g => new { g.Key, N = g.Count() })
            .ToDictionaryAsync(x => x.Key, x => x.N, ct);
        var mine = await db.EventRegistrations.AsNoTracking().Where(r => ids.Contains(r.ItemId) && r.UserId == uid).Select(r => r.ItemId).ToListAsync(ct);
        return page.Items.Select(i => new EventDto(i.Id, list.Id, Text(i.Values, ListTemplates.TitleKey) ?? $"#{i.Number}", Date(i.Values, "start"), Date(i.Values, "end"),
            i.Values.TryGetProperty("all_day", out var ad) && ad.ValueKind == JsonValueKind.True, Text(i.Values, "location"), Text(i.Values, "category"), Text(i.Values, "online_link"),
            counts.GetValueOrDefault(i.Id), mine.Contains(i.Id))).ToList();
    }

    /// <summary>Events lists read for one hub: each goes through the list's own query (trimming, approval, own-items rules).</summary>
    public const int MaxHubEventLists = 20;

    public async Task<IReadOnlyList<EventDto>> Handle(HubEventsQuery q, CancellationToken ct)
    {
        if (!await db.Sites.AnyAsync(s => s.Id == q.HubId && s.IsHub && s.DeletedAt == null, ct)) throw new NotFoundException("Không tìm thấy hub.");
        var hubSites = await HubHandlers.HubSitesAsync(db, q.HubId, ct);
        var viewer = await filter.ForAsync(me.RequireUserId(), ct);
        var visible = filter.Visible(viewer);
        var eventLists = await db.Lists.AsNoTracking()
            .Where(l => hubSites.Contains(l.SiteId) && l.Template == ListTemplate.Events && l.DeletedAt == null && visible.Contains(l.Id))
            .Join(db.Sites.Where(s => s.DeletedAt == null && s.LockState != SiteLockState.NoAccess), l => l.SiteId, s => s.Id, (l, s) => new { l.Id, s.UrlAlias })
            .OrderBy(x => x.Id).Take(MaxHubEventLists).ToListAsync(ct);
        var take = Math.Clamp(q.Take, 1, 50);
        var all = new List<EventDto>();
        foreach (var list in eventLists)
            all.AddRange((await Handle(new EventsQuery(list.Id, q.From, take), ct)).Select(e => e with { SiteAlias = list.UrlAlias }));
        return all.OrderBy(e => e.Start ?? DateTime.MaxValue).ThenBy(e => e.Id).Take(take).ToList();
    }

    public async Task<int> Handle(RegisterEventCommand cmd, CancellationToken ct)
    {
        var (item, list, _) = await lists.LoadItemAsync(cmd.ItemId, ct);
        var (rights, locked) = await lists.ItemRightsAsync(item, ct);
        if (list.Template != ListTemplate.Events) throw new AppException("Chỉ đăng ký tham dự được sự kiện.");
        if (locked) throw new AppException("Site đang ở chế độ chỉ đọc.", 423);
        _ = rights;
        var uid = me.RequireUserId();
        var existing = await db.EventRegistrations.FirstOrDefaultAsync(r => r.ItemId == item.Id && r.UserId == uid, ct);
        if (cmd.Register && existing is null) db.EventRegistrations.Add(new EventRegistration { ItemId = item.Id, UserId = uid, RegisteredAt = Now });
        if (!cmd.Register && existing is not null) db.EventRegistrations.Remove(existing);
        await db.SaveChangesAsync(ct);
        return await db.EventRegistrations.CountAsync(r => r.ItemId == item.Id, ct);
    }

    /// <summary>"Thêm vào lịch": an iCalendar file (RFC 5545) of the event.</summary>
    public async Task<(string, byte[])> Handle(EventIcsQuery q, CancellationToken ct)
    {
        var page = await mediator.Send(new GetListItemQuery(q.ItemId), ct);
        var item = page.Items[0];
        var start = Date(item.Values, "start") ?? throw new AppException("Sự kiện chưa có thời gian bắt đầu.");
        var end = Date(item.Values, "end") ?? start.AddHours(1);
        static string Esc(string? s) => (s ?? "").Replace("\\", "\\\\").Replace(";", "\\;").Replace(",", "\\,").Replace("\r", "").Replace("\n", "\\n");
        var title = Text(item.Values, ListTemplates.TitleKey) ?? "Event";
        var sb = new StringBuilder();
        sb.Append("BEGIN:VCALENDAR\r\nVERSION:2.0\r\nPRODID:-//BlueSite//Events//EN\r\nBEGIN:VEVENT\r\n");
        sb.Append($"UID:{item.Id}@bluesite\r\nDTSTAMP:{Now:yyyyMMdd'T'HHmmss'Z'}\r\n");
        sb.Append($"DTSTART:{start:yyyyMMdd'T'HHmmss'Z'}\r\nDTEND:{end:yyyyMMdd'T'HHmmss'Z'}\r\nSUMMARY:{Esc(title)}\r\n");
        if (Text(item.Values, "location") is { } loc) sb.Append($"LOCATION:{Esc(loc)}\r\n");
        var description = string.Join("\n", new[] { Text(item.Values, "description"), Text(item.Values, "online_link") }.Where(s => !string.IsNullOrWhiteSpace(s)));
        if (description.Length > 0) sb.Append($"DESCRIPTION:{Esc(description)}\r\n");
        if (Text(item.Values, "online_link") is { } url && Uri.TryCreate(url, UriKind.Absolute, out _)) sb.Append($"URL:{url}\r\n");
        sb.Append("END:VEVENT\r\nEND:VCALENDAR\r\n");
        var safe = string.Concat(title.Select(ch => char.IsLetterOrDigit(ch) ? ch : '-')).Trim('-');
        return ($"{(safe.Length == 0 ? "event" : safe[..Math.Min(60, safe.Length)])}.ics", Encoding.UTF8.GetBytes(sb.ToString()));
    }

    // ------------------------------------------------------------------ people

    private async Task<List<PersonCardDto>> CardsAsync(IQueryable<User> users, CancellationToken ct)
    {
        var rows = await users.AsNoTracking().Where(u => u.IsActive).Select(u => new { u.Id, u.FullName, u.Position, Unit = u.Organization != null ? u.Organization.Name : null, u.Email,
            u.Phone, u.ManagerId, u.AvatarFileId }).Take(200).ToListAsync(ct);
        return rows.Select(u => new PersonCardDto(u.Id, u.FullName, u.Position, u.Unit, u.Email is null ? null : pii.Unprotect(u.Email), u.Phone is null ? null : pii.Unprotect(u.Phone),
            u.ManagerId, u.AvatarFileId)).ToList();
    }

    public async Task<IReadOnlyList<PersonCardDto>> Handle(PeopleQuery q, CancellationToken ct)
    {
        var ids = q.UserIds.Distinct().Take(100).ToList();
        var cards = await CardsAsync(db.Users.Where(u => ids.Contains(u.Id)), ct);
        return ids.Select(id => cards.FirstOrDefault(c => c.Id == id)).OfType<PersonCardDto>().ToList();
    }

    public async Task<OrgChartDto> Handle(OrgChartQuery q, CancellationToken ct)
    {
        var person = (await CardsAsync(db.Users.Where(u => u.Id == q.UserId), ct)).FirstOrDefault() ?? throw new NotFoundException("Không tìm thấy người dùng.");
        var managers = new List<PersonCardDto>();
        var next = person.ManagerId;
        // Up the chain (at most 8 levels; a cycle stops it).
        while (next is { } m && managers.Count < 8 && managers.All(x => x.Id != m) && m != person.Id)
        {
            var card = (await CardsAsync(db.Users.Where(u => u.Id == m), ct)).FirstOrDefault();
            if (card is null) break;
            managers.Add(card);
            next = card.ManagerId;
        }
        managers.Reverse();
        var reports = await CardsAsync(db.Users.Where(u => u.ManagerId == person.Id).OrderBy(u => u.FullName), ct);
        return new OrgChartDto(managers, person, reports);
    }

    public async Task<Unit> Handle(SetManagerCommand cmd, CancellationToken ct)
    {
        if (!await rbac.HasAsync(me.RequireUserId(), Perm.UserEdit, ct)) throw new ForbiddenException("Bạn không có quyền sửa người dùng.");
        var user = await db.Users.FirstOrDefaultAsync(u => u.Id == cmd.UserId, ct) ?? throw new NotFoundException("Không tìm thấy người dùng.");
        if (cmd.ManagerId is { } m)
        {
            if (m == user.Id) throw new AppException("Người dùng không làm quản lý của chính mình.");
            // No cycle: the new manager is not below this person.
            var cur = (Guid?)m;
            for (var i = 0; i < 50 && cur is { } c; i++)
            {
                if (c == user.Id) throw new AppException("Quan hệ quản lý tạo thành vòng.");
                cur = await db.Users.Where(u => u.Id == c).Select(u => u.ManagerId).FirstOrDefaultAsync(ct);
            }
            if (!await db.Users.AnyAsync(u => u.Id == m && u.IsActive, ct)) throw new AppException("Không tìm thấy người quản lý.");
        }
        user.ManagerId = cmd.ManagerId;
        await db.SaveChangesAsync(ct);
        return Unit.Value;
    }

    // ------------------------------------------------------------------ activity

    /// <summary>"Hoạt động site": recent changes in the site, only of what the viewer can open now.</summary>
    public async Task<IReadOnlyList<SiteActivityDto>> Handle(SiteActivityQuery q, CancellationToken ct)
    {
        var (site, _) = await sites.LoadAsync(q.SiteId, ct);
        await sites.DemandReadAsync(site, ct);
        var uid = me.RequireUserId();
        AuditAction[] actions = [AuditAction.Create, AuditAction.Upload, AuditAction.Edit, AuditAction.Comment, AuditAction.Rename, AuditAction.Move];
        ResourceType?[] types = [ResourceType.File, ResourceType.Folder, ResourceType.Page, ResourceType.ListItem];
        var rows = await db.AuditLogs.AsNoTracking().Where(a => a.WorkspaceId == site.SpaceId && actions.Contains(a.Action) && types.Contains(a.ResourceType) && a.ResourceId != null)
            .OrderByDescending(a => a.Id).Take(200).ToListAsync(ct);
        var result = new List<SiteActivityDto>();
        var checkedIds = new Dictionary<Guid, bool>();
        foreach (var a in rows)
        {
            var id = a.ResourceId!.Value;
            if (!checkedIds.TryGetValue(id, out var ok)) checkedIds[id] = ok = await engine.HasAsync(uid, id, AccessRight.ViewItems, ct);
            if (!ok) continue;
            var url = a.ResourceType switch
            {
                ResourceType.Page => $"/sites/{site.UrlAlias}/pages/{id}",
                ResourceType.File => $"/files/{id}",
                _ => null,
            };
            result.Add(new SiteActivityDto(a.Action.ToString().ToLowerInvariant(), a.ResourceType!.Value.ToString().ToLowerInvariant(), id, a.ResourceName, a.Username, a.OccurredAt, url));
            if (result.Count >= Math.Clamp(q.Take, 1, 50)) break;
        }
        return result;
    }
}
