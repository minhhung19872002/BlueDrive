using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using BlueDrive.IntegrationTests.Infrastructure;
using FluentAssertions;
using BlueDrive.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace BlueDrive.IntegrationTests;

/// <summary>BlueSite Phase 4: news, boosting, digests, highlighted content, events, people (spec 6.3, 6.5; S-501 …).</summary>
[Collection(ApiCollection.Name)]
public class NewsTests(ApiFactory factory)
{
    private const string ReaderLevel = "0193f000-0000-7000-8000-000000000006";

    private static object Content(string html) => new
    {
        schemaVersion = 1,
        titleArea = new { style = "plain", showAuthor = true, showPublishedDate = true },
        sections = new object[] { new { id = "s1", layout = "one", columns = new object[] { new { webParts = new object[] { new { id = "w1", type = "text", props = new { html } } } } } } },
    };

    public static async Task<Guid> PublishNewsAsync(HttpClient c, Guid siteId, string title)
    {
        var page = await (await c.PostAsJsonAsync($"/api/v1/sites/{siteId}/pages", new { title, layout = "article", isNews = true })).ReadJsonAsync();
        var id = page.GetProperty("id").GetGuid();
        (await c.PostAsync($"/api/v1/pages/{id}/checkout", null)).IsSuccessStatusCode.Should().BeTrue();
        (await c.PutAsJsonAsync($"/api/v1/pages/{id}/content", new { content = Content($"<p>{title}</p>") })).IsSuccessStatusCode.Should().BeTrue();
        (await c.PostAsJsonAsync($"/api/v1/pages/{id}/publish", new { comment = "tin" })).IsSuccessStatusCode.Should().BeTrue();
        return id;
    }

    private static List<string?> Titles(JsonElement news) => news.EnumerateArray().Select(n => n.GetProperty("title").GetString()).ToList();

    [Fact]
    public async Task News_filter_by_title_words_recent_publishing_and_a_page_property()
    {
        await SiteTests.EnableSitesAsync(factory);
        var (owner, _, _) = await factory.CreateUserClientAsync("bien_tap");
        var site = await SiteTests.CreateSiteAsync(owner, "Tin có thuộc tính");
        var siteId = site.GetProperty("id").GetGuid();
        var lookup = await (await owner.GetAsync($"/api/v1/sites/by-alias/{site.GetProperty("alias").GetString()}")).ReadJsonAsync();
        var library = lookup.GetProperty("site").GetProperty("pagesLibraryId").GetGuid();
        var cols = $"/api/v1/workspaces/{site.GetProperty("spaceId").GetGuid()}/libraries/{library}/columns";
        (await owner.PostAsJsonAsync(cols, new { name = "Chủ đề", type = "choice", choices = new[] { "Dân số", "Sức khỏe" } })).IsSuccessStatusCode.Should().BeTrue();
        (await owner.PostAsJsonAsync(cols, new { name = "Khu vực", type = "choice", choices = new[] { "Bắc", "Nam" } })).IsSuccessStatusCode.Should().BeTrue();

        var health = await PublishNewsAsync(owner, siteId, "Tiêm chủng mùa thu");
        var people = await PublishNewsAsync(owner, siteId, "Điều tra dân số");
        await PublishNewsAsync(owner, siteId, "Tin chưa gắn chủ đề");
        async Task Tag(Guid page, string title, string topic, string region = "Nam")
        {
            var current = await (await owner.GetAsync($"/api/v1/pages/{page}?mode=edit")).ReadJsonAsync();
            var slug = current.GetProperty("summary").GetProperty("slug").GetString();
            (await owner.PutAsJsonAsync($"/api/v1/pages/{page}/details", new { title, slug, commentsEnabled = true, properties = new { chu_de = topic, khu_vuc = region } }))
                .StatusCode.Should().Be(HttpStatusCode.NoContent);
        }
        await Tag(health, "Tiêm chủng mùa thu", "Sức khỏe", "Bắc");
        await Tag(people, "Điều tra dân số", "Dân số");
        await using (var scope = factory.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var old = await db.Pages.SingleAsync(p => p.Id == people);
            old.PublishedAt = DateTime.UtcNow.AddDays(-40);
            await db.SaveChangesAsync();
        }

        async Task<List<string?>> Get(string filter) => Titles(await (await owner.GetAsync($"/api/v1/news?source=site&siteIds={siteId}&take=20&{filter}")).ReadJsonAsync());
        (await Get($"propertyKey=chu_de&propertyValue={Uri.EscapeDataString("Sức khỏe")}")).Should().Equal("Tiêm chủng mùa thu");
        // Several conditions: every one at once.
        string Both(string topic, string region) =>
            $"propertyKey=chu_de&propertyValue={Uri.EscapeDataString(topic)}&propertyKey=khu_vuc&propertyValue={Uri.EscapeDataString(region)}";
        (await Get(Both("Sức khỏe", "Bắc"))).Should().Equal("Tiêm chủng mùa thu");
        (await Get(Both("Sức khỏe", "Nam"))).Should().BeEmpty();
        (await Get(Both("Dân số", "Nam"))).Should().Equal("Điều tra dân số");
        (await owner.GetAsync($"/api/v1/news?source=site&siteIds={siteId}&propertyKey=chu_de&propertyKey=khu_vuc&propertyValue=x")).StatusCode
            .Should().Be(HttpStatusCode.BadRequest, "a key without its value");
        var six = string.Concat(Enumerable.Range(0, 6).Select(i => $"&propertyKey=k{i}&propertyValue=v"));
        (await owner.GetAsync($"/api/v1/news?source=site&siteIds={siteId}{six}")).StatusCode.Should().Be(HttpStatusCode.BadRequest, "at most five conditions");
        (await Get($"propertyKey=chu_de&propertyValue={Uri.EscapeDataString("Dân số")}")).Should().Equal("Điều tra dân số");
        (await Get("withinDays=30")).Should().BeEquivalentTo(["Tiêm chủng mùa thu", "Tin chưa gắn chủ đề"], "published within 30 days");
        (await Get("search=tiem chung")).Should().Equal(["Tiêm chủng mùa thu"], "title words without accents");
        (await owner.GetAsync($"/api/v1/news?source=site&siteIds={siteId}&propertyKey={new string('k', 65)}&propertyValue=x")).StatusCode.Should().Be(HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task Highlighted_content_sorts_by_views_of_the_last_30_days()
    {
        await SiteTests.EnableSitesAsync(factory);
        var (owner, ownerId, _) = await factory.CreateUserClientAsync("bien_tap");
        var site = await SiteTests.CreateSiteAsync(owner, "Xem nhiều");
        var siteId = site.GetProperty("id").GetGuid();
        var quiet = await PublishNewsAsync(owner, siteId, "Ít người xem");
        var popular = await PublishNewsAsync(owner, siteId, "Nhiều người xem");
        var once = await PublishNewsAsync(owner, siteId, "Xem một lần");
        var file = (await StorageTests.UploadAsync(owner, site.GetProperty("spaceId").GetGuid(), null, "bao-cao.txt", "x"u8.ToArray())).GetProperty("fileId").GetGuid();
        await using (var scope = factory.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var now = DateTime.UtcNow;
            void Page(Guid id, int n, int daysAgo) { for (var i = 0; i < n; i++) db.PageViews.Add(new() { PageId = id, SiteId = siteId, UserId = ownerId, ViewedAt = now.AddDays(-daysAgo) }); }
            Page(popular, 5, 1);
            Page(once, 1, 2);
            Page(quiet, 9, 45); // older than 30 days: not counted
            for (var i = 0; i < 3; i++) db.FileViews.Add(new() { FileId = file, SiteId = siteId, UserId = ownerId, ViewedAt = now.AddDays(-3) });
            await db.SaveChangesAsync();
        }

        var items = await (await owner.PostAsJsonAsync("/api/v1/highlighted-content", new { scope = "site", siteId, kinds = new[] { "news", "file" }, sort = "views", take = 10 })).ReadJsonAsync();
        items.EnumerateArray().Select(i => (i.GetProperty("title").GetString(), i.GetProperty("views").GetInt32())).Should()
            .Equal(("Nhiều người xem", 5), ("bao-cao.txt", 3), ("Xem một lần", 1), ("Ít người xem", 0));

        // Trending: this week's views minus the week before's. "Xem một lần" rises (+1 → add 3 more this week), "Nhiều người xem" was busier
        // the week before (10 views 8–13 days ago), so it falls behind despite its 5 recent views.
        await using (var scope = factory.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var now = DateTime.UtcNow;
            for (var i = 0; i < 3; i++) db.PageViews.Add(new() { PageId = once, SiteId = siteId, UserId = ownerId, ViewedAt = now.AddDays(-1) });
            for (var i = 0; i < 10; i++) db.PageViews.Add(new() { PageId = popular, SiteId = siteId, UserId = ownerId, ViewedAt = now.AddDays(-10) });
            await db.SaveChangesAsync();
        }
        var trending = await (await owner.PostAsJsonAsync("/api/v1/highlighted-content", new { scope = "site", siteId, kinds = new[] { "news" }, sort = "trending", take = 10 })).ReadJsonAsync();
        trending.EnumerateArray().Select(i => (i.GetProperty("title").GetString(), i.GetProperty("views").GetInt32(), i.GetProperty("trend").GetInt32())).Should()
            .Equal(("Xem một lần", 4, 4), ("Ít người xem", 0, 0), ("Nhiều người xem", 5, -5));
    }

    /// <summary>S-319: a Highlighted content part reads up to 200 items (SharePoint's limit), not 50.</summary>
    [Fact]
    public async Task Highlighted_content_reads_more_than_fifty_items()
    {
        await SiteTests.EnableSitesAsync(factory);
        var (owner, _, _) = await factory.CreateUserClientAsync("bien_tap");
        var site = await SiteTests.CreateSiteAsync(owner, "Nhiều tệp");
        var siteId = site.GetProperty("id").GetGuid();
        var space = site.GetProperty("spaceId").GetGuid();
        for (var i = 0; i < 55; i++) await StorageTests.UploadAsync(owner, space, null, $"tep-{i:00}.txt", "x"u8.ToArray());
        var items = await (await owner.PostAsJsonAsync("/api/v1/highlighted-content", new { scope = "site", siteId, kinds = new[] { "file" }, sort = "title", take = 500 })).ReadJsonAsync();
        items.GetArrayLength().Should().Be(55);
        items[54].GetProperty("title").GetString().Should().Be("tep-54.txt");
    }

    [Fact]
    public async Task Pinned_news_lead_in_their_order_from_any_site_and_stay_trimmed()
    {
        await SiteTests.EnableSitesAsync(factory);
        var (owner, _, _) = await factory.CreateUserClientAsync("bien_tap");
        var (stranger, _, _) = await factory.CreateUserClientAsync("bien_tap");
        var here = (await SiteTests.CreateSiteAsync(owner, "Tin ghim ở đây")).GetProperty("id").GetGuid();
        var there = (await SiteTests.CreateSiteAsync(owner, "Tin ghim nơi khác")).GetProperty("id").GetGuid();
        var hidden = (await SiteTests.CreateSiteAsync(stranger, "Tin ghim kín")).GetProperty("id").GetGuid();
        var h1 = await PublishNewsAsync(owner, here, "Ghim H1");
        await PublishNewsAsync(owner, here, "Ghim H2");
        var h3 = await PublishNewsAsync(owner, here, "Ghim H3");
        var t1 = await PublishNewsAsync(owner, there, "Ghim T1");
        var secret = await PublishNewsAsync(stranger, hidden, "Ghim bí mật");

        string Url(int take, int skip) => $"/api/v1/news?source=site&siteIds={here}&take={take}&skip={skip}&pinnedIds={t1}&pinnedIds={secret}&pinnedIds={h1}";
        Titles(await (await owner.GetAsync(Url(10, 0))).ReadJsonAsync()).Should().Equal(["Ghim T1", "Ghim H1", "Ghim H3", "Ghim H2"],
            "pinned news first in the chosen order (from another site too), the reader's hidden one left out, then the source's news newest first without repeats");
        Titles(await (await owner.GetAsync(Url(1, 0))).ReadJsonAsync()).Should().Equal("Ghim T1");
        Titles(await (await owner.GetAsync(Url(2, 1))).ReadJsonAsync()).Should().Equal(["Ghim H1", "Ghim H3"], "paging counts only the pinned news shown");
        Titles(await (await owner.GetAsync(Url(10, 3))).ReadJsonAsync()).Should().Equal("Ghim H2");
    }

    [Fact]
    public async Task News_is_trimmed_boosted_and_org_news_comes_first_for_me()
    {
        await SiteTests.EnableSitesAsync(factory);
        var (owner, _, _) = await factory.CreateUserClientAsync("bien_tap");
        var (reader, readerId, _) = await factory.CreateUserClientAsync("chi_xem");
        var open = await SiteTests.CreateSiteAsync(owner, "Tin mở");
        var closed = await SiteTests.CreateSiteAsync(owner, "Tin kín");
        var openId = open.GetProperty("id").GetGuid();
        var closedId = closed.GetProperty("id").GetGuid();
        (await owner.PostAsJsonAsync($"/api/v1/items/{open.GetProperty("spaceId").GetGuid()}/permissions",
            new { targets = new[] { new { kind = "user", id = readerId } }, levelId = ReaderLevel, notify = false })).IsSuccessStatusCode.Should().BeTrue();
        var first = await PublishNewsAsync(owner, openId, "Tin một");
        await PublishNewsAsync(owner, openId, "Tin hai");
        await PublishNewsAsync(owner, closedId, "Tin bí mật");
        // A draft news page is not news yet for readers.
        await owner.PostAsJsonAsync($"/api/v1/sites/{openId}/pages", new { title = "Tin nháp", layout = "article", isNews = true });

        var all = await (await reader.GetAsync("/api/v1/news?source=all&take=50")).ReadJsonAsync();
        Titles(all).Should().Contain(["Tin một", "Tin hai"]).And.NotContain("Tin bí mật").And.NotContain("Tin nháp");
        Titles(all).IndexOf("Tin hai").Should().BeLessThan(Titles(all).IndexOf("Tin một"), "newest first");

        (await reader.PutAsJsonAsync($"/api/v1/pages/{first}/boost", new { order = 1, until = DateTime.UtcNow.AddDays(3) })).StatusCode.Should().Be(HttpStatusCode.Forbidden,
            "a reader sees the news but cannot boost it");
        (await owner.PutAsJsonAsync($"/api/v1/pages/{first}/boost", new { order = 1, until = DateTime.UtcNow.AddDays(3) })).StatusCode.Should().Be(HttpStatusCode.NoContent);
        var boosted = await (await reader.GetAsync($"/api/v1/news?source=site&siteIds={openId}")).ReadJsonAsync();
        Titles(boosted)[0].Should().Be("Tin một");
        boosted[0].GetProperty("boosted").GetBoolean().Should().BeTrue();

        // Organisation news sites: an administrator marks them; "news for me" includes them even if not followed.
        var admin = await factory.AdminClientAsync();
        (await owner.PutAsJsonAsync($"/api/v1/sites/{openId}/org-news", new { on = true })).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await admin.PutAsJsonAsync($"/api/v1/sites/{openId}/org-news", new { on = true })).StatusCode.Should().Be(HttpStatusCode.NoContent);
        var forMe = await (await reader.GetAsync("/api/v1/news?source=forMe")).ReadJsonAsync();
        forMe.EnumerateArray().Should().Contain(n => n.GetProperty("orgNews").GetBoolean());
        (await admin.PutAsJsonAsync($"/api/v1/sites/{openId}/org-news", new { on = false })).IsSuccessStatusCode.Should().BeTrue();
    }

    [Fact]
    public async Task A_news_link_is_posted_and_internal_addresses_are_never_fetched()
    {
        await SiteTests.EnableSitesAsync(factory);
        var (owner, _, _) = await factory.CreateUserClientAsync("bien_tap");
        var site = await SiteTests.CreateSiteAsync(owner, "Tin liên kết");
        var siteId = site.GetProperty("id").GetGuid();
        var preview = await (await owner.PostAsJsonAsync("/api/v1/link-preview", new { url = "http://127.0.0.1:5432/" })).ReadJsonAsync();
        preview.GetProperty("title").ValueKind.Should().Be(JsonValueKind.Null, "loopback is refused before connecting");
        (await owner.PostAsJsonAsync("/api/v1/link-preview", new { url = "file:///etc/passwd" })).StatusCode.Should().Be(HttpStatusCode.BadRequest);
        var id = (await (await owner.PostAsJsonAsync($"/api/v1/sites/{siteId}/news-links", new { url = "https://example.org/report", title = "Báo cáo năm" })).ReadJsonAsync()).GetProperty("id").GetGuid();
        var news = await (await owner.GetAsync($"/api/v1/news?source=site&siteIds={siteId}")).ReadJsonAsync();
        var link = news.EnumerateArray().Single(n => n.GetProperty("pageId").GetGuid() == id);
        link.GetProperty("isLink").GetBoolean().Should().BeTrue();
        link.GetProperty("linkUrl").GetString().Should().Be("https://example.org/report");
    }

    [Fact]
    public async Task A_digest_sends_each_person_only_the_news_they_can_open()
    {
        await SiteTests.EnableSitesAsync(factory);
        var (owner, _, _) = await factory.CreateUserClientAsync("bien_tap");
        var (_, readerId, readerName) = await factory.CreateUserClientAsync("chi_xem");
        var (_, outsiderId, outsiderName) = await factory.CreateUserClientAsync("chi_xem");
        var site = await SiteTests.CreateSiteAsync(owner, "Bản tin");
        var siteId = site.GetProperty("id").GetGuid();
        (await owner.PostAsJsonAsync($"/api/v1/items/{site.GetProperty("spaceId").GetGuid()}/permissions",
            new { targets = new[] { new { kind = "user", id = readerId } }, levelId = ReaderLevel, notify = false })).IsSuccessStatusCode.Should().BeTrue();
        var news = await PublishNewsAsync(owner, siteId, "Lịch nghỉ Tết");
        var input = new { siteId, subject = "Bản tin tuần", intro = "Chào mọi người <b>", pageIds = new[] { news }, userIds = new[] { readerId, outsiderId } };
        var html = await (await owner.PostAsJsonAsync("/api/v1/news-digests/preview", input)).Content.ReadAsStringAsync();
        html.Should().Contain("Lịch nghỉ Tết").And.Contain("&lt;b&gt;").And.NotContain("<b>");
        var mail = factory.Services.GetRequiredService<FakeEmailSender>();
        var before = mail.Sent.Count;
        var sent = await (await owner.PostAsJsonAsync("/api/v1/news-digests", input)).ReadJsonAsync();
        sent.GetProperty("sent").GetInt32().Should().Be(1);
        mail.Sent.Skip(before).Should().ContainSingle(m => m.To == readerName, "a BlueID person's mail is their user name");
        mail.Sent.Skip(before).Should().NotContain(m => m.To == outsiderName);
    }

    [Fact]
    public async Task Highlighted_content_events_people_activity_and_stats_are_trimmed()
    {
        await SiteTests.EnableSitesAsync(factory);
        var (owner, ownerId, _) = await factory.CreateUserClientAsync("bien_tap");
        var (reader, readerId, _) = await factory.CreateUserClientAsync("chi_xem");
        var site = await SiteTests.CreateSiteAsync(owner, "Phòng sự kiện");
        var siteId = site.GetProperty("id").GetGuid();
        var spaceId = site.GetProperty("spaceId").GetGuid();
        (await owner.PostAsJsonAsync($"/api/v1/items/{spaceId}/permissions",
            new { targets = new[] { new { kind = "user", id = readerId } }, levelId = ReaderLevel, notify = false })).IsSuccessStatusCode.Should().BeTrue();
        await PublishNewsAsync(owner, siteId, "Tin sự kiện");
        var events = (await (await owner.PostAsJsonAsync($"/api/v1/sites/{siteId}/lists", new { title = "Lịch", template = "events" })).ReadJsonAsync()).GetProperty("id").GetGuid();
        var start = DateTime.UtcNow.Date.AddDays(3).AddHours(2);
        var ev = (await (await owner.PostAsJsonAsync($"/api/v1/lists/{events}/items", new
        {
            values = new { title = "Hội thảo, quý I", start = start.ToString("O"), end = start.AddHours(2).ToString("O"), location = "Phòng 301" },
        })).ReadJsonAsync()).GetProperty("id").GetGuid();
        var secret = (await (await owner.PostAsJsonAsync($"/api/v1/lists/{events}/items", new
        {
            values = new { title = "Họp kín", start = start.ToString("O"), end = start.AddHours(1).ToString("O") },
        })).ReadJsonAsync()).GetProperty("id").GetGuid();
        (await owner.PostAsync($"/api/v1/items/{secret}/inheritance?copy=false", null)).IsSuccessStatusCode.Should().BeTrue();

        var upcoming = await (await reader.GetAsync($"/api/v1/lists/{events}/events")).ReadJsonAsync();
        upcoming.EnumerateArray().Select(e => e.GetProperty("title").GetString()).Should().Equal("Hội thảo, quý I");
        (await (await reader.PutAsJsonAsync($"/api/v1/list-items/{ev}/registration", new { register = true })).ReadJsonAsync()).GetProperty("count").GetInt32().Should().Be(1);
        (await reader.PutAsJsonAsync($"/api/v1/list-items/{secret}/registration", new { register = true })).StatusCode.Should().Be(HttpStatusCode.NotFound);
        var ics = await (await reader.GetAsync($"/api/v1/list-items/{ev}/ics")).Content.ReadAsStringAsync();
        ics.Should().Contain("BEGIN:VEVENT").And.Contain("SUMMARY:Hội thảo\\, quý I").And.Contain("LOCATION:Phòng 301");

        var highlighted = await (await reader.PostAsJsonAsync("/api/v1/highlighted-content", new { scope = "site", siteId, kinds = new[] { "news", "listItem" }, take = 20 })).ReadJsonAsync();
        var titles = highlighted.EnumerateArray().Select(h => h.GetProperty("title").GetString()).ToList();
        titles.Should().Contain("Tin sự kiện").And.Contain("Hội thảo, quý I").And.NotContain("Họp kín");

        var stats = await (await reader.PostAsJsonAsync($"/api/v1/lists/{events}/stats", new { filters = Array.Empty<object>() })).ReadJsonAsync();
        stats.GetProperty("count").GetInt64().Should().Be(1, "the item with its own permissions is not counted for the reader");

        var activity = await (await reader.GetAsync($"/api/v1/sites/{siteId}/activity")).ReadJsonAsync();
        activity.EnumerateArray().Select(a => a.GetProperty("name").GetString()).Should().NotContain("Họp kín");

        // Org chart from the directory's manager relation; administrators set it, cycles are refused.
        var admin = await factory.AdminClientAsync();
        (await owner.PutAsJsonAsync($"/api/v1/users/{readerId}/manager", new { managerId = ownerId })).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await admin.PutAsJsonAsync($"/api/v1/users/{readerId}/manager", new { managerId = ownerId })).StatusCode.Should().Be(HttpStatusCode.NoContent);
        (await admin.PutAsJsonAsync($"/api/v1/users/{ownerId}/manager", new { managerId = readerId })).StatusCode.Should().Be(HttpStatusCode.BadRequest);
        var chart = await (await reader.GetAsync($"/api/v1/people/{readerId}/org-chart")).ReadJsonAsync();
        chart.GetProperty("managers").EnumerateArray().Select(m => m.GetProperty("id").GetGuid()).Should().Equal(ownerId);
        var mine = await (await reader.GetAsync($"/api/v1/people/{ownerId}/org-chart")).ReadJsonAsync();
        mine.GetProperty("reports").EnumerateArray().Select(m => m.GetProperty("id").GetGuid()).Should().Contain(readerId);
    }
}
