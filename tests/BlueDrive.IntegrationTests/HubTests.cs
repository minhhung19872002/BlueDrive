using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using BlueDrive.IntegrationTests.Infrastructure;
using FluentAssertions;

namespace BlueDrive.IntegrationTests;

/// <summary>BlueSite Phase 5: hubs, home site, global navigation, site directory (spec 6.7; S-701 … S-705).</summary>
[Collection(ApiCollection.Name)]
public class HubTests(ApiFactory factory)
{
    private static object Nav(string title, string url, Guid[]? audiences = null) => new { title, targetKind = "url", url, openInNewTab = false, audiences = audiences ?? [], children = Array.Empty<object>() };

    [Fact]
    public async Task Sites_join_a_hub_get_its_navigation_and_theme_and_its_news()
    {
        await SiteTests.EnableSitesAsync(factory);
        var admin = await factory.AdminClientAsync();
        var (owner, ownerId, _) = await factory.CreateUserClientAsync("bien_tap");
        var (other, _, _) = await factory.CreateUserClientAsync("bien_tap");
        var hub = await SiteTests.CreateSiteAsync(owner, "Hub khối", type: "communication", privacy: "public");
        var hubId = hub.GetProperty("id").GetGuid();
        var member = await SiteTests.CreateSiteAsync(owner, "Phòng A");
        var memberId = member.GetProperty("id").GetGuid();

        (await owner.PutAsJsonAsync($"/api/v1/sites/{hubId}/hub-registration", new { on = true })).StatusCode.Should().Be(HttpStatusCode.Forbidden, "only site administrators register hubs");
        (await admin.PutAsJsonAsync($"/api/v1/sites/{hubId}/hub-registration", new { on = true })).StatusCode.Should().Be(HttpStatusCode.NoContent);
        (await owner.PutAsJsonAsync($"/api/v1/sites/{hubId}/navigation", new { area = "hub", nodes = new[] { Nav("Quy chế", "https://example.org/quy-che") } }))
            .IsSuccessStatusCode.Should().BeTrue();
        (await owner.PutAsJsonAsync($"/api/v1/sites/{memberId}/hub", new { hubId })).StatusCode.Should().Be(HttpStatusCode.NoContent);

        var lookup = await (await owner.GetAsync($"/api/v1/sites/by-alias/{member.GetProperty("alias").GetString()}")).ReadJsonAsync();
        var site = lookup.GetProperty("site");
        site.GetProperty("hubId").GetGuid().Should().Be(hubId);
        site.GetProperty("hub").GetProperty("navigation").EnumerateArray().Select(n => n.GetProperty("title").GetString()).Should().Equal("Quy chế");
        site.GetProperty("theme").GetProperty("id").GetGuid().Should().Be(hub.GetProperty("theme").GetProperty("id").GetGuid(), "sites take the hub's theme");

        await NewsTests.PublishNewsAsync(owner, memberId, "Tin phòng A");
        var hubNews = await (await owner.GetAsync($"/api/v1/news?source=hub&siteIds={hubId}")).ReadJsonAsync();
        hubNews.EnumerateArray().Select(n => n.GetProperty("title").GetString()).Should().Contain("Tin phòng A");

        // Hub permissions: once set, only those principals (and hub managers, administrators) associate sites.
        (await admin.PutAsJsonAsync($"/api/v1/hubs/{hubId}/permissions", new { principalIds = new[] { ownerId } })).StatusCode.Should().Be(HttpStatusCode.NoContent);
        var otherSite = await SiteTests.CreateSiteAsync(other, "Phòng B");
        (await other.PutAsJsonAsync($"/api/v1/sites/{otherSite.GetProperty("id").GetGuid()}/hub", new { hubId })).StatusCode.Should().BeOneOf(HttpStatusCode.Forbidden, HttpStatusCode.NotFound);

        // Directory filtered by hub.
        var directory = await (await owner.GetAsync($"/api/v1/sites?hubId={hubId}")).ReadJsonAsync();
        directory.EnumerateArray().Select(s => s.GetProperty("id").GetGuid()).Should().BeEquivalentTo([hubId, memberId]);

        // Unregistering detaches the sites.
        (await admin.PutAsJsonAsync($"/api/v1/sites/{hubId}/hub-registration", new { on = false })).StatusCode.Should().Be(HttpStatusCode.NoContent);
        var after = await (await owner.GetAsync($"/api/v1/sites/by-alias/{member.GetProperty("alias").GetString()}")).ReadJsonAsync();
        after.GetProperty("site").GetProperty("hubId").ValueKind.Should().Be(JsonValueKind.Null);
    }

    [Fact]
    public async Task The_hub_events_roll_up_the_events_its_reader_may_see_in_every_hub_site()
    {
        const string readerLevel = "0193f000-0000-7000-8000-000000000006";
        await SiteTests.EnableSitesAsync(factory);
        var admin = await factory.AdminClientAsync();
        var (owner, _, _) = await factory.CreateUserClientAsync("bien_tap");
        var (reader, readerId, _) = await factory.CreateUserClientAsync("chi_xem");
        var hub = await SiteTests.CreateSiteAsync(owner, "Hub sự kiện");
        var hubId = hub.GetProperty("id").GetGuid();
        var open = await SiteTests.CreateSiteAsync(owner, "Phòng mở");
        var closed = await SiteTests.CreateSiteAsync(owner, "Phòng kín");
        (await admin.PutAsJsonAsync($"/api/v1/sites/{hubId}/hub-registration", new { on = true })).StatusCode.Should().Be(HttpStatusCode.NoContent);
        foreach (var site in new[] { open, closed })
            (await owner.PutAsJsonAsync($"/api/v1/sites/{site.GetProperty("id").GetGuid()}/hub", new { hubId })).StatusCode.Should().Be(HttpStatusCode.NoContent);
        foreach (var site in new[] { hub, open })
            (await owner.PostAsJsonAsync($"/api/v1/items/{site.GetProperty("spaceId").GetGuid()}/permissions",
                new { targets = new[] { new { kind = "user", id = readerId } }, levelId = readerLevel, notify = false })).IsSuccessStatusCode.Should().BeTrue();

        var day = DateTime.UtcNow.Date.AddHours(2);
        async Task<Guid> EventAsync(JsonElement site, string title, int inDays)
        {
            var siteId = site.GetProperty("id").GetGuid();
            var lists = await (await owner.GetAsync($"/api/v1/sites/{siteId}/lists")).ReadJsonAsync();
            var list = lists.EnumerateArray().Where(l => l.GetProperty("title").GetString() == "Lịch").Select(l => l.GetProperty("id").GetGuid()).FirstOrDefault();
            if (list == Guid.Empty)
                list = (await (await owner.PostAsJsonAsync($"/api/v1/sites/{siteId}/lists", new { title = "Lịch", template = "events" })).ReadJsonAsync()).GetProperty("id").GetGuid();
            var start = day.AddDays(inDays);
            return (await (await owner.PostAsJsonAsync($"/api/v1/lists/{list}/items", new
            {
                values = new { title, start = start.ToString("O"), end = start.AddHours(1).ToString("O") },
            })).ReadJsonAsync()).GetProperty("id").GetGuid();
        }
        await EventAsync(hub, "Hội nghị toàn khối", 5);
        await EventAsync(open, "Tập huấn phòng mở", 2);
        await EventAsync(open, "Đã qua", -3);
        var hidden = await EventAsync(open, "Họp riêng", 1);
        (await owner.PostAsync($"/api/v1/items/{hidden}/inheritance?copy=false", null)).IsSuccessStatusCode.Should().BeTrue();
        await EventAsync(closed, "Việc của phòng kín", 1);

        var events = await (await reader.GetAsync($"/api/v1/hubs/{hubId}/events?take=10")).ReadJsonAsync();
        events.EnumerateArray().Select(e => e.GetProperty("title").GetString()).Should().Equal(["Tập huấn phòng mở", "Hội nghị toàn khối"],
            "upcoming events of the hub's sites in start order, without the reader's hidden item, past events or the site they cannot open");
        events.EnumerateArray().Select(e => e.GetProperty("siteAlias").GetString()).Should().Equal(open.GetProperty("alias").GetString(), hub.GetProperty("alias").GetString());
        (await (await owner.GetAsync($"/api/v1/hubs/{hubId}/events?take=1")).ReadJsonAsync()).GetArrayLength().Should().Be(1);
        (await reader.GetAsync($"/api/v1/hubs/{open.GetProperty("id").GetGuid()}/events")).StatusCode.Should().Be(HttpStatusCode.NotFound, "a site that is not a hub");
    }

    [Fact]
    public async Task Hubs_nest_at_most_three_levels_without_cycles()
    {
        await SiteTests.EnableSitesAsync(factory);
        var admin = await factory.AdminClientAsync();
        var ids = new List<Guid>();
        for (var i = 1; i <= 4; i++)
        {
            var s = await SiteTests.CreateSiteAsync(admin, $"Hub cấp {i}");
            var id = s.GetProperty("id").GetGuid();
            (await admin.PutAsJsonAsync($"/api/v1/sites/{id}/hub-registration", new { on = true })).IsSuccessStatusCode.Should().BeTrue();
            ids.Add(id);
        }
        (await admin.PutAsJsonAsync($"/api/v1/sites/{ids[1]}/hub", new { hubId = ids[0] })).StatusCode.Should().Be(HttpStatusCode.NoContent);
        (await admin.PutAsJsonAsync($"/api/v1/sites/{ids[2]}/hub", new { hubId = ids[1] })).StatusCode.Should().Be(HttpStatusCode.NoContent);
        (await admin.PutAsJsonAsync($"/api/v1/sites/{ids[3]}/hub", new { hubId = ids[2] })).StatusCode.Should().Be(HttpStatusCode.BadRequest, "a fourth level");
        (await admin.PutAsJsonAsync($"/api/v1/sites/{ids[0]}/hub", new { hubId = ids[2] })).StatusCode.Should().Be(HttpStatusCode.BadRequest, "a cycle");
    }

    [Fact]
    public async Task The_home_site_carries_the_global_navigation_trimmed_by_audiences()
    {
        await SiteTests.EnableSitesAsync(factory);
        var admin = await factory.AdminClientAsync();
        var (user, _, _) = await factory.CreateUserClientAsync("chi_xem");
        var team = await SiteTests.CreateSiteAsync(admin, "Không phải cổng");
        (await admin.PutAsJsonAsync($"/api/v1/sites/{team.GetProperty("id").GetGuid()}/home-site", new { on = true })).StatusCode.Should().Be(HttpStatusCode.BadRequest);
        var portal = await SiteTests.CreateSiteAsync(admin, "Cổng nội bộ", type: "communication", privacy: "public");
        var portalId = portal.GetProperty("id").GetGuid();
        (await admin.PutAsJsonAsync($"/api/v1/sites/{portalId}/home-site", new { on = true })).StatusCode.Should().Be(HttpStatusCode.NoContent);
        var group = await factory.CreateGroupAsync($"Ban giám đốc {Guid.NewGuid():N}");
        (await admin.PutAsJsonAsync("/api/v1/global-navigation", new { nodes = new[] { Nav("Nhân sự", "https://example.org/hr"), Nav("Bảng lương", "https://example.org/pay", [group]) } }))
            .IsSuccessStatusCode.Should().BeTrue();
        (await user.PutAsJsonAsync("/api/v1/global-navigation", new { nodes = Array.Empty<object>() })).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        var nav = await (await user.GetAsync("/api/v1/global-navigation")).ReadJsonAsync();
        nav.GetProperty("nodes").EnumerateArray().Select(n => n.GetProperty("title").GetString()).Should().Equal("Nhân sự");
        nav.GetProperty("homeSiteId").GetGuid().Should().Be(portalId);
        (await admin.PutAsJsonAsync($"/api/v1/sites/{portalId}/home-site", new { on = false })).IsSuccessStatusCode.Should().BeTrue();
    }

    [Fact]
    public async Task A_template_creates_lists_and_joins_a_hub()
    {
        await SiteTests.EnableSitesAsync(factory);
        var admin = await factory.AdminClientAsync();
        var (owner, _, _) = await factory.CreateUserClientAsync("bien_tap");
        var hub = await SiteTests.CreateSiteAsync(owner, "Hub mẫu", type: "communication", privacy: "public");
        (await admin.PutAsJsonAsync($"/api/v1/sites/{hub.GetProperty("id").GetGuid()}/hub-registration", new { on = true })).StatusCode.Should().Be(HttpStatusCode.NoContent);
        var actions = JsonSerializer.SerializeToElement(new object[]
        {
            new { verb = "createList", titles = new { en = "Issues", vi = "Sự cố" }, template = "issues", inNavigation = true },
            new { verb = "joinHubSite", hubAlias = hub.GetProperty("alias").GetString() },
        });
        var code = $"t{Guid.NewGuid():N}"[..12];
        var templateResponse = await admin.PostAsJsonAsync("/api/v1/sites/templates", new { code, name = "Phòng có sự cố", type = "team", actions });
        templateResponse.IsSuccessStatusCode.Should().BeTrue(await templateResponse.Content.ReadAsStringAsync());
        var templateId = await templateResponse.Content.ReadFromJsonAsync<Guid>();
        var site = await SiteTests.CreateSiteAsync(owner, "Phòng mẫu", language: "vi");
        var siteId = site.GetProperty("id").GetGuid();
        var run = await (await owner.PostAsJsonAsync($"/api/v1/sites/{siteId}/template", new { templateId })).ReadJsonAsync();
        run.GetProperty("status").GetString().Should().Be("succeeded", run.ToString());
        var lists = await (await owner.GetAsync($"/api/v1/sites/{siteId}/lists")).ReadJsonAsync();
        lists.EnumerateArray().Should().Contain(l => l.GetProperty("title").GetString() == "Sự cố");
        var after = await (await owner.GetAsync($"/api/v1/sites/{siteId}")).ReadJsonAsync();
        after.GetProperty("hub").GetProperty("id").GetGuid().Should().Be(hub.GetProperty("id").GetGuid());
    }
}
