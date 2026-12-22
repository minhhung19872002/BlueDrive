using System.Text.Json;
using System.Text.Json.Nodes;
using BlueDrive.Application.Abstractions;
using BlueDrive.Application.Common;
using BlueDrive.Domain.Enums;
using static BlueDrive.Application.Features.Pages.JsonSchemaLite;

namespace BlueDrive.Application.Features.Pages;

/// <summary>
/// A page's canonical JSON (spec 2.2): <c>{ schemaVersion, titleArea, sections: [{ id, layout, vertical, background, collapsible, audiences,
/// columns: [{ webParts: [{ id, type, props, audiences, grid }] }] }] }</c>. Checked and cleaned on the server before saving; upgraded to the current
/// schema version when an older page is read; trimmed to the viewer's audiences.
/// </summary>
public static class PageContent
{
    public const int CurrentVersion = 1;
    public const int MaxSections = 100, MaxWebParts = 300;

    /// <summary>Columns per section layout (S-203).</summary>
    public static readonly IReadOnlyDictionary<string, int> SectionLayouts = new Dictionary<string, int>
    {
        ["one"] = 1, ["two"] = 2, ["three"] = 3, ["oneThirdLeft"] = 2, ["oneThirdRight"] = 2, ["fullWidth"] = 1, [FlexibleSection.Layout] = 1,
    };

    /// <summary>Web parts a full-width section accepts (wide media and simple blocks).</summary>
    public static readonly string[] FullWidthTypes = ["hero", "image", "imageGallery", "banner", "embed", "spacer", "divider", "text", "callToAction"];

    private static readonly JsonObject TitleAreaSchema = Obj(
        ("style", Str(20, "image", "plain", "colorBlock", "overlap"), true), ("imageFileId", Id(), false), ("focalX", Int(0, 100), false), ("focalY", Int(0, 100), false),
        ("alignment", Str(10, "left", "center"), false), ("showAuthor", Bool(), false), ("authorUserId", Id(), false), ("authorName", Str(255), false),
        ("showPublishedDate", Bool(), false), ("topicHeader", Str(40), false), ("showTopicHeader", Bool(), false), ("hidden", Bool(), false));

    private static readonly JsonObject BackgroundSchema = Obj(("kind", Str(10, "none", "neutral", "soft", "strong", "image"), true), ("imageFileId", Id(), false),
        ("overlay", Int(0, 100), false));

    private static readonly JsonObject CollapsibleSchema = Obj(("enabled", Bool(), true), ("title", Str(255), false), ("expanded", Bool(), false), ("showDivider", Bool(), false));

    /// <summary>A new page's content by layout (S-201): an article has a title area and a text section, an app page one full web part.</summary>
    public static JsonObject Default(PageLayout layout, string title) => layout switch
    {
        PageLayout.Blank => New(null, []),
        PageLayout.App => New(null, [Section("one", [[]])]),
        PageLayout.Home => New(null, [Section("one", [[WebPart("text", new JsonObject { ["html"] = "" })]])]),
        _ => New(new JsonObject { ["style"] = "image", ["alignment"] = "left", ["showAuthor"] = true, ["showPublishedDate"] = true },
            [Section("one", [[WebPart("text", new JsonObject { ["html"] = "" })]])]),
    };

    public static JsonObject New(JsonObject? titleArea, IEnumerable<JsonObject> sections)
    {
        var o = new JsonObject { ["schemaVersion"] = CurrentVersion, ["sections"] = new JsonArray(sections.Select(s => (JsonNode)s).ToArray()) };
        if (titleArea is not null) o["titleArea"] = titleArea;
        return o;
    }

    public static JsonObject Section(string layout, IEnumerable<IEnumerable<JsonObject>> columns, bool vertical = false) => new()
    {
        ["id"] = Guid.NewGuid().ToString("N")[..12], ["layout"] = layout, ["vertical"] = vertical,
        ["background"] = new JsonObject { ["kind"] = "none" },
        ["columns"] = new JsonArray(columns.Select(c => (JsonNode)new JsonObject { ["webParts"] = new JsonArray(c.Select(w => (JsonNode)w).ToArray()) }).ToArray()),
    };

    public static JsonObject WebPart(string type, JsonObject props) => new() { ["id"] = Guid.NewGuid().ToString("N")[..12], ["type"] = type, ["props"] = props };

    public static JsonObject Parse(string? json)
    {
        if (string.IsNullOrWhiteSpace(json)) return New(null, []);
        try { return Upgrade(JsonNode.Parse(json) as JsonObject ?? throw new AppException("Nội dung trang không hợp lệ.")); }
        catch (JsonException) { throw new AppException("Nội dung trang không phải JSON hợp lệ."); }
    }

    /// <summary>
    /// Brings older content to the current schema (spec 2.2: every schema change ships with its converter and a test). Version 0 (no
    /// "schemaVersion"): columns were plain arrays of web parts.
    /// </summary>
    public static JsonObject Upgrade(JsonObject content)
    {
        var version = content["schemaVersion"] is JsonValue sv && int.TryParse(sv.ToJsonString(), out var parsed) ? parsed : 0;
        if (version > CurrentVersion) throw new AppException("Trang được lưu bằng phiên bản BlueSite mới hơn.");
        if (version == 0)
        {
            foreach (var section in content["sections"]?.AsArray().OfType<JsonObject>() ?? [])
            {
                var cols = section["columns"]?.AsArray();
                if (cols is null) continue;
                var upgraded = new JsonArray();
                foreach (var col in cols.ToList())
                    upgraded.Add(col is JsonArray parts ? new JsonObject { ["webParts"] = parts.DeepClone() } : col!.DeepClone());
                section["columns"] = upgraded;
            }
            content["schemaVersion"] = 1;
        }
        return content;
    }

    /// <summary>Checks the whole content and cleans every web part (HTML, links, embeds); throws with the first problems found.</summary>
    public static JsonObject Validate(JsonObject content, IContentSanitizer sanitizer, WebPartContext ctx)
    {
        content = Upgrade((JsonObject)content.DeepClone());
        var errors = new List<string>();
        foreach (var key in content.Select(k => k.Key).ToList())
            if (key is not ("schemaVersion" or "titleArea" or "sections")) errors.Add($"$.{key}: thuộc tính không được hỗ trợ");
        if (content["titleArea"] is JsonObject ta)
        {
            errors.AddRange(JsonSchemaLite.Validate(TitleAreaSchema, ta, "$.titleArea"));
            foreach (var k in new[] { "authorName", "topicHeader" })
                if (ta[k] is JsonValue) ta[k] = sanitizer.Text(ta[k]!.GetValue<string>(), k == "topicHeader" ? 40 : 255);
        }
        var sections = content["sections"] as JsonArray ?? throw new AppException("Trang thiếu danh sách phần (sections).");
        if (sections.Count > MaxSections) errors.Add($"Trang có tối đa {MaxSections} phần.");
        var parts = 0;
        var verticals = 0;
        var ids = new HashSet<string>();
        for (var i = 0; i < sections.Count; i++)
        {
            var path = $"$.sections[{i}]";
            if (sections[i] is not JsonObject sec) { errors.Add($"{path}: phải là đối tượng"); continue; }
            var layout = sec["layout"]?.GetValue<string>() ?? "";
            if (!SectionLayouts.TryGetValue(layout, out var colCount)) { errors.Add($"{path}.layout: bố cục \"{layout}\" không hợp lệ"); continue; }
            if (sec["id"]?.GetValue<string>() is not { Length: > 0 and <= 40 } sid || !ids.Add(sid)) sec["id"] = Guid.NewGuid().ToString("N")[..12];
            var vertical = sec["vertical"]?.GetValue<bool>() ?? false;
            if (vertical && (++verticals > 1 || layout != "one")) errors.Add($"{path}: trang có tối đa một phần dọc, một cột");
            if (sec["background"] is JsonObject bg) errors.AddRange(JsonSchemaLite.Validate(BackgroundSchema, bg, $"{path}.background"));
            if (sec["collapsible"] is JsonObject col)
            {
                errors.AddRange(JsonSchemaLite.Validate(CollapsibleSchema, col, $"{path}.collapsible"));
                if (col["title"] is JsonValue) col["title"] = sanitizer.Text(col["title"]!.GetValue<string>(), 255);
            }
            CheckAudiences(sec, path, errors);
            var columns = sec["columns"] as JsonArray;
            if (columns is null || columns.Count != colCount) { errors.Add($"{path}.columns: bố cục \"{layout}\" cần {colCount} cột"); continue; }
            for (var c = 0; c < columns.Count; c++)
            {
                var webParts = (columns[c] as JsonObject)?["webParts"] as JsonArray;
                if (webParts is null) { errors.Add($"{path}.columns[{c}].webParts: thiếu"); continue; }
                for (var w = 0; w < webParts.Count; w++)
                {
                    var wpath = $"{path}.columns[{c}].webParts[{w}]";
                    if (++parts > MaxWebParts) { errors.Add($"Trang có tối đa {MaxWebParts} khối."); break; }
                    if (webParts[w] is not JsonObject wp) { errors.Add($"{wpath}: phải là đối tượng"); continue; }
                    var type = WebPartRegistry.Find(wp["type"]?.GetValue<string>() ?? "");
                    if (type is null) { errors.Add($"{wpath}.type: khối \"{wp["type"]}\" không tồn tại"); continue; }
                    if (layout == "fullWidth" && !FullWidthTypes.Contains(type.Key)) errors.Add($"{wpath}: khối \"{type.Key}\" không đặt được trong phần toàn chiều rộng");
                    if (wp["id"]?.GetValue<string>() is not { Length: > 0 and <= 40 } wid || !ids.Add(wid)) wp["id"] = Guid.NewGuid().ToString("N")[..12];
                    CheckAudiences(wp, wpath, errors);
                    if (layout != FlexibleSection.Layout) wp.Remove("grid");
                    else if (wp["grid"] is { } grid) errors.AddRange(JsonSchemaLite.Validate(FlexibleSection.GridSchema, grid, $"{wpath}.grid"));
                    var props = wp["props"] as JsonObject ?? new JsonObject();
                    wp["props"] = props;
                    var found = JsonSchemaLite.Validate(type.Schema, props, $"{wpath}.props");
                    if (found.Count > 0) { errors.AddRange(found); continue; }
                    try { type.Clean?.Invoke(props, sanitizer, ctx); }
                    catch (AppException ex) { errors.Add($"{wpath}: {ex.Message}"); }
                }
                if (layout == FlexibleSection.Layout && errors.Count == 0) FlexibleSection.Arrange(webParts);
            }
        }
        if (errors.Count > 0) throw new AppException("Nội dung trang không hợp lệ: " + string.Join("; ", errors.Take(10)));
        return content;
    }

    private static void CheckAudiences(JsonObject node, string path, List<string> errors)
    {
        if (node["audiences"] is null) return;
        if (node["audiences"] is not JsonArray a || a.Count > 50 || a.Any(x => x is not JsonValue v || !Guid.TryParse(v.GetValue<string>(), out _)))
            errors.Add($"{path}.audiences: phải là danh sách mã đối tượng (tối đa 50)");
    }

    /// <summary>The content a viewer sees (spec 6.2.9, lesson 14.2): sections and web parts for audiences they are not in are removed on the server.</summary>
    public static JsonObject ForViewer(JsonObject content, IReadOnlyCollection<Guid> principals)
    {
        var copy = (JsonObject)content.DeepClone();
        bool Visible(JsonObject n) => n["audiences"] is not JsonArray a || a.Count == 0 || a.Any(x => Guid.TryParse(x?.GetValue<string>(), out var g) && principals.Contains(g));
        var sections = copy["sections"] as JsonArray ?? [];
        foreach (var sec in sections.OfType<JsonObject>().Where(s => !Visible(s)).ToList()) sections.Remove(sec);
        foreach (var sec in sections.OfType<JsonObject>())
            foreach (var col in (sec["columns"] as JsonArray ?? []).OfType<JsonObject>())
            {
                var parts = col["webParts"] as JsonArray ?? [];
                foreach (var wp in parts.OfType<JsonObject>().Where(w => !Visible(w)).ToList()) parts.Remove(wp);
            }
        return copy;
    }

    /// <summary>Every file the content shows (title area, section backgrounds, web parts' file properties).</summary>
    public static HashSet<Guid> FileIds(JsonObject content)
    {
        var ids = new HashSet<Guid>();
        void Add(JsonNode? n)
        {
            if (n is JsonValue v && Guid.TryParse(v.GetValue<string>(), out var g)) ids.Add(g);
        }
        Add(content["titleArea"]?["imageFileId"]);
        foreach (var sec in (content["sections"] as JsonArray ?? []).OfType<JsonObject>())
        {
            Add(sec["background"]?["imageFileId"]);
            foreach (var col in (sec["columns"] as JsonArray ?? []).OfType<JsonObject>())
                foreach (var wp in (col["webParts"] as JsonArray ?? []).OfType<JsonObject>())
                {
                    var type = WebPartRegistry.Find(wp["type"]?.GetValue<string>() ?? "");
                    if (type is null || wp["props"] is not JsonObject props) continue;
                    foreach (var prop in type.FileProps)
                    {
                        if (prop.Split("[].") is [var list, var field])
                            foreach (var item in (props[list] as JsonArray ?? []).OfType<JsonObject>()) Add(item[field]);
                        else Add(props[prop]);
                    }
                }
        }
        return ids;
    }

    /// <summary>All text of the page (title, text and markdown web parts, captions) for search and for comparing versions.</summary>
    public static IEnumerable<(string WebPartId, string Type, string Text)> Texts(JsonObject content, IContentSanitizer sanitizer)
    {
        foreach (var sec in (content["sections"] as JsonArray ?? []).OfType<JsonObject>())
            foreach (var col in (sec["columns"] as JsonArray ?? []).OfType<JsonObject>())
                foreach (var wp in (col["webParts"] as JsonArray ?? []).OfType<JsonObject>())
                {
                    var type = wp["type"]?.GetValue<string>() ?? "";
                    var props = wp["props"] as JsonObject;
                    var text = type switch
                    {
                        "text" or "markdown" => sanitizer.Text(props?["html"]?.GetValue<string>(), 1_000_000),
                        "code" => props?["code"]?.GetValue<string>() ?? "",
                        _ => string.Join(" ", props?.Where(kv => kv.Value is JsonValue v && v.GetValueKind() == JsonValueKind.String && kv.Key is "title" or "caption" or "text" or "subtitle" or "alt" or "label")
                            .Select(kv => kv.Value!.GetValue<string>()) ?? []),
                    };
                    yield return (wp["id"]?.GetValue<string>() ?? "", type, text);
                }
    }
}
