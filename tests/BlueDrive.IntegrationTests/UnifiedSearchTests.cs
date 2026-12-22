using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using BlueDrive.IntegrationTests.Infrastructure;
using FluentAssertions;

namespace BlueDrive.IntegrationTests;

/// <summary>BlueSite Phase 7: unified search (spec 6.8; S-801 … S-805).</summary>
[Collection(ApiCollection.Name)]
public class UnifiedSearchTests(ApiFactory factory)
{
    private const string ReaderLevel = "0193f000-0000-7000-8000-000000000006";

    private static async Task<JsonElement> SearchAsync(HttpClient c, object body)
    {
        var r = await c.PostAsJsonAsync("/api/v1/search/all", body);
        r.StatusCode.Should().Be(HttpStatusCode.OK, await r.Content.ReadAsStringAsync());
        return await r.ReadJsonAsync();
    }

    private static List<string?> Titles(JsonElement result) => result.GetProperty("results").EnumerateArray().Select(r => r.GetProperty("title").GetString()).ToList();

    [Fact]
    public async Task Pages_news_and_items_are_found_trimmed_unaccented_and_by_bigrams()
    {
        await SiteTests.EnableSitesAsync(factory);
        var (owner, _, _) = await factory.CreateUserClientAsync("bien_tap");
        var (reader, readerId, _) = await factory.CreateUserClientAsync("chi_xem");
        var site = await SiteTests.CreateSiteAsync(owner, "Tìm kiếm thử");
        var siteId = site.GetProperty("id").GetGuid();
        (await owner.PostAsJsonAsync($"/api/v1/items/{site.GetProperty("spaceId").GetGuid()}/permissions",
            new { targets = new[] { new { kind = "user", id = readerId } }, levelId = ReaderLevel, notify = false })).IsSuccessStatusCode.Should().BeTrue();
        var marker = $"zq{Guid.NewGuid():N}"[..10];
        await NewsTests.PublishNewsAsync(owner, siteId, $"Báo cáo quý {marker}");
        await NewsTests.PublishNewsAsync(owner, siteId, $"東京都の計画 {marker}");
        await owner.PostAsJsonAsync($"/api/v1/sites/{siteId}/pages", new { title = $"Bản nháp {marker}", layout = "article" });
        var list = (await (await owner.PostAsJsonAsync($"/api/v1/sites/{siteId}/lists", new { title = "Sự cố" })).ReadJsonAsync()).GetProperty("id").GetGuid();
        await owner.PostAsJsonAsync($"/api/v1/lists/{list}/items", new { values = new { title = $"Máy chủ chậm {marker}" } });
        var secret = (await (await owner.PostAsJsonAsync($"/api/v1/lists/{list}/items", new { values = new { title = $"Hồ sơ mật {marker}" } })).ReadJsonAsync()).GetProperty("id").GetGuid();
        (await owner.PostAsync($"/api/v1/items/{secret}/inheritance?copy=false", null)).IsSuccessStatusCode.Should().BeTrue();

        var all = await SearchAsync(reader, new { q = marker, vertical = "all" });
        Titles(all).Should().Contain([$"Báo cáo quý {marker}", $"東京都の計画 {marker}", $"Máy chủ chậm {marker}"]);
        Titles(all).Should().NotContain($"Hồ sơ mật {marker}").And.NotContain($"Bản nháp {marker}");
        all.GetProperty("total").GetInt64().Should().Be(3, "counted after trimming");
        Titles(await SearchAsync(owner, new { q = marker })).Should().Contain($"Hồ sơ mật {marker}");

        Titles(await SearchAsync(reader, new { q = $"bao cao {marker}" })).Should().Equal($"Báo cáo quý {marker}");
        Titles(await SearchAsync(reader, new { q = $"東京 {marker}" })).Should().Equal($"東京都の計画 {marker}");
        var news = await SearchAsync(reader, new { q = marker, vertical = "news" });
        Titles(news).Should().HaveCount(2).And.NotContain($"Máy chủ chậm {marker}");
        var item = all.GetProperty("results").EnumerateArray().First(r => r.GetProperty("kind").GetString() == "list_item");
        item.GetProperty("url").GetString().Should().Contain($"/lists/{list}?item=");
        all.GetProperty("refiners").GetProperty("kind").EnumerateArray().Select(k => k.GetProperty("value").GetString()).Should().Contain(["news", "list_item"]);

        // Scope: this site only; another site's matching page is left out.
        var other = await SiteTests.CreateSiteAsync(owner, "Site khác");
        await NewsTests.PublishNewsAsync(owner, other.GetProperty("id").GetGuid(), $"Tin khác {marker}");
        Titles(await SearchAsync(owner, new { q = marker, scope = "site", siteId })).Should().NotContain($"Tin khác {marker}");
        Titles(await SearchAsync(owner, new { q = marker, scope = "all" })).Should().Contain($"Tin khác {marker}");

        var suggest = await (await reader.GetAsync($"/api/v1/search/suggest?q={Uri.EscapeDataString("bao " + marker[..6])}")).ReadJsonAsync();
        suggest.EnumerateArray().Select(s => s.GetProperty("title").GetString()).Should().Contain($"Báo cáo quý {marker}");
    }

    [Fact]
    public async Task An_item_shared_from_a_site_the_reader_cannot_open_is_found_alone()
    {
        // The organisation search first narrows to reachable sites: a site is reachable through its root, or through one node with its
        // own ACL shared with the user (checked on those nodes only — the 5-million-item load test).
        await SiteTests.EnableSitesAsync(factory);
        var (owner, _, _) = await factory.CreateUserClientAsync("bien_tap");
        var (reader, readerId, _) = await factory.CreateUserClientAsync("chi_xem");
        var site = await SiteTests.CreateSiteAsync(owner, "Site đóng");
        var siteId = site.GetProperty("id").GetGuid();
        var marker = $"zs{Guid.NewGuid():N}"[..10];
        await NewsTests.PublishNewsAsync(owner, siteId, $"Tin nội bộ {marker}");
        var list = (await (await owner.PostAsJsonAsync($"/api/v1/sites/{siteId}/lists", new { title = "Hồ sơ" })).ReadJsonAsync()).GetProperty("id").GetGuid();
        var shared = (await (await owner.PostAsJsonAsync($"/api/v1/lists/{list}/items", new { values = new { title = $"Hồ sơ chia sẻ {marker}" } })).ReadJsonAsync()).GetProperty("id").GetGuid();
        await owner.PostAsJsonAsync($"/api/v1/lists/{list}/items", new { values = new { title = $"Hồ sơ riêng {marker}" } });
        (await owner.PostAsync($"/api/v1/items/{shared}/inheritance?copy=false", null)).IsSuccessStatusCode.Should().BeTrue();
        (await owner.PostAsJsonAsync($"/api/v1/items/{shared}/permissions",
            new { targets = new[] { new { kind = "user", id = readerId } }, levelId = ReaderLevel, notify = false })).IsSuccessStatusCode.Should().BeTrue();

        Titles(await SearchAsync(reader, new { q = marker, vertical = "all" })).Should().Equal($"Hồ sơ chia sẻ {marker}");
        Titles(await SearchAsync(owner, new { q = marker, vertical = "all" })).Should().HaveCount(3);
    }

    [Fact]
    public async Task People_sites_and_bookmarks_with_audiences()
    {
        await SiteTests.EnableSitesAsync(factory);
        var admin = await factory.AdminClientAsync();
        var (user, _, username) = await factory.CreateUserClientAsync("chi_xem");
        var people = await SearchAsync(user, new { q = username, vertical = "people" });
        people.GetProperty("results").EnumerateArray().Should().Contain(r => r.GetProperty("kind").GetString() == "person");

        var keyword = $"phep{Guid.NewGuid():N}"[..12];
        (await user.PostAsJsonAsync("/api/v1/search/bookmarks", new { title = "X", url = "https://example.org", keywords = new[] { keyword } })).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await admin.PostAsJsonAsync("/api/v1/search/bookmarks", new { title = "Quy định nghỉ phép", url = "https://example.org/leave", keywords = new[] { keyword } })).IsSuccessStatusCode.Should().BeTrue();
        var group = await factory.CreateGroupAsync($"Nhóm {Guid.NewGuid():N}"[..14]);
        (await admin.PostAsJsonAsync("/api/v1/search/bookmarks", new { title = "Chỉ ban giám đốc", url = "https://example.org/board", keywords = new[] { keyword }, audiences = new[] { group } }))
            .IsSuccessStatusCode.Should().BeTrue();
        var found = await SearchAsync(user, new { q = keyword });
        found.GetProperty("bookmarks").EnumerateArray().Select(b => b.GetProperty("title").GetString()).Should().Equal("Quy định nghỉ phép");

        // SP-256: questions and acronyms answer above the results too.
        var word = $"Q{Guid.NewGuid():N}"[..8].ToUpperInvariant();
        (await admin.PostAsJsonAsync("/api/v1/search/bookmarks", new { kind = "acronym", title = word })).StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await admin.PostAsJsonAsync("/api/v1/search/bookmarks", new { kind = "acronym", title = word, standsFor = "Quy trình chất lượng", description = "Áp dụng toàn công ty" })).IsSuccessStatusCode.Should().BeTrue();
        (await admin.PostAsJsonAsync("/api/v1/search/bookmarks", new { kind = "qna", title = $"Đổi mật khẩu {word} ở đâu?" })).StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await admin.PostAsJsonAsync("/api/v1/search/bookmarks", new { kind = "qna", title = $"Đổi mật khẩu {word} ở đâu?", description = "Vào trang tài khoản.", keywords = new[] { $"mật khẩu {word}" } }))
            .IsSuccessStatusCode.Should().BeTrue();
        async Task<List<string?>> AnswersAsync(string q) => (await SearchAsync(user, new { q })).GetProperty("bookmarks").EnumerateArray().Select(b => b.GetProperty("kind").GetString()).ToList();
        foreach (var q in new[] { word.ToLowerInvariant(), $"{word} là gì?", $"What does {word} stand for?" }) (await AnswersAsync(q)).Should().Equal("acronym");
        (await AnswersAsync($"x{word}")).Should().BeEmpty("an acronym is a word of its own");
        (await AnswersAsync($"doi mat khau {word} o dau")).Should().Equal("qna");
        (await AnswersAsync($"quên mật khẩu {word}")).Should().Equal("qna");
        (await SearchAsync(user, new { q = word })).GetProperty("bookmarks")[0].GetProperty("standsFor").GetString().Should().Be("Quy trình chất lượng");

        var vertical = (await (await admin.PostAsJsonAsync("/api/v1/search/verticals", new { name = "Chỉ tin", kinds = new[] { "news" } })).ReadJsonAsync()).GetProperty("id").GetGuid();
        var verticals = await (await user.GetAsync("/api/v1/search/verticals")).ReadJsonAsync();
        verticals.EnumerateArray().Should().Contain(v => v.GetProperty("key").GetString() == vertical.ToString());
        (await user.PostAsJsonAsync("/api/v1/search/all", new { q = "x" })).IsSuccessStatusCode.Should().BeTrue();
        (await user.PostAsJsonAsync("/api/v1/search/all", new { q = "   " })).StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await admin.PostAsync("/api/v1/search/reindex", null)).IsSuccessStatusCode.Should().BeTrue();
    }
}
