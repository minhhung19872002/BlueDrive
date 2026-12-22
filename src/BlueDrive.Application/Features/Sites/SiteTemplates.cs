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
public static class BuiltInSiteTemplates
{
    public sealed record Definition(string Code, SiteType? Type, string Name, string Description, JsonArray Actions);

    public static Guid IdOf(string code) => StableGuid.From(StableGuid.Tenant, "site-template:" + code);

    private static JsonObject A(string verb, object props)
    {
        var o = JsonSerializer.SerializeToNode(props, SiteJson.Options)!.AsObject();
        o["verb"] = verb;
        return o;
    }

    private static object N(string en, string vi) => new Dictionary<string, string> { ["en"] = en, ["vi"] = vi };

    public static readonly IReadOnlyList<Definition> All =
    [
        new("blank-team", SiteType.Team, "Blank team site", "A team site with only the default libraries.", []),
        new("blank-communication", SiteType.Communication, "Blank communication site", "A communication site with only the default libraries.", []),
        new("team-project", SiteType.Team, "Project", "Plan, design, meetings and progress of a project.",
        [
            A("createFolder", new { names = N("Plans", "Kế hoạch") }),
            A("createFolder", new { names = N("Design", "Thiết kế") }),
            A("createFolder", new { names = N("Progress reports", "Báo cáo tiến độ") }),
            A("createLibrary", new { names = N("Meeting notes", "Biên bản họp") }),
            A("addLibraryColumn", new { library = N("Meeting notes", "Biên bản họp"), names = N("Meeting date", "Ngày họp"), type = "date_time" }),
            A("addLibraryColumn", new { names = N("Status", "Trạng thái"), type = "choice", choices = new[] { "Draft", "In review", "Final" } }),
            A("createPage", new { titles = N("Project charter", "Điều lệ dự án"), texts = N("Goals, scope, team and milestones of the project.", "Mục tiêu, phạm vi, nhân sự và mốc của dự án."), inNavigation = true }),
            A("applyTheme", new { theme = "Teal" }),
            A("addNavigationLink", new { titles = N("Documents", "Tài liệu"), target = "defaultLibrary" }),
            A("addNavigationLink", new { titles = N("Meeting notes", "Biên bản họp"), target = "library", library = N("Meeting notes", "Biên bản họp") }),
        ]),
        new("team-department", SiteType.Team, "Department", "Documents, reports and forms of a department.",
        [
            A("createFolder", new { names = N("Incoming", "Văn bản đến") }),
            A("createFolder", new { names = N("Outgoing", "Văn bản đi") }),
            A("createFolder", new { names = N("Reports", "Báo cáo") }),
            A("createLibrary", new { names = N("Forms", "Biểu mẫu") }),
            A("applyTheme", new { theme = "Ocean" }),
            A("addNavigationLink", new { titles = N("Documents", "Tài liệu"), target = "defaultLibrary" }),
            A("addNavigationLink", new { titles = N("Forms", "Biểu mẫu"), target = "library", library = N("Forms", "Biểu mẫu") }),
        ]),
        new("team-training", SiteType.Team, "Training", "Courses, materials and recordings of a training programme.",
        [
            A("createLibrary", new { names = N("Course materials", "Tài liệu khoá học") }),
            A("createPage", new { titles = N("Getting started", "Bắt đầu"), texts = N("How the training works and where to begin.", "Cách khoá học vận hành và bắt đầu từ đâu."), inNavigation = true }),
            A("addLibraryColumn", new { library = N("Course materials", "Tài liệu khoá học"), names = N("Level", "Cấp độ"), type = "choice", choices = new[] { "Beginner", "Intermediate", "Advanced" } }),
            A("createLibrary", new { names = N("Recordings", "Bản ghi") }),
            A("applyTheme", new { theme = "Forest" }),
            A("addNavigationLink", new { titles = N("Course materials", "Tài liệu khoá học"), target = "library", library = N("Course materials", "Tài liệu khoá học") }),
            A("addNavigationLink", new { titles = N("Recordings", "Bản ghi"), target = "library", library = N("Recordings", "Bản ghi") }),
        ]),
        new("comm-internal", SiteType.Communication, "Internal communications", "News and resources for the whole organisation.",
        [
            A("setHeader", new { layout = "extended", background = new { kind = "theme", themeColor = "strong" } }),
            A("setFooter", new { enabled = true, layout = "simple" }),
            A("createLibrary", new { names = N("Brand resources", "Tài nguyên thương hiệu") }),
            A("applyTheme", new { theme = "Violet" }),
            A("addNavigationLink", new { titles = N("Resources", "Tài nguyên"), target = "library", library = N("Brand resources", "Tài nguyên thương hiệu") }),
            A("addNavigationLink", new { titles = N("Site contents", "Nội dung site"), target = "contents", area = "footer" }),
        ]),
        new("comm-event", SiteType.Communication, "Event", "Agenda, speakers and materials of an event.",
        [
            A("setHeader", new { layout = "standard", background = new { kind = "theme", themeColor = "soft" } }),
            A("setFooter", new { enabled = true, layout = "simple" }),
            A("createLibrary", new { names = N("Event materials", "Tài liệu sự kiện") }),
            A("createPage", new { titles = N("Agenda", "Chương trình"), texts = N("Sessions, times and rooms.", "Các phiên, giờ và phòng."), inNavigation = true }),
            A("createPage", new { titles = N("Speakers", "Diễn giả"), texts = N("Who speaks at the event.", "Diễn giả của sự kiện."), inNavigation = true }),
            A("applyTheme", new { theme = "Sunset" }),
            A("addNavigationLink", new { titles = N("Materials", "Tài liệu"), target = "library", library = N("Event materials", "Tài liệu sự kiện") }),
        ]),
        new("comm-crisis", SiteType.Communication, "Crisis communications", "Official updates and guidance during an incident.",
        [
            A("setHeader", new { layout = "compact", background = new { kind = "theme", themeColor = "strong" } }),
            A("setFooter", new { enabled = true, layout = "simple" }),
            A("createLibrary", new { names = N("Official guidance", "Hướng dẫn chính thức") }),
            A("addLibraryColumn", new { library = N("Official guidance", "Hướng dẫn chính thức"), names = N("Effective from", "Hiệu lực từ"), type = "date_time" }),
            A("applyTheme", new { theme = "Ruby" }),
            A("addNavigationLink", new { titles = N("Guidance", "Hướng dẫn"), target = "library", library = N("Official guidance", "Hướng dẫn chính thức") }),
        ]),
    ];

    /// <summary>Verbs the runner knows (an administrator's template is checked against them before it is saved).</summary>
    public static readonly string[] Verbs = ["createLibrary", "createFolder", "addLibraryColumn", "applyTheme", "setHeader", "setFooter", "setRegional", "addNavigationLink", "createPage", "createList", "joinHubSite"];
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

    public async Task<SiteTemplateApplication> ApplyAsync(Site site, SiteTemplate template, CancellationToken ct)
    {
        var run = new SiteTemplateApplication { SiteId = site.Id, TemplateId = template.Id, Version = template.Version, Status = TemplateApplicationStatus.Running, TenantId = site.TenantId };
        db.SiteTemplateApplications.Add(run);
        await db.SaveChangesAsync(ct);
        var log = new List<Entry>();
        var language = SiteJson.Read<SiteLanguages>(site.Languages).Default;
        var failed = false;
        foreach (var node in ParseActions(template.Actions).OfType<JsonObject>())
        {
            var verb = node["verb"]!.GetValue<string>();
            try { log.Add(await RunAsync(site, node, verb, language, ct)); }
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
                if (html.Length > 0) content = Pages.PageContent.New(content["titleArea"]?.DeepClone() as JsonObject,
                    [Pages.PageContent.Section("one", [[Pages.PageContent.WebPart("text", new JsonObject { ["html"] = html })]])]);
                var page = await store.CreateAsync(site, title, layout, content, language, a["news"]?.GetValue<bool>() == true, ct);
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

    private async Task<Guid?> LibraryFolderAsync(Guid spaceId, string name, CancellationToken ct) =>
        await db.Folders.Where(f => f.WorkspaceId == spaceId && f.ParentId == null && f.IsLibrary && !f.IsDeleted && f.Name == name).Select(f => (Guid?)f.Id).FirstOrDefaultAsync(ct);

    private static string Required(string? value, string field) =>
        string.IsNullOrWhiteSpace(value) ? throw new AppException($"Hành động thiếu \"{field}\".") : value.Trim();
}
