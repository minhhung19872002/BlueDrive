using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using BlueDrive.Application.Common;
using BlueDrive.Application.Features.Libraries;
using BlueDrive.Application.Features.Lists.Formulas;
using BlueDrive.Domain.Entities;
using BlueDrive.Domain.Enums;

namespace BlueDrive.Application.Features.Lists;

/// <summary>
/// Values of list items: the shared column check (<see cref="ColumnValues.Normalize"/>), calculated columns (in dependency order), column
/// and item validation formulas, defaults ([Today], [Me]). Dates are stored in UTC; formulas see them in the site's time zone.
/// </summary>
public static partial class ListValues
{
    /// <summary>Keys of the item's own fields, usable in views and formulas (Created, Modified…) but not stored in values.</summary>
    public static readonly IReadOnlyDictionary<string, string> SystemFields = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
    {
        ["id"] = "ID", ["createdAt"] = "Created", ["createdBy"] = "Author", ["updatedAt"] = "Modified", ["updatedBy"] = "Editor", ["approval"] = "Approval",
    };

    [GeneratedRegex("^[a-z0-9_]{1,64}$")]
    public static partial Regex SafeKey();

    public static bool IsSystem(string key) => SystemFields.ContainsKey(key);

    public sealed record Clock(DateTime UtcNow, TimeZoneInfo Zone)
    {
        public DateTime Local(DateTime utc) => TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(utc, DateTimeKind.Utc), Zone);
        public DateTime Utc(DateTime local) => TimeZoneInfo.ConvertTimeToUtc(DateTime.SpecifyKind(local, DateTimeKind.Unspecified), Zone);
        public DateTime LocalNow => Local(UtcNow);

        public static TimeZoneInfo ZoneOf(string? id)
        {
            if (string.IsNullOrWhiteSpace(id)) return TimeZoneInfo.Utc;
            try { return TimeZoneInfo.FindSystemTimeZoneById(id); }
            catch (Exception e) when (e is TimeZoneNotFoundException or InvalidTimeZoneException) { return TimeZoneInfo.Utc; }
        }
    }

    /// <summary>A stored value as the formula engine sees it.</summary>
    public static FormulaValue ToFormula(LibraryColumn c, JsonNode? v, Clock clock)
    {
        if (v is null) return FormulaValue.Blank;
        var type = c.Type == ColumnType.Calculated ? c.ResultType ?? ColumnType.Text : c.Type;
        try
        {
            switch (v)
            {
                case JsonArray a:
                    return FormulaValue.Of(string.Join(", ", a.Select(x => x?.ToString())));
                case JsonValue jv when jv.GetValueKind() == JsonValueKind.True || jv.GetValueKind() == JsonValueKind.False:
                    return FormulaValue.Of(jv.GetValue<bool>());
                case JsonValue jv when jv.GetValueKind() == JsonValueKind.Number:
                    return FormulaValue.Of(decimal.Parse(jv.ToJsonString(), NumberStyles.Float, CultureInfo.InvariantCulture));
                case JsonValue jv when jv.GetValueKind() == JsonValueKind.String:
                {
                    var s = jv.GetValue<string>();
                    if (type == ColumnType.DateTime && DateTime.TryParse(s, CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out var d))
                        return FormulaValue.Of(clock.Local(d));
                    if (s.StartsWith('#') && s.EndsWith('!') || s == "#NAME?") return FormulaValue.Error(s);
                    return FormulaValue.Of(s);
                }
            }
        }
        catch (FormatException) { }
        return FormulaValue.Blank;
    }

    /// <summary>A formula result stored in a calculated column of <paramref name="resultType"/> (errors are kept as their code, like SharePoint shows them).</summary>
    public static JsonNode? FromFormula(FormulaValue v, ColumnType resultType, Clock clock)
    {
        if (v.IsError) return JsonValue.Create(v.Text);
        switch (resultType)
        {
            case ColumnType.Number or ColumnType.Currency:
                return FormulaEvaluator.TryNumber(v, out var n) ? JsonValue.Create(Math.Round(n, 10)) : v.Type == FormulaType.Text && v.Text == "" ? null : JsonValue.Create("#VALUE!");
            case ColumnType.Boolean:
                return v.Type == FormulaType.Blank ? null : JsonValue.Create(FormulaEvaluator.Truthy(v, out var err) && !err.IsError);
            case ColumnType.DateTime:
                if (v.Type == FormulaType.Date) return JsonValue.Create(clock.Utc(v.Date).ToString("O", CultureInfo.InvariantCulture));
                if (v.Type == FormulaType.Number) return JsonValue.Create(clock.Utc(FormulaEvaluator.FromSerial(v.Number)).ToString("O", CultureInfo.InvariantCulture));
                return v.Type is FormulaType.Blank || (v.Type == FormulaType.Text && v.Text == "") ? null : JsonValue.Create("#VALUE!");
            default:
                var text = FormulaEvaluator.AsText(v);
                if (v.Type == FormulaType.Date) text = v.Date.ToString(v.Date.TimeOfDay == TimeSpan.Zero ? "yyyy-MM-dd" : "yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture);
                return text.Length == 0 ? null : JsonValue.Create(text.Length > 2000 ? text[..2000] : text);
        }
    }

    /// <summary>What a formula on this item sees: every column by key and by display name, and the item's own fields.</summary>
    public static Dictionary<string, FormulaValue> FormulaColumns(IReadOnlyList<LibraryColumn> columns, JsonObject values, ItemFields item, Clock clock)
    {
        var map = new Dictionary<string, FormulaValue>(StringComparer.OrdinalIgnoreCase);
        foreach (var c in columns)
        {
            var fv = ToFormula(c, values[c.Key], clock);
            map[c.Key] = fv;
            map.TryAdd(c.Name, fv);
        }
        map.TryAdd("ID", FormulaValue.Of(item.Number));
        map.TryAdd("Created", FormulaValue.Of(clock.Local(item.CreatedAt)));
        map.TryAdd("Modified", FormulaValue.Of(clock.Local(item.ModifiedAt)));
        map.TryAdd("Author", FormulaValue.Of(item.AuthorName ?? ""));
        map.TryAdd("Editor", FormulaValue.Of(item.EditorName ?? ""));
        return map;
    }

    /// <summary>The item's own fields a formula can use.</summary>
    public sealed record ItemFields(decimal Number, DateTime CreatedAt, DateTime ModifiedAt, string? AuthorName, string? EditorName);

    /// <summary>Calculated columns in an order where each comes after the calculated columns it uses; a cycle is refused.</summary>
    public static IReadOnlyList<(LibraryColumn Column, FormulaNode Formula)> CalculationOrder(IReadOnlyList<LibraryColumn> columns)
    {
        var calc = columns.Where(c => c.Type == ColumnType.Calculated && !string.IsNullOrWhiteSpace(c.Formula)).ToList();
        var parsed = calc.ToDictionary(c => c.Key, c => FormulaParser.Parse(c.Formula));
        var byName = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var c in calc) { byName[c.Key] = c.Key; byName.TryAdd(c.Name, c.Key); }
        var order = new List<(LibraryColumn, FormulaNode)>();
        var state = new Dictionary<string, int>(); // 1 visiting, 2 done
        void Visit(LibraryColumn c)
        {
            if (state.TryGetValue(c.Key, out var s))
            {
                if (s == 1) throw new AppException($"Cột tính toán \"{c.Name}\" dùng vòng lại chính nó.");
                return;
            }
            state[c.Key] = 1;
            foreach (var r in FormulaParser.Columns(parsed[c.Key]))
                if (byName.TryGetValue(r, out var dep) && dep != c.Key) Visit(calc.First(x => x.Key == dep));
                else if (byName.TryGetValue(r, out var self) && self == c.Key) throw new AppException($"Cột tính toán \"{c.Name}\" không dùng được chính nó.");
            state[c.Key] = 2;
            order.Add((c, parsed[c.Key]));
        }
        foreach (var c in calc) Visit(c);
        return order;
    }

    /// <summary>Recomputes every calculated column of an item (in place).</summary>
    public static void Calculate(IReadOnlyList<LibraryColumn> columns, JsonObject values, ItemFields item, Clock clock)
    {
        var order = CalculationOrder(columns);
        if (order.Count == 0) return;
        var map = FormulaColumns(columns, values, item, clock);
        foreach (var (c, formula) in order)
        {
            FormulaValue result;
            try { result = FormulaEvaluator.Evaluate(formula, new FormulaContext { Columns = map, Now = clock.LocalNow, AllowVolatile = false }); }
            catch (FormulaException) { result = FormulaValue.Error("#NAME?"); }
            var stored = FromFormula(result, c.ResultType ?? ColumnType.Text, clock);
            if (stored is null) values.Remove(c.Key);
            else values[c.Key] = stored;
            map[c.Key] = ToFormula(c, stored, clock);
            map[c.Name] = map[c.Key];
        }
    }

    /// <summary>Checks a formula when a column or the list is saved: it parses, uses only existing columns, and (calculated) no [Today]/[Me].</summary>
    public static void CheckFormula(string formula, IReadOnlyList<LibraryColumn> columns, bool calculated, string? ownKey = null)
    {
        FormulaNode node;
        try { node = FormulaParser.Parse(formula); }
        catch (FormulaException e) { throw new AppException($"Công thức không hợp lệ: {e.Message}"); }
        var known = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "ID", "Created", "Modified", "Author", "Editor" };
        if (!calculated) { known.Add("Today"); known.Add("Me"); }
        foreach (var c in columns) { known.Add(c.Key); known.Add(c.Name); }
        foreach (var r in FormulaParser.Columns(node))
        {
            if (!known.Contains(r)) throw new AppException($"Công thức dùng cột \"{r}\" không có trong danh sách.");
            if (ownKey is not null && calculated && (r.Equals(ownKey, StringComparison.OrdinalIgnoreCase))) throw new AppException("Cột tính toán không dùng được chính nó.");
        }
        if (calculated && FormulaUsesVolatile(node)) throw new AppException("Cột tính toán không dùng được TODAY(), NOW(), [Today] hay [Me] (giá trị chỉ tính khi lưu mục).");
        // Evaluate once on blanks so arity errors surface now, not on the first save.
        try
        {
            var blanks = columns.SelectMany(c => new[] { c.Key, c.Name }).Distinct(StringComparer.OrdinalIgnoreCase)
                .ToDictionary(k => k, _ => FormulaValue.Blank, StringComparer.OrdinalIgnoreCase);
            foreach (var k in known) blanks.TryAdd(k, FormulaValue.Blank);
            FormulaEvaluator.Evaluate(node, new FormulaContext { Columns = blanks, Now = DateTime.UtcNow, AllowVolatile = !calculated });
        }
        catch (FormulaException e) { throw new AppException($"Công thức không hợp lệ: {e.Message}"); }
    }

    private static bool FormulaUsesVolatile(FormulaNode n) => n switch
    {
        CallNode c => c.Function is "TODAY" or "NOW" || c.Args.Any(FormulaUsesVolatile),
        ColumnNode c => c.Name.Equals("Today", StringComparison.OrdinalIgnoreCase) || c.Name.Equals("Me", StringComparison.OrdinalIgnoreCase),
        UnaryNode u => FormulaUsesVolatile(u.Operand),
        BinaryNode b => FormulaUsesVolatile(b.Left) || FormulaUsesVolatile(b.Right),
        _ => false,
    };

    /// <summary>Evaluates a validation formula: true passes; false, an error or a non-boolean fails.</summary>
    public static bool Passes(string formula, IReadOnlyDictionary<string, FormulaValue> columns, Clock clock, string? me)
    {
        try
        {
            var v = FormulaEvaluator.Evaluate(FormulaParser.Parse(formula), new FormulaContext { Columns = columns, Now = clock.LocalNow, Me = me });
            return !v.IsError && FormulaEvaluator.Truthy(v, out var err) && !err.IsError;
        }
        catch (FormulaException) { return false; }
    }

    /// <summary>A column's default for a new item: its JSON value, or [Today] (date) / [Me] (person).</summary>
    public static JsonElement? DefaultOf(LibraryColumn c, Clock clock, Guid me)
    {
        if (string.IsNullOrWhiteSpace(c.DefaultValue) || c.DefaultValue == "null") return null;
        using var doc = JsonDocument.Parse(c.DefaultValue);
        var v = doc.RootElement;
        if (v.ValueKind == JsonValueKind.String)
        {
            var s = v.GetString()!.Trim();
            if (c.Type == ColumnType.DateTime && s.Equals("[Today]", StringComparison.OrdinalIgnoreCase))
                return JsonSerializer.SerializeToElement(clock.Utc(clock.LocalNow.Date).ToString("O", CultureInfo.InvariantCulture));
            if (c.Type == ColumnType.Person && s.Equals("[Me]", StringComparison.OrdinalIgnoreCase))
                return c.Multi ? JsonSerializer.SerializeToElement(new[] { me.ToString() }) : JsonSerializer.SerializeToElement(me.ToString());
        }
        return v.Clone();
    }

    /// <summary>A default as typed in column settings: [Today] / [Me] are kept as such, anything else must be a valid value.</summary>
    public static string? CheckDefault(LibraryColumn c, JsonElement? value)
    {
        if (value is not { } d || d.ValueKind == JsonValueKind.Null) return null;
        if (d.ValueKind == JsonValueKind.String)
        {
            var s = d.GetString()!.Trim();
            if ((c.Type == ColumnType.DateTime && s.Equals("[Today]", StringComparison.OrdinalIgnoreCase)) || (c.Type == ColumnType.Person && s.Equals("[Me]", StringComparison.OrdinalIgnoreCase)))
                return JsonSerializer.Serialize(s);
        }
        if (c.Type == ColumnType.Calculated) throw new AppException("Cột tính toán không có giá trị mặc định.");
        return ColumnValues.Normalize(new LibraryColumn { Name = c.Name, Type = c.Type, Choices = c.Choices, Validation = c.Validation, Multi = c.Multi }, d).Json;
    }
}
