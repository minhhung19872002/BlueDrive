using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using BlueDrive.Application.Abstractions;
using BlueDrive.Application.Common;
using BlueDrive.Application.Features.Pages;
using BlueDrive.Domain.Entities;
using BlueDrive.Domain.Enums;
using Microsoft.EntityFrameworkCore;

namespace BlueDrive.Application.Features.M365;

/// <summary>
/// Modern pages and news of a SharePoint site into BlueSite pages (spec 4.4). Sections keep their layout and emphasis; text web parts keep
/// their HTML (cleaned like any page); other web parts — their types are not documented by Graph — become text blocks with their title,
/// texts and links, and are reported. The SharePoint home page fills the BlueSite site's home page.
/// </summary>
public sealed class M365Pages(IAppDbContext db, IM365Graph graph, IPageStore pages, TimeProvider clock)
{
    private const int ProblemsShown = 200;

    private static readonly Dictionary<string, string> Layouts = new(StringComparer.OrdinalIgnoreCase)
    {
        ["oneColumn"] = "one", ["twoColumns"] = "two", ["threeColumns"] = "three", ["oneThirdLeftColumn"] = "oneThirdLeft", ["oneThirdRightColumn"] = "oneThirdRight",
        ["fullWidth"] = "fullWidth",
    };

    public async Task<M365RunSource> MoveAsync(M365RunContext run, M365SiteRef source, Site? target, CancellationToken ct)
    {
        var stats = new M365RunStats();
        var problems = new List<string>();
        void Problem(string text)
        {
            if (problems.Count < ProblemsShown) problems.Add(text);
        }
        var siteId = Uri.EscapeDataString(source.Id);
        var row = await SourceAsync(run, source, ct);
        var known = run.Dry ? [] : await db.M365Items.Where(i => i.MigrationId == run.Migration.Id && i.SourceRowId == row.Id).ToDictionaryAsync(i => i.SourceKey, ct);
        await foreach (var page in graph.PagesAsync(run.Session, $"/sites/{siteId}/pages/microsoft.graph.sitePage", ct))
            foreach (var p in Values(page))
            {
                var id = Str(p, "id");
                var title = Str(p, "title") is { Length: > 0 } t ? t : Path.GetFileNameWithoutExtension(Str(p, "name"));
                var tag = Str(p, "eTag") is { Length: > 0 } etag ? etag : Str(p, "lastModifiedDateTime");
                var news = Str(p, "promotionKind") == "newsPost";
                known.TryGetValue(id, out var before);
                if (before is { Status: "done" } && before.Tag == tag && tag.Length > 0)
                {
                    stats.Unchanged++;
                    continue;
                }
                if (target is null)
                {
                    if (news) stats.News++;
                    else stats.Pages++;
                    continue;
                }
                try
                {
                    var full = await graph.GetAsync(run.Session, $"/sites/{siteId}/pages/{Uri.EscapeDataString(id)}/microsoft.graph.sitePage?$expand=canvasLayout", ct);
                    var (content, notes) = Convert(full);
                    foreach (var n in notes) Problem($"Trang \"{title}\": {n}");
                    var published = p.TryGetProperty("publishingState", out var ps) && Str(ps, "level") == "published";
                    var description = Str(full, "description");
                    var isHome = Str(p, "name").Equals("Home.aspx", StringComparison.OrdinalIgnoreCase);
                    Page? existing = before?.TargetId is { } tid ? await db.Pages.FirstOrDefaultAsync(x => x.Id == tid && x.DeletedAt == null, ct)
                        : isHome && target.HomePageId is { } home ? await db.Pages.FirstOrDefaultAsync(x => x.Id == home && x.DeletedAt == null, ct) : null;
                    Page saved;
                    if (existing is null)
                    {
                        saved = await pages.CreateAsync(target, title, PageLayout.Article, content, null, news, ct);
                        if (description.Length > 0) saved.Description = description.Length > 2000 ? description[..2000] : description;
                        saved.CreatedBy = run.Actor;
                        await db.SaveChangesAsync(ct);
                        if (news) stats.News++;
                        else stats.Pages++;
                    }
                    else
                    {
                        saved = existing;
                        await pages.CheckOutAsync(saved, run.Actor, ct);
                        // The home page keeps its own title (the site's name); its content comes from SharePoint.
                        await pages.AutosaveAsync(saved, run.Actor, saved.Layout == PageLayout.Home ? null : title, description, content, ct);
                        if (!published) await pages.SaveDraftAsync(saved, run.Actor, "Chuyển từ Microsoft 365", ct);
                        stats.Updated++;
                    }
                    if (published) await pages.PublishNowAsync(saved, run.Actor, "Chuyển từ Microsoft 365", ct);
                    else if (existing is null) Problem($"Trang \"{title}\" chưa xuất bản ở SharePoint — giữ là bản nháp.");
                    await RecordAsync(run, row, id, title, saved.Id, tag, "done", null, before, ct);
                }
                catch (Exception e) when (e is AppException or M365GraphException)
                {
                    stats.Failed++;
                    Problem($"Lỗi: trang \"{title}\" — {e.Message}");
                    Discard();
                    await RecordAsync(run, row, id, title, before?.TargetId, null, "failed", e.Message, before, ct);
                }
            }
        if (!run.Dry)
        {
            row.TargetId = target?.Id;
            row.Status = "done";
            row.StatsJson = JsonSerializer.Serialize(stats, M365Handlers.Json);
            await db.SaveChangesAsync(ct);
        }
        return new M365RunSource("pages", $"{source.Name} / Trang", target is null ? "site mới / Trang của site" : $"site /sites/{target.UrlAlias} / Trang của site", stats, problems);
    }

    /// <summary>canvasLayout → BlueSite page content, with what did not map as it is.</summary>
    public static (JsonObject Content, List<string> Notes) Convert(JsonElement page)
    {
        var notes = new List<string>();
        var sections = new List<JsonObject>();
        var webParts = 0;
        var layout = page.TryGetProperty("canvasLayout", out var cl) ? cl : default;
        if (layout.ValueKind == JsonValueKind.Object && layout.TryGetProperty("horizontalSections", out var hs) && hs.ValueKind == JsonValueKind.Array)
            foreach (var h in hs.EnumerateArray())
            {
                var kind = Layouts.GetValueOrDefault(Str(h, "layout"), "one");
                if (!Layouts.ContainsKey(Str(h, "layout"))) notes.Add($"bố cục phần \"{Str(h, "layout")}\" chuyển thành một cột.");
                var wanted = PageContent.SectionLayouts[kind];
                var columns = new List<List<JsonObject>>();
                if (h.TryGetProperty("columns", out var cols) && cols.ValueKind == JsonValueKind.Array)
                    foreach (var c in cols.EnumerateArray())
                        columns.Add(WebParts(c, notes, ref webParts));
                while (columns.Count < wanted) columns.Add([]);
                // More columns than the layout holds: the extra ones go into the last column.
                while (columns.Count > wanted)
                {
                    columns[wanted - 1].AddRange(columns[^1]);
                    columns.RemoveAt(columns.Count - 1);
                }
                var section = PageContent.Section(kind, columns);
                section["background"] = new JsonObject { ["kind"] = Emphasis(Str(h, "emphasis")) };
                sections.Add(section);
            }
        if (layout.ValueKind == JsonValueKind.Object && layout.TryGetProperty("verticalSection", out var vs) && vs.ValueKind == JsonValueKind.Object)
        {
            var section = PageContent.Section("one", [WebParts(vs, notes, ref webParts)]);
            section["background"] = new JsonObject { ["kind"] = Emphasis(Str(vs, "emphasis")) };
            sections.Add(section);
            notes.Add("phần dọc bên phải được đặt cuối trang.");
        }
        if (sections.Count > PageContent.MaxSections)
        {
            notes.Add($"trang có {sections.Count} phần — chỉ giữ {PageContent.MaxSections} phần đầu.");
            sections = sections.Take(PageContent.MaxSections).ToList();
        }
        var titleArea = new JsonObject
        {
            ["style"] = Str(page.TryGetProperty("titleArea", out var ta) ? ta : default, "layout") switch
            {
                "plain" => "plain", "colorBlock" => "colorBlock", "overlap" => "overlap", _ => "image",
            },
            ["alignment"] = Str(ta, "textAlignment") == "center" ? "center" : "left",
            ["showAuthor"] = ta.ValueKind != JsonValueKind.Object || !ta.TryGetProperty("showAuthor", out var sa) || sa.ValueKind != JsonValueKind.False,
            ["showPublishedDate"] = ta.ValueKind != JsonValueKind.Object || !ta.TryGetProperty("showPublishedDate", out var sp) || sp.ValueKind != JsonValueKind.False,
        };
        return (PageContent.New(titleArea, sections), notes);
    }

    private static List<JsonObject> WebParts(JsonElement column, List<string> notes, ref int count)
    {
        var result = new List<JsonObject>();
        if (!column.TryGetProperty("webparts", out var parts) || parts.ValueKind != JsonValueKind.Array) return result;
        foreach (var w in parts.EnumerateArray())
        {
            if (++count > PageContent.MaxWebParts)
            {
                if (count == PageContent.MaxWebParts + 1) notes.Add($"quá {PageContent.MaxWebParts} phần web — bỏ phần sau.");
                continue;
            }
            if (Str(w, "@odata.type").EndsWith("textWebPart", StringComparison.Ordinal) || w.TryGetProperty("innerHtml", out _))
            {
                result.Add(PageContent.WebPart("text", new JsonObject { ["html"] = Str(w, "innerHtml") }));
                continue;
            }
            var data = w.TryGetProperty("data", out var d) ? d : default;
            var title = Str(data, "title") is { Length: > 0 } t ? t : "Phần web";
            var html = new StringBuilder($"<h3>{WebUtility.HtmlEncode(title)}</h3>");
            if (Str(data, "description") is { Length: > 0 } desc) html.Append($"<p>{WebUtility.HtmlEncode(desc)}</p>");
            var spc = data.ValueKind == JsonValueKind.Object && data.TryGetProperty("serverProcessedContent", out var s) ? s : default;
            foreach (var text in Pairs(spc, "searchablePlainTexts")) html.Append($"<p>{WebUtility.HtmlEncode(text)}</p>");
            var links = Pairs(spc, "links").Where(l => Uri.TryCreate(l, UriKind.Absolute, out var u) && u.Scheme is "http" or "https").ToList();
            if (links.Count > 0)
                html.Append("<ul>").Append(string.Concat(links.Select(l => $"<li><a href=\"{WebUtility.HtmlEncode(l)}\">{WebUtility.HtmlEncode(l)}</a></li>"))).Append("</ul>");
            result.Add(PageContent.WebPart("text", new JsonObject { ["html"] = html.ToString() }));
            notes.Add($"phần web \"{title}\" chuyển thành khối chữ.");
        }
        return result;
    }

    /// <summary>serverProcessedContent's key/value lists (Graph returns them as arrays of { key, value }).</summary>
    private static IEnumerable<string> Pairs(JsonElement spc, string property)
    {
        if (spc.ValueKind != JsonValueKind.Object || !spc.TryGetProperty(property, out var list) || list.ValueKind != JsonValueKind.Array) yield break;
        foreach (var kv in list.EnumerateArray())
            if (Str(kv, "value") is { Length: > 0 } v) yield return v;
    }

    private static string Emphasis(string value) => value switch
    {
        "neutral" or "netural" => "neutral", "soft" => "soft", "strong" => "strong", _ => "none",
    };

    private async Task<M365Source> SourceAsync(M365RunContext run, M365SiteRef site, CancellationToken ct)
    {
        var s = await db.M365Sources.FirstOrDefaultAsync(x => x.MigrationId == run.Migration.Id && x.Kind == "pages" && x.SourceId == site.Id, ct);
        if (s is not null || run.Dry) return s ?? new M365Source { MigrationId = run.Migration.Id, Kind = "pages", SiteId = site.Id, SourceId = site.Id, Name = $"{site.Name} / Trang" };
        s = new M365Source { MigrationId = run.Migration.Id, Kind = "pages", SiteId = site.Id, SourceId = site.Id, Name = $"{site.Name} / Trang" };
        db.M365Sources.Add(s);
        await db.SaveChangesAsync(ct);
        return s;
    }

    private async Task RecordAsync(M365RunContext run, M365Source source, string key, string path, Guid? target, string? tag, string status, string? note, M365Item? row, CancellationToken ct)
    {
        if (run.Dry) return;
        if (row is null)
        {
            row = new M365Item { MigrationId = run.Migration.Id, SourceRowId = source.Id, SourceKey = key };
            db.M365Items.Add(row);
        }
        row.Kind = "page";
        row.Path = path.Length > 2000 ? path[..2000] : path;
        row.TargetId = target;
        row.Tag = tag;
        row.Status = status;
        row.Note = note is { Length: > 1000 } ? note[..1000] : note;
        row.UpdatedAt = clock.GetUtcNow().UtcDateTime;
        await db.SaveChangesAsync(ct);
    }

    private void Discard()
    {
        foreach (var entry in db.ChangeTracker.Entries().Where(e => e.State is EntityState.Added or EntityState.Modified).ToList())
            if (entry.Entity is not M365Source and not M365Migration and not M365Item)
                entry.State = entry.State == EntityState.Added ? EntityState.Detached : EntityState.Unchanged;
    }

    private static IEnumerable<JsonElement> Values(JsonElement page) =>
        page.TryGetProperty("value", out var v) && v.ValueKind == JsonValueKind.Array ? v.EnumerateArray() : [];

    private static string Str(JsonElement e, string property) =>
        e.ValueKind == JsonValueKind.Object && e.TryGetProperty(property, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() ?? "" : "";
}
