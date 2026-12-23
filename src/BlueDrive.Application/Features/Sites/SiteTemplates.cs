using System.Text.Json;
using System.Text.Json.Nodes;
using BlueDrive.Application.Abstractions;
using BlueDrive.Application.Common;
using BlueDrive.Application.Features.Libraries;
using BlueDrive.Application.Features.Storage;
using BlueDrive.Domain.Common;
using BlueDrive.Domain.Entities;
using BlueDrive.Domain.Enums;
using Microsoft.EntityFrameworkCore;
using LibraryService = BlueDrive.Application.Features.Libraries.Libraries;

namespace BlueDrive.Application.Features.Sites;

/// <summary>
/// Site templates (S-108): a declared list of actions, run on a new site or applied to an existing one, each action logged. Actions are
/// idempotent (what exists is skipped), so applying a template twice does not duplicate anything. Built-in templates are BlueSite's own
/// designs (not Microsoft's).
/// </summary>
public static partial class BuiltInSiteTemplates
{
    public sealed record Definition(string Code, SiteType? Type, string Name, string Description, JsonArray Actions);

    public static Guid IdOf(string code) => StableGuid.From(StableGuid.Tenant, "site-template:" + code);

    /// <summary>Verbs the runner knows (an administrator's template is checked against them before it is saved).</summary>
    public static readonly string[] Verbs = ["createLibrary", "createFolder", "addLibraryColumn", "applyTheme", "setHeader", "setFooter", "setRegional", "addNavigationLink", "createPage", "setHomePage", "createList", "addListColumn", "joinHubSite"];
}

/// <summary>Runs a template's actions on a site, as the system (the site's owner may not be the one applying it: approved requests).</summary>
public sealed class SiteTemplateRunner(IAppDbContext db, TimeProvider clock, IServiceProvider services)
{
    public sealed record Entry(string Verb, string? Target, string Outcome, string? Message);

    /// <summary>Checks an administrator's actions array (verbs known, an object each).</summary>
    public static JsonArray ParseActions(string json)
    {
        JsonNode? node;
        try { node = JsonNode.Parse(json); }
        catch (JsonException) { throw new AppException("Danh sách hành động của mẫu không phải JSON hợp lệ."); }
        if (node is not JsonArray arr) throw new AppException("Danh sách hành động của mẫu phải là một mảng.");
        if (arr.Count > 200) throw new AppException("Mẫu site có tối đa 200 hành động.");
        foreach (var a in arr)
        {
            var verb = (a as JsonObject)?["verb"]?.GetValue<string>();
            if (verb is null || !BuiltInSiteTemplates.Verbs.Contains(verb)) throw new AppException($"Hành động \"{verb}\" không được hỗ trợ.");
        }
        return arr;
    }

    /// <param name="fresh">The site is being created: its home page is still the first one, nobody's work.</param>
    public async Task<SiteTemplateApplication> ApplyAsync(Site site, SiteTemplate template, CancellationToken ct, bool fresh = false)
    {
        var before = await db.SiteTemplateApplications.AsNoTracking().Where(r => r.SiteId == site.Id).OrderByDescending(r => r.CreatedAt).ThenByDescending(r => r.Id)
            .Select(r => new { r.TemplateId, r.Version, r.Status }).FirstOrDefaultAsync(ct);
        var again = before is { Status: TemplateApplicationStatus.Succeeded } && before.TemplateId == template.Id && before.Version == template.Version;
        var run = new SiteTemplateApplication { SiteId = site.Id, TemplateId = template.Id, Version = template.Version, Status = TemplateApplicationStatus.Running, TenantId = site.TenantId };
        db.SiteTemplateApplications.Add(run);
        await db.SaveChangesAsync(ct);
        var log = new List<Entry>();
        var language = SiteJson.Read<SiteLanguages>(site.Languages).Default;
        var failed = false;
        foreach (var node in ParseActions(template.Actions).OfType<JsonObject>())
        {
            var verb = node["verb"]!.GetValue<string>();
            try { log.Add(verb == "setHomePage" ? await SetHomePageAsync(site, template, node, language, fresh, again, ct) : await RunAsync(site, node, verb, language, ct)); }
            catch (AppException ex)
            {
                failed = true;
                log.Add(new Entry(verb, Text(node, "names", language), "failed", ex.Message));
            }
        }
        site.TemplateId = template.Id;
        run.Status = failed ? TemplateApplicationStatus.Failed : TemplateApplicationStatus.Succeeded;
        run.Log = JsonSerializer.Serialize(log, SiteJson.Options);
        await db.SaveChangesAsync(ct);
        return run;
    }

    /// <summary>A localised text of an action: "names": { "en": …, "vi": … } (the site's language, else English) or a plain "name".</summary>
    private static string? Text(JsonObject a, string key, string language)
    {
        if (a[key] is JsonObject map) return (map[language] ?? map["en"] ?? map.FirstOrDefault().Value)?.GetValue<string>();
        return a[key.TrimEnd('s')]?.GetValue<string>();
    }

    private async Task<Entry> RunAsync(Site site, JsonObject a, string verb, string language, CancellationToken ct)
    {
        switch (verb)
        {
            case "createLibrary":
            {
                var name = Required(Text(a, "names", language), "name");
                if (await LibraryFolderAsync(site.SpaceId, name, ct) is not null) return new Entry(verb, name, "skipped", "exists");
                await LibraryService.CreateFolderLibraryAsync(db, site.SpaceId, name, clock, ct);
                return new Entry(verb, name, "done", null);
            }
            case "createFolder":
            {
                var name = Required(Text(a, "names", language), "name");
                var parent = a["library"] is null ? (Guid?)null : await LibraryFolderAsync(site.SpaceId, Required(Text(a, "library", language), "library"), ct)
                                                          ?? throw new AppException("Không tìm thấy thư viện của thư mục.");
                if (await db.Folders.AnyAsync(f => f.WorkspaceId == site.SpaceId && f.ParentId == parent && f.Name.ToLower() == name.ToLower() && !f.IsDeleted, ct))
                    return new Entry(verb, name, "skipped", "exists");
                var folder = new Folder { WorkspaceId = site.SpaceId, ParentId = parent, Name = name };
                var parentFolder = parent is { } pid ? await db.Folders.AsNoTracking().FirstAsync(f => f.Id == pid, ct) : null;
                folder.Path = StorageNames.FolderPath(parentFolder, folder.Id);
                db.Folders.Add(folder);
                await db.SaveChangesAsync(ct);
                return new Entry(verb, name, "done", null);
            }
            case "addLibraryColumn":
            {
                var name = Required(Text(a, "names", language), "name");
                var libraryId = a["library"] is null ? Access.PermissionProjection.LibraryOf(site.SpaceId)
                    : await LibraryFolderAsync(site.SpaceId, Required(Text(a, "library", language), "library"), ct) ?? throw new AppException("Không tìm thấy thư viện của cột.");
                var type = Enum.TryParse<ColumnType>((a["type"]?.GetValue<string>() ?? "text").Replace("_", ""), true, out var t) ? t : throw new AppException("Kiểu cột không hợp lệ.");
                if (type is ColumnType.Lookup or ColumnType.Calculated or ColumnType.Term) throw new AppException("Mẫu site chưa tạo được cột kiểu này.");
                var key = ColumnValues.KeyOf(name);
                if (await db.LibraryColumns.AnyAsync(c => c.LibraryId == libraryId && c.Key == key, ct)) return new Entry(verb, name, "skipped", "exists");
                var choices = (a["choices"] as JsonArray)?.Select(x => x!.GetValue<string>()).ToList() ?? [];
                if (type is ColumnType.Choice or ColumnType.MultiChoice && choices.Count == 0) throw new AppException("Cột lựa chọn cần ít nhất một lựa chọn.");
                var last = await db.LibraryColumns.Where(c => c.LibraryId == libraryId).MaxAsync(c => (int?)c.SortOrder, ct) ?? 0;
                db.LibraryColumns.Add(new LibraryColumn { LibraryId = libraryId, WorkspaceId = site.SpaceId, Name = name, Key = key, Type = type, Choices = choices, SortOrder = last + 1 });
                await db.SaveChangesAsync(ct);
                return new Entry(verb, name, "done", null);
            }
            case "applyTheme":
            {
                var name = Required(a["theme"]?.GetValue<string>(), "theme");
                var theme = await db.SiteThemes.AsNoTracking().FirstOrDefaultAsync(x => x.Name == name && x.DeletedAt == null && (x.TenantId == null || x.TenantId == site.TenantId), ct)
                            ?? throw new AppException($"Không tìm thấy chủ đề \"{name}\".");
                site.ThemeId = theme.Id;
                await db.SaveChangesAsync(ct);
                return new Entry(verb, name, "done", null);
            }
            case "setHeader":
            {
                var header = SiteJson.Read<SiteHeader>(site.Header);
                var patch = a.DeepClone().AsObject();
                patch.Remove("verb");
                var merged = JsonSerializer.SerializeToNode(header, SiteJson.Options)!.AsObject();
                foreach (var (k, v) in patch) merged[k] = v?.DeepClone();
                var next = merged.Deserialize<SiteHeader>(SiteJson.Options) ?? new SiteHeader();
                next.Validate();
                site.Header = SiteJson.Write(next);
                await db.SaveChangesAsync(ct);
                return new Entry(verb, next.Layout, "done", null);
            }
            case "setFooter":
            {
                var patch = a.DeepClone().AsObject();
                patch.Remove("verb");
                var footer = patch.Deserialize<SiteFooter>(SiteJson.Options) ?? new SiteFooter();
                footer.Validate();
                if (site.Type != SiteType.Communication) return new Entry(verb, null, "skipped", "team sites have no footer");
                site.Footer = SiteJson.Write(footer);
                await db.SaveChangesAsync(ct);
                return new Entry(verb, footer.Layout, "done", null);
            }
            case "setRegional":
            {
                var patch = a.DeepClone().AsObject();
                patch.Remove("verb");
                var regional = patch.Deserialize<SiteRegional>(SiteJson.Options) ?? new SiteRegional();
                regional.Validate();
                site.Regional = SiteJson.Write(regional);
                await db.SaveChangesAsync(ct);
                return new Entry(verb, regional.TimeZone, "done", null);
            }
            case "addNavigationLink":
            {
                var title = Required(Text(a, "titles", language), "title");
                var area = a["area"]?.GetValue<string>() == "footer" ? NavigationArea.Footer : NavigationArea.Site;
                if (await db.NavigationNodes.AnyAsync(n => n.SiteId == site.Id && n.Area == area && n.ParentId == null && n.Title == title && n.DeletedAt == null, ct))
                    return new Entry(verb, title, "skipped", "exists");
                var node = new NavigationNode { Area = area, SiteId = site.Id, Title = title, TenantId = site.TenantId };
                var target = a["target"]?.GetValue<string>();
                if (target is null)
                {
                    node.TargetKind = NavigationTargetKind.Url;
                    node.Url = SiteNavigation.CheckUrl(Required(a["url"]?.GetValue<string>(), "url"));
                }
                else if (target == "contents")
                {
                    node.TargetKind = NavigationTargetKind.Url;
                    node.Url = $"/sites/{site.UrlAlias}/contents";
                }
                else if (target == "defaultLibrary")
                {
                    node.TargetKind = NavigationTargetKind.Library;
                    node.TargetId = Access.PermissionProjection.LibraryOf(site.SpaceId);
                }
                else if (target == "library")
                {
                    var libName = Required(Text(a, "library", language), "library");
                    node.TargetKind = NavigationTargetKind.Library;
                    node.TargetId = await LibraryFolderAsync(site.SpaceId, libName, ct) ?? throw new AppException($"Không tìm thấy thư viện \"{libName}\".");
                }
                else throw new AppException($"Đích liên kết \"{target}\" không hợp lệ.");
                node.SortOrder = (await db.NavigationNodes.Where(n => n.SiteId == site.Id && n.Area == area && n.ParentId == null && n.DeletedAt == null).MaxAsync(n => (int?)n.SortOrder, ct) ?? 0) + 1;
                db.NavigationNodes.Add(node);
                await db.SaveChangesAsync(ct);
                return new Entry(verb, title, "done", null);
            }
            case "createPage":
            {
                // A page with a text and the template's own words, published (and in the navigation when asked).
                var title = Required(Text(a, "titles", language), "title");
                if (await db.Pages.AnyAsync(p => p.SiteId == site.Id && p.Title == title && p.DeletedAt == null, ct)) return new Entry(verb, title, "skipped", "exists");
                var store = (Pages.IPageStore)services.GetService(typeof(Pages.IPageStore))!;
                var html = Text(a, "texts", language) is { } t ? $"<p>{System.Net.WebUtility.HtmlEncode(t)}</p>" : "";
                var layout = a["layout"]?.GetValue<string>() == "home" ? PageLayout.Home : PageLayout.Article;
                var content = Pages.PageContent.Default(layout, title);
                if (a["sections"] is JsonArray sections)
                    content = await new SiteTemplatePages(db, clock, site, language).ContentAsync(sections, content["titleArea"]?.DeepClone() as JsonObject, ct);
                else if (html.Length > 0) content = Pages.PageContent.New(content["titleArea"]?.DeepClone() as JsonObject,
                    [Pages.PageContent.Section("one", [[Pages.PageContent.WebPart("text", new JsonObject { ["html"] = html })]])]);
                var page = await store.CreateAsync(site, title, layout, content, language, a["news"]?.GetValue<bool>() == true, ct);
                if (a["template"]?.GetValue<bool>() == true)
                {
                    // A page template ("Lưu làm mẫu"): offered when someone makes a page, never shown as a page itself.
                    page.IsTemplate = true;
                    page.IsNews = false;
                    await db.SaveChangesAsync(ct);
                    return new Entry(verb, title, "done", null);
                }
                await store.PublishNowAsync(page, site.CreatedBy, null, ct);
                if (a["inNavigation"]?.GetValue<bool>() == true)
                {
                    db.NavigationNodes.Add(new NavigationNode
                    {
                        TenantId = site.TenantId, Area = NavigationArea.Site, SiteId = site.Id, Title = title, TargetKind = NavigationTargetKind.Page, TargetId = page.Id,
                        SortOrder = (await db.NavigationNodes.Where(n => n.SiteId == site.Id && n.Area == NavigationArea.Site && n.ParentId == null).MaxAsync(n => (int?)n.SortOrder, ct) ?? 0) + 1,
                    });
                    await db.SaveChangesAsync(ct);
                }
                return new Entry(verb, title, "done", null);
            }
            case "createList":
            {
                // A list from a built-in list template (spec 6.4.1), optionally in the site's navigation.
                var title = Required(Text(a, "titles", language), "title");
                if (await db.Lists.AnyAsync(l => l.SiteId == site.Id && l.Title == title && l.DeletedAt == null, ct)) return new Entry(verb, title, "skipped", "exists");
                var code = a["template"]?.GetValue<string>() ?? "custom";
                if (!Enum.TryParse<ListTemplate>(code.Replace("_", ""), true, out var template)) throw new AppException($"Mẫu danh sách \"{code}\" không có.");
                var schema = (Lists.ListSchema)services.GetService(typeof(Lists.ListSchema))!;
                var list = await schema.CreateAsync(site, title, Text(a, "descriptions", language), template, ct);
                await schema.ApplyTemplateAsync(site, list, Lists.ListTemplates.Find(template), ct);
                if (a["inNavigation"]?.GetValue<bool>() == true) await schema.SetNavigationAsync(site, list, true, ct);
                return new Entry(verb, title, "done", null);
            }
            case "addListColumn":
            {
                var name = Required(Text(a, "names", language), "name");
                var title = Required(Text(a, "list", language), "list");
                var list = await db.Lists.FirstOrDefaultAsync(l => l.SiteId == site.Id && l.Title == title && l.DeletedAt == null, ct) ?? throw new AppException($"Không tìm thấy danh sách \"{title}\" của mẫu.");
                var type = Enum.TryParse<ColumnType>((a["type"]?.GetValue<string>() ?? "text").Replace("_", ""), true, out var t) ? t : throw new AppException("Kiểu cột không hợp lệ.");
                if (type is ColumnType.Lookup or ColumnType.Calculated or ColumnType.Term) throw new AppException("Mẫu site chưa tạo được cột kiểu này.");
                var key = ColumnValues.KeyOf(name);
                if (await db.LibraryColumns.AnyAsync(c => c.LibraryId == list.Id && c.Key == key, ct)) return new Entry(verb, name, "skipped", "exists");
                var choices = (a["choices"] as JsonArray)?.Select(x => x!.GetValue<string>()).ToList() ?? [];
                if (type is ColumnType.Choice or ColumnType.MultiChoice && choices.Count == 0) throw new AppException("Cột lựa chọn cần ít nhất một lựa chọn.");
                var last = await db.LibraryColumns.Where(c => c.LibraryId == list.Id).MaxAsync(c => (int?)c.SortOrder, ct) ?? 0;
                var column = ((Lists.ListSchema)services.GetService(typeof(Lists.ListSchema))!).NewColumn(list, site, key, name, type, last + 1);
                column.Choices = choices;
                db.LibraryColumns.Add(column);
                // Shown in the list's default view, like a column added by hand.
                if (await db.LibraryViews.FirstOrDefaultAsync(v => v.LibraryId == list.Id && v.OwnerUserId == null && v.IsDefault, ct) is { } view) view.Columns = [.. view.Columns, key];
                await db.SaveChangesAsync(ct);
                return new Entry(verb, name, "done", null);
            }
            case "joinHubSite":
            {
                // The hub is named by its address; a hub site itself is not moved under another hub by a template.
                var alias = Required(a["hubAlias"]?.GetValue<string>(), "hubAlias").ToLowerInvariant();
                var hub = await db.Sites.FirstOrDefaultAsync(h => h.UrlAlias == alias && h.IsHub && h.DeletedAt == null, ct) ?? throw new AppException($"Không có hub \"{alias}\".");
                if (site.IsHub || hub.Id == site.Id) return new Entry(verb, alias, "skipped", "is a hub");
                if (site.HubId == hub.Id) return new Entry(verb, alias, "skipped", "exists");
                if (hub.HubRequiresApproval)
                {
                    // The hub's owners decide (SP-047): the template asks on behalf of who applies it.
                    var me = (ICurrentUser)services.GetService(typeof(ICurrentUser))!;
                    var joins = (HubJoinRequests)services.GetService(typeof(HubJoinRequests))!;
                    if ((me.UserId ?? site.CreatedBy) is not { } requester) return new Entry(verb, alias, "skipped", "needs approval");
                    await joins.CreateAsync(site, hub, requester, ct);
                    return new Entry(verb, alias, "done", "waiting for approval");
                }
                // The previous hub's visitors (SP-049) leave with it.
                var visited = site.AcceptsHubVisitors;
                site.AcceptsHubVisitors = false;
                site.HubId = hub.Id;
                await db.SaveChangesAsync(ct);
                if (visited) await ((Access.PermissionProjection)services.GetService(typeof(Access.PermissionProjection))!).SyncHubVisitorsAsync([site.SpaceId], ct);
                return new Entry(verb, alias, "done", null);
            }
        }
        throw new AppException($"Hành động \"{verb}\" không được hỗ trợ.");
    }

    /// <summary>
    /// The site's home page as the template designs it. On a site people already use, the page as it was stays as a draft page of the site
    /// (SharePoint: "existing content will be stored as a duplicate page"); applying the same template again leaves the home page alone.
    /// </summary>
    private async Task<Entry> SetHomePageAsync(Site site, SiteTemplate template, JsonObject a, string language, bool fresh, bool again, CancellationToken ct)
    {
        const string verb = "setHomePage";
        var sections = a["sections"] as JsonArray ?? throw new AppException("Hành động thiếu \"sections\".");
        if (again) return new Entry(verb, null, "skipped", "exists");
        var content = await new SiteTemplatePages(db, clock, site, language).ContentAsync(sections, null, ct);
        var store = (Pages.IPageStore)services.GetService(typeof(Pages.IPageStore))!;
        var actor = ((ICurrentUser)services.GetService(typeof(ICurrentUser))!).UserId ?? site.CreatedBy ?? Guid.Empty;
        var home = site.HomePageId is { } id ? await db.Pages.FirstOrDefaultAsync(p => p.Id == id && p.DeletedAt == null, ct) : null;
        if (home is null)
        {
            home = await store.CreateAsync(site, language == "vi" ? "Trang chủ" : "Home", PageLayout.Home, content, language, false, ct);
            await store.PublishNowAsync(home, actor, null, ct);
            site.HomePageId = home.Id;
            await db.SaveChangesAsync(ct);
            return new Entry(verb, home.Title, "done", null);
        }
        if (!fresh)
        {
            var kept = home.Title + (language == "vi" ? " (trước khi áp mẫu)" : " (before the template)");
            await store.CopyAsync(home, site, kept.Length > 255 ? kept[^255..] : kept, actor, ct);
        }
        await store.AutosaveAsync(home, actor, null, null, content, ct);
        await store.PublishNowAsync(home, actor, template.Name, ct);
        // Whoever has the page open for editing starts again from the new content.
        if (!fresh) await ((Pages.PageLiveSessions)services.GetService(typeof(Pages.PageLiveSessions))!).RestartAsync(home, actor, ct);
        return new Entry(verb, home.Title, "done", null);
    }

    private async Task<Guid?> LibraryFolderAsync(Guid spaceId, string name, CancellationToken ct) =>
        await db.Folders.Where(f => f.WorkspaceId == spaceId && f.ParentId == null && f.IsLibrary && !f.IsDeleted && f.Name == name).Select(f => (Guid?)f.Id).FirstOrDefaultAsync(ct);

    private static string Required(string? value, string field) =>
        string.IsNullOrWhiteSpace(value) ? throw new AppException($"Hành động thiếu \"{field}\".") : value.Trim();
}
