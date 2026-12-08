using System.Text.Json;
using System.Text.Json.Nodes;
using BlueDrive.Application.Abstractions;
using BlueDrive.Application.Common;
using BlueDrive.Application.Features.Access;
using BlueDrive.Application.Features.Comments;
using BlueDrive.Domain.Entities;
using BlueDrive.Domain.Enums;
using BlueDrive.Domain.Permissions;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace BlueDrive.Application.Features.Lists;

// Spec 6.4.3–6.4.6: reading a view, items and their versions, approval, attachments, comments; the shared form (6.4.5).

public sealed record ListItemsQuery(Guid ListId, Guid? ViewId, IReadOnlyList<ListFilter>? Filters, string? SortBy, bool? SortDescending, string? Search, string? Cursor,
    int Page = 1, int PageSize = 100, bool IncludeTotal = true, bool IgnoreViewFilters = false, bool NoGroups = false) : IRequest<ListItemsPage>;

public sealed record GetListItemQuery(Guid Id) : IRequest<ListItemsPage>;

public sealed record CreateListItemCommand(Guid ListId, IReadOnlyDictionary<string, JsonElement> Values) : IRequest<ListItemDto>;

public sealed record UpdateListItemCommand(Guid Id, IReadOnlyDictionary<string, JsonElement> Values) : IRequest<ListItemDto>;

public sealed record ItemPatch(Guid Id, IReadOnlyDictionary<string, JsonElement> Values);

/// <summary>Grid editing and bulk edit (spec 6.4.4): up to 500 items in one transaction — all saved or none, the error names the item.</summary>
public sealed record BulkUpdateListItemsCommand(Guid ListId, IReadOnlyList<ItemPatch> Items) : IRequest<int>;

public sealed record DeleteListItemsCommand(Guid ListId, IReadOnlyList<Guid> Ids) : IRequest<int>;

public sealed record RestoreListItemsCommand(Guid ListId, IReadOnlyList<Guid> Ids) : IRequest<int>;

public sealed record DeletedListItemDto(Guid Id, int Number, string Title, PersonRef? DeletedBy, DateTime DeletedAt);

public sealed record ListDeletedItemsQuery(Guid ListId) : IRequest<IReadOnlyList<DeletedListItemDto>>;

public sealed record ListItemVersionsQuery(Guid Id) : IRequest<IReadOnlyList<ListItemVersionDto>>;

public sealed record RestoreListItemVersionCommand(Guid Id, Guid VersionId) : IRequest<Unit>;

public sealed record DecideListItemCommand(Guid Id, bool Approve, string? Comment) : IRequest<Unit>;

public sealed record ListAttachmentsQuery(Guid ItemId) : IRequest<IReadOnlyList<ListAttachmentDto>>;

public sealed record AddListAttachmentCommand(Guid ItemId, string FileName, string? ContentType, long Length, Stream Content) : IRequest<ListAttachmentDto>;

public sealed record OpenListAttachmentQuery(Guid ItemId, Guid Id) : IRequest<(Stream Content, string FileName, string ContentType)>;

public sealed record DeleteListAttachmentCommand(Guid ItemId, Guid Id) : IRequest<Unit>;

public sealed record ListItemCommentsQuery(Guid ItemId) : IRequest<IReadOnlyList<CommentDto>>;

public sealed record AddListItemCommentCommand(Guid ItemId, Guid? ParentId, string Content, IReadOnlyList<Guid>? Mentions) : IRequest<CommentDto>;

public sealed record LookupOption(Guid Id, int Number, string Title);

/// <summary>Choices of a lookup column: items of the target list the person can see, searched by text.</summary>
public sealed record LookupOptionsQuery(Guid ListId, string Column, string? Search, int Take = 20) : IRequest<IReadOnlyList<LookupOption>>;

public sealed record PublicFormDto(string ListTitle, string SiteTitle, JsonElement Layout, IReadOnlyList<ListColumnDto> Columns);

public sealed record GetPublicFormQuery(string Token) : IRequest<PublicFormDto>;

public sealed record SubmitPublicFormCommand(string Token, IReadOnlyDictionary<string, JsonElement> Values) : IRequest<int>;

public sealed class ListItemHandlers(IAppDbContext db, ListAccess access, ListItemStore store, IItemPermissionService engine, IFileContentService files,
    IFileTypeInspector types, IUserNotifier notify, IAuditLogger audit)
    : IRequestHandler<ListItemsQuery, ListItemsPage>, IRequestHandler<GetListItemQuery, ListItemsPage>, IRequestHandler<CreateListItemCommand, ListItemDto>,
      IRequestHandler<UpdateListItemCommand, ListItemDto>, IRequestHandler<BulkUpdateListItemsCommand, int>, IRequestHandler<DeleteListItemsCommand, int>,
      IRequestHandler<RestoreListItemsCommand, int>, IRequestHandler<ListDeletedItemsQuery, IReadOnlyList<DeletedListItemDto>>,
      IRequestHandler<ListItemVersionsQuery, IReadOnlyList<ListItemVersionDto>>, IRequestHandler<RestoreListItemVersionCommand, Unit>, IRequestHandler<DecideListItemCommand, Unit>,
      IRequestHandler<ListAttachmentsQuery, IReadOnlyList<ListAttachmentDto>>, IRequestHandler<AddListAttachmentCommand, ListAttachmentDto>,
      IRequestHandler<OpenListAttachmentQuery, (Stream Content, string FileName, string ContentType)>, IRequestHandler<DeleteListAttachmentCommand, Unit>,
      IRequestHandler<ListItemCommentsQuery, IReadOnlyList<CommentDto>>, IRequestHandler<AddListItemCommentCommand, CommentDto>,
      IRequestHandler<LookupOptionsQuery, IReadOnlyList<LookupOption>>, IRequestHandler<GetPublicFormQuery, PublicFormDto>, IRequestHandler<SubmitPublicFormCommand, int>
{
    public const long MaxAttachmentBytes = 250L * 1024 * 1024; // SharePoint's list attachment limit

    private async Task<ListItemStore.Context> ContextAsync(SiteList list, Site site, AccessRight rights, CancellationToken ct)
    {
        var uid = access.UserId;
        var name = await db.Users.AsNoTracking().Where(u => u.Id == uid).Select(u => u.FullName).FirstAsync(ct);
        return new ListItemStore.Context(list, site, await access.ColumnsAsync(list.Id, ct), await access.ClockAsync(site, ct), uid, name, rights.Has(AccessRight.ApproveItems));
    }

    // ------------------------------------------------------------------ reading

    public async Task<ListItemsPage> Handle(ListItemsQuery q, CancellationToken ct)
    {
        var (list, site) = await access.LoadAsync(q.ListId, ct);
        var (rights, locked) = await access.RightsAsync(list, ct);
        var columns = await access.ColumnsAsync(list.Id, ct);
        var view = q.ViewId is { } vid
            ? await db.LibraryViews.AsNoTracking().FirstOrDefaultAsync(v => v.Id == vid && v.LibraryId == list.Id && (v.OwnerUserId == null || v.OwnerUserId == access.UserId), ct)
              ?? throw new NotFoundException("Không tìm thấy dạng xem.")
            : await db.LibraryViews.AsNoTracking().Where(v => v.LibraryId == list.Id && v.OwnerUserId == null).OrderByDescending(v => v.IsDefault).ThenBy(v => v.SortOrder).FirstOrDefaultAsync(ct);
        var reader = await access.ReaderAsync(list, rights, ct);
        var clock = await access.ClockAsync(site, ct);
        var query = new ListQuery(list, columns, reader, clock);
        if (view is not null && !q.IgnoreViewFilters)
            foreach (var f in JsonSerializer.Deserialize<List<ListFilter>>(view.Filters, ListFormat.Web) ?? []) query.Filter(f);
        foreach (var f in q.Filters ?? []) query.Filter(f);
        query.Search(q.Search);
        var pageSize = Math.Clamp(q.PageSize, 1, ListQuery.MaxPageSize);
        var page = Math.Max(1, q.Page);
        var sortKey = q.SortBy ?? view?.SortBy;
        var descending = q.SortDescending ?? (q.SortBy is null && (view?.SortDescending ?? false));
        if (sortKey is null)
        {
            // Not sorted, but filtered "equals" on an indexed column: read that column's index (expr, id). Every row has the same value, so the
            // order is the id's (v7 = creation, like the item number, as in grouped views) — while the item-number index would make PostgreSQL
            // walk the whole list when the trimming hides the matches (tests/load/bluesite: 1 % hidden items, 1.6 s → index range).
            var indexed = (q.Filters ?? []).Concat(view is not null && !q.IgnoreViewFilters ? JsonSerializer.Deserialize<List<ListFilter>>(view.Filters, ListFormat.Web) ?? [] : [])
                .FirstOrDefault(f => f.Op == "eq" && columns.Any(c => c.Key == f.Column && c.IsIndexed));
            if (indexed is not null) sortKey = indexed.Column;
        }
        var order = query.SortOrder(sortKey, descending);
        // The view's "then by" applies while the reader keeps the view's sort (a column header click sorts by that column alone).
        if (q.SortBy is null && view?.SortBy2 is { } then && view.SortBy is not null) order = order with { Then = query.SortOrder(then, view.SortDescending2) };
        var groupBy = q.NoGroups ? null : view?.GroupBy;
        List<ListItemRow> rows;
        List<ListGroupDto>? groups = null;
        if (groupBy is not null)
        {
            var groupRows = await db.Database.SqlQueryRaw<ListGroupRow>(query.GroupsSql(groupBy, view!.GroupBy2), [.. query.Parameters]).ToListAsync(ct);
            groups = BuildGroups(groupRows, view.GroupBy2 is not null, view.GroupDescending);
            rows = await db.Database.SqlQueryRaw<ListItemRow>(query.GroupedPageSql(groupBy, view.GroupBy2, view.GroupDescending, order, (page - 1) * pageSize, pageSize + 1),
                [.. query.Parameters]).ToListAsync(ct);
        }
        else
        {
            var cursor = ListQuery.Cursor.Decode(q.Cursor);
            rows = await RowsAsync(query, query.PageSql(order, cursor, (page - 1) * pageSize, pageSize + 1), pageSize + 1, ct);
        }
        var more = rows.Count > pageSize;
        if (more) rows.RemoveAt(rows.Count - 1);
        long total = -1;
        var capped = false;
        if (q.IncludeTotal)
        {
            total = (await db.Database.SqlQueryRaw<long>(query.CappedCountSql(), [.. query.Parameters]).ToListAsync(ct))[0];
            if (total > ListQuery.CountLimit) (total, capped) = (ListQuery.CountLimit, true);
        }
        var groupsCapped = groups is not null && groups.Sum(g => g.Count) > ListQuery.GroupScanLimit;
        Dictionary<string, decimal?>? totals = null;
        if (view?.Totals is { } totalsJson && JsonSerializer.Deserialize<Dictionary<string, string>>(totalsJson) is { Count: > 0 } wanted
            && query.TotalsSql(wanted, out var keys) is { } totalsSql)
        {
            var values = (await db.Database.SqlQueryRaw<decimal?[]>(totalsSql, [.. query.Parameters]).ToListAsync(ct))[0];
            totals = keys.Select((k, i) => (k, values[i])).ToDictionary(x => x.k, x => x.Item2);
        }
        var next = more && groupBy is null && order.Then is null && rows.Count > 0 ? new ListQuery.Cursor(rows[^1].SortKey, rows[^1].Id).Encode() : null;
        return await PageAsync(list, rights, locked, columns, rows, total, page, pageSize, next, groups, totals, ct) with
        {
            TotalIsLowerBound = capped, GroupsAreLowerBounds = groupsCapped, PagedByNumber = more && (groupBy is not null || order.Then is not null),
        };
    }

    /// <summary>Runs the segments of a page in order until it is full.</summary>
    private async Task<List<ListItemRow>> RowsAsync(ListQuery query, IReadOnlyList<string> segments, int take, CancellationToken ct)
    {
        var rows = new List<ListItemRow>();
        foreach (var sql in segments)
        {
            rows.AddRange(await db.Database.SqlQueryRaw<ListItemRow>(sql, [.. query.Parameters]).ToListAsync(ct));
            if (rows.Count >= take) break;
        }
        return rows.Count > take ? rows[..take] : rows;
    }

    private static List<ListGroupDto> BuildGroups(List<ListGroupRow> rows, bool twoLevels, bool desc)
    {
        static JsonElement? V(string? s) => s is null ? null : JsonSerializer.SerializeToElement(s);
        var first = rows.GroupBy(r => r.G1).Select(g => new ListGroupDto(V(g.Key), g.Sum(r => r.Count),
            twoLevels ? g.Select(r => new ListGroupDto(V(r.G2), r.Count, null)).ToList() : null));
        // Same order as the items: blanks first ascending, last descending; numbers as numbers.
        var list = first.ToList();
        var numeric = list.All(g => g.Value is null || decimal.TryParse(g.Value.Value.GetString(), System.Globalization.NumberStyles.Number, System.Globalization.CultureInfo.InvariantCulture, out _));
        IComparer<string?> cmp = numeric
            ? Comparer<string?>.Create((a, b) => decimal.Parse(a!, System.Globalization.CultureInfo.InvariantCulture).CompareTo(decimal.Parse(b!, System.Globalization.CultureInfo.InvariantCulture)))
            : StringComparer.Ordinal;
        var ordered = desc ? list.OrderBy(g => g.Value is null).ThenByDescending(g => g.Value?.GetString(), cmp)
            : list.OrderBy(g => g.Value is not null).ThenBy(g => g.Value?.GetString(), cmp);
        return ordered.Take(ListQuery.MaxGroups).ToList();
    }

    private async Task<ListItemsPage> PageAsync(SiteList list, AccessRight rights, bool locked, IReadOnlyList<LibraryColumn> columns, IReadOnlyList<ListItemRow> rows,
        long total, int page, int pageSize, string? next, IReadOnlyList<ListGroupDto>? groups, IReadOnlyDictionary<string, decimal?>? totals, CancellationToken ct)
    {
        var uid = access.UserId;
        var ids = rows.Select(r => r.Id).ToList();
        var unique = await db.Securables.AsNoTracking().Where(s => ids.Contains(s.Id) && s.HasUniqueAcl).Select(s => s.Id).ToListAsync(ct);
        var attachments = await db.ListAttachments.AsNoTracking().Where(a => ids.Contains(a.ItemId) && a.DeletedAt == null).GroupBy(a => a.ItemId)
            .Select(g => new { g.Key, Count = g.Count() }).ToDictionaryAsync(x => x.Key, x => x.Count, ct);
        var settings = ListSettings.Parse(list.Settings);
        var manage = rights.Has(AccessRight.ManageLists);
        var items = new List<ListItemDto>();
        var people = new HashSet<Guid>();
        foreach (var r in rows)
        {
            var itemRights = rights;
            var itemLocked = locked;
            // Items with their own permissions are checked one by one (at most a page of them).
            if (unique.Contains(r.Id)) (itemRights, itemLocked) = await engine.GetWithLockAsync(uid, r.Id, ct);
            var mine = r.CreatedBy == uid;
            var ownOnly = settings.ItemEdit == "own" || settings.ItemRead == "own";
            bool Can(AccessRight x) => !itemLocked && itemRights.Has(x) && (!ownOnly || mine || manage);
            items.Add(new ListItemDto(r.Id, r.Number, JsonDocument.Parse(r.Values).RootElement.Clone(), r.VersionMajor, Enum.TryParse<ItemApprovalStatus>(r.ApprovalStatus.Replace("_", ""), true, out var st) ? st : ItemApprovalStatus.Approved,
                r.CreatedBy is { } cb ? new PersonRef(cb, "") : null, r.CreatedAt, (r.UpdatedBy ?? r.CreatedBy) is { } ub ? new PersonRef(ub, "") : null, r.UpdatedAt ?? r.CreatedAt,
                attachments.GetValueOrDefault(r.Id), Can(AccessRight.EditItems), Can(AccessRight.DeleteItems), unique.Contains(r.Id)));
            if (r.CreatedBy is { } a) people.Add(a);
            if (r.UpdatedBy is { } b) people.Add(b);
        }
        // People and lookups shown in the page, resolved once.
        var personColumns = columns.Where(c => c.Type == ColumnType.Person).Select(c => c.Key).ToList();
        var lookupColumns = columns.Where(c => c.Type == ColumnType.Lookup).ToList();
        var lookupIds = new Dictionary<Guid, HashSet<Guid>>();
        foreach (var item in items)
        {
            foreach (var key in personColumns)
                foreach (var g in Ids(item.Values, key)) people.Add(g);
            foreach (var c in lookupColumns)
                foreach (var g in Ids(item.Values, c.Key))
                {
                    if (!lookupIds.TryGetValue(c.LookupListId!.Value, out var set)) lookupIds[c.LookupListId.Value] = set = [];
                    set.Add(g);
                }
        }
        var names = await db.Users.AsNoTracking().Where(u => people.Contains(u.Id)).ToDictionaryAsync(u => u.Id, u => u.FullName, ct);
        items = items.Select(i => i with
        {
            CreatedBy = i.CreatedBy is { } c ? c with { Name = names.GetValueOrDefault(c.Id, "") } : null,
            ModifiedBy = i.ModifiedBy is { } m ? m with { Name = names.GetValueOrDefault(m.Id, "") } : null,
        }).ToList();
        var lookups = new Dictionary<string, JsonElement>();
        foreach (var (targetId, set) in lookupIds)
        {
            var target = await db.Lists.AsNoTracking().FirstOrDefaultAsync(l => l.Id == targetId && l.DeletedAt == null, ct);
            if (target is null || !(await access.RightsOrNoneAsync(target, ct)).Rights.Has(AccessRight.ViewItems)) continue;
            var targetItems = await db.ListItems.AsNoTracking().Where(i => set.Contains(i.Id) && i.ListId == targetId && i.DeletedAt == null).ToListAsync(ct);
            var targetUnique = await db.Securables.AsNoTracking().Where(s => set.Contains(s.Id) && s.HasUniqueAcl).Select(s => s.Id).ToListAsync(ct);
            foreach (var t in targetItems)
            {
                if (targetUnique.Contains(t.Id) && !await engine.HasAsync(uid, t.Id, AccessRight.ViewItems, ct)) continue;
                var v = JsonNode.Parse(t.Values) as JsonObject ?? [];
                v["id"] = t.Number;
                lookups[t.Id.ToString()] = JsonSerializer.SerializeToElement(v);
            }
        }
        // Catalog and term values: their names (catalogs are reference data every signed-in user reads).
        var termKeys = columns.Where(c => c.Type is ColumnType.Catalog or ColumnType.Term).Select(c => c.Key).ToList();
        var termIds = items.SelectMany(i => termKeys.SelectMany(k => Ids(i.Values, k))).Distinct().ToList();
        var terms = termIds.Count == 0 ? new Dictionary<Guid, string>()
            : await db.CatalogItems.AsNoTracking().Where(c => termIds.Contains(c.Id)).ToDictionaryAsync(c => c.Id, c => c.Name, ct);
        return new ListItemsPage(items, total, page, pageSize, next, groups, totals, lookups, names, Terms: terms);
    }

    private static IEnumerable<Guid> Ids(JsonElement values, string key)
    {
        if (!values.TryGetProperty(key, out var v)) yield break;
        if (v.ValueKind == JsonValueKind.String && Guid.TryParse(v.GetString(), out var g)) yield return g;
        if (v.ValueKind == JsonValueKind.Array)
            foreach (var x in v.EnumerateArray())
                if (x.ValueKind == JsonValueKind.String && Guid.TryParse(x.GetString(), out var h)) yield return h;
    }

    /// <summary>One item, in the shape of a page (its people and lookups resolved). Readers of a pending edit see the approved values.</summary>
    public async Task<ListItemsPage> Handle(GetListItemQuery q, CancellationToken ct)
    {
        var (item, list, _) = await access.LoadItemAsync(q.Id, ct);
        var (rights, locked) = await access.ItemRightsAsync(item, ct);
        var drafts = rights.Has(AccessRight.ViewDrafts) || rights.Has(AccessRight.EditItems) || rights.Has(AccessRight.ApproveItems) || item.CreatedBy == access.UserId;
        var values = item.ApprovalStatus != ItemApprovalStatus.Approved && !drafts && item.PublishedValues is not null ? item.PublishedValues : item.Values;
        var row = new ListItemRow
        {
            Id = item.Id, Number = item.Number, Values = values, ApprovalStatus = item.ApprovalStatus.ToString().ToLowerInvariant(), CreatedBy = item.CreatedBy, CreatedAt = item.CreatedAt,
            UpdatedBy = item.UpdatedBy, UpdatedAt = item.UpdatedAt, VersionMajor = item.VersionMajor,
        };
        return await PageAsync(list, rights, locked, await access.ColumnsAsync(list.Id, ct), [row], 1, 1, 1, null, null, null, ct);
    }

    private async Task<ListItemDto> OneAsync(ListItem item, CancellationToken ct) => (await Handle(new GetListItemQuery(item.Id), ct)).Items[0];

    // ------------------------------------------------------------------ writing

    public async Task<ListItemDto> Handle(CreateListItemCommand cmd, CancellationToken ct)
    {
        var (list, site) = await access.LoadAsync(cmd.ListId, ct);
        var rights = await access.DemandListAsync(list, AccessRight.AddItems, "Bạn không có quyền thêm mục vào danh sách này.", ct);
        var item = await store.CreateAsync(await ContextAsync(list, site, rights, ct), cmd.Values, ct);
        return await OneAsync(item, ct);
    }

    public async Task<ListItemDto> Handle(UpdateListItemCommand cmd, CancellationToken ct)
    {
        var (item, list, site) = await access.LoadItemAsync(cmd.Id, ct);
        var rights = await access.DemandItemAsync(item, AccessRight.EditItems, "Bạn không có quyền sửa mục này.", ct);
        await store.UpdateAsync(await ContextAsync(list, site, rights, ct), item, cmd.Values, ct);
        return await OneAsync(item, ct);
    }

    public async Task<int> Handle(BulkUpdateListItemsCommand cmd, CancellationToken ct)
    {
        if (cmd.Items.Count is 0 or > 500) throw new AppException("Sửa từ 1 đến 500 mục mỗi lần.");
        var (list, site) = await access.LoadAsync(cmd.ListId, ct);
        var listRights = await access.DemandListAsync(list, AccessRight.ViewItems, "", ct);
        var context = await ContextAsync(list, site, listRights, ct);
        store.Batch = true;
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var count = 0;
        foreach (var patch in cmd.Items)
        {
            var item = await db.ListItems.FirstOrDefaultAsync(i => i.Id == patch.Id && i.ListId == list.Id && i.DeletedAt == null, ct) ?? throw new NotFoundException("Không tìm thấy mục.");
            var rights = await access.DemandItemAsync(item, AccessRight.EditItems, $"Bạn không có quyền sửa mục #{item.Number}.", ct);
            try { await store.UpdateAsync(context with { CanApprove = rights.Has(AccessRight.ApproveItems) }, item, patch.Values, ct); }
            catch (AppException e) when (e is not NotFoundException and not ForbiddenException)
            {
                throw new AppException($"Mục #{item.Number}: {e.Message}", e.StatusCode);
            }
            count++;
        }
        await tx.CommitAsync(ct);
        await audit.LogAsync(new AuditEntry(AuditAction.Edit, ResourceType.List, list.Id, list.Title, site.SpaceId,
            new { items = cmd.Items.Count, columns = cmd.Items.SelectMany(i => i.Values.Keys).Distinct() }), ct);
        return count;
    }

    public async Task<int> Handle(DeleteListItemsCommand cmd, CancellationToken ct)
    {
        if (cmd.Ids.Count is 0 or > 500) throw new AppException("Xoá từ 1 đến 500 mục mỗi lần.");
        var (list, site) = await access.LoadAsync(cmd.ListId, ct);
        var listRights = await access.DemandListAsync(list, AccessRight.ViewItems, "", ct);
        var context = await ContextAsync(list, site, listRights, ct);
        store.Batch = true;
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        foreach (var id in cmd.Ids.Distinct())
        {
            var item = await db.ListItems.FirstOrDefaultAsync(i => i.Id == id && i.ListId == list.Id && i.DeletedAt == null, ct) ?? throw new NotFoundException("Không tìm thấy mục.");
            await access.DemandItemAsync(item, AccessRight.DeleteItems, $"Bạn không có quyền xoá mục #{item.Number}.", ct);
            await store.DeleteAsync(context, item, ct);
        }
        await tx.CommitAsync(ct);
        await store.RecountAsync(list.Id, ct);
        await audit.LogAsync(new AuditEntry(AuditAction.Delete, ResourceType.List, list.Id, list.Title, site.SpaceId, new { items = cmd.Ids }), ct);
        return cmd.Ids.Count;
    }

    public async Task<IReadOnlyList<DeletedListItemDto>> Handle(ListDeletedItemsQuery q, CancellationToken ct)
    {
        var (list, _) = await access.LoadAsync(q.ListId, ct);
        var (rights, _) = await access.RightsAsync(list, ct);
        var uid = access.UserId;
        // The list's recycle bin: what I deleted; everything for who manages the list (SharePoint's site recycle bin).
        var manage = rights.Has(AccessRight.ManageLists);
        var rows = await db.ListItems.AsNoTracking().Where(i => i.ListId == list.Id && i.DeletedAt != null && (manage || i.UpdatedBy == uid))
            .OrderByDescending(i => i.DeletedAt).Take(1000).ToListAsync(ct);
        var who = rows.Where(r => r.UpdatedBy.HasValue).Select(r => r.UpdatedBy!.Value).Distinct().ToList();
        var names = await db.Users.AsNoTracking().Where(u => who.Contains(u.Id)).ToDictionaryAsync(u => u.Id, u => u.FullName, ct);
        return rows.Select(r => new DeletedListItemDto(r.Id, r.Number, ListRuleEngine.Title(JsonNode.Parse(r.Values) as JsonObject ?? [], r),
            r.UpdatedBy is { } u ? new PersonRef(u, names.GetValueOrDefault(u, "")) : null, r.DeletedAt!.Value)).ToList();
    }

    public async Task<int> Handle(RestoreListItemsCommand cmd, CancellationToken ct)
    {
        var (list, site) = await access.LoadAsync(cmd.ListId, ct);
        var rights = await access.DemandListAsync(list, AccessRight.ViewItems, "", ct);
        var context = await ContextAsync(list, site, rights, ct);
        var count = 0;
        foreach (var id in cmd.Ids.Distinct().Take(500))
        {
            var item = await db.ListItems.FirstOrDefaultAsync(i => i.Id == id && i.ListId == list.Id && i.DeletedAt != null, ct) ?? throw new NotFoundException("Không tìm thấy mục đã xoá.");
            if (!rights.Has(AccessRight.ManageLists) && !(item.UpdatedBy == access.UserId && rights.Has(AccessRight.DeleteItems)))
                throw new ForbiddenException("Bạn không có quyền khôi phục mục này.");
            await store.RestoreAsync(context, item, ct);
            count++;
        }
        return count;
    }

    // ------------------------------------------------------------------ versions, approval

    public async Task<IReadOnlyList<ListItemVersionDto>> Handle(ListItemVersionsQuery q, CancellationToken ct)
    {
        var (item, _, _) = await access.LoadItemAsync(q.Id, ct);
        var (rights, _) = await access.ItemRightsAsync(item, ct);
        if (!rights.Has(AccessRight.ViewVersions)) throw new ForbiddenException("Bạn không có quyền xem lịch sử phiên bản.");
        var versions = await db.ListItemVersions.AsNoTracking().Where(v => v.ItemId == item.Id).OrderByDescending(v => v.Major).ThenByDescending(v => v.Minor).ToListAsync(ct);
        var who = versions.Where(v => v.ModifiedBy.HasValue).Select(v => v.ModifiedBy!.Value).Distinct().ToList();
        var names = await db.Users.AsNoTracking().Where(u => who.Contains(u.Id)).ToDictionaryAsync(u => u.Id, u => u.FullName, ct);
        return versions.Select(v => new ListItemVersionDto(v.Id, $"{v.Major}.{v.Minor}", JsonDocument.Parse(v.Values).RootElement.Clone(),
            v.ModifiedBy is { } m ? new PersonRef(m, names.GetValueOrDefault(m, "")) : null, v.ModifiedAt, v.Major == item.VersionMajor)).ToList();
    }

    public async Task<Unit> Handle(RestoreListItemVersionCommand cmd, CancellationToken ct)
    {
        var (item, list, site) = await access.LoadItemAsync(cmd.Id, ct);
        var rights = await access.DemandItemAsync(item, AccessRight.EditItems, "Bạn không có quyền khôi phục phiên bản.", ct);
        var version = await db.ListItemVersions.AsNoTracking().FirstOrDefaultAsync(v => v.Id == cmd.VersionId && v.ItemId == item.Id, ct) ?? throw new NotFoundException("Không tìm thấy phiên bản.");
        await store.RestoreVersionAsync(await ContextAsync(list, site, rights, ct), item, version, ct);
        return Unit.Value;
    }

    public async Task<Unit> Handle(DecideListItemCommand cmd, CancellationToken ct)
    {
        var (item, list, site) = await access.LoadItemAsync(cmd.Id, ct);
        var rights = await access.DemandItemAsync(item, AccessRight.ApproveItems, "Bạn không có quyền duyệt mục.", ct);
        await store.DecideAsync(await ContextAsync(list, site, rights, ct), item, cmd.Approve, cmd.Comment, ct);
        if (item.CreatedBy is { } author && author != access.UserId)
            await notify.NotifyUserAsync(author, "list_approval", cmd.Approve ? $"Mục \"{ListRuleEngine.Title(JsonNode.Parse(item.Values) as JsonObject ?? [], item)}\" đã được duyệt"
                    : $"Mục \"{ListRuleEngine.Title(JsonNode.Parse(item.Values) as JsonObject ?? [], item)}\" bị từ chối", cmd.Comment,
                $"/sites/{site.UrlAlias}/lists/{list.Id}?item={item.Id}", ct);
        return Unit.Value;
    }

    // ------------------------------------------------------------------ attachments

    public async Task<IReadOnlyList<ListAttachmentDto>> Handle(ListAttachmentsQuery q, CancellationToken ct)
    {
        var (item, _, _) = await access.LoadItemAsync(q.ItemId, ct);
        await access.ItemRightsAsync(item, ct);
        var rows = await db.ListAttachments.AsNoTracking().Where(a => a.ItemId == item.Id && a.DeletedAt == null).OrderBy(a => a.CreatedAt).ToListAsync(ct);
        var who = rows.Where(r => r.CreatedBy.HasValue).Select(r => r.CreatedBy!.Value).Distinct().ToList();
        var names = await db.Users.AsNoTracking().Where(u => who.Contains(u.Id)).ToDictionaryAsync(u => u.Id, u => u.FullName, ct);
        return rows.Select(a => new ListAttachmentDto(a.Id, a.FileName, a.ContentType, a.SizeBytes, a.CreatedBy is { } c ? new PersonRef(c, names.GetValueOrDefault(c, "")) : null, a.CreatedAt))
            .ToList();
    }

    public async Task<ListAttachmentDto> Handle(AddListAttachmentCommand cmd, CancellationToken ct)
    {
        var (item, list, site) = await access.LoadItemAsync(cmd.ItemId, ct);
        await access.DemandItemAsync(item, AccessRight.EditItems, "Bạn không có quyền thêm tệp đính kèm.", ct);
        if (!ListSettings.Parse(list.Settings).Attachments) throw new AppException("Danh sách không cho đính kèm tệp.");
        var name = Path.GetFileName(cmd.FileName ?? "").Trim();
        if (name.Length is 0 or > 255) throw new AppException("Tên tệp không hợp lệ.");
        if (cmd.Length <= 0 || cmd.Length > MaxAttachmentBytes) throw new AppException("Tệp đính kèm tối đa 250 MB.", 413);
        var ext = Path.GetExtension(name).TrimStart('.');
        if (types.IsBlockedExtension(ext)) throw new AppException($"Không cho phép đính kèm tệp thực thi/kịch bản (.{ext}).", 415);
        if (await db.ListAttachments.CountAsync(a => a.ItemId == item.Id && a.DeletedAt == null, ct) >= 100) throw new AppException("Mỗi mục có tối đa 100 tệp đính kèm.");
        var buffer = new MemoryStream();
        await cmd.Content.CopyToAsync(buffer, ct);
        if (buffer.Length > MaxAttachmentBytes) throw new AppException("Tệp đính kèm tối đa 250 MB.", 413);
        var header = buffer.GetBuffer().AsSpan(0, (int)Math.Min(buffer.Length, 8192));
        if (types.ValidateContent(name, header) is { } problem) throw new AppException(problem, 415);
        buffer.Position = 0;
        var stored = await files.SaveAsync(buffer, $"lists/{list.Id:N}", ct);
        var info = types.FromName(name);
        var attachment = new ListAttachment
        {
            ItemId = item.Id, FileName = name, ContentType = info.MimeType, SizeBytes = stored.SizeBytes, StorageKey = stored.StorageKey, IsEncrypted = stored.IsEncrypted,
            WrappedKey = stored.WrappedKey, TenantId = list.TenantId,
        };
        db.ListAttachments.Add(attachment);
        await db.SaveChangesAsync(ct);
        await audit.LogAsync(new AuditEntry(AuditAction.Upload, ResourceType.ListItem, item.Id, name, site.SpaceId, new { attachment = attachment.Id, size = stored.SizeBytes }), ct);
        return (await Handle(new ListAttachmentsQuery(item.Id), ct)).First(a => a.Id == attachment.Id);
    }

    public async Task<(Stream Content, string FileName, string ContentType)> Handle(OpenListAttachmentQuery q, CancellationToken ct)
    {
        var (item, _, site) = await access.LoadItemAsync(q.ItemId, ct);
        var (rights, _) = await access.ItemRightsAsync(item, ct);
        if (!rights.Has(AccessRight.Download)) throw new ForbiddenException("Bạn không có quyền tải tệp đính kèm.");
        var a = await db.ListAttachments.AsNoTracking().FirstOrDefaultAsync(x => x.Id == q.Id && x.ItemId == item.Id && x.DeletedAt == null, ct) ?? throw new NotFoundException("Không tìm thấy tệp đính kèm.");
        var stream = await files.OpenReadAsync(a.StorageKey, a.IsEncrypted, a.WrappedKey, ct);
        await audit.LogAsync(new AuditEntry(AuditAction.Download, ResourceType.ListItem, item.Id, a.FileName, site.SpaceId, new { attachment = a.Id }), ct);
        return (stream, a.FileName, a.ContentType);
    }

    public async Task<Unit> Handle(DeleteListAttachmentCommand cmd, CancellationToken ct)
    {
        var (item, _, site) = await access.LoadItemAsync(cmd.ItemId, ct);
        await access.DemandItemAsync(item, AccessRight.EditItems, "Bạn không có quyền xoá tệp đính kèm.", ct);
        var a = await db.ListAttachments.FirstOrDefaultAsync(x => x.Id == cmd.Id && x.ItemId == item.Id && x.DeletedAt == null, ct) ?? throw new NotFoundException("Không tìm thấy tệp đính kèm.");
        a.DeletedAt = DateTime.UtcNow;
        await db.SaveChangesAsync(ct);
        await files.DeleteAsync(a.StorageKey, ct);
        await audit.LogAsync(new AuditEntry(AuditAction.Delete, ResourceType.ListItem, item.Id, a.FileName, site.SpaceId, new { attachment = a.Id }), ct);
        return Unit.Value;
    }

    // ------------------------------------------------------------------ comments

    public async Task<IReadOnlyList<CommentDto>> Handle(ListItemCommentsQuery q, CancellationToken ct)
    {
        var (item, _, _) = await access.LoadItemAsync(q.ItemId, ct);
        await access.ItemRightsAsync(item, ct);
        var rows = await db.Comments.AsNoTracking().Where(c => c.FileId == item.Id).OrderBy(c => c.CreatedAt).ToListAsync(ct);
        return await CommentMapping.MapAsync(db, rows, access.UserId, ct);
    }

    public async Task<CommentDto> Handle(AddListItemCommentCommand cmd, CancellationToken ct)
    {
        var (item, list, site) = await access.LoadItemAsync(cmd.ItemId, ct);
        await access.DemandItemAsync(item, AccessRight.Comment, "Bạn không có quyền bình luận.", ct);
        if (!ListSettings.Parse(list.Settings).Comments) throw new AppException("Bình luận đang tắt trên danh sách này.");
        var content = cmd.Content?.Trim() ?? "";
        if (content.Length is 0 or > 5000) throw new AppException("Bình luận từ 1 đến 5000 ký tự.");
        if (cmd.ParentId is { } pid && !await db.Comments.AnyAsync(c => c.Id == pid && c.FileId == item.Id, ct)) throw new NotFoundException("Không tìm thấy bình luận được trả lời.");
        var uid = access.UserId;
        var mentions = (cmd.Mentions ?? []).Distinct().ToList();
        mentions = await db.Users.Where(u => mentions.Contains(u.Id) && u.IsActive).Select(u => u.Id).ToListAsync(ct);
        var comment = new Comment { FileId = item.Id, ParentId = cmd.ParentId, Content = content, Mentions = mentions };
        db.Comments.Add(comment);
        await db.SaveChangesAsync(ct);
        var dto = (await CommentMapping.MapAsync(db, [comment], uid, ct))[0];
        var title = ListRuleEngine.Title(JsonNode.Parse(item.Values) as JsonObject ?? [], item);
        var link = $"/sites/{site.UrlAlias}/lists/{list.Id}?item={item.Id}";
        var preview = content.Length > 120 ? content[..120] + "…" : content;
        foreach (var m in mentions.Where(m => m != uid))
            if (await engine.HasAsync(m, item.Id, AccessRight.ViewItems, ct))
                await notify.NotifyUserAsync(m, "mention", $"{dto.AuthorName} đã nhắc đến bạn trong \"{title}\"", preview, link, ct);
        if (item.CreatedBy is { } author && author != uid && !mentions.Contains(author) && await engine.HasAsync(author, item.Id, AccessRight.ViewItems, ct))
            await notify.NotifyUserAsync(author, "comment", $"{dto.AuthorName} đã bình luận về \"{title}\"", preview, link, ct);
        await audit.LogAsync(new AuditEntry(AuditAction.Comment, ResourceType.ListItem, item.Id, title, site.SpaceId, new { commentId = comment.Id, mentions }), ct);
        return dto;
    }

    // ------------------------------------------------------------------ lookups

    public async Task<IReadOnlyList<LookupOption>> Handle(LookupOptionsQuery q, CancellationToken ct)
    {
        var (list, _) = await access.LoadAsync(q.ListId, ct);
        await access.RightsAsync(list, ct);
        var column = (await access.ColumnsAsync(list.Id, ct)).FirstOrDefault(c => c.Key == q.Column && c.Type == ColumnType.Lookup) ?? throw new NotFoundException("Không tìm thấy cột tra cứu.");
        return await LookupAsync(column, q.Search, q.Take, ct);
    }

    private async Task<IReadOnlyList<LookupOption>> LookupAsync(LibraryColumn column, string? search, int take, CancellationToken ct)
    {
        var (target, site) = await access.LoadAsync(column.LookupListId!.Value, ct);
        var (rights, _) = await access.RightsAsync(target, ct);
        var reader = await access.ReaderAsync(target, rights, ct);
        var query = new ListQuery(target, await access.ColumnsAsync(target.Id, ct), reader, await access.ClockAsync(site, ct));
        query.Search(search);
        var shown = column.LookupColumn ?? ListTemplates.TitleKey;
        var order = query.SortOrder(shown == "id" ? null : shown, false);
        var rows = await RowsAsync(query, query.PageSql(order, null, 0, Math.Clamp(take, 1, 100)), Math.Clamp(take, 1, 100), ct);
        return rows.Select(r =>
        {
            using var doc = JsonDocument.Parse(r.Values);
            var title = shown == "id" ? r.Number.ToString() : doc.RootElement.TryGetProperty(shown, out var v) ? v.ToString() : $"#{r.Number}";
            return new LookupOption(r.Id, r.Number, title);
        }).ToList();
    }

    // ------------------------------------------------------------------ shared form

    private async Task<(SiteList List, Site Site)> FormListAsync(string token, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(token) || token.Length > 64) throw new NotFoundException("Không tìm thấy biểu mẫu.");
        // The token is in a jsonb document: the lookup uses the settings' text, then compares exactly.
        var candidates = await db.Lists.FromSqlRaw("SELECT * FROM lists.lists WHERE deleted_at IS NULL AND settings->>'formToken' = {0}", token).AsNoTracking().ToListAsync(ct);
        var list = candidates.FirstOrDefault(l => ListSettings.Parse(l.Settings).FormToken == token) ?? throw new NotFoundException("Không tìm thấy biểu mẫu.");
        var site = await db.Sites.AsNoTracking().FirstAsync(s => s.Id == list.SiteId, ct);
        if (site.DeletedAt is not null || site.LockState != SiteLockState.None) throw new NotFoundException("Không tìm thấy biểu mẫu.");
        return (list, site);
    }

    public async Task<PublicFormDto> Handle(GetPublicFormQuery q, CancellationToken ct)
    {
        var (list, site) = await FormListAsync(q.Token, ct);
        var ws = await db.Workspaces.AsNoTracking().FirstAsync(w => w.Id == site.SpaceId, ct);
        var form = await db.ListForms.AsNoTracking().FirstOrDefaultAsync(f => f.ListId == list.Id && f.ContentTypeId == null && f.DeletedAt == null, ct);
        // Someone who only adds items does not see lookups into lists they cannot open, nor calculated values of other items.
        var columns = new List<ListColumnDto>();
        foreach (var c in await access.ColumnsAsync(list.Id, ct))
        {
            if (c.Hidden || c.Type == ColumnType.Calculated) continue;
            if (c.Type == ColumnType.Lookup && (await db.Lists.AsNoTracking().FirstOrDefaultAsync(l => l.Id == c.LookupListId, ct) is not { } t
                                                || !(await access.RightsOrNoneAsync(t, ct)).Rights.Has(AccessRight.ViewItems))) continue;
            columns.Add(ListSchemaHandlers.ToDto(c));
        }
        return new PublicFormDto(list.Title, ws.Name, Libraries.ColumnValues.Parse(form?.Layout ?? "{}") ?? default, columns);
    }

    public async Task<int> Handle(SubmitPublicFormCommand cmd, CancellationToken ct)
    {
        var (list, site) = await FormListAsync(cmd.Token, ct);
        var allowed = (await Handle(new GetPublicFormQuery(cmd.Token), ct)).Columns.Select(c => c.Key).ToHashSet();
        if (cmd.Values.Keys.FirstOrDefault(k => !allowed.Contains(k)) is { } bad) throw new AppException($"Biểu mẫu không có cột \"{bad}\".");
        // The form gives "thêm mục" only: never approval, whatever the person's rights elsewhere.
        var context = await ContextAsync(list, site, AccessRight.None, ct);
        var item = await store.CreateAsync(context, cmd.Values, ct);
        return item.Number;
    }
}
