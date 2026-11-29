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
        new("list", 1, "data", Obj(("listId", Id(), true), ("viewId", Id(), false), ("title", Str(255), false), ("itemCount", Int(5, 100), false)),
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
