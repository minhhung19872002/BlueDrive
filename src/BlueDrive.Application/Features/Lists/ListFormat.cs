using System.Text.Json;
using System.Text.Json.Nodes;
using BlueDrive.Application.Common;
using BlueDrive.Domain.Entities;
using BlueDrive.Domain.Enums;

namespace BlueDrive.Application.Features.Lists;

/// <summary>
/// The declarative formatter of columns and views (spec 6.4.3, BlueSite's own — no JSON-to-HTML like SharePoint's column formatting): colours are
/// named tokens the web maps to accessible theme colours, icons are names from a fixed set. Nothing a user types becomes CSS or markup.
/// Also checks cards, totals and the item form layout.
/// </summary>
public static class ListFormat
{
    /// <summary>The API's JSON shape (camelCase, enums as snake_case strings) for JSON read from form fields and stored filters.</summary>
    public static readonly JsonSerializerOptions Web = new(JsonSerializerDefaults.Web) { Converters = { new System.Text.Json.Serialization.JsonStringEnumConverter(JsonNamingPolicy.SnakeCaseLower) } };

    public static readonly IReadOnlySet<string> Colors = new HashSet<string>
    {
        "red", "orange", "yellow", "green", "teal", "blue", "purple", "pink", "gray",
        "red-soft", "orange-soft", "yellow-soft", "green-soft", "teal-soft", "blue-soft", "purple-soft", "pink-soft", "gray-soft",
    };

    public static readonly IReadOnlySet<string> Icons = new HashSet<string>
    {
        "check", "close", "warning", "info", "star", "flag", "clock", "fire", "lock", "user", "arrow-up", "arrow-down", "minus", "question",
    };

    private const int MaxBytes = 16_384;

    private static JsonObject Object(JsonElement e, string what)
    {
        var raw = e.GetRawText();
        if (raw.Length > MaxBytes) throw new AppException($"{what} quá lớn.");
        return JsonNode.Parse(raw) as JsonObject ?? throw new AppException($"{what} không hợp lệ.");
    }

    private static string Color(JsonNode? n)
    {
        var s = n?.GetValueKind() == JsonValueKind.String ? n.GetValue<string>() : null;
        return s is not null && Colors.Contains(s) ? s : throw new AppException($"Màu \"{s}\" không có trong bảng màu.");
    }

    /// <summary>{ choiceColors: { choice: color }, choiceIcons: { choice: icon }, dataBar: { max, color }, overdue: color }.</summary>
    public static string CheckColumn(JsonElement e)
    {
        var o = Object(e, "Định dạng cột");
        var r = new JsonObject();
        if (o["choiceColors"] is JsonObject colors)
        {
            var m = new JsonObject();
            foreach (var (k, v) in colors.Take(500)) m[k[..Math.Min(k.Length, 255)]] = Color(v);
            r["choiceColors"] = m;
        }
        if (o["choiceIcons"] is JsonObject icons)
        {
            var m = new JsonObject();
            foreach (var (k, v) in icons.Take(500))
            {
                var name = v?.GetValueKind() == JsonValueKind.String ? v.GetValue<string>() : "";
                if (!Icons.Contains(name)) throw new AppException($"Biểu tượng \"{name}\" không có.");
                m[k[..Math.Min(k.Length, 255)]] = name;
            }
            r["choiceIcons"] = m;
        }
        if (o["dataBar"] is JsonObject bar)
        {
            var max = bar["max"]?.GetValueKind() == JsonValueKind.Number ? bar["max"]!.GetValue<decimal>() : 100;
            if (max <= 0) throw new AppException("Giá trị lớn nhất của thanh dữ liệu phải lớn hơn 0.");
            r["dataBar"] = new JsonObject { ["max"] = max, ["color"] = Color(bar["color"] ?? "blue") };
        }
        if (o["overdue"] is { } overdue) r["overdue"] = Color(overdue);
        return r.ToJsonString();
    }

    /// <summary>{ "en": "...", "vi": "..." } — titles of a column in other languages.</summary>
    public static string CheckTranslations(JsonElement e)
    {
        var o = Object(e, "Bản dịch");
        var r = new JsonObject();
        foreach (var (lang, v) in o.Take(20))
            if (lang.Length is >= 2 and <= 10 && v?.GetValueKind() == JsonValueKind.String && v.GetValue<string>().Trim() is { Length: > 0 and <= 255 } t) r[lang] = t;
        return r.ToJsonString();
    }

    /// <summary>{ image: key, fields: [keys] } of gallery and board cards.</summary>
    public static string CheckCard(JsonElement e, IEnumerable<string> keys)
    {
        var known = keys.ToHashSet();
        var o = Object(e, "Thẻ");
        var r = new JsonObject();
        if (o["image"]?.GetValueKind() == JsonValueKind.String && o["image"]!.GetValue<string>() is var img && known.Contains(img)) r["image"] = img;
        if (o["fields"] is JsonArray fields)
            r["fields"] = new JsonArray(fields.Select(f => f?.GetValueKind() == JsonValueKind.String ? f.GetValue<string>() : null)
                .Where(f => f is not null && (known.Contains(f) || ListValues.IsSystem(f))).Distinct().Take(8).Select(f => (JsonNode)JsonValue.Create(f)!).ToArray());
        return r.ToJsonString();
    }

    public static string CheckTotals(JsonElement e, Func<string, bool> known)
    {
        var o = Object(e, "Tổng");
        var r = new JsonObject();
        foreach (var (k, v) in o.Take(50))
        {
            var fn = v?.GetValueKind() == JsonValueKind.String ? v.GetValue<string>().ToLowerInvariant() : "";
            if (!known(k) || fn is not ("count" or "sum" or "avg" or "min" or "max")) throw new AppException($"Tổng của cột \"{k}\" không hợp lệ.");
            r[k] = fn;
        }
        return r.ToJsonString();
    }

    /// <summary>{ rows: [ { column, op, value, color } ] } — the first matching rule colours a row (at most 20 rules).</summary>
    public static string CheckView(JsonElement e, Func<string, bool> known)
    {
        var o = Object(e, "Định dạng dạng xem");
        var rows = new JsonArray();
        if (o["rows"] is JsonArray rules)
            foreach (var rule in rules.Take(20).OfType<JsonObject>())
            {
                var column = rule["column"]?.GetValueKind() == JsonValueKind.String ? rule["column"]!.GetValue<string>() : "";
                var op = rule["op"]?.GetValueKind() == JsonValueKind.String ? rule["op"]!.GetValue<string>() : "";
                if (!known(column) || op is not ("eq" or "ne" or "gt" or "lt" or "ge" or "le" or "empty" or "notempty" or "contains" or "overdue"))
                    throw new AppException("Quy tắc định dạng dòng không hợp lệ.");
                rows.Add(new JsonObject { ["column"] = column, ["op"] = op, ["value"] = rule["value"]?.DeepClone(), ["color"] = Color(rule["color"]) });
            }
        return new JsonObject { ["rows"] = rows }.ToJsonString();
    }

    /// <summary>
    /// The item form (spec 6.4.5): { sections: [{ title, columns: [keys] }], conditions: { key: formula }, header, footer }. A required column has
    /// no show/hide formula (a hidden required field could never be filled); each column appears once.
    /// </summary>
    public static string CheckForm(JsonElement e, IReadOnlyList<LibraryColumn> columns)
    {
        var o = Object(e, "Biểu mẫu");
        var byKey = columns.ToDictionary(c => c.Key);
        var used = new HashSet<string>();
        var sections = new JsonArray();
        if (o["sections"] is JsonArray input)
            foreach (var s in input.Take(30).OfType<JsonObject>())
            {
                var keys = new JsonArray();
                if (s["columns"] is JsonArray cols)
                    foreach (var k in cols.Select(c => c?.GetValueKind() == JsonValueKind.String ? c.GetValue<string>() : null))
                        if (k is not null && byKey.ContainsKey(k) && used.Add(k)) keys.Add(k);
                var title = s["title"]?.GetValueKind() == JsonValueKind.String ? s["title"]!.GetValue<string>().Trim() : "";
                sections.Add(new JsonObject { ["title"] = title.Length > 255 ? title[..255] : title, ["columns"] = keys });
            }
        var conditions = new JsonObject();
        if (o["conditions"] is JsonObject conds)
            foreach (var (k, f) in conds)
            {
                if (!byKey.TryGetValue(k, out var c) || f?.GetValueKind() != JsonValueKind.String || string.IsNullOrWhiteSpace(f.GetValue<string>())) continue;
                if (c.Required) throw new AppException($"Cột bắt buộc \"{c.Name}\" không ẩn theo điều kiện được.");
                ListValues.CheckFormula(f.GetValue<string>(), columns, calculated: false);
                conditions[k] = f.GetValue<string>().Trim();
            }
        string? Text(string name) => o[name]?.GetValueKind() == JsonValueKind.String && o[name]!.GetValue<string>().Trim() is { Length: > 0 } t ? (t.Length > 2000 ? t[..2000] : t) : null;
        var r = new JsonObject { ["sections"] = sections, ["conditions"] = conditions };
        if (Text("header") is { } header) r["header"] = header;
        if (Text("footer") is { } footer) r["footer"] = footer;
        return r.ToJsonString();
    }
}
