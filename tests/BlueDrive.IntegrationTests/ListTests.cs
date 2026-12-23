using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using BlueDrive.Infrastructure.Persistence;
using BlueDrive.IntegrationTests.Infrastructure;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace BlueDrive.IntegrationTests;

/// <summary>BlueSite Phase 3: lists on the shared column engine (spec 6.4; docs/doi-chieu-sharepoint.md S-401 …).</summary>
[Collection(ApiCollection.Name)]
public class ListTests(ApiFactory factory)
{
    private const string ReaderLevel = "0193f000-0000-7000-8000-000000000006";

    private sealed record Ctx(HttpClient Owner, HttpClient Member, Guid MemberId, HttpClient Visitor, Guid VisitorId, Guid SiteId, Guid SpaceId);

    private async Task<Ctx> SiteAsync()
    {
        await SiteTests.EnableSitesAsync(factory);
        var (owner, _, _) = await factory.CreateUserClientAsync("bien_tap");
        var (member, memberId, _) = await factory.CreateUserClientAsync("bien_tap");
        var (visitor, visitorId, _) = await factory.CreateUserClientAsync("chi_xem");
        var site = await SiteTests.CreateSiteAsync(owner, "Danh sách thử");
        var spaceId = site.GetProperty("spaceId").GetGuid();
        (await owner.PostAsJsonAsync($"/api/v1/workspaces/{spaceId}/members", new { userIds = new[] { memberId }, role = "editor" })).IsSuccessStatusCode.Should().BeTrue();
        (await owner.PostAsJsonAsync($"/api/v1/items/{spaceId}/permissions",
            new { targets = new[] { new { kind = "user", id = visitorId } }, levelId = ReaderLevel, notify = false })).IsSuccessStatusCode.Should().BeTrue();
        return new Ctx(owner, member, memberId, visitor, visitorId, site.GetProperty("id").GetGuid(), spaceId);
    }

    private static async Task<Guid> CreateListAsync(HttpClient c, Guid siteId, string title, string template = "custom")
    {
        var r = await c.PostAsJsonAsync($"/api/v1/sites/{siteId}/lists", new { title, template });
        r.StatusCode.Should().Be(HttpStatusCode.OK, await r.Content.ReadAsStringAsync());
        return (await r.ReadJsonAsync()).GetProperty("id").GetGuid();
    }

    private static async Task<Guid> AddColumnAsync(HttpClient c, Guid listId, object body)
    {
        var r = await c.PostAsJsonAsync($"/api/v1/lists/{listId}/columns", body);
        r.StatusCode.Should().Be(HttpStatusCode.OK, await r.Content.ReadAsStringAsync());
        return (await r.ReadJsonAsync()).GetProperty("id").GetGuid();
    }

    private static async Task<JsonElement> AddItemAsync(HttpClient c, Guid listId, object values)
    {
        var r = await c.PostAsJsonAsync($"/api/v1/lists/{listId}/items", new { values });
        r.StatusCode.Should().Be(HttpStatusCode.OK, await r.Content.ReadAsStringAsync());
        return await r.ReadJsonAsync();
    }

    private static async Task<JsonElement> QueryAsync(HttpClient c, Guid listId, object? body = null)
    {
        var r = await c.PostAsJsonAsync($"/api/v1/lists/{listId}/items/query", body ?? new { });
        r.StatusCode.Should().Be(HttpStatusCode.OK, await r.Content.ReadAsStringAsync());
        return await r.ReadJsonAsync();
    }

    private static IEnumerable<string?> Titles(JsonElement page) => page.GetProperty("items").EnumerateArray().Select(i => i.GetProperty("values").TryGetProperty("title", out var t) ? t.GetString() : null);

    [Fact]
    public async Task Recent_lists_gather_what_a_person_opened_across_sites_and_drop_what_they_lost()
    {
        var c = await SiteAsync();
        var first = await CreateListAsync(c.Owner, c.SiteId, "Việc cần làm");
        var second = await CreateListAsync(c.Owner, c.SiteId, "Thiết bị");
        (await c.Member.PostAsync($"/api/v1/lists/{first}/visit", null)).StatusCode.Should().Be(HttpStatusCode.NoContent);
        (await c.Member.PostAsync($"/api/v1/lists/{second}/visit", null)).StatusCode.Should().Be(HttpStatusCode.NoContent);
        var (stranger, _, _) = await factory.CreateUserClientAsync("bien_tap");
        (await stranger.PostAsync($"/api/v1/lists/{first}/visit", null)).StatusCode.Should().Be(HttpStatusCode.NotFound);

        var recent = (await (await c.Member.GetAsync("/api/v1/lists/recent")).ReadJsonAsync()).EnumerateArray().ToList();
        recent.Select(r => r.GetProperty("id").GetGuid()).Should().Equal(second, first);
        recent[0].GetProperty("siteAlias").GetString().Should().NotBeNullOrEmpty();
        recent[0].GetProperty("siteTitle").GetString().Should().Be("Danh sách thử");
        (await (await stranger.GetAsync("/api/v1/lists/recent")).ReadJsonAsync()).EnumerateArray().Should().BeEmpty();

        // Favourites: one never opened can be marked too; it is then not "recent"; unmarking it removes it.
        var third = await CreateListAsync(c.Owner, c.SiteId, "Liên hệ");
        (await c.Member.PutAsJsonAsync($"/api/v1/lists/{third}/favorite", new { favorite = true })).StatusCode.Should().Be(HttpStatusCode.NoContent);
        (await c.Member.PutAsJsonAsync($"/api/v1/lists/{first}/favorite", new { favorite = true })).StatusCode.Should().Be(HttpStatusCode.NoContent);
        (await stranger.PutAsJsonAsync($"/api/v1/lists/{first}/favorite", new { favorite = true })).StatusCode.Should().Be(HttpStatusCode.NotFound);
        var favorites = (await (await c.Member.GetAsync("/api/v1/lists/favorites")).ReadJsonAsync()).EnumerateArray().ToList();
        favorites.Select(r => r.GetProperty("id").GetGuid()).Should().BeEquivalentTo([first, third]);
        favorites.Should().OnlyContain(r => r.GetProperty("isFavorite").GetBoolean());
        (await (await c.Member.GetAsync("/api/v1/lists/recent")).ReadJsonAsync()).EnumerateArray().Select(r => r.GetProperty("id").GetGuid()).Should().Equal(second, first);
        (await c.Member.PutAsJsonAsync($"/api/v1/lists/{third}/favorite", new { favorite = false })).StatusCode.Should().Be(HttpStatusCode.NoContent);
        (await c.Member.PutAsJsonAsync($"/api/v1/lists/{first}/favorite", new { favorite = false })).StatusCode.Should().Be(HttpStatusCode.NoContent);
        (await (await c.Member.GetAsync("/api/v1/lists/favorites")).ReadJsonAsync()).EnumerateArray().Should().BeEmpty();
        (await (await c.Member.GetAsync("/api/v1/lists/recent")).ReadJsonAsync()).EnumerateArray().Should().HaveCount(2, "unmarking keeps the visit");

        // A deleted list is no longer offered.
        (await c.Owner.DeleteAsync($"/api/v1/lists/{second}")).IsSuccessStatusCode.Should().BeTrue();
        (await (await c.Member.GetAsync("/api/v1/lists/recent")).ReadJsonAsync()).EnumerateArray().Select(r => r.GetProperty("id").GetGuid()).Should().Equal(first);
    }

    [Fact]
    public async Task Personal_lists_live_outside_every_site_and_are_seen_only_by_who_they_are_shared_with()
    {
        var (owner, ownerId, _) = await factory.CreateUserClientAsync("bien_tap");
        var (friend, friendId, _) = await factory.CreateUserClientAsync("bien_tap");
        async Task<List<JsonElement>> RowsAsync(HttpClient c, string url)
        {
            var body = await (await c.GetAsync(url)).ReadJsonAsync();
            return (body.ValueKind == JsonValueKind.Array ? body : body.GetProperty("items")).EnumerateArray().ToList();
        }
        async Task<Guid> PlaceAsync(HttpClient c) =>
            (await (await c.PostAsJsonAsync("/api/v1/lists/personal/site", new { language = "vi" })).ReadJsonAsync()).GetProperty("id").GetGuid();

        (await RowsAsync(owner, "/api/v1/lists/personal")).Should().BeEmpty();
        // Two tabs asking at the same time end up in the same place.
        var places = await Task.WhenAll(PlaceAsync(owner), PlaceAsync(owner));
        var place = places[0];
        places[1].Should().Be(place);
        (await PlaceAsync(owner)).Should().Be(place);
        var listId = await CreateListAsync(owner, place, "Sách muốn đọc");
        await AddItemAsync(owner, listId, new { title = "Dế Mèn phiêu lưu ký" });
        var mine = await RowsAsync(owner, "/api/v1/lists/personal");
        mine.Should().ContainSingle().Which.GetProperty("id").GetGuid().Should().Be(listId);
        mine[0].GetProperty("isPersonal").GetBoolean().Should().BeTrue();
        var alias = mine[0].GetProperty("siteAlias").GetString();

        // No listing of sites or Spaces shows the place, not even to administrators; it cannot be deleted under the lists.
        using var admin = await factory.AdminClientAsync();
        (await RowsAsync(owner, "/api/v1/sites")).Should().NotContain(s => s.GetProperty("id").GetGuid() == place);
        (await RowsAsync(admin, $"/api/v1/sites/admin/sites?query={alias}")).Should().BeEmpty();
        var site = await (await owner.GetAsync($"/api/v1/sites/{place}")).ReadJsonAsync();
        site.GetProperty("isPersonal").GetBoolean().Should().BeTrue();
        var space = site.GetProperty("spaceId").GetGuid();
        (await RowsAsync(owner, "/api/v1/workspaces")).Should().NotContain(w => w.GetProperty("id").GetGuid() == space);
        (await owner.DeleteAsync($"/api/v1/sites/{place}")).StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await owner.DeleteAsync($"/api/v1/workspaces/{space}")).StatusCode.Should().Be(HttpStatusCode.BadRequest);

        // Nobody else, then the person it is shared with: that list only.
        (await friend.GetAsync($"/api/v1/lists/{listId}")).StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await admin.GetAsync($"/api/v1/lists/{listId}")).StatusCode.Should().Be(HttpStatusCode.NotFound);
        var hidden = await CreateListAsync(owner, place, "Riêng tôi");
        var share = await owner.PostAsJsonAsync($"/api/v1/items/{listId}/permissions", new { targets = new[] { new { kind = "user", id = friendId } }, levelId = ReaderLevel, notify = false });
        share.IsSuccessStatusCode.Should().BeTrue(await share.Content.ReadAsStringAsync());
        Titles(await QueryAsync(friend, listId)).Should().Equal("Dế Mèn phiêu lưu ký");
        (await friend.GetAsync($"/api/v1/lists/{hidden}")).StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await friend.PostAsync($"/api/v1/lists/{listId}/visit", null)).StatusCode.Should().Be(HttpStatusCode.NoContent);
        (await RowsAsync(friend, "/api/v1/lists/recent")).Should().ContainSingle().Which.GetProperty("isPersonal").GetBoolean().Should().BeTrue();
        (await RowsAsync(friend, "/api/v1/lists/personal")).Should().BeEmpty("it belongs to someone else");
        // The screen of a shared list asks for its site by address.
        (await friend.GetAsync($"/api/v1/sites/by-alias/{alias}")).StatusCode.Should().Be(HttpStatusCode.OK);

        // Deleted, seen by its owner alone, and restored with its items.
        (await owner.DeleteAsync($"/api/v1/lists/{listId}")).IsSuccessStatusCode.Should().BeTrue();
        (await RowsAsync(owner, "/api/v1/lists/personal/deleted")).Should().ContainSingle().Which.GetProperty("id").GetGuid().Should().Be(listId);
        (await RowsAsync(friend, "/api/v1/lists/personal/deleted")).Should().BeEmpty();
        (await friend.PostAsync($"/api/v1/lists/{listId}/restore", null)).IsSuccessStatusCode.Should().BeFalse();
        (await owner.PostAsync($"/api/v1/lists/{listId}/restore", null)).IsSuccessStatusCode.Should().BeTrue();
        (await RowsAsync(owner, "/api/v1/lists/personal/deleted")).Should().BeEmpty();
        Titles(await QueryAsync(friend, listId)).Should().Equal("Dế Mèn phiêu lưu ký");

        // The person leaves: who takes over finds the lists in an ordinary site.
        var report = await admin.PostAsJsonAsync($"/api/v1/admin/offboarding/{ownerId}", new { recipientId = friendId, revokeLinks = true, deactivate = true });
        report.IsSuccessStatusCode.Should().BeTrue(await report.Content.ReadAsStringAsync());
        (await RowsAsync(friend, "/api/v1/sites")).Should().Contain(s => s.GetProperty("id").GetGuid() == place);
        (await friend.GetAsync($"/api/v1/lists/{hidden}")).StatusCode.Should().Be(HttpStatusCode.OK);
    }

    [Fact]
    public async Task A_list_from_a_template_has_its_columns_views_and_indexes_and_items_follow_the_column_rules()
    {
        var c = await SiteAsync();
        var listId = await CreateListAsync(c.Owner, c.SiteId, "Vấn đề", "issues");
        var columns = (await (await c.Owner.GetAsync($"/api/v1/lists/{listId}/columns")).ReadJsonAsync()).EnumerateArray().ToList();
        columns.Select(x => x.GetProperty("key").GetString()).Should().Contain(["title", "status", "priority", "assigned_to", "due", "days_allowed"]);
        var views = (await (await c.Owner.GetAsync($"/api/v1/lists/{listId}/views")).ReadJsonAsync()).EnumerateArray().ToList();
        views.Should().Contain(v => v.GetProperty("kind").GetString() == "board" && v.GetProperty("boardColumn").GetString() == "status");
        // "Đánh chỉ mục" makes a real expression index (decision Z3).
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var indexes = await db.Database.SqlQuery<string>($"SELECT indexname AS \"Value\" FROM pg_indexes WHERE schemaname = 'lists' AND indexdef LIKE {"%" + listId + "%"}").ToListAsync();
            indexes.Should().HaveCount(3, "status, assigned_to and due are indexed in the issue tracker template");
        }

        var item = await AddItemAsync(c.Member, listId, new { title = "Máy in hỏng", status = "New", priority = "High", due = "2026-12-05T00:00:00Z" });
        item.GetProperty("values").GetProperty("days_allowed").ValueKind.Should().Be(JsonValueKind.Number, "the calculated column is computed on save");
        // Required, choices and types are the shared column rules (ColumnValues.Normalize).
        (await c.Member.PostAsJsonAsync($"/api/v1/lists/{listId}/items", new { values = new { status = "New" } })).StatusCode.Should().Be(HttpStatusCode.BadRequest);
        var bad = await c.Member.PostAsJsonAsync($"/api/v1/lists/{listId}/items", new { values = new { title = "X", status = "Maybe" } });
        bad.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await bad.Content.ReadAsStringAsync()).Should().Contain("lựa chọn");
        (await c.Member.PostAsJsonAsync($"/api/v1/lists/{listId}/items", new { values = new { title = "X", status = "New", days_allowed = 3 } })).StatusCode.Should().Be(HttpStatusCode.BadRequest);
        // Readers read but do not add.
        (await c.Visitor.PostAsJsonAsync($"/api/v1/lists/{listId}/items", new { values = new { title = "X", status = "New" } })).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        Titles(await QueryAsync(c.Visitor, listId)).Should().Contain("Máy in hỏng");
        (await (await c.Owner.GetAsync($"/api/v1/lists/{listId}")).ReadJsonAsync()).GetProperty("itemCount").GetInt32().Should().Be(1);
    }

    [Fact]
    public async Task Every_built_in_template_makes_a_working_list()
    {
        // SP-188: the Microsoft Lists set. Each template's columns, views and rules fit together and take an item.
        var c = await SiteAsync();
        var templates = (await (await c.Owner.GetAsync("/api/v1/list-templates")).ReadJsonAsync()).EnumerateArray().Select(t => t.GetProperty("template").GetString()!).ToList();
        templates.Should().Contain(["issues", "assets", "onboarding", "work_progress", "content_scheduler", "event_itinerary", "recruitment", "travel_requests"]);
        var lists = new Dictionary<string, Guid>();
        foreach (var t in templates)
        {
            var id = lists[t] = await CreateListAsync(c.Owner, c.SiteId, $"Mẫu {t}", t);
            var keys = (await (await c.Owner.GetAsync($"/api/v1/lists/{id}/columns")).ReadJsonAsync()).EnumerateArray().Select(x => x.GetProperty("key").GetString()).ToHashSet();
            foreach (var v in (await (await c.Owner.GetAsync($"/api/v1/lists/{id}/views")).ReadJsonAsync()).EnumerateArray())
            {
                v.GetProperty("columns").EnumerateArray().Select(x => x.GetString()).Should().BeSubsetOf(keys, t);
                foreach (var used in new[] { "sortBy", "groupBy", "boardColumn", "calendarStart", "calendarEnd" })
                    if (v.TryGetProperty(used, out var k) && k.GetString() is { } key) keys.Should().Contain(key, $"{used} of {t}");
            }
        }

        var trip = await AddItemAsync(c.Owner, lists["travel_requests"], new
        {
            title = "Đà Nẵng", reason = "Khảo sát", requester = c.MemberId, start = "2026-12-01T01:00:00Z", end = "2026-12-03T10:00:00Z", airfare = 3200000,
        });
        trip.GetProperty("values").GetProperty("days").GetDouble().Should().Be(3);
        var session = await AddItemAsync(c.Owner, lists["event_itinerary"], new
        {
            title = "Khai mạc", start = "2026-12-01T01:00:00Z", end = "2026-12-01T02:30:00Z", speakers = new[] { c.MemberId, c.VisitorId },
        });
        session.GetProperty("values").GetProperty("minutes").GetDouble().Should().Be(90);
        session.GetProperty("values").GetProperty("speakers").GetArrayLength().Should().Be(2);

        // The issue tracker links issues of the same list, and tells the assigned person — but not about their own change.
        async Task<int> ToldAsync()
        {
            using var scope = factory.Services.CreateScope();
            return await scope.ServiceProvider.GetRequiredService<AppDbContext>().Notifications.CountAsync(n => n.UserId == c.MemberId && n.Type == "list_rule");
        }
        var issues = lists["issues"];
        var first = (await AddItemAsync(c.Owner, issues, new { title = "Mất mạng", status = "New", assigned_to = c.MemberId })).GetProperty("id").GetGuid();
        (await ToldAsync()).Should().Be(1);
        await AddItemAsync(c.Owner, issues, new { title = "Mất mạng tầng 2", status = "Duplicate", related_issue = first });
        (await ToldAsync()).Should().Be(1);
        async Task StatusAsync(HttpClient who, string status) =>
            (await who.PatchAsJsonAsync($"/api/v1/list-items/{first}", new { values = new { status } })).StatusCode.Should().Be(HttpStatusCode.OK);
        await StatusAsync(c.Member, "In progress");
        (await ToldAsync()).Should().Be(1);
        await StatusAsync(c.Owner, "Blocked");
        (await ToldAsync()).Should().Be(2);
    }

    [Fact]
    public async Task Multiple_choices_and_tags_are_saved_as_text_not_as_references()
    {
        var c = await SiteAsync();
        var listId = await CreateListAsync(c.Owner, c.SiteId, "Nhiều lựa chọn");
        await AddColumnAsync(c.Owner, listId, new { name = "Kinds", type = "multiChoice", choices = new[] { "A", "B", "C" } });
        await AddColumnAsync(c.Owner, listId, new { name = "Labels", type = "tags" });
        var item = await AddItemAsync(c.Member, listId, new { title = "X", kinds = new[] { "A", "C" }, labels = new[] { "đỏ", "xanh" } });
        item.GetProperty("values").GetProperty("kinds").EnumerateArray().Select(x => x.GetString()).Should().Equal("A", "C");
        item.GetProperty("values").GetProperty("labels").EnumerateArray().Select(x => x.GetString()).Should().Equal("đỏ", "xanh");
    }

    [Fact]
    public async Task Tags_become_keywords_offered_to_everyone()
    {
        // SP-242: words of this run only, the keyword set is the whole organisation's.
        var run = Guid.NewGuid().ToString("N")[..8];
        var c = await SiteAsync();
        var listId = await CreateListAsync(c.Owner, c.SiteId, "Từ khoá");
        await AddColumnAsync(c.Owner, listId, new { name = "Labels", type = "tags" });
        async Task<string?[]> SuggestAsync(string q) =>
            (await (await c.Owner.GetAsync($"/api/v1/keywords?q={Uri.EscapeDataString(q)}")).ReadJsonAsync()).EnumerateArray().Select(x => x.GetString()).ToArray();
        static string?[] Labels(JsonElement item) => item.GetProperty("values").GetProperty("labels").EnumerateArray().Select(x => x.GetString()).ToArray();

        (await SuggestAsync($"{run}")).Should().BeEmpty();
        await AddItemAsync(c.Member, listId, new { title = "X", labels = new[] { $"Đấu thầu {run}", $"Gói {run}" } });
        // Someone else is offered the word, typed without accents.
        (await SuggestAsync($"dau thau {run}")).Should().Equal($"Đấu thầu {run}");
        // Another case of the same word is that word, and the same word twice is one tag.
        Labels(await AddItemAsync(c.Owner, listId, new { title = "Y", labels = new[] { $"đấu THẦU {run}", $"Đấu thầu {run}" } })).Should().Equal($"Đấu thầu {run}");
        (await SuggestAsync(run)).Should().BeEquivalentTo([$"Đấu thầu {run}", $"Gói {run}"]);

        // The set is in the term store: renaming a term there renames what is written from then on; a deprecated one is not offered.
        var admin = await factory.AdminClientAsync();
        var set = (await (await admin.GetAsync("/api/v1/term-store")).ReadJsonAsync()).EnumerateArray()
            .SelectMany(g => g.GetProperty("sets").EnumerateArray()).Single(s => s.GetProperty("name").GetString() == "Keywords").GetProperty("id").GetGuid();
        var terms = (await (await admin.GetAsync($"/api/v1/term-sets/{set}")).ReadJsonAsync()).GetProperty("terms").EnumerateArray().ToList();
        Guid Term(string name) => terms.Single(t => t.GetProperty("name").GetString() == name).GetProperty("id").GetGuid();
        (await admin.PutAsJsonAsync($"/api/v1/term-sets/{set}/terms/{Term($"Đấu thầu {run}")}", new { name = $"Mua sắm {run}" })).EnsureSuccessStatusCode();
        (await admin.PutAsJsonAsync($"/api/v1/term-sets/{set}/terms/{Term($"Gói {run}")}", new { name = $"Gói {run}", isDeprecated = true })).EnsureSuccessStatusCode();
        Labels(await AddItemAsync(c.Owner, listId, new { title = "Z", labels = new[] { $"Đấu thầu {run}", $"MUA SẮM {run}" } })).Should().Equal($"Mua sắm {run}");
        (await SuggestAsync(run)).Should().Equal($"Mua sắm {run}");
    }

    [Fact]
    public async Task A_list_created_on_the_navigation_says_so_in_its_settings()
    {
        // The settings page reads the list's own setting: unset, saving that page took the list off the navigation.
        var c = await SiteAsync();
        var r = await c.Owner.PostAsJsonAsync($"/api/v1/sites/{c.SiteId}/lists", new { title = "Trên điều hướng", template = "issues", showInNavigation = true });
        r.StatusCode.Should().Be(HttpStatusCode.OK, await r.Content.ReadAsStringAsync());
        var listId = (await r.ReadJsonAsync()).GetProperty("id").GetGuid();
        var list = await (await c.Owner.GetAsync($"/api/v1/lists/{listId}")).ReadJsonAsync();
        list.GetProperty("settings").GetProperty("showInNavigation").GetBoolean().Should().BeTrue();
        (await (await c.Owner.GetAsync($"/api/v1/sites/{c.SiteId}/lists")).ReadJsonAsync()).EnumerateArray()
            .Single(l => l.GetProperty("id").GetGuid() == listId).GetProperty("showInNavigation").GetBoolean().Should().BeTrue();
    }

    [Fact]
    public async Task Formulas_validation_and_uniqueness_are_checked_on_the_server()
    {
        var c = await SiteAsync();
        var listId = await CreateListAsync(c.Owner, c.SiteId, "Đơn hàng");
        await AddColumnAsync(c.Owner, listId, new { name = "Code", type = "text", unique = true });
        await AddColumnAsync(c.Owner, listId, new { name = "Qty", type = "number", formula = "=[Qty]>0", validationMessage = "Số lượng phải lớn hơn 0" });
        await AddColumnAsync(c.Owner, listId, new { name = "Price", type = "currency", currency = "VND" });
        await AddColumnAsync(c.Owner, listId, new { name = "Total", type = "calculated", formula = "=[Qty]*[Price]", resultType = "currency" });
        await AddColumnAsync(c.Owner, listId, new { name = "Label", type = "calculated", formula = "=UPPER([Code])&\"-\"&TEXT([Total],\"#,##0\")", resultType = "text" });
        // Calculated columns cannot use volatile values; cycles and unknown columns are refused.
        (await c.Owner.PostAsJsonAsync($"/api/v1/lists/{listId}/columns", new { name = "Bad", type = "calculated", formula = "=TODAY()", resultType = "datetime" })).StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await c.Owner.PostAsJsonAsync($"/api/v1/lists/{listId}/columns", new { name = "Bad", type = "calculated", formula = "=[Nope]+1", resultType = "number" })).StatusCode.Should().Be(HttpStatusCode.BadRequest);
        // Item validation across columns.
        var list = await (await c.Owner.GetAsync($"/api/v1/lists/{listId}")).ReadJsonAsync();
        (await c.Owner.PutAsJsonAsync($"/api/v1/lists/{listId}", new
        {
            title = "Đơn hàng", description = (string?)null,
            settings = new { versioning = true, versionLimit = 50, attachments = true, comments = true, itemRead = "all", itemEdit = "all", validation = "=[Price]<=1000000", validationMessage = "Giá tối đa 1 triệu" },
        })).StatusCode.Should().Be(HttpStatusCode.NoContent);
        _ = list;

        var a = await AddItemAsync(c.Member, listId, new { title = "A", code = "ab1", qty = 2, price = 1500 });
        a.GetProperty("values").GetProperty("total").GetDecimal().Should().Be(3000);
        a.GetProperty("values").GetProperty("label").GetString().Should().Be("AB1-3,000");
        var dup = await c.Member.PostAsJsonAsync($"/api/v1/lists/{listId}/items", new { values = new { title = "B", code = "AB1", qty = 1, price = 1 } });
        dup.StatusCode.Should().Be(HttpStatusCode.Conflict, "uniqueness ignores case like SharePoint");
        var zero = await c.Member.PostAsJsonAsync($"/api/v1/lists/{listId}/items", new { values = new { title = "C", code = "c1", qty = 0, price = 1 } });
        (await zero.Content.ReadAsStringAsync()).Should().Contain("Số lượng phải lớn hơn 0");
        var expensive = await c.Member.PostAsJsonAsync($"/api/v1/lists/{listId}/items", new { values = new { title = "D", code = "d1", qty = 1, price = 2000000 } });
        (await expensive.Content.ReadAsStringAsync()).Should().Contain("Giá tối đa 1 triệu");

        // Changing a formula recomputes every item.
        var totalId = (await (await c.Owner.GetAsync($"/api/v1/lists/{listId}/columns")).ReadJsonAsync()).EnumerateArray().First(x => x.GetProperty("key").GetString() == "total").GetProperty("id").GetGuid();
        (await c.Owner.PutAsJsonAsync($"/api/v1/lists/{listId}/columns/{totalId}", new { name = "Total", type = "calculated", formula = "=[Qty]*[Price]*2", resultType = "currency" }))
            .IsSuccessStatusCode.Should().BeTrue();
        var page = await QueryAsync(c.Member, listId);
        page.GetProperty("items")[0].GetProperty("values").GetProperty("total").GetDecimal().Should().Be(6000);
        // A column used by a formula cannot be deleted.
        var qtyId = (await (await c.Owner.GetAsync($"/api/v1/lists/{listId}/columns")).ReadJsonAsync()).EnumerateArray().First(x => x.GetProperty("key").GetString() == "qty").GetProperty("id").GetGuid();
        (await c.Owner.DeleteAsync($"/api/v1/lists/{listId}/columns/{qtyId}")).StatusCode.Should().Be(HttpStatusCode.Conflict);
    }

    /// <summary>S-403: a view sorts by a second column ("then by"), paged by number; a column header click sorts by that column alone.</summary>
    [Fact]
    public async Task A_view_sorts_by_two_columns()
    {
        var c = await SiteAsync();
        var listId = await CreateListAsync(c.Owner, c.SiteId, "Hai cột sắp");
        await AddColumnAsync(c.Owner, listId, new { name = "Status", type = "choice", choices = new[] { "Open", "Done" } });
        await AddColumnAsync(c.Owner, listId, new { name = "Points", type = "number" });
        var data = new (string Title, string? Status, int Points)[] { ("A", "Open", 1), ("B", "Done", 5), ("C", "Open", 7), ("D", null, 2), ("E", "Done", 3), ("F", "Open", 4) };
        foreach (var (title, status, points) in data) await AddItemAsync(c.Member, listId, new { title, status, points });

        var viewResponse = await c.Owner.PostAsJsonAsync($"/api/v1/lists/{listId}/views", new
        {
            name = "Trạng thái rồi điểm", kind = "list", personal = false, isDefault = false, columns = new[] { "title", "status", "points" },
            sortBy = "status", sortDescending = false, sortBy2 = "points", sortDescending2 = true,
        });
        viewResponse.StatusCode.Should().Be(HttpStatusCode.OK, await viewResponse.Content.ReadAsStringAsync());
        var viewId = (await viewResponse.ReadJsonAsync()).GetProperty("id").GetGuid();
        var view = (await (await c.Visitor.GetAsync($"/api/v1/lists/{listId}/views")).ReadJsonAsync()).EnumerateArray().Single(v => v.GetProperty("id").GetGuid() == viewId);
        view.GetProperty("sortBy2").GetString().Should().Be("points");
        view.GetProperty("sortDescending2").GetBoolean().Should().BeTrue();

        // Blank status first (ascending), then Done by points down, then Open by points down; pages by number, no cursor.
        var seen = new List<string?>();
        for (var page = 1; ; page++)
        {
            var p = await QueryAsync(c.Visitor, listId, new { viewId, pageSize = 4, page });
            p.GetProperty("nextCursor").ValueKind.Should().Be(JsonValueKind.Null);
            seen.AddRange(Titles(p));
            if (!p.GetProperty("pagedByNumber").GetBoolean()) break;
        }
        seen.Should().Equal("D", "B", "E", "C", "F", "A");
        // A header click: that column alone, with a cursor again.
        Titles(await QueryAsync(c.Visitor, listId, new { viewId, sortBy = "points" })).Should().Equal("A", "D", "E", "F", "B", "C");

        // "Then by" needs a first sort and another column; a multi-value column cannot sort.
        var bad = await c.Owner.PutAsJsonAsync($"/api/v1/lists/{listId}/views/{viewId}", new
        {
            name = "Trạng thái rồi điểm", kind = "list", personal = false, isDefault = false, columns = new[] { "title" }, sortBy2 = "points",
        });
        bad.StatusCode.Should().Be(HttpStatusCode.OK);
        (await (await c.Visitor.GetAsync($"/api/v1/lists/{listId}/views")).ReadJsonAsync()).EnumerateArray().Single(v => v.GetProperty("id").GetGuid() == viewId)
            .GetProperty("sortBy2").ValueKind.Should().Be(JsonValueKind.Null);
        (await c.Owner.PutAsJsonAsync($"/api/v1/lists/{listId}/views/{viewId}", new
        {
            name = "Sai", kind = "list", personal = false, isDefault = false, columns = new[] { "title" }, sortBy = "status", sortBy2 = "khong_co",
        })).StatusCode.Should().Be(HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task Views_filter_sort_group_total_and_page_with_a_cursor()
    {
        var c = await SiteAsync();
        var listId = await CreateListAsync(c.Owner, c.SiteId, "Công việc");
        await AddColumnAsync(c.Owner, listId, new { name = "Status", type = "choice", choices = new[] { "Open", "Done" }, isIndexed = true });
        await AddColumnAsync(c.Owner, listId, new { name = "Points", type = "number", isIndexed = true });
        for (var i = 1; i <= 9; i++) await AddItemAsync(c.Member, listId, new { title = $"Việc {i}", status = i % 3 == 0 ? "Done" : "Open", points = i });

        // Keyset paging over a sort: every item once, in order.
        var seen = new List<string?>();
        string? cursor = null;
        do
        {
            var page = await QueryAsync(c.Visitor, listId, new { sortBy = "points", sortDescending = true, pageSize = 4, cursor });
            page.GetProperty("total").GetInt64().Should().Be(9);
            seen.AddRange(Titles(page));
            cursor = page.GetProperty("nextCursor").GetString();
        } while (cursor is not null);
        seen.Should().Equal(Enumerable.Range(1, 9).Reverse().Select(i => $"Việc {i}"));

        var filtered = await QueryAsync(c.Visitor, listId, new { filters = new object[] { new { column = "status", op = "eq", value = "Done" }, new { column = "points", op = "gt", value = 3 } } });
        Titles(filtered).Should().BeEquivalentTo(["Việc 6", "Việc 9"]);
        // Unsorted "equals" on an indexed column reads that column's index: still creation order, and keyset paging still sees every item once.
        var open = new List<string?>();
        cursor = null;
        do
        {
            var page = await QueryAsync(c.Visitor, listId, new { filters = new object[] { new { column = "status", op = "eq", value = "Open" } }, pageSize = 4, cursor });
            open.AddRange(Titles(page));
            cursor = page.GetProperty("nextCursor").GetString();
        } while (cursor is not null);
        open.Should().Equal(new[] { 1, 2, 4, 5, 7, 8 }.Select(i => $"Việc {i}"));
        Titles(await QueryAsync(c.Visitor, listId, new { search = "viec 7" })).Should().Equal("Việc 7");
        Titles(await QueryAsync(c.Visitor, listId, new { filters = new object[] { new { column = "status", op = "in", value = new[] { "Done" } } } })).Should().HaveCount(3);

        // A view with grouping and totals (count per group over every matching item, not the page).
        var viewResponse = await c.Owner.PostAsJsonAsync($"/api/v1/lists/{listId}/views", new
        {
            name = "Theo trạng thái", kind = "list", personal = false, isDefault = false, columns = new[] { "title", "status", "points" }, groupBy = "status",
            totals = new Dictionary<string, string> { ["points"] = "sum", ["title"] = "count" },
        });
        viewResponse.StatusCode.Should().Be(HttpStatusCode.OK, await viewResponse.Content.ReadAsStringAsync());
        var viewId = (await viewResponse.ReadJsonAsync()).GetProperty("id").GetGuid();
        var grouped = await QueryAsync(c.Visitor, listId, new { viewId, pageSize = 2 });
        grouped.GetProperty("groups").EnumerateArray().Select(g => (g.GetProperty("value").GetString(), g.GetProperty("count").GetInt32())).Should().BeEquivalentTo([("Done", 3), ("Open", 6)]);
        grouped.GetProperty("totals").GetProperty("points").GetDecimal().Should().Be(45);
        grouped.GetProperty("totals").GetProperty("title").GetDecimal().Should().Be(9);
        // Readers make personal views only; public views are for who manages the list.
        (await c.Visitor.PostAsJsonAsync($"/api/v1/lists/{listId}/views", new { name = "Của tôi", kind = "list", personal = false, isDefault = false, columns = new[] { "title" } }))
            .StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await c.Visitor.PostAsJsonAsync($"/api/v1/lists/{listId}/views", new { name = "Của tôi", kind = "list", personal = true, isDefault = false, columns = new[] { "title" } }))
            .StatusCode.Should().Be(HttpStatusCode.OK);
        (await c.Owner.PostAsJsonAsync($"/api/v1/lists/{listId}/views", new { name = "Bảng", kind = "board", personal = false, isDefault = false, columns = new[] { "title" }, boardColumn = "points" }))
            .StatusCode.Should().Be(HttpStatusCode.BadRequest, "a board splits by a choice column");
    }

    [Fact]
    public async Task Item_permissions_and_own_items_settings_trim_views_in_SQL()
    {
        var c = await SiteAsync();
        var listId = await CreateListAsync(c.Owner, c.SiteId, "Hồ sơ");
        var secret = await AddItemAsync(c.Owner, listId, new { title = "Bí mật" });
        await AddItemAsync(c.Owner, listId, new { title = "Công khai" });
        var secretId = secret.GetProperty("id").GetGuid();
        // Stop inheriting without copying: only who manages it keeps access (S-409 item-level permissions).
        (await c.Owner.PostAsync($"/api/v1/items/{secretId}/inheritance?copy=false", null)).IsSuccessStatusCode.Should().BeTrue();
        var page = await QueryAsync(c.Visitor, listId);
        Titles(page).Should().Equal("Công khai");
        page.GetProperty("total").GetInt64().Should().Be(1, "the count is over the trimmed set");
        (await c.Visitor.GetAsync($"/api/v1/list-items/{secretId}")).StatusCode.Should().Be(HttpStatusCode.NotFound);
        Titles(await QueryAsync(c.Owner, listId)).Should().HaveCount(2);

        // "Người dùng chỉ đọc mục của mình": for people without "Quản lý danh sách" (SharePoint's Edit level has it, so members see all).
        var (contributor, contributorId, _) = await factory.CreateUserClientAsync("bien_tap");
        (await c.Owner.PostAsJsonAsync($"/api/v1/items/{c.SpaceId}/permissions",
            new { targets = new[] { new { kind = "user", id = contributorId } }, levelId = "0193f000-0000-7000-8000-000000000004", notify = false })).IsSuccessStatusCode.Should().BeTrue();
        var other = await CreateListAsync(c.Owner, c.SiteId, "Phiếu");
        await AddItemAsync(c.Owner, other, new { title = "Của chủ" });
        var mine = (await AddItemAsync(contributor, other, new { title = "Của người đóng góp" })).GetProperty("id").GetGuid();
        (await c.Owner.PutAsJsonAsync($"/api/v1/lists/{other}", new
        {
            title = "Phiếu", description = (string?)null, settings = new { versioning = true, versionLimit = 50, attachments = true, comments = true, itemRead = "own", itemEdit = "own" },
        })).StatusCode.Should().Be(HttpStatusCode.NoContent);
        Titles(await QueryAsync(contributor, other)).Should().Equal("Của người đóng góp");
        Titles(await QueryAsync(c.Member, other)).Should().HaveCount(2, "who manages the list sees every item");
        var ownersItem = (await QueryAsync(c.Owner, other)).GetProperty("items").EnumerateArray().First(i => i.GetProperty("id").GetGuid() != mine).GetProperty("id").GetGuid();
        (await contributor.GetAsync($"/api/v1/list-items/{ownersItem}")).StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await contributor.PatchAsJsonAsync($"/api/v1/list-items/{mine}", new { values = new { title = "Đã sửa" } })).IsSuccessStatusCode.Should().BeTrue();
    }

    [Fact]
    public async Task Content_approval_hides_pending_items_and_keeps_the_approved_values_for_readers()
    {
        var c = await SiteAsync();
        var listId = await CreateListAsync(c.Owner, c.SiteId, "Tin nội bộ");
        (await c.Owner.PutAsJsonAsync($"/api/v1/lists/{listId}", new
        {
            title = "Tin nội bộ", description = (string?)null, settings = new { versioning = true, versionLimit = 50, attachments = true, contentApproval = true, comments = true, itemRead = "all", itemEdit = "all" },
        })).StatusCode.Should().Be(HttpStatusCode.NoContent);
        var item = await AddItemAsync(c.Member, listId, new { title = "Bản một" });
        item.GetProperty("approvalStatus").GetString().Should().Be("pending");
        var id = item.GetProperty("id").GetGuid();
        Titles(await QueryAsync(c.Visitor, listId)).Should().BeEmpty();
        (await c.Visitor.GetAsync($"/api/v1/list-items/{id}")).StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await c.Member.PostAsJsonAsync($"/api/v1/list-items/{id}/decision", new { approve = true })).StatusCode.Should().Be(HttpStatusCode.Forbidden);

        var (approver, approverId, _) = await factory.CreateUserClientAsync("phe_duyet");
        (await c.Owner.PostAsJsonAsync($"/api/v1/workspaces/{c.SpaceId}/members", new { userIds = new[] { approverId }, role = "approver" })).IsSuccessStatusCode.Should().BeTrue();
        (await approver.PostAsJsonAsync($"/api/v1/list-items/{id}/decision", new { approve = true, comment = "OK" })).StatusCode.Should().Be(HttpStatusCode.NoContent);
        Titles(await QueryAsync(c.Visitor, listId)).Should().Equal("Bản một");

        (await c.Member.PatchAsJsonAsync($"/api/v1/list-items/{id}", new { values = new { title = "Bản hai" } })).IsSuccessStatusCode.Should().BeTrue();
        Titles(await QueryAsync(c.Visitor, listId)).Should().Equal("Bản một");
        Titles(await QueryAsync(c.Member, listId)).Should().Equal("Bản hai");
    }

    [Fact]
    public async Task Lookups_resolve_titles_and_protect_or_cascade_on_delete()
    {
        var c = await SiteAsync();
        var customers = await CreateListAsync(c.Owner, c.SiteId, "Khách hàng");
        await AddColumnAsync(c.Owner, customers, new { name = "City", type = "text" });
        var acme = (await AddItemAsync(c.Owner, customers, new { title = "ACME", city = "Hà Nội" })).GetProperty("id").GetGuid();
        var orders = await CreateListAsync(c.Owner, c.SiteId, "Đơn");
        var lookupId = await AddColumnAsync(c.Owner, orders, new { name = "Customer", type = "lookup", lookupListId = customers, lookupExtra = new[] { "city" }, lookupDelete = "restrict" });
        var order = await AddItemAsync(c.Owner, orders, new { title = "Đơn 1", customer = acme.ToString() });
        order.GetProperty("values").GetProperty("customer").GetString().Should().Be(acme.ToString());
        var page = await QueryAsync(c.Visitor, orders);
        page.GetProperty("lookups").GetProperty(acme.ToString()).GetProperty("title").GetString().Should().Be("ACME");
        page.GetProperty("lookups").GetProperty(acme.ToString()).GetProperty("city").GetString().Should().Be("Hà Nội");
        (await c.Owner.PostAsJsonAsync($"/api/v1/lists/{orders}/items", new { values = new { title = "X", customer = Guid.NewGuid().ToString() } })).StatusCode.Should().Be(HttpStatusCode.BadRequest);
        var options = await (await c.Owner.GetAsync($"/api/v1/lists/{orders}/columns/customer/lookup?query=acm")).ReadJsonAsync();
        options.EnumerateArray().Single().GetProperty("title").GetString().Should().Be("ACME");

        (await c.Owner.PostAsJsonAsync($"/api/v1/lists/{customers}/items/delete", new { ids = new[] { acme } })).StatusCode.Should().Be(HttpStatusCode.Conflict);
        (await c.Owner.DeleteAsync($"/api/v1/lists/{customers}")).StatusCode.Should().Be(HttpStatusCode.Conflict);
        (await c.Owner.PutAsJsonAsync($"/api/v1/lists/{orders}/columns/{lookupId}", new { name = "Customer", type = "lookup", lookupListId = customers, lookupDelete = "cascade" }))
            .IsSuccessStatusCode.Should().BeTrue();
        (await c.Owner.PostAsJsonAsync($"/api/v1/lists/{customers}/items/delete", new { ids = new[] { acme } })).IsSuccessStatusCode.Should().BeTrue();
        Titles(await QueryAsync(c.Owner, orders)).Should().BeEmpty("the order went with its customer");
        // Both are in their list's recycle bin and come back.
        (await (await c.Owner.GetAsync($"/api/v1/lists/{orders}/items/deleted")).ReadJsonAsync()).EnumerateArray().Should().ContainSingle();
        (await c.Owner.PostAsJsonAsync($"/api/v1/lists/{customers}/items/restore", new { ids = new[] { acme } })).IsSuccessStatusCode.Should().BeTrue();
        (await (await c.Owner.GetAsync($"/api/v1/lists/{customers}")).ReadJsonAsync()).GetProperty("itemCount").GetInt32().Should().Be(1);
    }

    [Fact]
    public async Task Versions_bulk_edit_attachments_and_comments()
    {
        var c = await SiteAsync();
        var listId = await CreateListAsync(c.Owner, c.SiteId, "Tài sản");
        await AddColumnAsync(c.Owner, listId, new { name = "Owner", type = "person" });
        var a = (await AddItemAsync(c.Member, listId, new { title = "Laptop" })).GetProperty("id").GetGuid();
        var b = (await AddItemAsync(c.Member, listId, new { title = "Màn hình" })).GetProperty("id").GetGuid();
        (await c.Member.PatchAsJsonAsync($"/api/v1/list-items/{a}", new { values = new { title = "Laptop 14\"" } })).IsSuccessStatusCode.Should().BeTrue();
        var versions = (await (await c.Member.GetAsync($"/api/v1/list-items/{a}/versions")).ReadJsonAsync()).EnumerateArray().ToList();
        versions.Select(v => v.GetProperty("label").GetString()).Should().Equal("2.0", "1.0");
        (await c.Member.PostAsync($"/api/v1/list-items/{a}/versions/{versions[1].GetProperty("id").GetGuid()}/restore", null)).StatusCode.Should().Be(HttpStatusCode.NoContent);
        var restored = await (await c.Member.GetAsync($"/api/v1/list-items/{a}")).ReadJsonAsync();
        restored.GetProperty("items")[0].GetProperty("values").GetProperty("title").GetString().Should().Be("Laptop");
        restored.GetProperty("items")[0].GetProperty("version").GetInt32().Should().Be(3);

        // Grid paste: all or nothing, the error names the item.
        var bad = await c.Member.PatchAsJsonAsync($"/api/v1/lists/{listId}/items", new
        {
            items = new object[] { new { id = a, values = new { owner = c.MemberId.ToString() } }, new { id = b, values = new { owner = "not-a-person" } } },
        });
        bad.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await bad.Content.ReadAsStringAsync()).Should().Contain("#2");
        var page = await QueryAsync(c.Member, listId);
        page.GetProperty("items").EnumerateArray().Select(i => i.GetProperty("values").TryGetProperty("owner", out var o)).Should().OnlyContain(has => !has, "nothing of the failed batch was saved");
        (await c.Member.PatchAsJsonAsync($"/api/v1/lists/{listId}/items", new
        {
            items = new object[] { new { id = a, values = new { owner = c.MemberId.ToString() } }, new { id = b, values = new { owner = c.MemberId.ToString() } } },
        })).IsSuccessStatusCode.Should().BeTrue();
        var withPeople = await QueryAsync(c.Visitor, listId);
        withPeople.GetProperty("people").GetProperty(c.MemberId.ToString()).GetString().Should().NotBeNullOrEmpty();

        using var form = new MultipartFormDataContent();
        var file = new ByteArrayContent(Encoding.UTF8.GetBytes("serial: 123"));
        file.Headers.ContentType = new MediaTypeHeaderValue("text/plain");
        form.Add(file, "file", "serial.txt");
        var att = await (await c.Member.PostAsync($"/api/v1/list-items/{a}/attachments", form)).ReadJsonAsync();
        var download = await c.Visitor.GetAsync($"/api/v1/list-items/{a}/attachments/{att.GetProperty("id").GetGuid()}");
        (await download.Content.ReadAsStringAsync()).Should().Be("serial: 123");
        using var exe = new MultipartFormDataContent { { new ByteArrayContent([0x4D, 0x5A, 0, 0]), "file", "tool.exe" } };
        (await c.Member.PostAsync($"/api/v1/list-items/{a}/attachments", exe)).StatusCode.Should().Be(HttpStatusCode.UnsupportedMediaType);

        (await c.Visitor.PostAsJsonAsync($"/api/v1/list-items/{a}/comments", new { content = "Xem" })).StatusCode.Should().Be(HttpStatusCode.Forbidden, "\"Chỉ xem\" does not comment");
        (await c.Member.PostAsJsonAsync($"/api/v1/list-items/{a}/comments", new { content = "Đã kiểm tra @người xem", mentions = new[] { c.VisitorId } })).IsSuccessStatusCode.Should().BeTrue();
        (await (await c.Visitor.GetAsync($"/api/v1/list-items/{a}/comments")).ReadJsonAsync()).EnumerateArray().Should().ContainSingle();
        using (var scope = factory.Services.CreateScope())
            (await scope.ServiceProvider.GetRequiredService<AppDbContext>().Notifications.CountAsync(n => n.UserId == c.VisitorId && n.Type == "mention")).Should().Be(1);
    }

    [Fact]
    public async Task Rules_notify_only_people_who_can_see_the_item_and_set_values()
    {
        var c = await SiteAsync();
        var listId = await CreateListAsync(c.Owner, c.SiteId, "Yêu cầu");
        await AddColumnAsync(c.Owner, listId, new { name = "Status", type = "choice", choices = new[] { "New", "Approved" } });
        await AddColumnAsync(c.Owner, listId, new { name = "Reviewed", type = "boolean" });
        var (outsider, outsiderId, _) = await factory.CreateUserClientAsync("bien_tap");
        (await c.Owner.PostAsJsonAsync($"/api/v1/lists/{listId}/rules", new
        {
            name = "Báo khi duyệt", trigger = "column_changed", condition = new { column = "status", equals = "Approved" }, action = "notify",
            recipients = new { userIds = new[] { c.VisitorId, outsiderId }, email = true },
        })).IsSuccessStatusCode.Should().BeTrue();
        (await c.Visitor.PutAsJsonAsync("/api/v1/auth/me", new { fullName = "Người nhận", email = $"{c.VisitorId:N}@nhan.test" })).EnsureSuccessStatusCode();
        (await c.Owner.PostAsJsonAsync($"/api/v1/lists/{listId}/rules", new
        {
            trigger = "column_changed", condition = new { column = "status", equals = "Approved" }, action = "set_value", recipients = new { column = "reviewed", value = true },
        })).IsSuccessStatusCode.Should().BeTrue();
        // A personal alert: any change by others.
        (await c.Member.PostAsJsonAsync($"/api/v1/lists/{listId}/rules", new { trigger = "item_created", condition = new { }, action = "notify", recipients = new { }, personal = true }))
            .IsSuccessStatusCode.Should().BeTrue();
        (await c.Visitor.PostAsJsonAsync($"/api/v1/lists/{listId}/rules", new { trigger = "item_created", condition = new { }, action = "notify", recipients = new { userIds = new[] { outsiderId } } }))
            .StatusCode.Should().Be(HttpStatusCode.Forbidden);

        var item = await AddItemAsync(c.Owner, listId, new { title = "Mua ghế", status = "New" });
        var id = item.GetProperty("id").GetGuid();
        var updated = await (await c.Owner.PatchAsJsonAsync($"/api/v1/list-items/{id}", new { values = new { status = "Approved" } })).ReadJsonAsync();
        updated.GetProperty("values").GetProperty("reviewed").GetBoolean().Should().BeTrue();

        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        (await db.Notifications.CountAsync(n => n.UserId == c.VisitorId && n.Type == "list_rule")).Should().Be(1);
        (await db.Notifications.CountAsync(n => n.UserId == outsiderId && n.Type == "list_rule")).Should().Be(0, "the outsider cannot open the list");
        (await db.Notifications.CountAsync(n => n.UserId == c.MemberId && n.Type == "list_rule")).Should().Be(1, "the member's alert on new items");
        factory.Services.GetRequiredService<FakeEmailSender>().Sent.Single(m => m.To == $"{c.VisitorId:N}@nhan.test").Body
            .Should().MatchRegex("href=\"https?://[^\"]+/sites/[^\"]+/lists/" + listId);
        _ = outsider;
    }

    [Fact]
    public async Task A_list_is_created_from_a_CSV_file_and_exported_with_the_view_filters()
    {
        var c = await SiteAsync();
        var csv = "Tên;Ngày;Số tiền;Đã trả;Loại\n" + string.Join("\n", Enumerable.Range(1, 12).Select(i => $"Hoá đơn {i};{i:00}/11/2026;{i * 1000};{(i % 2 == 0 ? "có" : "không")};{(i % 3 == 0 ? "A" : "B")}"));
        using var preview = new MultipartFormDataContent { { new ByteArrayContent(Encoding.UTF8.GetBytes(csv)), "file", "hoa-don.csv" } };
        var guess = await (await c.Owner.PostAsync($"/api/v1/sites/{c.SiteId}/lists/import/preview", preview)).ReadJsonAsync();
        guess.GetProperty("rowCount").GetInt32().Should().Be(12);
        guess.GetProperty("columns").EnumerateArray().Select(x => x.GetProperty("type").GetString()).Should().Equal("text", "date_time", "number", "boolean", "choice");

        using var create = new MultipartFormDataContent
        {
            { new ByteArrayContent(Encoding.UTF8.GetBytes(csv)), "file", "hoa-don.csv" },
            { new StringContent("Hoá đơn"), "title" },
            { new StringContent(JsonSerializer.Serialize(guess.GetProperty("columns").EnumerateArray().Select(x => new
                { header = x.GetProperty("header").GetString(), name = x.GetProperty("header").GetString(), type = x.GetProperty("type").GetString(), isTitle = x.GetProperty("header").GetString() == "Tên" }))), "columns" },
        };
        var result = await (await c.Owner.PostAsync($"/api/v1/sites/{c.SiteId}/lists/import", create)).ReadJsonAsync();
        result.GetProperty("imported").GetInt32().Should().Be(12);
        result.GetProperty("errors").GetArrayLength().Should().Be(0);
        var listId = result.GetProperty("listId").GetGuid();
        var columns = (await (await c.Owner.GetAsync($"/api/v1/lists/{listId}/columns")).ReadJsonAsync()).EnumerateArray().ToDictionary(x => x.GetProperty("name").GetString()!, x => x.GetProperty("key").GetString()!);

        var export = await c.Owner.PostAsJsonAsync($"/api/v1/lists/{listId}/export", new { format = "csv", filters = new object[] { new { column = columns["Loại"], op = "eq", value = "A" } } });
        export.StatusCode.Should().Be(HttpStatusCode.OK);
        var text = await export.Content.ReadAsStringAsync();
        text.Split('\n', StringSplitOptions.RemoveEmptyEntries).Should().HaveCount(5, "the header and the 4 items of type A");
        text.Should().Contain("Hoá đơn 3").And.NotContain("Hoá đơn 2,");

        // Import more rows into the existing list; a bad row is reported, the others go in.
        using var more = new MultipartFormDataContent
        {
            { new ByteArrayContent(Encoding.UTF8.GetBytes("Tên,Số tiền\nThêm 1,500\nThêm 2,abc")), "file", "them.csv" },
            { new StringContent(JsonSerializer.Serialize(new Dictionary<string, string> { ["Tên"] = "title", ["Số tiền"] = columns["Số tiền"] })), "mapping" },
        };
        var appended = await (await c.Owner.PostAsync($"/api/v1/lists/{listId}/import", more)).ReadJsonAsync();
        appended.GetProperty("imported").GetInt32().Should().Be(1);
        appended.GetProperty("errors")[0].GetProperty("row").GetInt32().Should().Be(3);
    }

    [Fact]
    public async Task A_shared_form_adds_items_without_giving_access_to_the_list()
    {
        var c = await SiteAsync();
        var listId = await CreateListAsync(c.Owner, c.SiteId, "Góp ý");
        await AddColumnAsync(c.Owner, listId, new { name = "Detail", type = "multiline_text", required = true });
        var token = (await (await c.Owner.PostAsJsonAsync($"/api/v1/lists/{listId}/form-link", new { enabled = true })).ReadJsonAsync()).GetProperty("token").GetString()!;
        var seen = (await (await c.Visitor.GetAsync($"/api/v1/lists/{listId}")).ReadJsonAsync()).GetProperty("settings");
        (seen.TryGetProperty("formToken", out var hidden) && hidden.ValueKind == JsonValueKind.String).Should().BeFalse("the link is for who manages the list");
        var (outsider, _, _) = await factory.CreateUserClientAsync("chi_xem");
        (await outsider.GetAsync($"/api/v1/lists/{listId}")).StatusCode.Should().Be(HttpStatusCode.NotFound);
        var form = await (await outsider.GetAsync($"/api/v1/list-forms/{token}")).ReadJsonAsync();
        form.GetProperty("listTitle").GetString().Should().Be("Góp ý");
        (await outsider.PostAsJsonAsync($"/api/v1/list-forms/{token}", new { values = new { title = "Ý kiến" } })).StatusCode.Should().Be(HttpStatusCode.BadRequest, "Detail is required");
        (await outsider.PostAsJsonAsync($"/api/v1/list-forms/{token}", new { values = new { title = "Ý kiến", detail = "Thêm ghế" } })).IsSuccessStatusCode.Should().BeTrue();
        Titles(await QueryAsync(c.Owner, listId)).Should().Equal("Ý kiến");
        (await c.Owner.PostAsJsonAsync($"/api/v1/lists/{listId}/form-link", new { enabled = false })).IsSuccessStatusCode.Should().BeTrue();
        (await outsider.GetAsync($"/api/v1/list-forms/{token}")).StatusCode.Should().Be(HttpStatusCode.NotFound);
    }

    /// <summary>SP-202: a location column keeps an address or "lat, lon" on one line, sorts like text.</summary>
    [Fact]
    public async Task A_location_column_holds_one_line_places()
    {
        var c = await SiteAsync();
        var listId = await CreateListAsync(c.Owner, c.SiteId, "Điểm đến");
        await AddColumnAsync(c.Owner, listId, new { name = "Địa điểm", type = "location" });
        var key = (await (await c.Owner.GetAsync($"/api/v1/lists/{listId}/columns")).ReadJsonAsync()).EnumerateArray()
            .First(x => x.GetProperty("type").GetString() == "location").GetProperty("key").GetString()!;
        await AddItemAsync(c.Owner, listId, new Dictionary<string, object> { ["title"] = "Văn phòng", [key] = "Số 8 Tôn Thất Thuyết, Hà Nội" });
        await AddItemAsync(c.Owner, listId, new Dictionary<string, object> { ["title"] = "Kho", [key] = "21.028333, 105.85" });
        var bad = await c.Owner.PostAsJsonAsync($"/api/v1/lists/{listId}/items", new { values = new Dictionary<string, object> { ["title"] = "X", [key] = "dòng 1\ndòng 2" } });
        bad.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await bad.Content.ReadAsStringAsync()).Should().Contain("chỉ gồm một dòng");
        Titles(await QueryAsync(c.Owner, listId, new { sortBy = key, sortDescending = false })).Should().Equal("Kho", "Văn phòng");
    }
}
