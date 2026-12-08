using System.Globalization;
using System.Text;
using System.Text.Json;
using BlueDrive.Application.Common;
using BlueDrive.Domain.Entities;
using BlueDrive.Domain.Enums;
using BlueDrive.Domain.Permissions;

namespace BlueDrive.Application.Features.Lists;

/// <summary>
/// SQL of a list view (decision Z3): values jsonb with expression indexes, security trimming by the item's ACL scope in the same statement,
/// keyset paging (cursor = last sort value + id), OFFSET only for grouped views. Column keys are checked against a strict pattern before
/// they reach the SQL text; every value is a parameter.
/// </summary>
public sealed class ListQuery
{
    public const int MaxPageSize = 500, MaxGroups = 500;

    /// <summary>
    /// Who reads: trimming by item ACL, own items only, drafts (pending approval) visible or not. <paramref name="InheritedVisible"/>: the list's
    /// own scope is visible to the reader, so only items with their own ACL can be hidden (an anti-join on those few nodes, not a check per row).
    /// </summary>
    public sealed record Reader(Guid UserId, IReadOnlyList<Guid> Principals, bool TrimItems, bool OwnOnly, bool SeesDrafts, bool InheritedVisible = false);

    private readonly SiteList _list;
    private readonly Dictionary<string, LibraryColumn> _columns;
    private readonly Reader _reader;
    private readonly ListValues.Clock _clock;
    private readonly List<object> _params = [];
    private readonly StringBuilder _where = new();

    public ListQuery(SiteList list, IEnumerable<LibraryColumn> columns, Reader reader, ListValues.Clock clock)
    {
        _list = list;
        _columns = columns.ToDictionary(c => c.Key, StringComparer.Ordinal);
        _reader = reader;
        _clock = clock;
        // The tenant first (step B7): every query of this class reads its WHERE from here.
        var tenant = P(list.TenantId);
        _where.Append($"i.tenant_id = {tenant} AND i.list_id = {P(list.Id)} AND i.deleted_at IS NULL");
        if (reader.OwnOnly) _where.Append($" AND i.created_by = {P(reader.UserId)}");
        if (!reader.SeesDrafts)
            _where.Append($" AND (i.approval_status = 'approved' OR i.created_by = {P(reader.UserId)} OR i.published_values IS NOT NULL)");
        if (reader.TrimItems)
        {
            var principals = P(reader.Principals.ToArray());
            var view = P((long)AccessRight.ViewItems);
            var visible = $"(s.owner_user_id = {P(reader.UserId)}"
                          + $" OR s.acl_scope_id IN (SELECT g.scope_id FROM scope_grants g WHERE g.tenant_id = {tenant} AND g.principal_id = ANY({principals}) AND (g.permissions & {view}) <> 0)"
                          + $" OR s.id IN (SELECT e.scope_id FROM acl_entries e JOIN permission_levels l ON l.tenant_id = e.tenant_id AND l.id = e.permission_level_id WHERE e.tenant_id = {tenant} AND NOT e.applies_to_children"
                          + $" AND e.principal_id = ANY({principals}) AND (e.expires_at IS NULL OR e.expires_at > now()) AND (l.permissions & {view}) <> 0))";
            // Items without their own ACL use the list's scope, visible here: hide the unique-ACL items the reader cannot see
            // (a partial index on securables.parent_id WHERE has_unique_acl holds just those nodes). Otherwise every item is checked.
            _where.Append(reader.InheritedVisible
                // "IS NOT TRUE", not "NOT": owner_user_id is NULL on site nodes and NOT (NULL OR false) is NULL, which would show the item.
                ? $" AND NOT EXISTS (SELECT 1 FROM securables s WHERE s.tenant_id = {tenant} AND s.parent_id = {P(list.Id)} AND s.has_unique_acl AND s.id = i.id AND {visible} IS NOT TRUE)"
                : $" AND EXISTS (SELECT 1 FROM securables s WHERE s.tenant_id = {tenant} AND s.id = i.id AND NOT s.is_deleted AND {visible})");
        }
    }

    public IReadOnlyList<object> Parameters => _params;

    private string P(object value)
    {
        _params.Add(value);
        return $"{{{_params.Count - 1}}}";
    }

    /// <summary>The values a reader sees: with content approval, readers see the last approved values of an item waiting for approval.</summary>
    private string V => _reader.SeesDrafts
        ? "i.values"
        : $"(CASE WHEN i.approval_status = 'approved' OR i.published_values IS NULL OR i.created_by = '{_reader.UserId}' THEN i.values ELSE i.published_values END)";

    public enum Kind { Text, Number, Date, Bool, Array, System }

    public LibraryColumn? Column(string key) => _columns.GetValueOrDefault(key);

    public static Kind KindOf(LibraryColumn c)
    {
        var t = c.Type == ColumnType.Calculated ? c.ResultType ?? ColumnType.Text : c.Type;
        if (c.Multi || t is ColumnType.MultiChoice or ColumnType.Tags) return Kind.Array;
        return t switch
        {
            ColumnType.Number or ColumnType.Currency or ColumnType.Rating => Kind.Number,
            ColumnType.DateTime => Kind.Date,
            ColumnType.Boolean => Kind.Bool,
            _ => Kind.Text,
        };
    }

    /// <summary>The SQL expression of a column (the same text as its expression index, so the planner uses it).</summary>
    public string Expr(string key, out Kind kind)
    {
        switch (key)
        {
            case "id": kind = Kind.Number; return "i.number";
            case "createdAt": kind = Kind.Date; return "to_char(i.created_at AT TIME ZONE 'UTC', 'YYYY-MM-DD\"T\"HH24:MI:SS.US0\"Z\"')";
            case "updatedAt": kind = Kind.Date; return "to_char(coalesce(i.updated_at, i.created_at) AT TIME ZONE 'UTC', 'YYYY-MM-DD\"T\"HH24:MI:SS.US0\"Z\"')";
            case "createdBy": kind = Kind.Text; return "i.created_by::text";
            case "updatedBy": kind = Kind.Text; return "coalesce(i.updated_by, i.created_by)::text";
            case "approval": kind = Kind.Text; return "i.approval_status";
        }
        if (!ListValues.SafeKey().IsMatch(key) || !_columns.TryGetValue(key, out var c)) throw new AppException($"Danh sách không có cột \"{key}\".");
        kind = KindOf(c);
        return kind switch
        {
            Kind.Number when c.Type == ColumnType.Calculated => $"(CASE WHEN jsonb_typeof({V}->'{key}') = 'number' THEN ({V}->>'{key}')::numeric END)",
            Kind.Number => $"(({V}->>'{key}')::numeric)",
            Kind.Array => $"({V}->'{key}')",
            _ => $"({V}->>'{key}')",
        };
    }

    /// <summary>The expression index of an indexed column (created when "đánh chỉ mục" is turned on).</summary>
    public static string IndexSql(SiteList list, LibraryColumn c, out string name)
    {
        name = IndexName(list.Id, c.Id);
        var kind = KindOf(c);
        if (kind == Kind.Array) return $"CREATE INDEX IF NOT EXISTS {name} ON lists.list_items USING gin ((values->'{c.Key}')) WHERE list_id = '{list.Id}'";
        var expr = kind == Kind.Number && c.Type != ColumnType.Calculated ? $"((values->>'{c.Key}')::numeric)" : $"(values->>'{c.Key}')";
        return $"CREATE INDEX IF NOT EXISTS {name} ON lists.list_items ({expr} NULLS FIRST, id) WHERE list_id = '{list.Id}' AND deleted_at IS NULL";
    }

    /// <summary>The random half of the column id (a v7 id starts with its creation time: columns of one template share it).</summary>
    public static string IndexName(Guid listId, Guid columnId) => $"li_{listId:N}_{columnId.ToString("N")[16..]}";

    /// <summary>Adds a filter (view filters and the filter pane are ANDed; "in" gives OR within one column, like SharePoint's filter pane).</summary>
    public void Filter(ListFilter f)
    {
        var expr = Expr(f.Column, out var kind);
        var op = f.Op.ToLowerInvariant();
        if (op is "empty" or "notempty")
        {
            var empty = kind == Kind.Array ? $"({expr} IS NULL OR jsonb_array_length({expr}) = 0)" : kind == Kind.Text ? $"({expr} IS NULL OR {expr} = '')" : $"{expr} IS NULL";
            _where.Append(op == "empty" ? $" AND {empty}" : $" AND NOT {empty}");
            return;
        }
        if (f.Value is not { } raw || raw.ValueKind == JsonValueKind.Null) throw new AppException($"Bộ lọc cột \"{f.Column}\" cần giá trị.");
        if (op == "in")
        {
            if (raw.ValueKind != JsonValueKind.Array) throw new AppException("Bộ lọc \"in\" cần danh sách giá trị.");
            var values = raw.EnumerateArray().Take(200).Select(x => Token(x, kind)).ToList();
            if (values.Count == 0) { _where.Append(" AND false"); return; }
            if (kind == Kind.Array)
                _where.Append(" AND (" + string.Join(" OR ", values.Select(v => $"{expr} @> jsonb_build_array({P(v.ToString()!)}::text)")) + ")");
            else if (values.Any(v => v is null))
                _where.Append($" AND ({expr} IS NULL OR {expr} = ANY({P(values.Where(v => v is not null).Select(v => v!.ToString()!).ToArray())}))");
            else if (kind == Kind.Number)
                _where.Append($" AND {expr} = ANY({P(values.Select(v => (decimal)v!).ToArray())})");
            else
                _where.Append($" AND {expr} = ANY({P(values.Select(v => v!.ToString()!).ToArray())})");
            return;
        }
        if (kind == Kind.Array)
        {
            var token = Token(raw, kind)?.ToString() ?? "";
            var has = $"{expr} @> jsonb_build_array({P(token)}::text)";
            _where.Append(op switch { "eq" or "contains" => $" AND {has}", "ne" => $" AND ({expr} IS NULL OR NOT {has})", _ => throw BadOp(f) });
            return;
        }
        if (kind == Kind.Date && raw.ValueKind == JsonValueKind.String && DayOf(raw.GetString()!) is { } day)
        {
            // A day (yyyy-MM-dd or [Today]±n) is the whole local day of the site.
            var (from, to) = (P(Iso(_clock.Utc(day))), P(Iso(_clock.Utc(day.AddDays(1)))));
            _where.Append(op switch
            {
                "eq" => $" AND {expr} >= {from} AND {expr} < {to}",
                "ne" => $" AND ({expr} IS NULL OR {expr} < {from} OR {expr} >= {to})",
                "gt" => $" AND {expr} >= {to}",
                "ge" => $" AND {expr} >= {from}",
                "lt" => $" AND {expr} < {from}",
                "le" => $" AND {expr} < {to}",
                _ => throw BadOp(f),
            });
            return;
        }
        var value = Token(raw, kind);
        if (value is null) throw new AppException($"Giá trị lọc của cột \"{f.Column}\" không hợp lệ.");
        var p = P(value);
        if (op == "contains")
        {
            if (kind != Kind.Text) throw BadOp(f);
            _where.Append($" AND f_unaccent({expr}) ILIKE '%' || f_unaccent({p}) || '%'");
            return;
        }
        var sqlOp = op switch { "eq" => "=", "ne" => "<>", "gt" => ">", "ge" => ">=", "lt" => "<", "le" => "<=", _ => throw BadOp(f) };
        _where.Append(op == "ne" ? $" AND ({expr} IS NULL OR {expr} <> {p})" : $" AND {expr} {sqlOp} {p}");
    }

    private static AppException BadOp(ListFilter f) => new($"Phép lọc \"{f.Op}\" không dùng được cho cột \"{f.Column}\".");

    private static string Iso(DateTime utc) => DateTime.SpecifyKind(utc, DateTimeKind.Utc).ToString("O", CultureInfo.InvariantCulture);

    /// <summary>"2026-11-29", "[Today]", "[Today]-7" → a local day; a full date-time is not a day.</summary>
    private DateTime? DayOf(string s)
    {
        s = s.Trim();
        if (s.StartsWith("[Today]", StringComparison.OrdinalIgnoreCase))
        {
            var rest = s[7..].Replace(" ", "");
            var offset = rest.Length == 0 ? 0 : int.TryParse(rest, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var n) ? n : 0;
            return _clock.LocalNow.Date.AddDays(offset);
        }
        return s.Length == 10 && DateTime.TryParseExact(s, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var d) ? d : null;
    }

    /// <summary>A filter value as a parameter of the column's kind; [Me] is the reader's id.</summary>
    private object? Token(JsonElement v, Kind kind)
    {
        if (v.ValueKind == JsonValueKind.Null) return null;
        if (v.ValueKind == JsonValueKind.String && v.GetString()!.Trim().Equals("[Me]", StringComparison.OrdinalIgnoreCase)) return _reader.UserId.ToString();
        switch (kind)
        {
            case Kind.Number:
                if (v.ValueKind == JsonValueKind.Number) return v.GetDecimal();
                return v.ValueKind == JsonValueKind.String && decimal.TryParse(v.GetString(), NumberStyles.Number, CultureInfo.InvariantCulture, out var n) ? n : null;
            case Kind.Bool:
                return v.ValueKind switch { JsonValueKind.True => "true", JsonValueKind.False => "false", JsonValueKind.String => v.GetString()!.ToLowerInvariant(), _ => null };
            case Kind.Date:
                if (v.ValueKind == JsonValueKind.String && DateTime.TryParse(v.GetString(), CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out var d))
                    return Iso(d);
                return null;
            default:
                return v.ValueKind == JsonValueKind.String ? v.GetString() : v.ToString();
        }
    }

    public void Search(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return;
        var q = text.Trim();
        if (q.Length > 200) q = q[..200];
        _where.Append($" AND EXISTS (SELECT 1 FROM jsonb_each_text({V}) t WHERE f_unaccent(t.value) ILIKE '%' || f_unaccent({P(q)}) || '%')");
    }

    public string Where => _where.ToString();

    // Result columns are snake_case: the naming convention of the context applies to SqlQuery types too.
    private const string Columns = "i.id, i.number, {V} AS values, i.approval_status, i.created_by, i.created_at, i.updated_by, i.updated_at, i.version_major";

    /// <param name="Then">A second sort column (S-403). Such a page is read by OFFSET, not by cursor (<see cref="PageSql"/>).</param>
    public sealed record Order(string Expr, Kind Kind, bool Desc, Order? Then = null);

    public Order SortOrder(string? key, bool desc)
    {
        if (string.IsNullOrWhiteSpace(key)) return new Order("i.number", Kind.Number, desc);
        var expr = Expr(key, out var kind);
        if (kind == Kind.Array) throw new AppException("Không sắp xếp được theo cột nhiều giá trị.");
        return new Order(expr, kind, desc);
    }

    /// <summary>
    /// Blanks come first ascending and last descending (like SharePoint), and the id follows the sort's direction: exactly the order of the
    /// column's index (expr NULLS FIRST, id) read forwards or backwards.
    /// </summary>
    private static string OrderBy(Order o) => o.Then is { } then
        ? $"{Key(o)}, {Key(then)}, i.id {(o.Desc ? "DESC" : "ASC")}"
        : o.Expr == "i.number"
            // The item number is unique and never blank: the (list_id, number) index alone.
            ? (o.Desc ? "i.number DESC" : "i.number ASC")
            : $"{Key(o)}, i.id {(o.Desc ? "DESC" : "ASC")}";

    private static string Key(Order o) => o.Desc ? $"{o.Expr} DESC NULLS LAST" : $"{o.Expr} ASC NULLS FIRST";

    private string Select(string where, Order order, int take, int offset = 0) =>
        $"SELECT {Columns.Replace("{V}", V)}, ({order.Expr})::text AS sort_key FROM lists.list_items i WHERE {where} ORDER BY {OrderBy(order)} LIMIT {take}"
        + (offset > 0 ? $" OFFSET {offset}" : "");

    /// <summary>
    /// A page without grouping: OFFSET for the first pages, else the rows after <paramref name="cursor"/>. A cursor page is one or two index range
    /// scans (row comparison on (expr, id), then the blank segment) — never an OR that would make PostgreSQL read the whole list.
    /// </summary>
    public IReadOnlyList<string> PageSql(Order order, Cursor? cursor, int offset, int take)
    {
        // Two sort columns: OFFSET pages (the view's filters keep them small; a cursor over two nullable columns would need OR-ed ranges).
        if (cursor is null || order.Then is not null) return [Select(Where, order, take, offset)];
        var id = P(cursor.Id);
        var blank = $"{order.Expr} IS NULL";
        var filled = $"{order.Expr} IS NOT NULL";
        if (cursor.Value is null)
        {
            // In the blank segment: first ascending (then every filled value), last descending (nothing after it).
            return order.Desc
                ? [Select($"{Where} AND {blank} AND i.id < {id}", order, take)]
                : [Select($"{Where} AND {blank} AND i.id > {id}", order, take), Select($"{Where} AND {filled}", order, take)];
        }
        var v = order.Kind == Kind.Number ? P(decimal.Parse(cursor.Value, CultureInfo.InvariantCulture)) : P(cursor.Value);
        if (order.Expr == "i.number") return [Select($"{Where} AND i.number {(order.Desc ? "<" : ">")} {v}", order, take)];
        return order.Desc
            ? [Select($"{Where} AND {filled} AND ({order.Expr}, i.id) < ({v}, {id})", order, take), Select($"{Where} AND {blank}", order, take)]
            : [Select($"{Where} AND {filled} AND ({order.Expr}, i.id) > ({v}, {id})", order, take)];
    }

    /// <summary>A page of a grouped view: group values first (two levels), then the sort.</summary>
    public string GroupedPageSql(string group1, string? group2, bool groupDesc, Order order, int offset, int take)
    {
        var g1 = GroupExpr(group1);
        var keys = groupDesc ? $"{g1} DESC NULLS LAST" : $"{g1} ASC NULLS FIRST";
        if (group2 is not null) keys += $", {GroupExpr(group2)} ASC NULLS FIRST";
        // Unsorted inside groups: by id (v7 ids follow creation, like the item number), which the group column's index (expr, id) already has —
        // a big group is then read for one page only, not sorted whole.
        var inside = order.Expr == "i.number" ? (order.Desc ? "i.id DESC" : "i.id ASC") : OrderBy(order);
        return $"SELECT {Columns.Replace("{V}", V)}, NULL::text AS sort_key FROM lists.list_items i WHERE {Where}"
               + $" ORDER BY {keys}, {inside} LIMIT {take} OFFSET {offset}";
    }

    /// <summary>
    /// The value a view groups by, as the column's index has it (so a grouped page is an index scan plus an incremental sort);
    /// dates group by the site's local day.
    /// </summary>
    public string GroupExpr(string key)
    {
        var expr = Expr(key, out var kind);
        if (kind == Kind.Array) throw new AppException("Không nhóm được theo cột nhiều giá trị.");
        if (kind == Kind.Date) return $"(to_char((({expr})::timestamptz AT TIME ZONE {P(_clock.Zone.Id)}), 'YYYY-MM-DD'))";
        return expr;
    }

    /// <summary>Group counts read at most this many items; past it the counts are "at least" (the page itself is not limited).</summary>
    public const int GroupScanLimit = 100_000;

    public string GroupsSql(string group1, string? group2) =>
        $"SELECT g1, g2, count(*)::int AS count FROM (SELECT ({GroupExpr(group1)})::text AS g1, {(group2 is null ? "NULL::text" : $"({GroupExpr(group2)})::text")} AS g2"
        + $" FROM lists.list_items i WHERE {Where} LIMIT {GroupScanLimit + 1}) x GROUP BY 1, 2 ORDER BY 1, 2 LIMIT {MaxGroups * 4}";

    /// <summary>Totals count at most this many items exactly; past it the view shows "5.000+" (counting a million rows costs seconds).</summary>
    public const int CountLimit = 5_000;

    public string CappedCountSql() => $"SELECT count(*) AS \"Value\" FROM (SELECT 1 FROM lists.list_items i WHERE {Where} LIMIT {CountLimit + 1}) x";


    /// <summary>Totals of a view (spec 6.4.3): count, sum, average, min, max over every matching item.</summary>
    public string? TotalsSql(IReadOnlyDictionary<string, string> totals, out List<string> order)
    {
        order = [];
        var parts = new List<string>();
        foreach (var (key, fn) in totals)
        {
            var f = fn.ToLowerInvariant();
            if (f is not ("count" or "sum" or "avg" or "min" or "max")) continue;
            var expr = Expr(key, out var kind);
            string part;
            if (f == "count") part = kind == Kind.Array ? $"count(*) FILTER (WHERE {expr} IS NOT NULL AND jsonb_array_length({expr}) > 0)" : $"count({expr})";
            else if (kind == Kind.Number) part = $"{f}({expr})";
            else continue;
            parts.Add($"({part})::numeric");
            order.Add(key);
        }
        return parts.Count == 0 ? null : $"SELECT ARRAY[{string.Join(", ", parts)}] AS \"Value\" FROM lists.list_items i WHERE {Where}";
    }

    /// <summary>Opaque keyset cursor: the last row's sort value and id.</summary>
    public sealed record Cursor(string? Value, Guid Id)
    {
        public string Encode() => Convert.ToBase64String(JsonSerializer.SerializeToUtf8Bytes(this)).TrimEnd('=').Replace('+', '-').Replace('/', '_');

        public static Cursor? Decode(string? s)
        {
            if (string.IsNullOrWhiteSpace(s)) return null;
            try
            {
                var b64 = s.Replace('-', '+').Replace('_', '/');
                b64 = b64.PadRight(b64.Length + (4 - b64.Length % 4) % 4, '=');
                return JsonSerializer.Deserialize<Cursor>(Convert.FromBase64String(b64));
            }
            catch (Exception e) when (e is FormatException or JsonException) { throw new AppException("Con trỏ trang không hợp lệ."); }
        }
    }
}

/// <summary>A row of a view query.</summary>
public sealed class ListItemRow
{
    public Guid Id { get; set; }
    public int Number { get; set; }
    public string Values { get; set; } = "{}";
    public string ApprovalStatus { get; set; } = "approved";
    public Guid? CreatedBy { get; set; }
    public DateTime CreatedAt { get; set; }
    public Guid? UpdatedBy { get; set; }
    public DateTime? UpdatedAt { get; set; }
    public int VersionMajor { get; set; }
    public string? SortKey { get; set; }
}

public sealed class ListGroupRow
{
    public string? G1 { get; set; }
    public string? G2 { get; set; }
    public int Count { get; set; }
}
