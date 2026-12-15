using System.Text.Json.Nodes;
using BlueDrive.Application.Abstractions;
using BlueDrive.Application.Common;
using static BlueDrive.Application.Features.Pages.JsonSchemaLite;

namespace BlueDrive.Application.Features.Pages;

/// <summary>Context of a save: the tenant's allowed embed hosts.</summary>
public sealed record WebPartContext(IReadOnlyCollection<string> EmbedHosts);

/// <summary>A web part type: its manifest (properties schema) and how its properties are cleaned before saving and before showing.</summary>
public sealed record WebPartType(string Key, int Version, string Group, JsonObject Schema, Action<JsonObject, IContentSanitizer, WebPartContext>? Clean = null)
{
    /// <summary>Property names holding file ids (images, videos, documents): readers get short-lived addresses for them.</summary>
    public IReadOnlyList<string> FileProps { get; init; } = [];
}

/// <summary>
/// The one server-side registry of web parts (spec 11): schema and cleaning per type. The browser has its registry
/// (<c>web/src/features/pages/webparts/registry.tsx</c>); <c>WebPartRegistryTests</c> checks both list the same keys.
/// </summary>
public static class WebPartRegistry
{
    private static readonly string[] Aligns = ["left", "center", "right"];
    private static readonly string[] Backgrounds = ["none", "neutral", "soft", "strong"];
    public static readonly string[] CodeLanguages =
        ["plaintext", "csharp", "javascript", "typescript", "python", "java", "sql", "json", "xml", "html", "css", "bash", "powershell", "go", "rust", "cpp", "yaml", "markdown"];

    private static void CleanText(JsonObject p, IContentSanitizer s, string key, int max) => p[key] = s.Text(p[key]?.GetValue<string>(), max);

    private static void CleanLink(JsonObject p, IContentSanitizer s, string key)
    {
        if (p[key] is null) return;
        var raw = p[key]!.GetValue<string>();
        if (raw.Length == 0) return;
        p[key] = s.Link(raw) ?? throw new AppException($"Liên kết \"{raw}\" không hợp lệ.");
    }

    private static JsonObject ImageItem() => Obj(("fileId", Id(), true), ("alt", Str(500), false), ("caption", Str(500), false), ("link", Str(2000), false));

    public static readonly IReadOnlyList<WebPartType> All =
    [
        // Text and layout
        new("text", 1, "text", Obj(("html", Str(200_000), true)), (p, s, _) => p["html"] = s.Html(p["html"]?.GetValue<string>())),
        new("markdown", 1, "text", Obj(("source", Str(100_000), true), ("html", Str(400_000), false)),
            (p, s, _) => p["html"] = s.Markdown(p["source"]?.GetValue<string>())),
        new("code", 1, "text", Obj(("code", Str(100_000), true), ("language", Str(20, CodeLanguages), true), ("wrap", Bool(), false), ("lineNumbers", Bool(), false))),
        new("divider", 1, "text", Obj(("width", Int(10, 100), false))),
        new("spacer", 1, "text", Obj(("height", Int(8, 400), true))),
        new("toc", 1, "text", Obj(("title", Str(100), false), ("levels", Int(1, 3), true)), (p, s, _) => CleanText(p, s, "title", 100)),
        new("banner", 1, "text", Obj(("title", Str(255), true), ("subtitle", Str(500), false), ("imageFileId", Id(), false), ("background", Str(10, Backgrounds), false),
                ("alignment", Str(10, Aligns), false), ("overlay", Int(0, 100), false)),
            (p, s, _) => { CleanText(p, s, "title", 255); CleanText(p, s, "subtitle", 500); }) { FileProps = ["imageFileId"] },
        new("button", 1, "text", Obj(("label", Str(80), true), ("url", Str(2000), true), ("alignment", Str(10, Aligns), false), ("style", Str(10, "primary", "default"), false)),
            (p, s, _) => { CleanText(p, s, "label", 80); CleanLink(p, s, "url"); }),
        new("callToAction", 1, "text", Obj(("text", Str(500), true), ("buttonLabel", Str(80), true), ("url", Str(2000), true), ("background", Str(10, Backgrounds), false),
                ("imageFileId", Id(), false), ("alignment", Str(10, Aligns), false)),
            (p, s, _) => { CleanText(p, s, "text", 500); CleanText(p, s, "buttonLabel", 80); CleanLink(p, s, "url"); }) { FileProps = ["imageFileId"] },
        // Images and media
        new("image", 1, "media", Obj(("fileId", Id(), true), ("alt", Str(500), false), ("caption", Str(500), false), ("link", Str(2000), false),
                ("aspect", Str(10, "original", "16:9", "4:3", "3:2", "1:1"), false), ("focalX", Int(0, 100), false), ("focalY", Int(0, 100), false)),
            (p, s, _) => { CleanText(p, s, "alt", 500); CleanText(p, s, "caption", 500); CleanLink(p, s, "link"); }) { FileProps = ["fileId"] },
        new("imageGallery", 1, "media", Obj(("layout", Str(10, "grid", "carousel", "tiles"), true), ("images", Arr(ImageItem(), 100), true)),
            (p, s, _) =>
            {
                foreach (var img in p["images"]!.AsArray().OfType<JsonObject>()) { CleanText(img, s, "alt", 500); CleanText(img, s, "caption", 500); CleanLink(img, s, "link"); }
            }) { FileProps = ["images[].fileId"] },
        new("hero", 1, "media", Obj(("layout", Str(10, "tiles", "layers"), true),
                ("items", Arr(Obj(("title", Str(100), true), ("description", Str(300), false), ("fileId", Id(), false), ("link", Str(2000), false), ("buttonLabel", Str(80), false)), 5, 1), true)),
            (p, s, _) =>
            {
                foreach (var it in p["items"]!.AsArray().OfType<JsonObject>())
                {
                    CleanText(it, s, "title", 100); CleanText(it, s, "description", 300); CleanText(it, s, "buttonLabel", 80); CleanLink(it, s, "link");
                }
            }) { FileProps = ["items[].fileId"] },
        new("video", 1, "media", Obj(("fileId", Id(), true), ("title", Str(255), false), ("showTitle", Bool(), false)), (p, s, _) => CleanText(p, s, "title", 255)) { FileProps = ["fileId"] },
        new("embed", 1, "media", Obj(("source", Str(4000), true), ("src", Str(4000), false), ("title", Str(200), true), ("height", Int(100, 2000), false)),
            (p, s, ctx) =>
            {
                CleanText(p, s, "title", 200);
                p["src"] = s.EmbedSource(p["source"]?.GetValue<string>(), ctx.EmbedHosts)
                           ?? throw new AppException("Chỉ nhúng được trang https thuộc các miền được phép (khối Nhúng chỉ nhận địa chỉ hoặc mã <iframe>, không nhận <script>).");
                // Nothing of a pasted embed code is kept but its address.
                p["source"] = p["src"]!.GetValue<string>();
            }),
        // Documents and data
        new("fileViewer", 1, "data", Obj(("fileId", Id(), true), ("height", Int(200, 2000), false))) { FileProps = ["fileId"] },
        new("documentLibrary", 1, "data", Obj(("libraryId", Id(), true), ("viewId", Id(), false), ("title", Str(255), false), ("itemCount", Int(5, 100), false)),
            (p, s, _) => CleanText(p, s, "title", 255)),
        // BlueSite Phase 3: a view of a list of the site (the list API trims by permissions; no access → the web part shows nothing).
        // Third-party web part (Phase 10): the package key and its flat properties; the package runs in a sandboxed iframe.
        new("custom", 1, "custom", Obj(("key", Str(200), true), ("title", Str(255), false), ("properties", new JsonObject { ["type"] = "object" }, false)),
            (p, s, _) =>
            {
                CleanText(p, s, "title", 255);
                if (p["properties"] is not JsonObject props) return;
                if (props.Count > 20) throw new AppException("Khối tuỳ chỉnh có tối đa 20 thuộc tính.");
                foreach (var (k, v) in props.ToList())
                {
                    if (k.Length > 40 || v is not JsonValue value) throw new AppException($"Thuộc tính \"{k}\" của khối tuỳ chỉnh không hợp lệ.");
                    if (value.TryGetValue<string>(out var text)) props[k] = s.Text(text, 2000);
                    else if (value.GetValueKind() is not (System.Text.Json.JsonValueKind.Number or System.Text.Json.JsonValueKind.True or System.Text.Json.JsonValueKind.False)) throw new AppException($"Thuộc tính \"{k}\" phải là chữ, số hoặc đúng/sai.");
                }
            }),
        new("list", 1, "data", Obj(("listId", Id(), true), ("viewId", Id(), false), ("title", Str(255), false), ("itemCount", Int(5, 100), false)),
            (p, s, _) => CleanText(p, s, "title", 255)),
        // Phase 4: news, events, links, people (spec 6.3, 6.5). Data comes from trimmed endpoints, never from the page content.
        new("news", 1, "news", Obj(("source", Str(10, "site", "sites", "all", "forMe", "hub"), true), ("siteIds", Arr(Id(), 50), false),
                ("layout", Str(12, "topStory", "list", "sideBySide", "carousel", "tiles", "filmstrip"), true), ("count", Int(1, 30), true), ("title", Str(255), false),
                ("authorId", Id(), false), ("showAddNews", Bool(), false), ("pinnedIds", Arr(Id(), 10), false), ("search", Str(200), false),
                ("withinDays", Int(1, 3650), false), ("propertyKey", Str(64), false), ("propertyValue", Str(255), false),
                ("propertyKey2", Str(64), false), ("propertyValue2", Str(255), false), ("propertyKey3", Str(64), false), ("propertyValue3", Str(255), false)),
            (p, s, _) =>
            {
                CleanText(p, s, "title", 255);
                CleanText(p, s, "search", 200);
                foreach (var n in new[] { "", "2", "3" }) { CleanText(p, s, "propertyKey" + n, 64); CleanText(p, s, "propertyValue" + n, 255); }
            }),
        new("highlightedContent", 1, "news", Obj(("scope", Str(10, "site", "all"), true), ("kinds", Arr(Str(10, "page", "news", "file", "video", "listItem"), 5, 1), true),
                ("layout", Str(10, "cards", "list", "carousel"), true), ("count", Int(1, 200), true), ("sort", Str(10, "modified", "created", "title", "views", "trending"), false),
                ("withinDays", Int(1, 3650), false), ("search", Str(200), false), ("title", Str(255), false)),
            (p, s, _) => { CleanText(p, s, "title", 255); CleanText(p, s, "search", 200); }),
        // source "hub": the events of the page's hub (the site's own hub, read when the page shows), no list chosen.
        new("events", 1, "news", Obj(("source", Str(10, "list", "hub"), false), ("listId", Id(), false), ("layout", Str(10, "cards", "compact"), true), ("count", Int(1, 30), true),
                ("title", Str(255), false)),
            (p, s, _) =>
            {
                CleanText(p, s, "title", 255);
                if (p["source"]?.GetValue<string>() != "hub" && p["listId"] is null) throw new AppException("Khối Sự kiện cần một danh sách Sự kiện.");
            }),
        new("quickLinks", 1, "news", Obj(("layout", Str(12, "compact", "filmstrip", "grid", "button", "list", "tiles"), true), ("title", Str(255), false),
                ("items", Arr(Obj(("title", Str(100), true), ("url", Str(2000), true), ("description", Str(300), false), ("icon", Str(30), false), ("fileId", Id(), false)), 50, 1), true)),
            (p, s, _) =>
            {
                CleanText(p, s, "title", 255);
                foreach (var it in p["items"]!.AsArray().OfType<JsonObject>()) { CleanText(it, s, "title", 100); CleanText(it, s, "description", 300); CleanLink(it, s, "url"); }
            }),
        new("link", 1, "news", Obj(("url", Str(2000), true), ("title", Str(255), false), ("description", Str(500), false)),
            (p, s, _) => { CleanLink(p, s, "url"); CleanText(p, s, "title", 255); CleanText(p, s, "description", 500); }),
        new("sites", 1, "news", Obj(("source", Str(10, "following", "frequent", "selected", "hub"), true), ("siteIds", Arr(Id(), 50), false), ("count", Int(1, 30), true),
                ("layout", Str(10, "cards", "compact"), true), ("title", Str(255), false)),
            (p, s, _) => CleanText(p, s, "title", 255)),
        new("siteActivity", 1, "news", Obj(("count", Int(1, 50), true), ("title", Str(255), false)), (p, s, _) => CleanText(p, s, "title", 255)),
        new("savedForLater", 1, "news", Obj(("count", Int(1, 30), true), ("title", Str(255), false)), (p, s, _) => CleanText(p, s, "title", 255)),
        new("countdown", 1, "news", Obj(("target", Str(40), true), ("title", Str(255), false), ("completedText", Str(255), false), ("url", Str(2000), false)),
            (p, s, _) => { CleanText(p, s, "title", 255); CleanText(p, s, "completedText", 255); CleanLink(p, s, "url"); }),
        new("worldClock", 1, "news", Obj(("zones", Arr(Obj(("zone", Str(64), true), ("label", Str(60), false)), 12, 1), true), ("title", Str(255), false)),
            (p, s, _) =>
            {
                CleanText(p, s, "title", 255);
                foreach (var it in p["zones"]!.AsArray().OfType<JsonObject>()) CleanText(it, s, "label", 60);
            }),
        new("people", 1, "people", Obj(("userIds", Arr(Id(), 50, 1), true), ("layout", Str(10, "compact", "descriptive"), true), ("title", Str(255), false)),
            (p, s, _) => CleanText(p, s, "title", 255)),
        new("orgChart", 1, "people", Obj(("userId", Id(), true), ("showReports", Bool(), false), ("title", Str(255), false)), (p, s, _) => CleanText(p, s, "title", 255)),
        // display "bar"/"pie": the counts per value as a chart (SharePoint's Quick chart over list data), the numbers stay below it.
        new("quickStats", 1, "data", Obj(("listId", Id(), true), ("groupBy", Str(64), false), ("label", Str(100), false), ("title", Str(255), false),
                ("display", Str(10, "numbers", "bar", "pie"), false)),
            (p, s, _) => { CleanText(p, s, "title", 255); CleanText(p, s, "label", 100); }),
        // SP-110: fields of the item picked in a List web part of the same list (the item is read through the trimmed list API).
        new("listProperties", 1, "data", Obj(("listId", Id(), true), ("columns", Arr(Str(64), 50), false), ("title", Str(255), false)),
            (p, s, _) => CleanText(p, s, "title", 255)),
        new("pageProperties", 1, "data", Obj(("columns", Arr(Str(64), 50), true), ("title", Str(255), false)), (p, s, _) => CleanText(p, s, "title", 255)),
        new("recentDocuments", 1, "data", Obj(("count", Int(1, 30), true), ("layout", Str(10, "compact", "filmstrip"), false), ("title", Str(255), false)),
            (p, s, _) => CleanText(p, s, "title", 255)),
    ];

    public static WebPartType? Find(string key) => All.FirstOrDefault(t => t.Key == key);

    /// <summary>The manifest list sent to the browser and the documentation (docs/bluesite-khoi-noi-dung.md).</summary>
    public static JsonArray Manifests() => new(All.Select(t => (JsonNode)new JsonObject
    {
        ["key"] = t.Key, ["version"] = t.Version, ["group"] = t.Group, ["schema"] = t.Schema.DeepClone(),
    }).ToArray());
}
