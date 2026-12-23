using System.Text.Json.Nodes;
using BlueDrive.Application.Abstractions;
using BlueDrive.Application.Common;
using BlueDrive.Domain.Entities;
using BlueDrive.Domain.Enums;
using Microsoft.EntityFrameworkCore;

namespace BlueDrive.Application.Features.Sites;

/// <summary>
/// The "sections" of a template's page (SP-017), made into page content for one site: texts in the site's language, and references by name
/// to what the template made before the page. A reference is an object with one key: "$list" / "$library" (the id, or "default" for the
/// Documents library), "$page" / "$listUrl" / "$libraryUrl" (an address in the site), "$contents" (the site contents' address),
/// "$inDays" (a moment that many days from now), "$owners" (the site's owners).
/// </summary>
public sealed class SiteTemplatePages(IAppDbContext db, TimeProvider clock, Site site, string language)
{
    public async Task<JsonObject> ContentAsync(JsonArray sections, JsonObject? titleArea, CancellationToken ct)
    {
        var made = new List<JsonObject>();
        foreach (var s in sections.OfType<JsonObject>())
        {
            var columns = new List<List<JsonObject>>();
            foreach (var column in s["columns"] as JsonArray ?? throw new AppException("Phần của trang mẫu thiếu \"columns\"."))
            {
                var parts = new List<JsonObject>();
                foreach (var p in (column as JsonArray ?? []).OfType<JsonObject>())
                {
                    var type = p["type"]?.GetValue<string>() ?? throw new AppException("Khối của trang mẫu thiếu \"type\".");
                    parts.Add(Pages.PageContent.WebPart(type, await ResolveAsync(p["props"], ct) as JsonObject ?? []));
                }
                columns.Add(parts);
            }
            var section = Pages.PageContent.Section(s["layout"]?.GetValue<string>() ?? "one", columns, s["vertical"]?.GetValue<bool>() == true);
            if (s["background"]?.GetValue<string>() is { } background) section["background"] = new JsonObject { ["kind"] = background };
            made.Add(section);
        }
        var content = Pages.PageContent.New(titleArea, made);
        // A file on a page is read by everyone who reads the page: a template names no file, only what it makes itself.
        if (Pages.PageContent.FileIds(content).Count > 0) throw new AppException("Trang của mẫu site không gắn tệp được; hãy thêm ảnh sau khi tạo site.");
        return content;
    }

    private async Task<JsonNode?> ResolveAsync(JsonNode? node, CancellationToken ct)
    {
        switch (node)
        {
            case JsonArray items:
            {
                var made = new JsonArray();
                foreach (var i in items) made.Add(await ResolveAsync(i, ct));
                return made;
            }
            case JsonObject o when o.Count == 1 && o.First().Key.StartsWith('$'):
                return await ReferenceAsync(o.First().Key, o.First().Value, ct);
            case JsonObject o when IsText(o):
                return Localised(o);
            case JsonObject o:
            {
                var made = new JsonObject();
                foreach (var (k, v) in o) made[k] = await ResolveAsync(v, ct);
                return made;
            }
            default:
                return node?.DeepClone();
        }
    }

    private static bool IsText(JsonObject o) => o.ContainsKey("en") && o.All(x => SiteLanguages.Supported.Contains(x.Key) && x.Value is JsonValue);

    private string? Localised(JsonNode? node) => node is JsonObject o ? (o[language] ?? o["en"])?.GetValue<string>() : node?.GetValue<string>();

    private async Task<JsonNode> ReferenceAsync(string key, JsonNode? value, CancellationToken ct)
    {
        switch (key)
        {
            case "$contents":
                return $"/sites/{site.UrlAlias}/contents";
            case "$inDays":
                return clock.GetUtcNow().UtcDateTime.Date.AddDays(value?.GetValue<int>() ?? 30).ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", System.Globalization.CultureInfo.InvariantCulture);
            case "$owners":
            {
                var owners = await db.WorkspaceMembers.Where(m => m.WorkspaceId == site.SpaceId && (m.MemberRole == WorkspaceMemberRole.Owner || m.MemberRole == WorkspaceMemberRole.Manager))
                    .OrderBy(m => m.MemberRole == WorkspaceMemberRole.Owner ? 0 : 1).ThenBy(m => m.AddedAt).Select(m => m.UserId).Take(10).ToListAsync(ct);
                return new JsonArray([.. owners.Distinct().Select(id => (JsonNode)id.ToString())]);
            }
        }
        var name = Localised(value) ?? throw new AppException($"Tham chiếu \"{key}\" của mẫu thiếu tên.");
        switch (key)
        {
            case "$page":
            {
                var id = await db.Pages.Where(p => p.SiteId == site.Id && p.Title == name && p.DeletedAt == null && !p.IsTemplate).Select(p => (Guid?)p.Id).FirstOrDefaultAsync(ct)
                         ?? throw new AppException($"Không tìm thấy trang \"{name}\" của mẫu.");
                return $"/sites/{site.UrlAlias}/pages/{id}";
            }
            case "$list" or "$listUrl":
            {
                var id = await db.Lists.Where(l => l.SiteId == site.Id && l.Title == name && l.DeletedAt == null).Select(l => (Guid?)l.Id).FirstOrDefaultAsync(ct)
                         ?? throw new AppException($"Không tìm thấy danh sách \"{name}\" của mẫu.");
                return key == "$list" ? id.ToString() : $"/sites/{site.UrlAlias}/lists/{id}";
            }
            case "$library" or "$libraryUrl":
            {
                var id = name == "default" ? Access.PermissionProjection.LibraryOf(site.SpaceId)
                    : await db.Folders.Where(f => f.WorkspaceId == site.SpaceId && f.ParentId == null && f.IsLibrary && !f.IsDeleted && f.Name == name).Select(f => (Guid?)f.Id).FirstOrDefaultAsync(ct)
                      ?? throw new AppException($"Không tìm thấy thư viện \"{name}\".");
                return key == "$library" ? id.ToString() : $"/sites/{site.UrlAlias}/lib/{id}";
            }
        }
        throw new AppException($"Tham chiếu \"{key}\" của mẫu không được hỗ trợ.");
    }
}
