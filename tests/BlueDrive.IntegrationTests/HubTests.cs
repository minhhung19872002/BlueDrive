using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using BlueDrive.Application.Features.Access;
using BlueDrive.IntegrationTests.Infrastructure;
using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;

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

    /// <summary>SP-047: a hub that wants an approval — the site joins once a hub owner says yes; asking again, cancelling, declining.</summary>
    [Fact]
    public async Task Joining_a_hub_waits_for_its_owners_when_the_hub_wants_an_approval()
    {
        await SiteTests.EnableSitesAsync(factory);
        var admin = await factory.AdminClientAsync();
        var (hubOwner, _, _) = await factory.CreateUserClientAsync("bien_tap");
        var (siteOwner, _, _) = await factory.CreateUserClientAsync("bien_tap");
        var hub = await SiteTests.CreateSiteAsync(hubOwner, "Hub có duyệt", type: "communication", privacy: "public");
        var hubId = hub.GetProperty("id").GetGuid();
        (await admin.PutAsJsonAsync($"/api/v1/sites/{hubId}/hub-registration", new { on = true })).StatusCode.Should().Be(HttpStatusCode.NoContent);
        (await siteOwner.PutAsJsonAsync($"/api/v1/hubs/{hubId}/approval", new { on = true })).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await hubOwner.PutAsJsonAsync($"/api/v1/hubs/{hubId}/approval", new { on = true })).StatusCode.Should().Be(HttpStatusCode.NoContent);
        var site = await SiteTests.CreateSiteAsync(siteOwner, "Phòng xin gắn");
        var siteId = site.GetProperty("id").GetGuid();
        async Task<string?> HubOfSiteAsync() => (await (await siteOwner.GetAsync($"/api/v1/sites/{siteId}")).ReadJsonAsync()).GetProperty("hubId") is { ValueKind: JsonValueKind.String } h ? h.GetString() : null;
        async Task<List<JsonElement>> WaitingAsync() => (await (await hubOwner.GetAsync($"/api/v1/hubs/{hubId}/join-requests")).ReadJsonAsync()).EnumerateArray().ToList();
        async Task<List<string>> NotesAsync(HttpClient c) => (await (await c.GetAsync("/api/v1/notifications")).ReadJsonAsync()).GetProperty("items").EnumerateArray()
            .Where(n => n.GetProperty("type").GetString() == "hub_join").Select(n => n.GetProperty("title").GetString()!).ToList();

        // Asked twice: one request, one notice.
        for (var i = 0; i < 2; i++)
            (await siteOwner.PutAsJsonAsync($"/api/v1/sites/{siteId}/hub", new { hubId })).StatusCode.Should().Be(HttpStatusCode.Accepted);
        (await HubOfSiteAsync()).Should().BeNull("the hub's owners have not answered");
        var request = (await WaitingAsync()).Should().ContainSingle().Subject;
        request.GetProperty("siteTitle").GetString().Should().Be("Phòng xin gắn");
        (await NotesAsync(hubOwner)).Should().ContainSingle(n => n.Contains("Phòng xin gắn"));
        (await siteOwner.GetAsync($"/api/v1/hubs/{hubId}/join-requests")).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        var decision = $"/api/v1/hubs/{hubId}/join-requests/{request.GetProperty("id").GetGuid()}/decision";
        (await siteOwner.PostAsJsonAsync(decision, new { approve = true })).StatusCode.Should().Be(HttpStatusCode.Forbidden, "nobody approves their own site");

        // Declined: told why, still outside; decided once.
        (await hubOwner.PostAsJsonAsync(decision, new { approve = false, note = "Chưa đúng khối" })).StatusCode.Should().Be(HttpStatusCode.NoContent);
        (await hubOwner.PostAsJsonAsync(decision, new { approve = true })).StatusCode.Should().Be(HttpStatusCode.Conflict);
        (await HubOfSiteAsync()).Should().BeNull();
        (await NotesAsync(siteOwner)).Should().ContainSingle(n => n.Contains("từ chối"));

        // Cancelled by the site's owner.
        (await siteOwner.PutAsJsonAsync($"/api/v1/sites/{siteId}/hub", new { hubId })).StatusCode.Should().Be(HttpStatusCode.Accepted);
        (await (await siteOwner.GetAsync($"/api/v1/sites/{siteId}/hub-requests")).ReadJsonAsync()).EnumerateArray().Should().ContainSingle();
        (await siteOwner.DeleteAsync($"/api/v1/sites/{siteId}/hub-requests")).StatusCode.Should().Be(HttpStatusCode.NoContent);
        (await WaitingAsync()).Should().BeEmpty();

        // Approved: joined.
        (await siteOwner.PutAsJsonAsync($"/api/v1/sites/{siteId}/hub", new { hubId })).StatusCode.Should().Be(HttpStatusCode.Accepted);
        var last = (await WaitingAsync()).Single().GetProperty("id").GetGuid();
        (await hubOwner.PostAsJsonAsync($"/api/v1/hubs/{hubId}/join-requests/{last}/decision", new { approve = true })).StatusCode.Should().Be(HttpStatusCode.NoContent);
        (await HubOfSiteAsync()).Should().Be(hubId.ToString());
        (await WaitingAsync()).Should().BeEmpty();

        // A hub owner's own site joins at once.
        var own = await SiteTests.CreateSiteAsync(hubOwner, "Phòng của chủ hub");
        (await hubOwner.PutAsJsonAsync($"/api/v1/sites/{own.GetProperty("id").GetGuid()}/hub", new { hubId })).StatusCode.Should().Be(HttpStatusCode.NoContent);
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

    /// <summary>SP-049: the hub's visitors read the hub and the joined sites that accept them — people and groups, and no longer than that.</summary>
    [Fact]
    public async Task Visitors_of_a_hub_read_the_sites_that_accept_them()
    {
        await SiteTests.EnableSitesAsync(factory);
        var admin = await factory.AdminClientAsync();
        var (hubOwner, _, _) = await factory.CreateUserClientAsync("bien_tap");
        var (siteOwner, _, _) = await factory.CreateUserClientAsync("bien_tap");
        var (visitor, visitorId, _) = await factory.CreateUserClientAsync("chi_xem");
        var (grouped, groupedId, _) = await factory.CreateUserClientAsync("chi_xem");
        var (outsider, _, _) = await factory.CreateUserClientAsync("chi_xem");
        var groupId = await factory.CreateGroupAsync("Nhóm khách hub", groupedId);
        var hubId = (await SiteTests.CreateSiteAsync(hubOwner, "Hub khách xem", type: "communication", privacy: "private")).GetProperty("id").GetGuid();
        (await admin.PutAsJsonAsync($"/api/v1/sites/{hubId}/hub-registration", new { on = true })).StatusCode.Should().Be(HttpStatusCode.NoContent);
        var site = await SiteTests.CreateSiteAsync(siteOwner, "Phòng kín", privacy: "private");
        var siteId = site.GetProperty("id").GetGuid();
        // Joined by an administrator: the site's owner cannot open the private hub.
        (await admin.PutAsJsonAsync($"/api/v1/sites/{siteId}/hub", new { hubId })).StatusCode.Should().Be(HttpStatusCode.NoContent);

        async Task<bool> Reads(HttpClient who, Guid id) => (await who.GetAsync($"/api/v1/sites/{id}")).IsSuccessStatusCode;
        Task<HttpResponseMessage> Share(HttpClient who, bool on, params Guid[] ids) => who.PutAsJsonAsync($"/api/v1/hubs/{hubId}/visitors", new { on, principalIds = ids });
        Task<HttpResponseMessage> Accept(HttpClient who, bool on) => who.PutAsJsonAsync($"/api/v1/sites/{siteId}/hub-visitors", new { on });

        (await Accept(siteOwner, true)).StatusCode.Should().Be(HttpStatusCode.BadRequest, "the hub does not share its visitors yet");
        (await Share(siteOwner, true, visitorId)).IsSuccessStatusCode.Should().BeFalse("only the hub's managers choose its visitors");
        (await Share(hubOwner, true, Enumerable.Range(0, 11).Select(_ => Guid.NewGuid()).ToArray())).StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await Share(hubOwner, true, visitorId, groupId)).StatusCode.Should().Be(HttpStatusCode.NoContent);
        (await Reads(visitor, hubId)).Should().BeTrue();
        (await Reads(grouped, hubId)).Should().BeTrue();
        (await Reads(visitor, siteId)).Should().BeFalse("the site's owner has not accepted them");

        (await Accept(visitor, true)).IsSuccessStatusCode.Should().BeFalse();
        (await Accept(siteOwner, true)).StatusCode.Should().Be(HttpStatusCode.NoContent);
        var seen = await (await siteOwner.GetAsync($"/api/v1/sites/{siteId}/hub-visitors")).ReadJsonAsync();
        seen.GetProperty("accepted").GetBoolean().Should().BeTrue();
        seen.GetProperty("visitors").EnumerateArray().Select(v => v.GetProperty("id").GetGuid()).Should().BeEquivalentTo([visitorId, groupId]);
        (await Reads(visitor, siteId)).Should().BeTrue();
        (await Reads(grouped, siteId)).Should().BeTrue();
        (await Reads(outsider, siteId)).Should().BeFalse();
        var card = (await (await visitor.GetAsync($"/api/v1/sites/{siteId}")).ReadJsonAsync()).GetProperty("rights");
        card.GetProperty("design").GetBoolean().Should().BeFalse("visitors only read");
        (await visitor.GetAsync($"/api/v1/sites/{siteId}/hub-visitors")).IsSuccessStatusCode.Should().BeFalse();

        // A full rebuild of the permission model keeps them.
        using (var scope = factory.Services.CreateScope())
            await scope.ServiceProvider.GetRequiredService<PermissionProjection>().RebuildAsync(CancellationToken.None);
        (await Reads(visitor, siteId)).Should().BeTrue();

        // Taken off the hub's list: out of the sites too.
        (await Share(hubOwner, true, groupId)).StatusCode.Should().Be(HttpStatusCode.NoContent);
        (await Reads(visitor, siteId)).Should().BeFalse();
        (await Reads(visitor, hubId)).Should().BeFalse();
        (await Reads(grouped, siteId)).Should().BeTrue();

        // Off and on again at the hub, then the site leaves: the owners' yes does not follow it back.
        (await Share(hubOwner, false, groupId)).StatusCode.Should().Be(HttpStatusCode.NoContent);
        (await Reads(grouped, siteId)).Should().BeFalse();
        (await Share(hubOwner, true, groupId)).StatusCode.Should().Be(HttpStatusCode.NoContent);
        (await Reads(grouped, siteId)).Should().BeTrue();
        (await siteOwner.PutAsJsonAsync($"/api/v1/sites/{siteId}/hub", new { hubId = (Guid?)null })).StatusCode.Should().Be(HttpStatusCode.NoContent);
        (await Reads(grouped, siteId)).Should().BeFalse();
        (await admin.PutAsJsonAsync($"/api/v1/sites/{siteId}/hub", new { hubId })).StatusCode.Should().Be(HttpStatusCode.NoContent);
        (await Reads(grouped, siteId)).Should().BeFalse();

        // The hub is no hub any more: its visitors leave everywhere.
        (await Accept(siteOwner, true)).StatusCode.Should().Be(HttpStatusCode.NoContent);
        (await Reads(grouped, siteId)).Should().BeTrue();
        (await admin.PutAsJsonAsync($"/api/v1/sites/{hubId}/hub-registration", new { on = false })).StatusCode.Should().Be(HttpStatusCode.NoContent);
        (await Reads(grouped, siteId)).Should().BeFalse();
        (await Reads(grouped, hubId)).Should().BeFalse();
    }
}
