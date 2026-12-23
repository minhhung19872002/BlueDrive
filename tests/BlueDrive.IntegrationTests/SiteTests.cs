using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using BlueDrive.Application.Features.Sites;
using BlueDrive.IntegrationTests.Infrastructure;
using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.EntityFrameworkCore;

namespace BlueDrive.IntegrationTests;

/// <summary>BlueSite Phase 0–1 (PROMPT_BlueSite_ClaudeCode.md 6.1, Z4; docs/doi-chieu-sharepoint.md S-101 … S-116).</summary>
[Collection(ApiCollection.Name)]
public class SiteTests(ApiFactory factory)
{
    public static async Task EnableSitesAsync(ApiFactory factory, string creation = "everyone", string[]? licensedGroups = null)
    {
        var admin = await factory.AdminClientAsync();
        (await admin.PutAsJsonAsync("/api/v1/settings", new Dictionary<string, object>
        {
            ["bluesite.enabled"] = true, ["bluesite.site_creation"] = creation, ["bluesite.licensed_groups"] = licensedGroups ?? [],
        })).IsSuccessStatusCode.Should().BeTrue();
    }

    public static async Task<JsonElement> CreateSiteAsync(HttpClient c, string title, string? alias = null, string type = "team", string? template = null,
        string language = "en", string privacy = "private")
    {
        alias ??= "s" + Guid.NewGuid().ToString("N")[..12];
        var created = await (await c.PostAsJsonAsync("/api/v1/sites", new { type, title, alias, privacy, templateCode = template, language, timeZone = "Asia/Ho_Chi_Minh" })).ReadJsonAsync();
        var lookup = await (await c.GetAsync($"/api/v1/sites/by-alias/{created.GetProperty("alias").GetString()}")).ReadJsonAsync();
        return lookup.GetProperty("site");
    }

    [Fact]
    public async Task Without_a_licence_BlueSite_is_invisible()
    {
        // The BlueSite licence is BlueID's "site.standard" (step B1): a person with BlueDrive only.
        var user = factory.BearerClient(FakeBlueId.Person.Member(["drive.standard"]));
        (await (await user.GetAsync("/api/v1/me/entitlements")).ReadJsonAsync()).GetProperty("sites").GetBoolean().Should().BeFalse();
        // Every BlueSite endpoint answers 404 (the product does not show it exists), even where a permission would answer 403.
        (await user.GetAsync("/api/v1/sites")).StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await user.PostAsJsonAsync("/api/v1/sites", new { type = "team", title = "X", alias = "x-site", privacy = "private" })).StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await user.GetAsync("/api/v1/sites/requests?pending=true")).StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await user.PostAsJsonAsync("/api/v1/sites/themes", new { name = "T" })).StatusCode.Should().Be(HttpStatusCode.NotFound);
        // BlueDrive itself is unchanged.
        (await user.GetAsync("/api/v1/workspaces")).StatusCode.Should().Be(HttpStatusCode.OK);

        // With the licence (BlueID "site.standard"), BlueSite is there.
        var licensed = factory.BearerClient(FakeBlueId.Person.Member(["drive.standard", "site.standard"]));
        (await licensed.GetAsync("/api/v1/sites")).StatusCode.Should().Be(HttpStatusCode.OK);
        (await (await licensed.GetAsync("/api/v1/me/entitlements")).ReadJsonAsync()).GetProperty("canCreateSites").GetBoolean().Should().BeTrue();
    }

    [Fact]
    public async Task A_site_from_a_template_runs_every_action_and_keeps_its_nodes()
    {
        await EnableSitesAsync(factory);
        var (owner, _, _) = await factory.CreateUserClientAsync("bien_tap");
        var (member, memberId, _) = await factory.CreateUserClientAsync("bien_tap");
        var site = await CreateSiteAsync(owner, "Dự án Alpha", template: "team-project", language: "vi");
        var siteId = site.GetProperty("id").GetGuid();
        var spaceId = site.GetProperty("spaceId").GetGuid();
        site.GetProperty("type").GetString().Should().Be("team");
        site.GetProperty("templateCode").GetString().Should().Be("team-project");
        site.GetProperty("theme").GetProperty("name").GetString().Should().Be("Teal");
        site.GetProperty("rights").GetProperty("manage").GetBoolean().Should().BeTrue();
        site.GetProperty("navigation").EnumerateArray().Select(n => n.GetProperty("title").GetString()).Should().Equal("Điều lệ dự án", "Theo dõi dự án", "Theo dõi vấn đề", "Lịch dự án", "Tài liệu", "Biên bản họp");

        var runs = (await (await owner.GetAsync($"/api/v1/sites/{siteId}/template-runs")).ReadJsonAsync()).EnumerateArray().ToList();
        runs.Should().ContainSingle();
        runs[0].GetProperty("status").GetString().Should().Be("succeeded", runs[0].GetProperty("log").ToString());
        runs[0].GetProperty("log").EnumerateArray().Select(e => e.GetProperty("outcome").GetString()).Should().OnlyContain(o => o == "done");

        // Libraries: Documents, Site Assets, the template's "Biên bản họp" with its column; folders in Documents.
        var contents = await (await owner.GetAsync($"/api/v1/sites/{siteId}/contents")).ReadJsonAsync();
        var libraries = contents.GetProperty("libraries").EnumerateArray().Select(l => l.GetProperty("name").GetString()).ToList();
        libraries.Should().Contain(["Tài sản site", "Biên bản họp"]);
        var meeting = contents.GetProperty("libraries").EnumerateArray().First(l => l.GetProperty("name").GetString() == "Biên bản họp").GetProperty("id").GetGuid();
        (await (await owner.GetAsync($"/api/v1/workspaces/{spaceId}/libraries/{meeting}/columns")).ReadJsonAsync()).EnumerateArray()
            .Select(c => c.GetProperty("name").GetString()).Should().Contain("Ngày họp");
        var top = await (await owner.GetAsync($"/api/v1/workspaces/{spaceId}/items")).ReadJsonAsync();
        top.ToString().Should().Contain("Kế hoạch").And.Contain("Báo cáo tiến độ");

        // Applying again skips what exists.
        var again = await (await owner.PostAsJsonAsync($"/api/v1/sites/{siteId}/template", new { templateId = runs[0].GetProperty("templateId").GetGuid() })).ReadJsonAsync();
        again.GetProperty("log").EnumerateArray().Where(e => e.GetProperty("verb").GetString() is "createLibrary" or "createFolder")
            .Select(e => e.GetProperty("outcome").GetString()).Should().OnlyContain(o => o == "skipped");

        // The "Trang của site" library is a node of the tree: a member change (projection) keeps it.
        var pagesLibrary = site.GetProperty("pagesLibraryId").GetGuid();
        (await owner.GetAsync($"/api/v1/items/{pagesLibrary}/effective-permissions")).StatusCode.Should().Be(HttpStatusCode.OK);
        (await member.GetAsync($"/api/v1/sites/{siteId}")).StatusCode.Should().Be(HttpStatusCode.NotFound, "a private site is hidden from people outside it");
        (await owner.PostAsJsonAsync($"/api/v1/workspaces/{spaceId}/members", new { userIds = new[] { memberId }, role = "editor" })).IsSuccessStatusCode.Should().BeTrue();
        var rights = await (await member.GetAsync($"/api/v1/items/{pagesLibrary}/effective-permissions")).ReadJsonAsync();
        rights.GetProperty("rights").EnumerateArray().Select(r => r.GetString()).Should().Contain("AddAndCustomizePages");
        (await member.GetAsync($"/api/v1/sites/{siteId}")).StatusCode.Should().Be(HttpStatusCode.OK);
    }

    /// <summary>SP-017: a template for each purpose SharePoint has one for; each makes its pages, lists, libraries and home page.</summary>
    [Fact]
    public async Task Every_built_in_template_makes_a_whole_site()
    {
        await EnableSitesAsync(factory);
        var (owner, _, _) = await factory.CreateUserClientAsync("bien_tap");
        var templates = (await (await owner.GetAsync("/api/v1/sites/templates")).ReadJsonAsync()).EnumerateArray().Where(t => t.GetProperty("isBuiltIn").GetBoolean()).ToList();
        templates.Select(t => t.GetProperty("code").GetString()).Should().BeEquivalentTo(BuiltInSiteTemplates.All.Select(t => t.Code));
        var problems = new List<string>();
        const string language = "vi"; // English names are checked by the unit test SiteTemplateTests
        foreach (var t in templates)
        {
            var code = t.GetProperty("code").GetString()!;
            var site = await CreateSiteAsync(owner, $"{code} {language}", type: t.GetProperty("type").GetString()!, template: code, language: language);
            var id = site.GetProperty("id").GetGuid();
            var run = (await (await owner.GetAsync($"/api/v1/sites/{id}/template-runs")).ReadJsonAsync()).EnumerateArray().Single();
            run.GetProperty("log").EnumerateArray().Where(e => e.GetProperty("outcome").GetString() != "done")
                .Select(e => $"{code} {language}: {e.GetProperty("verb")} {e.GetProperty("target")} — {e.GetProperty("message")}").ToList().ForEach(problems.Add);
            var home = await (await owner.GetAsync($"/api/v1/pages/{site.GetProperty("homePageId").GetGuid()}")).ReadJsonAsync();
            var content = home.GetProperty("content").ToString();
            content.Should().NotContain("\"$", code).And.NotContain("\"vi\"", code);
            home.GetProperty("summary").GetProperty("status").GetString().Should().Be("published", code);
        }
        problems.Should().BeEmpty();
    }

    [Fact]
    public async Task A_template_on_a_site_in_use_keeps_the_old_home_page_and_does_not_replace_it_twice()
    {
        await EnableSitesAsync(factory);
        var (owner, _, _) = await factory.CreateUserClientAsync("bien_tap");
        var site = await CreateSiteAsync(owner, "Hỗ trợ CNTT", language: "vi");
        var siteId = site.GetProperty("id").GetGuid();
        var homeId = site.GetProperty("homePageId").GetGuid();
        var templateId = BuiltInSiteTemplates.IdOf("team-helpdesk");

        var first = await (await owner.PostAsJsonAsync($"/api/v1/sites/{siteId}/template", new { templateId })).ReadJsonAsync();
        first.GetProperty("status").GetString().Should().Be("succeeded", first.GetProperty("log").ToString());
        (await (await owner.GetAsync($"/api/v1/pages/{homeId}")).ReadJsonAsync()).GetProperty("content").ToString().Should().Contain("Chúng tôi giúp gì được cho bạn?");
        var again = await (await owner.PostAsJsonAsync($"/api/v1/sites/{siteId}/template", new { templateId })).ReadJsonAsync();
        again.GetProperty("log").EnumerateArray().Single(e => e.GetProperty("verb").GetString() == "setHomePage").GetProperty("outcome").GetString().Should().Be("skipped");

        // The page as it was: one draft of the site; the page template is a template, not a page readers see.
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<BlueDrive.Infrastructure.Persistence.AppDbContext>();
        var pages = await db.Pages.AsNoTracking().Where(p => p.SiteId == siteId && p.DeletedAt == null).ToListAsync();
        var kept = pages.Should().ContainSingle(p => p.Title == "Trang chủ (trước khi áp mẫu)").Subject;
        kept.PublishedVersionId.Should().BeNull();
        kept.Content.Should().Contain("Chào mừng bạn đến với");
        pages.Should().ContainSingle(p => p.IsTemplate).Which.Title.Should().Be("Trang hỏi đáp");
        // Columns of a list from the template are in its default view.
        var store = await CreateSiteAsync(owner, "Cửa hàng 1", template: "team-store", language: "vi");
        var storeId = store.GetProperty("id").GetGuid();
        var stock = await db.Lists.AsNoTracking().SingleAsync(l => l.SiteId == storeId && l.Title == "Hàng tồn");
        (await db.LibraryViews.AsNoTracking().SingleAsync(v => v.LibraryId == stock.Id && v.IsDefault)).Columns.Should().Contain(["ma_hang", "so_luong_ton"]);
    }

    [Fact]
    public async Task Addresses_are_checked_unique_even_when_asked_at_the_same_time()
    {
        await EnableSitesAsync(factory);
        var clients = new List<HttpClient>();
        for (var i = 0; i < 3; i++) clients.Add((await factory.CreateUserClientAsync("bien_tap")).Client);
        (await (await clients[0].GetAsync("/api/v1/sites/alias-check?alias=Admin")).ReadJsonAsync()).GetProperty("available").GetBoolean().Should().BeFalse();
        (await (await clients[0].GetAsync("/api/v1/sites/alias-check?alias=.bad")).ReadJsonAsync()).GetProperty("available").GetBoolean().Should().BeFalse();
        var alias = "race-" + Guid.NewGuid().ToString("N")[..8];
        (await (await clients[0].GetAsync($"/api/v1/sites/alias-check?alias={alias.ToUpperInvariant()}")).ReadJsonAsync()).GetProperty("available").GetBoolean().Should().BeTrue();
        using var start = new SemaphoreSlim(0);
        var tasks = clients.Select(async c =>
        {
            await start.WaitAsync();
            return await c.PostAsJsonAsync("/api/v1/sites", new { type = "team", title = "Race", alias, privacy = "private" });
        }).ToList();
        start.Release(3);
        var results = await Task.WhenAll(tasks);
        results.Count(r => r.IsSuccessStatusCode).Should().Be(1);
        results.Where(r => !r.IsSuccessStatusCode).Should().OnlyContain(r => r.StatusCode == HttpStatusCode.Conflict);
        (await (await clients[0].GetAsync($"/api/v1/sites/alias-check?alias={alias}")).ReadJsonAsync()).GetProperty("available").GetBoolean().Should().BeFalse();
    }

    [Fact]
    public async Task Address_change_redirects_lock_and_trash_work_like_SharePoint()
    {
        await EnableSitesAsync(factory);
        var admin = await factory.AdminClientAsync();
        var (owner, _, _) = await factory.CreateUserClientAsync("bien_tap");
        var site = await CreateSiteAsync(owner, "Truyền thông", type: "communication", template: "comm-internal");
        var id = site.GetProperty("id").GetGuid();
        var oldAlias = site.GetProperty("alias").GetString();
        site.GetProperty("footer").GetProperty("enabled").GetBoolean().Should().BeTrue();
        site.GetProperty("header").GetProperty("layout").GetString().Should().Be("extended");

        // Only administrators change the address; the old one redirects.
        (await owner.PostAsJsonAsync($"/api/v1/sites/{id}/address", new { alias = "x" + oldAlias })).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        var newAlias = "news-" + Guid.NewGuid().ToString("N")[..8];
        (await admin.PostAsJsonAsync($"/api/v1/sites/{id}/address", new { alias = newAlias })).IsSuccessStatusCode.Should().BeTrue();
        var moved = await (await owner.GetAsync($"/api/v1/sites/by-alias/{oldAlias}")).ReadJsonAsync();
        moved.GetProperty("redirectTo").GetString().Should().Be(newAlias);
        (await (await owner.GetAsync($"/api/v1/sites/alias-check?alias={oldAlias}")).ReadJsonAsync()).GetProperty("available").GetBoolean().Should().BeFalse("the old address keeps redirecting");

        // Read only: reading works, writing answers 423; no access: nobody opens it.
        (await admin.PostAsJsonAsync($"/api/v1/sites/{id}/lock", new { state = "read_only" })).IsSuccessStatusCode.Should().BeTrue();
        var ro = (await (await owner.GetAsync($"/api/v1/sites/by-alias/{newAlias}")).ReadJsonAsync()).GetProperty("site");
        ro.GetProperty("lockState").GetString().Should().Be("read_only");
        ro.GetProperty("rights").GetProperty("design").GetBoolean().Should().BeFalse();
        (await owner.PutAsJsonAsync($"/api/v1/sites/{id}", new { title = "Mới", privacy = "private" })).StatusCode.Should().Be((HttpStatusCode)423);
        (await admin.PostAsJsonAsync($"/api/v1/sites/{id}/lock", new { state = "no_access" })).IsSuccessStatusCode.Should().BeTrue();
        var locked = await owner.GetAsync($"/api/v1/sites/by-alias/{newAlias}");
        locked.StatusCode.Should().Be(HttpStatusCode.Forbidden);
        var problem = JsonDocument.Parse(await locked.Content.ReadAsStringAsync()).RootElement;
        problem.GetProperty("code").GetString().Should().Be("site_locked");
        problem.TryGetProperty("redirectUrl", out _).Should().BeFalse();
        // S-113: the organisation's redirect address for such visits (https only).
        (await admin.PutAsJsonAsync("/api/v1/settings", new Dictionary<string, object> { ["bluesite.no_access_redirect_url"] = "http://khong-an-toan.example" }))
            .StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await admin.PutAsJsonAsync("/api/v1/settings", new Dictionary<string, object> { ["bluesite.no_access_redirect_url"] = "https://intranet.example/da-khoa" }))
            .IsSuccessStatusCode.Should().BeTrue();
        try
        {
            JsonDocument.Parse(await (await owner.GetAsync($"/api/v1/sites/by-alias/{newAlias}")).Content.ReadAsStringAsync()).RootElement.GetProperty("redirectUrl").GetString().Should().Be("https://intranet.example/da-khoa");
        }
        finally
        {
            (await admin.PutAsJsonAsync("/api/v1/settings", new Dictionary<string, object> { ["bluesite.no_access_redirect_url"] = "" })).IsSuccessStatusCode.Should().BeTrue();
        }
        (await owner.GetAsync($"/api/v1/sites/{id}")).StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await (await owner.GetAsync("/api/v1/sites")).ReadJsonAsync()).EnumerateArray().Should().NotContain(s => s.GetProperty("id").GetGuid() == id);
        (await admin.PostAsJsonAsync($"/api/v1/sites/{id}/lock", new { state = "none" })).IsSuccessStatusCode.Should().BeTrue();

        // Delete → trash (93 days), address reserved; administrators restore.
        (await owner.DeleteAsync($"/api/v1/sites/{id}")).StatusCode.Should().Be(HttpStatusCode.NoContent);
        (await owner.GetAsync($"/api/v1/sites/{id}")).StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await (await owner.GetAsync($"/api/v1/sites/alias-check?alias={newAlias}")).ReadJsonAsync()).GetProperty("available").GetBoolean().Should().BeFalse();
        (await owner.PostAsync($"/api/v1/sites/{id}/restore", null)).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await admin.PostAsync($"/api/v1/sites/{id}/restore", null)).StatusCode.Should().Be(HttpStatusCode.NoContent);
        (await owner.GetAsync($"/api/v1/sites/{id}")).StatusCode.Should().Be(HttpStatusCode.OK);
    }

    /// <summary>
    /// SharePoint's "Permanently delete" in Deleted sites: an administrator deletes a site in the trash for good (pages, lists, libraries with
    /// it) and its address is free again; owners cannot, and a site not deleted first is refused.
    /// </summary>
    [Fact]
    public async Task A_deleted_site_is_deleted_for_good_by_an_administrator()
    {
        await EnableSitesAsync(factory);
        var admin = await factory.AdminClientAsync();
        var (owner, _, _) = await factory.CreateUserClientAsync("bien_tap");
        var site = await CreateSiteAsync(owner, "Xoá hẳn");
        var id = site.GetProperty("id").GetGuid();
        var alias = site.GetProperty("alias").GetString();
        (await owner.PostAsJsonAsync($"/api/v1/sites/{id}/lists", new { title = "Danh sách" })).IsSuccessStatusCode.Should().BeTrue();
        (await owner.PostAsJsonAsync($"/api/v1/sites/{id}/pages", new { title = "Trang", layout = "article" })).IsSuccessStatusCode.Should().BeTrue();

        (await admin.DeleteAsync($"/api/v1/sites/{id}/purge")).StatusCode.Should().Be(HttpStatusCode.BadRequest, "only a site in the trash");
        (await owner.DeleteAsync($"/api/v1/sites/{id}")).StatusCode.Should().Be(HttpStatusCode.NoContent);
        (await owner.DeleteAsync($"/api/v1/sites/{id}/purge")).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await admin.DeleteAsync($"/api/v1/sites/{id}/purge")).StatusCode.Should().Be(HttpStatusCode.NoContent);

        (await admin.PostAsync($"/api/v1/sites/{id}/restore", null)).StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await (await owner.GetAsync($"/api/v1/sites/alias-check?alias={alias}")).ReadJsonAsync()).GetProperty("available").GetBoolean().Should().BeTrue();
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<BlueDrive.Infrastructure.Persistence.AppDbContext>();
        (await db.Workspaces.IgnoreQueryFilters().CountAsync(w => w.Id == site.GetProperty("spaceId").GetGuid())).Should().Be(0);
    }

    [Fact]
    public async Task Creation_policy_with_approval_makes_a_request_an_administrator_decides()
    {
        var admin = await factory.AdminClientAsync();
        await EnableSitesAsync(factory, creation: "approval");
        try
        {
            var (user, userId, _) = await factory.CreateUserClientAsync("bien_tap");
            var alias = "req-" + Guid.NewGuid().ToString("N")[..8];
            var created = await (await user.PostAsJsonAsync("/api/v1/sites", new { type = "team", title = "Phòng KH", alias, privacy = "private", reason = "Cần không gian" })).ReadJsonAsync();
            created.GetProperty("siteId").ValueKind.Should().Be(JsonValueKind.Null);
            var requestId = created.GetProperty("requestId").GetGuid();
            (await user.PostAsJsonAsync("/api/v1/sites", new { type = "team", title = "Lặp", alias, privacy = "private" })).StatusCode.Should().Be(HttpStatusCode.Conflict);
            (await user.GetAsync("/api/v1/sites/requests?pending=true")).StatusCode.Should().Be(HttpStatusCode.Forbidden);
            (await (await admin.GetAsync("/api/v1/sites/requests?pending=true")).ReadJsonAsync()).EnumerateArray().Should().Contain(r => r.GetProperty("id").GetGuid() == requestId);

            // Two administrators approve at once: one site.
            var decisions = await Task.WhenAll(admin.PostAsJsonAsync($"/api/v1/sites/requests/{requestId}/decision", new { approve = true }),
                (await factory.AdminClientAsync()).PostAsJsonAsync($"/api/v1/sites/requests/{requestId}/decision", new { approve = true }));
            decisions.Count(d => d.IsSuccessStatusCode).Should().Be(1);
            var site = (await (await user.GetAsync($"/api/v1/sites/by-alias/{alias}")).ReadJsonAsync()).GetProperty("site");
            site.GetProperty("rights").GetProperty("manage").GetBoolean().Should().BeTrue("the requester owns the approved site");
            (await (await user.GetAsync("/api/v1/sites/requests")).ReadJsonAsync()).EnumerateArray().Single(r => r.GetProperty("id").GetGuid() == requestId)
                .GetProperty("status").GetString().Should().Be("approved");
            _ = userId;
        }
        finally { await EnableSitesAsync(factory); }
    }

    [Fact]
    public async Task Look_navigation_and_audiences_are_saved_checked_and_trimmed_on_the_server()
    {
        await EnableSitesAsync(factory);
        var admin = await factory.AdminClientAsync();
        var (owner, _, _) = await factory.CreateUserClientAsync("bien_tap");
        var (reader, readerId, _) = await factory.CreateUserClientAsync("bien_tap");
        var site = await CreateSiteAsync(owner, "Cổng", privacy: "public");
        var id = site.GetProperty("id").GetGuid();
        // Public: everyone in the organisation reads it.
        (await reader.GetAsync($"/api/v1/sites/{id}")).StatusCode.Should().Be(HttpStatusCode.OK);
        (await reader.PutAsJsonAsync($"/api/v1/sites/{id}/navigation", new { area = "site", nodes = Array.Empty<object>() })).StatusCode.Should().Be(HttpStatusCode.Forbidden);

        var themes = (await (await owner.GetAsync("/api/v1/sites/themes")).ReadJsonAsync()).EnumerateArray().ToList();
        themes.Should().HaveCountGreaterThanOrEqualTo(8);
        var night = themes.First(t => t.GetProperty("name").GetString() == "Night").GetProperty("id").GetGuid();
        (await owner.PutAsJsonAsync($"/api/v1/sites/{id}/look", new
        {
            themeId = night, header = new { layout = "minimal", background = new { kind = "theme", themeColor = "soft" }, navigation = new { orientation = "horizontal", style = "mega" } },
            footer = new { enabled = false, layout = "simple" },
        })).StatusCode.Should().Be(HttpStatusCode.NoContent);
        (await owner.PutAsJsonAsync($"/api/v1/sites/{id}/look", new { themeId = night, header = new { layout = "huge" }, footer = new { } }))
            .StatusCode.Should().Be(HttpStatusCode.BadRequest);

        // A theme below WCAG AA contrast is refused; hidden themes are not offered.
        (await admin.PostAsJsonAsync("/api/v1/sites/themes", new { name = "Low " + Guid.NewGuid().ToString("N")[..4], palette = new { primary = "#eeeeee", onPrimary = "#ffffff", accent = "#000000", background = "#ffffff", text = "#999999", soft = "#ffffff", neutral = "#ffffff", link = "#aaaaaa" } }))
            .StatusCode.Should().Be(HttpStatusCode.BadRequest);

        // Navigation: 3 levels max, safe links only, audiences filtered on the server.
        var navGroup = "Nav " + Guid.NewGuid().ToString("N")[..6];
        var groupId = await factory.CreateGroupAsync(navGroup);
        object Link(string title, object[]? children = null, Guid[]? audiences = null) => new { title, url = "/sites/x", targetKind = "url", openInNewTab = false, audiences, children };
        (await owner.PutAsJsonAsync($"/api/v1/sites/{id}/navigation", new { area = "site", nodes = new[] { Link("A", [Link("B", [Link("C", [Link("D")])])]) } }))
            .StatusCode.Should().Be(HttpStatusCode.BadRequest, "4 levels");
        (await owner.PutAsJsonAsync($"/api/v1/sites/{id}/navigation", new { area = "site", nodes = new[] { new { title = "Xấu", url = "javascript:alert(1)", targetKind = "url" } } }))
            .StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await owner.PutAsJsonAsync($"/api/v1/sites/{id}/navigation", new
        {
            area = "site", nodes = new[] { Link("Mọi người", [Link("Con")]), Link("Chỉ nhóm", audiences: [groupId]) },
        })).IsSuccessStatusCode.Should().BeTrue();
        var seen = (await (await reader.GetAsync($"/api/v1/sites/{id}")).ReadJsonAsync()).GetProperty("navigation").EnumerateArray().Select(n => n.GetProperty("title").GetString());
        seen.Should().Equal("Mọi người");
        (await (await owner.GetAsync($"/api/v1/sites/{id}/navigation?area=site")).ReadJsonAsync()).EnumerateArray().Should().HaveCount(2, "the editor sees every link");
        await factory.AddToGroupAsync(groupId, readerId);
        (await (await reader.GetAsync($"/api/v1/sites/{id}")).ReadJsonAsync()).GetProperty("navigation").EnumerateArray().Should().HaveCount(2);

        // Follow → in "followed"; a visit → in "frequent".
        (await reader.PostAsync($"/api/v1/sites/{id}/follow", null)).StatusCode.Should().Be(HttpStatusCode.NoContent);
        (await (await reader.GetAsync("/api/v1/sites?kind=followed")).ReadJsonAsync()).EnumerateArray().Should().Contain(s => s.GetProperty("id").GetGuid() == id);
        await reader.GetAsync($"/api/v1/sites/by-alias/{site.GetProperty("alias").GetString()}");
        (await (await reader.GetAsync("/api/v1/sites?kind=frequent")).ReadJsonAsync()).EnumerateArray().Should().Contain(s => s.GetProperty("id").GetGuid() == id);

        // Private again: the reader loses access.
        (await owner.PutAsJsonAsync($"/api/v1/sites/{id}", new { title = "Cổng", privacy = "private" })).StatusCode.Should().Be(HttpStatusCode.NoContent);
        (await reader.GetAsync($"/api/v1/sites/{id}")).StatusCode.Should().Be(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task Suggested_sites_are_those_others_use_that_I_never_opened()
    {
        await EnableSitesAsync(factory);
        var (owner, _, _) = await factory.CreateUserClientAsync("bien_tap");
        var (fan, _, _) = await factory.CreateUserClientAsync("chi_xem");
        var (reader, _, _) = await factory.CreateUserClientAsync("chi_xem");
        var busy = await CreateSiteAsync(owner, "Site đông người", privacy: "public");
        var quiet = await CreateSiteAsync(owner, "Site vắng", privacy: "public");
        await fan.GetAsync($"/api/v1/sites/by-alias/{busy.GetProperty("alias").GetString()}");
        await fan.PostAsync($"/api/v1/sites/{busy.GetProperty("id").GetGuid()}/follow", null);

        var ids = (await (await reader.GetAsync("/api/v1/sites?kind=suggested")).ReadJsonAsync()).EnumerateArray().Select(x => x.GetProperty("id").GetGuid()).ToList();
        ids.Should().Contain(busy.GetProperty("id").GetGuid()).And.Contain(quiet.GetProperty("id").GetGuid());
        ids.IndexOf(busy.GetProperty("id").GetGuid()).Should().BeLessThan(ids.IndexOf(quiet.GetProperty("id").GetGuid()), "more people visit and follow it");

        // Once visited, it is no longer a suggestion (it is in "frequent").
        await reader.GetAsync($"/api/v1/sites/by-alias/{busy.GetProperty("alias").GetString()}");
        (await (await reader.GetAsync("/api/v1/sites?kind=suggested")).ReadJsonAsync()).EnumerateArray().Select(x => x.GetProperty("id").GetGuid())
            .Should().NotContain(busy.GetProperty("id").GetGuid());
        (await (await fan.GetAsync("/api/v1/sites?kind=suggested")).ReadJsonAsync()).EnumerateArray().Select(x => x.GetProperty("id").GetGuid())
            .Should().NotContain(busy.GetProperty("id").GetGuid(), "the fan follows it");
    }

    [Fact]
    public async Task Only_site_owners_share_when_the_site_says_so()
    {
        // SP-040: Site settings › Sharing — "only site owners can share files, folders and the site".
        await EnableSitesAsync(factory);
        var (owner, _, _) = await factory.CreateUserClientAsync("bien_tap");
        var (member, memberId, _) = await factory.CreateUserClientAsync("bien_tap");
        var (_, friendId, _) = await factory.CreateUserClientAsync("bien_tap");
        var site = await CreateSiteAsync(owner, "Chia sẻ chặt");
        var spaceId = site.GetProperty("spaceId").GetGuid();
        (await owner.PostAsJsonAsync($"/api/v1/workspaces/{spaceId}/members", new { userIds = new[] { memberId }, role = "editor" })).IsSuccessStatusCode.Should().BeTrue();
        var file = (await StorageTests.UploadAsync(member, spaceId, null, "bien-ban.txt", System.Text.Encoding.UTF8.GetBytes("x"))).GetProperty("fileId").GetGuid();
        var levels = (await (await owner.GetAsync("/api/v1/permission-levels")).ReadJsonAsync()).EnumerateArray().ToDictionary(l => l.GetProperty("code").GetString()!, l => l.GetProperty("id").GetGuid());
        object Grant() => new { targets = new[] { new { kind = "user", id = friendId } }, levelId = levels["viewer"], notify = false };

        (await (await member.GetAsync($"/api/v1/workspaces/{spaceId}/sharing-policy")).ReadJsonAsync()).GetProperty("canEdit").GetBoolean().Should().BeFalse();
        (await member.PutAsJsonAsync($"/api/v1/workspaces/{spaceId}/sharing-policy", new { external = (string?)null, membersShareOutside = false, allowItemSharing = false, accessRequestDeciders = "space_owners" }))
            .IsSuccessStatusCode.Should().BeFalse("members do not change the site's sharing settings");
        (await (await owner.GetAsync($"/api/v1/workspaces/{spaceId}/sharing-policy")).ReadJsonAsync()).GetProperty("canEdit").GetBoolean().Should().BeTrue();
        (await owner.PutAsJsonAsync($"/api/v1/workspaces/{spaceId}/sharing-policy", new { external = (string?)null, membersShareOutside = false, allowItemSharing = false, accessRequestDeciders = "space_owners" }))
            .StatusCode.Should().Be(HttpStatusCode.NoContent);

        (await member.PostAsJsonAsync($"/api/v1/items/{file}/permissions", Grant())).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await member.PostAsJsonAsync("/api/v1/share-links", new { resourceType = "file", resourceId = file, scope = "organization", levelId = levels["viewer"], allowDownload = true })).IsSuccessStatusCode.Should().BeFalse("a link for the organization shares outside the site");
        (await owner.PostAsJsonAsync($"/api/v1/items/{file}/permissions", Grant())).IsSuccessStatusCode.Should().BeTrue("site owners still share");
    }
    [Fact]
    public async Task Site_owners_see_what_each_folder_takes()
    {
        // SP-054: storage metrics of the site — each folder with everything below it, largest first, opening a folder goes down.
        await EnableSitesAsync(factory);
        var (owner, _, _) = await factory.CreateUserClientAsync("bien_tap");
        var (member, memberId, _) = await factory.CreateUserClientAsync("bien_tap");
        var site = await CreateSiteAsync(owner, "Dung lượng");
        var spaceId = site.GetProperty("spaceId").GetGuid();
        (await owner.PostAsJsonAsync($"/api/v1/workspaces/{spaceId}/members", new { userIds = new[] { memberId }, role = "editor" })).IsSuccessStatusCode.Should().BeTrue();
        async Task<Guid> Folder(Guid? parent, string name) =>
            (await (await owner.PostAsJsonAsync("/api/v1/folders", new { workspaceId = spaceId, parentId = parent, name })).ReadJsonAsync()).GetProperty("id").GetGuid();
        static byte[] Text(int n) => System.Text.Encoding.ASCII.GetBytes(new string('a', n));
        var reports = await Folder(null, "Báo cáo");
        var y2025 = await Folder(reports, "2025");
        var small = await Folder(null, "Nhỏ");
        await StorageTests.UploadAsync(owner, spaceId, y2025, "nam.txt", Text(3000));
        await StorageTests.UploadAsync(owner, spaceId, reports, "tong.txt", Text(1000));
        await StorageTests.UploadAsync(owner, spaceId, small, "it.txt", Text(10));
        var loose = (await StorageTests.UploadAsync(owner, spaceId, null, "le.txt", Text(2000))).GetProperty("fileId").GetGuid();

        var top = await (await owner.GetAsync($"/api/v1/storage/folders?workspaceId={spaceId}")).ReadJsonAsync();
        var rows = top.GetProperty("items").GetProperty("items").EnumerateArray()
            .Select(r => (Name: r.GetProperty("item").GetProperty("name").GetString(), Bytes: r.GetProperty("totalBytes").GetInt64(), Files: r.GetProperty("files").GetInt32())).ToList();
        rows.Where(r => r.Name is "Báo cáo" or "le.txt" or "Nhỏ").Should().Equal(("Báo cáo", 4000L, 2), ("le.txt", 2000L, 1), ("Nhỏ", 10L, 1));
        top.GetProperty("bytes").GetInt64().Should().BeGreaterThanOrEqualTo(6010);

        var inside = await (await owner.GetAsync($"/api/v1/storage/folders?workspaceId={spaceId}&folderId={reports}")).ReadJsonAsync();
        inside.GetProperty("bytes").GetInt64().Should().Be(4000);
        inside.GetProperty("path").EnumerateArray().Select(c => c.GetProperty("name").GetString()).Skip(1).Should().Equal("Báo cáo");
        inside.GetProperty("items").GetProperty("items").EnumerateArray().Select(r => r.GetProperty("item").GetProperty("name").GetString()).Should().Equal("2025", "tong.txt");

        // A deleted file no longer counts; members without "manage" do not see the metrics.
        (await owner.PostAsJsonAsync("/api/v1/items/delete", new { items = new[] { new { type = "file", id = loose } } })).IsSuccessStatusCode.Should().BeTrue();
        (await (await owner.GetAsync($"/api/v1/storage/folders?workspaceId={spaceId}")).ReadJsonAsync()).GetProperty("items").GetProperty("items").EnumerateArray()
            .Should().NotContain(r => r.GetProperty("item").GetProperty("id").GetGuid() == loose);
        (await member.GetAsync($"/api/v1/storage/folders?workspaceId={spaceId}")).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await owner.GetAsync($"/api/v1/storage/folders?workspaceId={spaceId}&folderId={Guid.NewGuid()}")).StatusCode.Should().Be(HttpStatusCode.NotFound);
    }

    /// <summary>
    /// SP-053: the classification label is chosen when the site is made (the create dialog): the site carries it and new files in
    /// the site get it; an unknown label is refused.
    /// </summary>
    [Fact]
    public async Task A_site_made_with_a_classification_label_gives_it_to_its_new_files()
    {
        await EnableSitesAsync(factory);
        var (owner, _, _) = await factory.CreateUserClientAsync("bien_tap");
        var labels = (await (await owner.GetAsync("/api/v1/labels")).ReadJsonAsync()).EnumerateArray().ToDictionary(l => l.GetProperty("name").GetString()!, l => l.GetProperty("id").GetGuid());
        var restricted = labels["Hạn chế"];

        var alias = "lbl" + Guid.NewGuid().ToString("N")[..12];
        (await owner.PostAsJsonAsync("/api/v1/sites", new { type = "team", title = "Hồ sơ nhân sự", alias, privacy = "private", language = "vi", classificationLabelId = restricted }))
            .EnsureSuccessStatusCode();
        var site = (await (await owner.GetAsync($"/api/v1/sites/by-alias/{alias}")).ReadJsonAsync()).GetProperty("site");
        site.GetProperty("classificationLabelId").GetGuid().Should().Be(restricted);

        var file = (await StorageTests.UploadAsync(owner, site.GetProperty("spaceId").GetGuid(), null, "hop-dong.txt", System.Text.Encoding.UTF8.GetBytes("x"))).GetProperty("fileId").GetGuid();
        (await (await owner.GetAsync($"/api/v1/items/{file}/label")).ReadJsonAsync()).GetProperty("label").GetProperty("id").GetGuid().Should().Be(restricted);

        (await owner.PostAsJsonAsync("/api/v1/sites", new { type = "team", title = "Sai nhãn", alias = "lbl" + Guid.NewGuid().ToString("N")[..12], privacy = "private", classificationLabelId = Guid.NewGuid() }))
            .StatusCode.Should().Be(HttpStatusCode.BadRequest);
    }
}
