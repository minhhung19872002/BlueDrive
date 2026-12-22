using System.Text.Json;
using System.Text.Json.Nodes;
using BlueDrive.Application.Abstractions;
using BlueDrive.Application.Common;
using BlueDrive.Application.Features.Access;
using BlueDrive.Application.Features.Libraries;
using BlueDrive.Application.Features.Lists.Formulas;
using BlueDrive.Domain.Entities;
using BlueDrive.Domain.Enums;
using Microsoft.EntityFrameworkCore;

namespace BlueDrive.Application.Features.Lists;

/// <summary>
/// The one writer of list items (like <c>IPageStore</c> for pages): every create, edit, bulk edit, import, delete and restore goes through
/// here so the column rules, calculated columns, validation, uniqueness, lookups, versions, approval and rules are the same on every path.
/// </summary>
public sealed class ListItemStore(IAppDbContext db, AclEditor acl, ListRuleEngine rules, IAuditLogger audit, Search.ISearchIndexer search,
    Extensibility.ListWebhookDispatcher webhooks, Keywords keywords)
{
    public sealed record Context(SiteList List, Site Site, IReadOnlyList<LibraryColumn> Columns, ListValues.Clock Clock, Guid UserId, string UserName, bool CanApprove)
    {
        public ListSettings Settings { get; } = ListSettings.Parse(List.Settings);
    }

    /// <summary>Set by bulk paths (import, bulk edit) so the item count and audit run once at the end.</summary>
    public bool Batch { get; set; }

    private static JsonObject Parse(string? json) => (string.IsNullOrWhiteSpace(json) ? null : JsonNode.Parse(json) as JsonObject) ?? [];

    /// <summary>Runs <paramref name="work"/> in a transaction (the uniqueness lock and the item number hold until commit) unless one is open.</summary>
    private async Task<T> InTransactionAsync<T>(Func<Task<T>> work, CancellationToken ct)
    {
        if (db.Database.CurrentTransaction is not null) return await work();
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var result = await work();
        await tx.CommitAsync(ct);
        return result;
    }

    public async Task<ListItem> CreateAsync(Context c, IReadOnlyDictionary<string, JsonElement> input, CancellationToken ct)
    {
        var (item, values) = await InTransactionAsync(() => CreateCoreAsync(c, input, ct), ct);
        await search.IndexListItemAsync(item.Id, ct);
        await webhooks.ItemChangedAsync(item.ListId, item.Id, ListChangeKind.Added, ct);
        if (!Batch)
        {
            await RecountAsync(c.List.Id, ct);
            await audit.LogAsync(new AuditEntry(AuditAction.Create, ResourceType.ListItem, item.Id, ListRuleEngine.Title(values, item), c.Site.SpaceId, new { listId = c.List.Id, number = item.Number }), ct);
        }
        await rules.AfterSaveAsync(new ListRuleEngine.Change(c.List, c.Site, item, null, values, c.Columns, c.UserId, c.UserName), ct);
        return item;
    }

    private async Task<(ListItem, JsonObject)> CreateCoreAsync(Context c, IReadOnlyDictionary<string, JsonElement> input, CancellationToken ct)
    {
        var values = new JsonObject();
        foreach (var col in c.Columns.Where(x => x.Type != ColumnType.Calculated && !input.ContainsKey(x.Key)))
            if (ListValues.DefaultOf(col, c.Clock, c.UserId) is { } d)
                Set(col, values, d);
        await ApplyInputAsync(c, values, input, null, ct);
        var number = await db.Database.SqlQueryRaw<int>("UPDATE lists.lists SET last_item_number = last_item_number + 1 WHERE tenant_id = {1} AND id = {0} RETURNING last_item_number AS \"Value\"", c.List.Id, db.TenantId)
            .ToListAsync(ct);
        var item = new ListItem { ListId = c.List.Id, Number = number[0], VersionMajor = 1, TenantId = c.List.TenantId };
        item.CreatedAt = c.Clock.UtcNow;
        item.CreatedBy = c.UserId;
        var fields = new ListValues.ItemFields(item.Number, item.CreatedAt, item.CreatedAt, c.UserName, c.UserName);
        await FinishAsync(c, item, null, values, fields, ct);
        item.ApprovalStatus = c.Settings.ContentApproval && !c.CanApprove ? ItemApprovalStatus.Pending : ItemApprovalStatus.Approved;
        item.Values = values.ToJsonString();
        db.ListItems.Add(item);
        var listNode = await db.Securables.AsNoTracking().FirstAsync(s => s.Id == c.List.Id, ct);
        db.Securables.Add(acl.NewChild(listNode, item.Id, SecurableKind.ListItem, ListRuleEngine.Title(values, item)));
        if (c.Settings.Versioning) AddVersion(item, values, c);
        await db.SaveChangesAsync(ct);
        return (item, values);
    }

    public async Task<ListItem> UpdateAsync(Context c, ListItem item, IReadOnlyDictionary<string, JsonElement> patch, CancellationToken ct)
    {
        var before = Parse(item.Values);
        var values = await InTransactionAsync(() => UpdateCoreAsync(c, item, before, patch, ct), ct);
        if (values is null) return item;
        await search.IndexListItemAsync(item.Id, ct);
        await webhooks.ItemChangedAsync(item.ListId, item.Id, ListChangeKind.Updated, ct);
        await PruneVersionsAsync(c, item.Id, ct);
        if (!Batch)
        {
            var changed = c.Columns.Where(col => !JsonNode.DeepEquals(before[col.Key], values[col.Key])).Select(col => col.Key).ToList();
            await audit.LogAsync(new AuditEntry(AuditAction.Edit, ResourceType.ListItem, item.Id, ListRuleEngine.Title(values, item), c.Site.SpaceId, new { listId = c.List.Id, columns = changed }), ct);
        }
        await rules.AfterSaveAsync(new ListRuleEngine.Change(c.List, c.Site, item, before, values, c.Columns, c.UserId, c.UserName), ct);
        return item;
    }

    /// <summary>The edit itself; null when nothing changed.</summary>
    private async Task<JsonObject?> UpdateCoreAsync(Context c, ListItem item, JsonObject before, IReadOnlyDictionary<string, JsonElement> patch, CancellationToken ct)
    {
        var values = before.DeepClone().AsObject();
        await ApplyInputAsync(c, values, patch, before, ct);
        var fields = new ListValues.ItemFields(item.Number, item.CreatedAt, c.Clock.UtcNow, await NameAsync(item.CreatedBy, ct), c.UserName);
        await FinishAsync(c, item, before, values, fields, ct);
        if (JsonNode.DeepEquals(before, values)) return null;
        if (c.Settings.ContentApproval && !c.CanApprove)
        {
            // Readers keep seeing the last approved values until the edit is approved (SharePoint content approval).
            if (item.ApprovalStatus == ItemApprovalStatus.Approved) item.PublishedValues = item.Values;
            item.ApprovalStatus = ItemApprovalStatus.Pending;
        }
        else if (c.Settings.ContentApproval)
        {
            item.ApprovalStatus = ItemApprovalStatus.Approved;
            item.PublishedValues = null;
        }
        item.Values = values.ToJsonString();
        item.VersionMajor++;
        item.UpdatedAt = c.Clock.UtcNow;
        item.UpdatedBy = c.UserId;
        if (c.Settings.Versioning) AddVersion(item, values, c);
        var title = ListRuleEngine.Title(values, item);
        if (ListRuleEngine.Title(before, item) != title)
            await db.Securables.Where(s => s.Id == item.Id).ExecuteUpdateAsync(u => u.SetProperty(s => s.Name, title.Length > 255 ? title[..255] : title), ct);
        await db.SaveChangesAsync(ct);
        return values;
    }

    /// <summary>Approve or reject an item waiting for approval (spec 6.4.6).</summary>
    public async Task DecideAsync(Context c, ListItem item, bool approve, string? comment, CancellationToken ct)
    {
        if (!c.Settings.ContentApproval) throw new AppException("Danh sách không bật phê duyệt nội dung.");
        item.ApprovalStatus = approve ? ItemApprovalStatus.Approved : ItemApprovalStatus.Rejected;
        if (approve) item.PublishedValues = null;
        await db.SaveChangesAsync(ct);
        await search.IndexListItemAsync(item.Id, ct);
        await webhooks.ItemChangedAsync(item.ListId, item.Id, ListChangeKind.Updated, ct);
        await audit.LogAsync(new AuditEntry(approve ? AuditAction.Approve : AuditAction.Reject, ResourceType.ListItem, item.Id, ListRuleEngine.Title(Parse(item.Values), item),
            c.Site.SpaceId, new { listId = c.List.Id, comment }), ct);
    }

    /// <summary>Restores the values of an older version as a new version (spec 6.4.6).</summary>
    public async Task<ListItem> RestoreVersionAsync(Context c, ListItem item, ListItemVersion version, CancellationToken ct)
    {
        var old = Parse(version.Values);
        var patch = new Dictionary<string, JsonElement>();
        foreach (var col in c.Columns.Where(x => x.Type != ColumnType.Calculated))
            patch[col.Key] = old[col.Key] is { } v ? JsonSerializer.SerializeToElement(v) : JsonSerializer.SerializeToElement<object?>(null);
        var restored = await UpdateAsync(c, item, patch, ct);
        await audit.LogAsync(new AuditEntry(AuditAction.VersionRestore, ResourceType.ListItem, item.Id, null, c.Site.SpaceId, new { version = $"{version.Major}.{version.Minor}" }), ct);
        return restored;
    }

    /// <summary>
    /// Deletes an item (to the list's recycle bin). Lookups pointing at it either refuse the delete or delete their items too, as each lookup
    /// column says (spec 6.4.2).
    /// </summary>
    public async Task DeleteAsync(Context c, ListItem item, CancellationToken ct, int depth = 0)
    {
        if (depth > 5) throw new AppException("Xoá dây chuyền qua quá nhiều danh sách tra cứu.");
        var lookups = await db.LibraryColumns.AsNoTracking().Where(x => x.Type == ColumnType.Lookup && x.LookupListId == c.List.Id && x.OwnerKind == ColumnOwnerKind.List).ToListAsync(ct);
        foreach (var col in lookups)
        {
            if (!ListValues.SafeKey().IsMatch(col.Key)) continue;
            var referencing = await ReferencingAsync(col, item.Id, ct);
            if (referencing.Count == 0) continue;
            var other = await db.Lists.AsNoTracking().FirstAsync(l => l.Id == col.LibraryId, ct);
            if (referencing.Count > MaxCascade)
                throw new ConflictException($"Không xoá được: hơn {MaxCascade:N0} mục của danh sách \"{other.Title}\" tra cứu tới mục này (giới hạn xoá dây chuyền, như SharePoint).");
            if (col.LookupDelete == LookupDeleteBehavior.Restrict)
                throw new ConflictException($"Không xoá được: {referencing.Count} mục của danh sách \"{other.Title}\" tra cứu tới mục này (cột \"{col.Name}\").");
            var otherCtx = c with { List = other, Columns = await db.LibraryColumns.AsNoTracking().Where(x => x.LibraryId == other.Id && x.OwnerKind == ColumnOwnerKind.List).ToListAsync(ct) };
            foreach (var r in referencing) await DeleteAsync(otherCtx, r, ct, depth + 1);
        }
        item.DeletedAt = c.Clock.UtcNow;
        item.UpdatedBy = c.UserId;
        await db.SaveChangesAsync(ct);
        await db.Securables.Where(s => s.Id == item.Id).ExecuteUpdateAsync(u => u.SetProperty(s => s.IsDeleted, true), ct);
        await search.RemoveAsync(item.Id, ct);
        await webhooks.ItemChangedAsync(item.ListId, item.Id, ListChangeKind.Deleted, ct);
        var values = Parse(item.Values);
        if (!Batch)
        {
            await RecountAsync(c.List.Id, ct);
            await audit.LogAsync(new AuditEntry(AuditAction.Delete, ResourceType.ListItem, item.Id, ListRuleEngine.Title(values, item), c.Site.SpaceId, new { listId = c.List.Id }), ct);
        }
        await rules.AfterDeleteAsync(new ListRuleEngine.Change(c.List, c.Site, item, values, values, c.Columns, c.UserId, c.UserName), ct);
    }

    private Task<List<ListItem>> ReferencingAsync(LibraryColumn col, Guid itemId, CancellationToken ct) =>
        (col.Multi
            ? db.ListItems.FromSqlRaw($"SELECT * FROM lists.list_items WHERE list_id = {{0}} AND deleted_at IS NULL AND values->'{col.Key}' @> jsonb_build_array({{1}}::text)", col.LibraryId, itemId.ToString())
            : db.ListItems.FromSqlRaw($"SELECT * FROM lists.list_items WHERE list_id = {{0}} AND deleted_at IS NULL AND values->>'{col.Key}' = {{1}}", col.LibraryId, itemId.ToString()))
        .Take(MaxCascade + 1).ToListAsync(ct);

    /// <summary>A cascade or restrict check never deletes more than this many looking-up items at once (SharePoint blocks over 1,000).</summary>
    public const int MaxCascade = 1000;

    public async Task RestoreAsync(Context c, ListItem item, CancellationToken ct)
    {
        item.DeletedAt = null;
        await db.SaveChangesAsync(ct);
        await db.Securables.Where(s => s.Id == item.Id).ExecuteUpdateAsync(u => u.SetProperty(s => s.IsDeleted, false), ct);
        await search.IndexListItemAsync(item.Id, ct);
        await webhooks.ItemChangedAsync(item.ListId, item.Id, ListChangeKind.Restored, ct);
        await RecountAsync(c.List.Id, ct);
        await audit.LogAsync(new AuditEntry(AuditAction.Restore, ResourceType.ListItem, item.Id, ListRuleEngine.Title(Parse(item.Values), item), c.Site.SpaceId, new { listId = c.List.Id }), ct);
    }

    /// <summary>Item count is recomputed, never incremented (spec 11).</summary>
    public Task RecountAsync(Guid listId, CancellationToken ct) => db.Database.ExecuteSqlRawAsync(
        "UPDATE lists.lists SET item_count = (SELECT count(*) FROM lists.list_items WHERE tenant_id = {1} AND list_id = {0} AND deleted_at IS NULL) WHERE tenant_id = {1} AND id = {0}", [listId, db.TenantId], ct);

    /// <summary>Recomputes the calculated columns of every item (a formula changed). Runs in pages so a large list does not load at once.</summary>
    public async Task<int> RecalculateAllAsync(SiteList list, IReadOnlyList<LibraryColumn> columns, ListValues.Clock clock, CancellationToken ct)
    {
        var count = 0;
        var after = 0;
        var authors = new Dictionary<Guid, string>();
        while (true)
        {
            var page = await db.ListItems.Where(i => i.ListId == list.Id && i.Number > after).OrderBy(i => i.Number).Take(500).ToListAsync(ct);
            if (page.Count == 0) break;
            foreach (var item in page)
            {
                var values = Parse(item.Values);
                var before = values.ToJsonString();
                string? Name(Guid? id) => id is { } g && authors.TryGetValue(g, out var n) ? n : null;
                ListValues.Calculate(columns, values, new ListValues.ItemFields(item.Number, item.CreatedAt, item.UpdatedAt ?? item.CreatedAt, Name(item.CreatedBy), Name(item.UpdatedBy)), clock);
                var now = values.ToJsonString();
                if (now != before) { item.Values = now; count++; }
            }
            await db.SaveChangesAsync(ct);
            after = page[^1].Number;
        }
        return count;
    }

    // ------------------------------------------------------------------ values

    private static void Set(LibraryColumn col, JsonObject values, JsonElement v)
    {
        var (json, _, _, _) = ColumnValues.Normalize(col, v);
        if (json == "null") values.Remove(col.Key);
        else values[col.Key] = JsonNode.Parse(json);
    }

    private async Task ApplyInputAsync(Context c, JsonObject values, IReadOnlyDictionary<string, JsonElement> input, JsonObject? before, CancellationToken ct)
    {
        var byKey = c.Columns.ToDictionary(x => x.Key);
        foreach (var (key, raw) in input)
        {
            if (!byKey.TryGetValue(key, out var col)) throw new AppException($"Danh sách \"{c.List.Title}\" không có cột \"{key}\".");
            if (col.Type == ColumnType.Calculated) throw new AppException($"Cột \"{col.Name}\" được tính tự động, không nhập được.");
            var required = col.Required;
            col.Required = false; // checked on the whole item below (a patch may leave other columns untouched)
            try { Set(col, values, raw); }
            finally { col.Required = required; }
        }
        // References must exist: people, lookups (live items of the target list), images (files).
        // Only reference columns: multiple choices and tags are arrays of text.
        foreach (var col in c.Columns.Where(x => input.ContainsKey(x.Key) && values[x.Key] is not null
                     && x.Type is ColumnType.Person or ColumnType.Lookup or ColumnType.Image or ColumnType.Term or ColumnType.Catalog))
        {
            var ids = values[col.Key] is JsonArray a ? a.Select(x => Guid.Parse(x!.ToString())).ToList() : [Guid.Parse(values[col.Key]!.ToString())];
            if (ids.Count == 0) continue;
            var found = col.Type switch
            {
                ColumnType.Person => await db.Users.CountAsync(u => ids.Contains(u.Id), ct),
                ColumnType.Lookup => await db.ListItems.CountAsync(i => ids.Contains(i.Id) && i.ListId == col.LookupListId && i.DeletedAt == null, ct),
                ColumnType.Image => await db.Files.CountAsync(f => ids.Contains(f.Id) && !f.IsDeleted, ct),
                // Terms of the column's set, active and not deprecated (spec 6.6: deprecated terms are not assigned any more).
                ColumnType.Term => await db.CatalogItems.CountAsync(i => ids.Contains(i.Id) && i.CatalogId == col.TermSetId && i.IsActive && !i.IsDeprecated, ct),
                ColumnType.Catalog => await db.CatalogItems.CountAsync(i => ids.Contains(i.Id) && i.CatalogId == col.CatalogId && i.IsActive && !i.IsDeprecated, ct),
                _ => ids.Count,
            };
            if (found != ids.Count) throw new AppException($"Giá trị của cột \"{col.Name}\" trỏ tới mục không còn tồn tại.");
        }
        await rules.ApplySetValuesAsync(new ListRuleEngine.Change(c.List, c.Site, new ListItem { ListId = c.List.Id }, before, values, c.Columns, c.UserId, c.UserName), ct);
    }

    /// <summary>Calculated columns, required, column validation, item validation, uniqueness — on the item as it will be saved.</summary>
    private async Task FinishAsync(Context c, ListItem item, JsonObject? before, JsonObject values, ListValues.ItemFields fields, CancellationToken ct)
    {
        // SP-242: tags are the organisation's keywords, whoever set them (the form, an import, a rule).
        foreach (var col in c.Columns.Where(x => x.Type == ColumnType.Tags))
            if (values[col.Key] is JsonArray { Count: > 0 } tags && (before is null || !JsonNode.DeepEquals(before[col.Key], tags)))
                values[col.Key] = JsonSerializer.SerializeToNode(await keywords.UseAsync(tags.Select(x => x!.ToString()).ToList(), ct));
        ListValues.Calculate(c.Columns, values, fields, c.Clock);
        foreach (var col in c.Columns.Where(x => x.Required && x.Type != ColumnType.Calculated))
            if (values[col.Key] is null || values[col.Key] is JsonArray { Count: 0 } || values[col.Key] is JsonValue jv && jv.GetValueKind() == JsonValueKind.String && jv.GetValue<string>().Length == 0)
                throw new AppException($"Cột \"{col.Name}\" là bắt buộc.");
        var map = ListValues.FormulaColumns(c.Columns, values, fields, c.Clock);
        foreach (var col in c.Columns.Where(x => x.Type != ColumnType.Calculated && !string.IsNullOrWhiteSpace(x.Formula)))
        {
            // A column's validation runs when its value changed (or on a new item), like SharePoint.
            if (before is not null && JsonNode.DeepEquals(before[col.Key], values[col.Key])) continue;
            if (!ListValues.Passes(col.Formula!, map, c.Clock, c.UserName))
                throw new AppException(col.ValidationMessage ?? $"Giá trị của cột \"{col.Name}\" không đạt điều kiện kiểm tra.");
        }
        if (!string.IsNullOrWhiteSpace(c.Settings.Validation) && !ListValues.Passes(c.Settings.Validation, map, c.Clock, c.UserName))
            throw new AppException(c.Settings.ValidationMessage ?? "Mục không đạt điều kiện kiểm tra của danh sách.");
        foreach (var col in c.Columns.Where(x => x.Unique && values[x.Key] is JsonValue))
        {
            if (before is not null && JsonNode.DeepEquals(before[col.Key], values[col.Key])) continue;
            // Serialised per list and column for the transaction so two saves of the same value at once cannot both pass.
            await db.Database.ExecuteSqlRawAsync("SELECT pg_advisory_xact_lock(hashtext({0}))", [$"{c.List.Id}:{col.Key}"], ct);
            var text = values[col.Key]!.ToString();
            var taken = await db.Database.SqlQueryRaw<bool>(
                $"SELECT EXISTS (SELECT 1 FROM lists.list_items WHERE tenant_id = {{3}} AND list_id = {{0}} AND deleted_at IS NULL AND id <> {{1}} AND lower(values->>'{col.Key}') = lower({{2}})) AS \"Value\"",
                c.List.Id, item.Id, text, db.TenantId).FirstAsync(ct);
            if (taken) throw new ConflictException($"Giá trị \"{text}\" đã có ở mục khác trong cột \"{col.Name}\" (cột không cho trùng).");
        }
    }

    private void AddVersion(ListItem item, JsonObject values, Context c) => db.ListItemVersions.Add(new ListItemVersion
    {
        ItemId = item.Id, Major = item.VersionMajor, Minor = 0, Values = values.ToJsonString(), ModifiedBy = c.UserId, ModifiedAt = c.Clock.UtcNow,
    });

    private async Task PruneVersionsAsync(Context c, Guid itemId, CancellationToken ct)
    {
        var limit = Math.Clamp(c.Settings.VersionLimit, 1, 50_000);
        var old = await db.ListItemVersions.Where(v => v.ItemId == itemId).OrderByDescending(v => v.Major).Skip(limit).Select(v => v.Id).ToListAsync(ct);
        if (old.Count > 0) await db.ListItemVersions.Where(v => old.Contains(v.Id)).ExecuteDeleteAsync(ct);
    }

    private async Task<string?> NameAsync(Guid? userId, CancellationToken ct) =>
        userId is { } id ? await db.Users.AsNoTracking().Where(u => u.Id == id).Select(u => u.FullName).FirstOrDefaultAsync(ct) : null;

    /// <summary>For tests and the formula preview of forms.</summary>
    public static FormulaValue Preview(Context c, JsonObject values, string formula)
    {
        var map = ListValues.FormulaColumns(c.Columns, values, new ListValues.ItemFields(0, c.Clock.UtcNow, c.Clock.UtcNow, c.UserName, c.UserName), c.Clock);
        return FormulaEvaluator.Evaluate(FormulaParser.Parse(formula), new FormulaContext { Columns = map, Now = c.Clock.LocalNow, Me = c.UserName });
    }
}
