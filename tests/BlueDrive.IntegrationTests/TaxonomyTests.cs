using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using BlueDrive.Application.Features.Lists;
using BlueDrive.IntegrationTests.Infrastructure;
using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;

namespace BlueDrive.IntegrationTests;

/// <summary>BlueSite Phase 6: term store, content types, multilingual pages, page audiences (spec 6.6, 6.2.8–9; S-601 … S-604, S-208, S-209).</summary>
[Collection(ApiCollection.Name)]
public class TaxonomyTests(ApiFactory factory)
{
    private static async Task<Guid> IdAsync(HttpResponseMessage r)
    {
        r.StatusCode.Should().Be(HttpStatusCode.OK, await r.Content.ReadAsStringAsync());
        return (await r.ReadJsonAsync()).GetProperty("id").GetGuid();
    }

    [Fact]
    public async Task Term_sets_have_nested_terms_synonyms_labels_reuse_and_deprecation()
    {
        await SiteTests.EnableSitesAsync(factory);
        var admin = await factory.AdminClientAsync();
        var (manager, managerId, _) = await factory.CreateUserClientAsync("bien_tap");
        var (other, _, _) = await factory.CreateUserClientAsync("bien_tap");
        var group = await IdAsync(await admin.PostAsJsonAsync("/api/v1/term-groups", new { name = $"Phân loại {Guid.NewGuid():N}"[..20], managerIds = new[] { managerId } }));
        (await other.PostAsJsonAsync("/api/v1/term-sets", new { groupId = group, name = "Phòng ban" })).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        var set = await IdAsync(await manager.PostAsJsonAsync("/api/v1/term-sets", new { groupId = group, name = "Phòng ban" }));
        var hr = await IdAsync(await manager.PostAsJsonAsync($"/api/v1/term-sets/{set}/terms", new { name = "Nhân sự", labels = new { en = "Human resources" }, synonyms = new[] { "HR" } }));
        var payroll = await IdAsync(await manager.PostAsJsonAsync($"/api/v1/term-sets/{set}/terms", new { parentId = hr, name = "Tiền lương" }));
        (await manager.PutAsJsonAsync($"/api/v1/term-sets/{set}/terms/{hr}", new { parentId = payroll, name = "Nhân sự" })).StatusCode.Should().Be(HttpStatusCode.BadRequest, "no cycle");

        var bySynonym = await (await other.GetAsync($"/api/v1/term-sets/{set}/search?query=hr&language=en")).ReadJsonAsync();
        bySynonym.EnumerateArray().Select(t => t.GetProperty("label").GetString()).Should().Contain("Human resources");
        var path = await (await other.GetAsync($"/api/v1/term-sets/{set}/search?query=luong&language=vi")).ReadJsonAsync();
        path[0].GetProperty("path").GetString().Should().Be("Nhân sự › Tiền lương");

        // Reuse in another set: the copy follows the source's name.
        var other2 = await IdAsync(await manager.PostAsJsonAsync("/api/v1/term-sets", new { groupId = group, name = "Chủ đề" }));
        var copy = await IdAsync(await manager.PostAsJsonAsync($"/api/v1/term-sets/{other2}/reuse", new { sourceTermId = hr }));
        (await manager.PutAsJsonAsync($"/api/v1/term-sets/{set}/terms/{hr}", new { name = "Tổ chức nhân sự", synonyms = new[] { "HR" } })).IsSuccessStatusCode.Should().BeTrue();
        var reused = await (await manager.GetAsync($"/api/v1/term-sets/{other2}")).ReadJsonAsync();
        reused.GetProperty("terms").EnumerateArray().Single(t => t.GetProperty("id").GetGuid() == copy).GetProperty("name").GetString().Should().Be("Tổ chức nhân sự");
        (await manager.DeleteAsync($"/api/v1/terms/{hr}")).StatusCode.Should().Be(HttpStatusCode.Conflict);

        // A term column takes terms of its set; a deprecated term is not offered nor assigned any more.
        var site = await SiteTests.CreateSiteAsync(manager, "Thuật ngữ");
        var list = await IdAsync(await manager.PostAsJsonAsync($"/api/v1/sites/{site.GetProperty("id").GetGuid()}/lists", new { title = "Hồ sơ" }));
        await IdAsync(await manager.PostAsJsonAsync($"/api/v1/lists/{list}/columns", new { name = "Dept", type = "term", termSetId = set }));
        (await manager.PostAsJsonAsync($"/api/v1/lists/{list}/items", new { values = new { title = "A", dept = payroll.ToString() } })).IsSuccessStatusCode.Should().BeTrue();
        (await manager.PostAsJsonAsync($"/api/v1/lists/{list}/items", new { values = new { title = "B", dept = copy.ToString() } })).StatusCode.Should().Be(HttpStatusCode.BadRequest, "a term of another set");
        (await manager.PutAsJsonAsync($"/api/v1/term-sets/{set}/terms/{payroll}", new { parentId = hr, name = "Tiền lương", isDeprecated = true })).IsSuccessStatusCode.Should().BeTrue();
        (await manager.PostAsJsonAsync($"/api/v1/lists/{list}/items", new { values = new { title = "C", dept = payroll.ToString() } })).StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await (await other.GetAsync($"/api/v1/term-sets/{set}/search?query=luong")).ReadJsonAsync()).GetArrayLength().Should().Be(0);
    }

    [Fact]
    public async Task A_site_takes_its_navigation_from_a_term_set()
    {
        // SP-284 (SharePoint's managed navigation).
        await SiteTests.EnableSitesAsync(factory);
        var admin = await factory.AdminClientAsync();
        var (owner, ownerId, _) = await factory.CreateUserClientAsync("bien_tap");
        var (reader, _, _) = await factory.CreateUserClientAsync("bien_tap");
        var group = await IdAsync(await admin.PostAsJsonAsync("/api/v1/term-groups", new { name = $"Menu {Guid.NewGuid():N}"[..20], managerIds = new[] { ownerId } }));
        var set = await IdAsync(await owner.PostAsJsonAsync("/api/v1/term-sets", new { groupId = group, name = "Menu", customSort = true }));
        Task<HttpResponseMessage> Add(object term) => owner.PostAsJsonAsync($"/api/v1/term-sets/{set}/terms", term);
        (await Add(new { name = "Xấu", navigationUrl = "javascript:alert(1)" })).StatusCode.Should().Be(HttpStatusCode.BadRequest);
        var services = await IdAsync(await Add(new { name = "Dịch vụ", labels = new { en = "Services" }, sortOrder = 2 }));
        var hr = await IdAsync(await Add(new { name = "Nhân sự", parentId = services, navigationUrl = "/sites/nhan-su" }));
        var level3 = await IdAsync(await Add(new { name = "Lương", parentId = hr, navigationUrl = "https://example.org/luong" }));
        await IdAsync(await Add(new { name = "Cấp 4", parentId = level3, navigationUrl = "/x" }));
        await IdAsync(await Add(new { name = "Trang chủ", sortOrder = 1, navigationUrl = "/" }));
        await IdAsync(await Add(new { name = "Cũ", sortOrder = 0, navigationUrl = "/cu", isDeprecated = true }));

        var id = (await SiteTests.CreateSiteAsync(owner, "Menu thuật ngữ", privacy: "public")).GetProperty("id").GetGuid();
        async Task<List<JsonElement>> Menu() => (await (await reader.GetAsync($"/api/v1/sites/{id}")).ReadJsonAsync()).GetProperty("navigation").EnumerateArray().ToList();
        static string? Title(JsonElement n) => n.GetProperty("title").GetString();
        (await owner.PutAsJsonAsync($"/api/v1/sites/{id}/navigation", new { area = "site", nodes = new[] { new { title = "Riêng", url = "/", targetKind = "url" } } })).IsSuccessStatusCode.Should().BeTrue();
        (await reader.PutAsJsonAsync($"/api/v1/sites/{id}/navigation-source", new { termSetId = set })).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await owner.PutAsJsonAsync($"/api/v1/sites/{id}/navigation-source", new { termSetId = set })).StatusCode.Should().Be(HttpStatusCode.NoContent);

        var menu = await Menu();
        menu.Select(Title).Should().Equal("Trang chủ", "Dịch vụ");
        menu[1].GetProperty("targetKind").GetString().Should().Be("label");
        menu[1].GetProperty("titleTranslations").GetProperty("en").GetString().Should().Be("Services");
        var second = menu[1].GetProperty("children").EnumerateArray().Single();
        second.GetProperty("url").GetString().Should().Be("/sites/nhan-su");
        second.GetProperty("children").EnumerateArray().Single().GetProperty("children").GetArrayLength().Should().Be(0, "three levels");

        // The term store changes every site that uses the set.
        await IdAsync(await owner.PutAsJsonAsync($"/api/v1/term-sets/{set}/terms/{services}", new { name = "Dịch vụ nội bộ", sortOrder = 0 }));
        (await Menu()).Select(Title).Should().Equal("Dịch vụ nội bộ", "Trang chủ");

        // Another site's own term set is not to be had; back to the site's links, which were kept.
        var otherSite = (await SiteTests.CreateSiteAsync(owner, "Site khác")).GetProperty("id").GetGuid();
        var otherGroup = await IdAsync(await owner.PostAsync($"/api/v1/sites/{otherSite}/term-group", null));
        var otherSet = await IdAsync(await owner.PostAsJsonAsync("/api/v1/term-sets", new { groupId = otherGroup, name = "Riêng" }));
        (await owner.PutAsJsonAsync($"/api/v1/sites/{id}/navigation-source", new { termSetId = otherSet })).StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await owner.PutAsJsonAsync($"/api/v1/sites/{id}/navigation-source", new { termSetId = (Guid?)null })).StatusCode.Should().Be(HttpStatusCode.NoContent);
        (await Menu()).Select(Title).Should().Equal("Riêng");
    }

    /// <summary>S-601: a content type's calculated column (formula over the type's columns) reaches its lists and recomputes their items.</summary>
    [Fact]
    public async Task Term_group_contributors_edit_terms_and_managers_choose_contributors()
    {
        // SP-240: site administrators choose a group's managers; managers choose its contributors; contributors edit its sets and terms.
        await SiteTests.EnableSitesAsync(factory);
        var admin = await factory.AdminClientAsync();
        var (manager, managerId, _) = await factory.CreateUserClientAsync("bien_tap");
        var (contributor, contributorId, _) = await factory.CreateUserClientAsync("bien_tap");
        var (other, otherId, _) = await factory.CreateUserClientAsync("bien_tap");
        var name = $"Vai trò {Guid.NewGuid():N}"[..20];
        (await manager.PostAsJsonAsync("/api/v1/term-groups", new { name = "Không được tạo" })).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        var group = await IdAsync(await admin.PostAsJsonAsync("/api/v1/term-groups", new { name, managerIds = new[] { managerId } }));

        (await manager.PutAsJsonAsync($"/api/v1/term-groups/{group}", new { name, description = "Thuật ngữ dùng chung", managerIds = new[] { managerId }, contributorIds = new[] { contributorId } }))
            .IsSuccessStatusCode.Should().BeTrue("managers choose the contributors");
        (await manager.PutAsJsonAsync($"/api/v1/term-groups/{group}", new { name, managerIds = new[] { managerId, otherId } }))
            .StatusCode.Should().Be(HttpStatusCode.Forbidden, "only site administrators change the managers");
        (await contributor.PutAsJsonAsync($"/api/v1/term-groups/{group}", new { name = "Đổi tên", contributorIds = new[] { contributorId, otherId } }))
            .StatusCode.Should().Be(HttpStatusCode.Forbidden, "contributors do not change the group");

        async Task<System.Text.Json.JsonElement> Seen(HttpClient c) =>
            (await (await c.GetAsync("/api/v1/term-store")).ReadJsonAsync()).EnumerateArray().Single(g => g.GetProperty("id").GetGuid() == group);
        var asManager = await Seen(manager);
        (asManager.GetProperty("canManage").GetBoolean(), asManager.GetProperty("canEditGroup").GetBoolean(), asManager.GetProperty("canEditManagers").GetBoolean()).Should().Be((true, true, false));
        asManager.GetProperty("description").GetString().Should().Be("Thuật ngữ dùng chung");
        asManager.GetProperty("people").EnumerateArray().Select(p => p.GetProperty("id").GetGuid()).Should().BeEquivalentTo([managerId, contributorId]);
        var asContributor = await Seen(contributor);
        (asContributor.GetProperty("canManage").GetBoolean(), asContributor.GetProperty("canEditGroup").GetBoolean()).Should().Be((true, false));
        var asOther = await Seen(other);
        (asOther.GetProperty("canManage").GetBoolean(), asOther.GetProperty("canEditGroup").GetBoolean()).Should().Be((false, false));
        (await Seen(admin)).GetProperty("canEditManagers").GetBoolean().Should().BeTrue();

        var set = await IdAsync(await contributor.PostAsJsonAsync("/api/v1/term-sets", new { groupId = group, name = "Dự án" }));
        var term = await IdAsync(await contributor.PostAsJsonAsync($"/api/v1/term-sets/{set}/terms", new { name = "Cổng dữ liệu" }));
        (await contributor.PutAsJsonAsync($"/api/v1/term-sets/{set}/terms/{term}", new { name = "Cổng dữ liệu dân số" })).IsSuccessStatusCode.Should().BeTrue();
        (await other.PostAsJsonAsync($"/api/v1/term-sets/{set}/terms", new { name = "Không được" })).StatusCode.Should().Be(HttpStatusCode.Forbidden);

        // Removed as contributor: no longer edits.
        (await manager.PutAsJsonAsync($"/api/v1/term-groups/{group}", new { name, contributorIds = Array.Empty<Guid>() })).IsSuccessStatusCode.Should().BeTrue();
        (await contributor.PostAsJsonAsync($"/api/v1/term-sets/{set}/terms", new { name = "Hết quyền" })).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await Seen(manager)).GetProperty("managerIds").EnumerateArray().Select(m => m.GetGuid()).Should().Equal(managerId);
    }

    [Fact]
    public async Task A_sites_own_term_group_is_managed_by_its_owners_and_seen_only_there()
    {
        // SP-239: a site collection term group — made by the site's owners, used by its lists, unseen by other sites.
        await SiteTests.EnableSitesAsync(factory);
        var admin = await factory.AdminClientAsync();
        var (owner, _, _) = await factory.CreateUserClientAsync("bien_tap");
        var (member, memberId, _) = await factory.CreateUserClientAsync("bien_tap");
        var (outsider, _, _) = await factory.CreateUserClientAsync("bien_tap");
        var site = await SiteTests.CreateSiteAsync(owner, "Thuật ngữ riêng");
        var siteId = site.GetProperty("id").GetGuid();
        var spaceId = site.GetProperty("spaceId").GetGuid();
        (await owner.PostAsJsonAsync($"/api/v1/workspaces/{spaceId}/members", new { userIds = new[] { memberId }, role = "editor" })).IsSuccessStatusCode.Should().BeTrue();

        (await member.PostAsync($"/api/v1/sites/{siteId}/term-group", null)).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        var group = await IdAsync(await owner.PostAsync($"/api/v1/sites/{siteId}/term-group", null));
        (await IdAsync(await owner.PostAsync($"/api/v1/sites/{siteId}/term-group", null))).Should().Be(group, "one group per site");
        var set = await IdAsync(await owner.PostAsJsonAsync("/api/v1/term-sets", new { groupId = group, name = "Hạng mục" }));
        await IdAsync(await owner.PostAsJsonAsync($"/api/v1/term-sets/{set}/terms", new { name = "Hạ tầng" }));
        (await member.PostAsJsonAsync("/api/v1/term-sets", new { groupId = group, name = "Không được" })).StatusCode.Should().Be(HttpStatusCode.Forbidden);

        async Task<List<System.Text.Json.JsonElement>> Store(HttpClient c, Guid? at) =>
            (await (await c.GetAsync(at is null ? "/api/v1/term-store" : $"/api/v1/term-store?siteId={at}")).ReadJsonAsync()).EnumerateArray().ToList();
        var mine = (await Store(owner, siteId)).Single(g => g.GetProperty("id").GetGuid() == group);
        (mine.GetProperty("siteId").GetGuid(), mine.GetProperty("canManage").GetBoolean(), mine.GetProperty("name").GetString()).Should().Be((siteId, true, "Thuật ngữ riêng"));
        (await Store(member, siteId)).Single(g => g.GetProperty("id").GetGuid() == group).GetProperty("canManage").GetBoolean().Should().BeFalse();
        (await (await member.GetAsync($"/api/v1/term-sets/{set}/search?query=h")).ReadJsonAsync()).GetArrayLength().Should().Be(1, "the site's lists use its terms");

        // Elsewhere it does not exist: not in the organisation's term store, not among catalogs, not readable from outside the site.
        (await Store(owner, null)).Should().NotContain(g => g.GetProperty("id").GetGuid() == group);
        (await outsider.GetAsync($"/api/v1/term-store?siteId={siteId}")).IsSuccessStatusCode.Should().BeFalse();
        (await outsider.GetAsync($"/api/v1/term-sets/{set}")).StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await (await admin.GetAsync("/api/v1/catalogs")).ReadJsonAsync()).EnumerateArray().Should().NotContain(c => c.GetProperty("id").GetGuid() == set);
        (await (await admin.GetAsync($"/api/v1/catalogs?siteId={siteId}")).ReadJsonAsync()).EnumerateArray().Should().Contain(c => c.GetProperty("id").GetGuid() == set);
        (await Store(admin, null)).Should().Contain(g => g.GetProperty("id").GetGuid() == group, "site administrators see every site's group");
    }

    [Fact]
    public async Task A_content_types_calculated_column_reaches_its_lists()
    {
        await SiteTests.EnableSitesAsync(factory);
        var (owner, _, _) = await factory.CreateUserClientAsync("bien_tap");
        var siteId = (await SiteTests.CreateSiteAsync(owner, "Đơn hàng")).GetProperty("id").GetGuid();
        object[] Columns(string formula) =>
        [
            new { key = "qty", name = "Số lượng", type = "number" }, new { key = "price", name = "Đơn giá", type = "number" },
            new { key = "amount", name = "Thành tiền", type = "calculated", formula, resultType = "number" },
        ];
        var type = await IdAsync(await owner.PostAsJsonAsync("/api/v1/content-types", new { scope = "site", scopeId = siteId, name = "Đơn hàng", columns = Columns("=[qty]*[price]") }));
        var list = await IdAsync(await owner.PostAsJsonAsync($"/api/v1/sites/{siteId}/lists", new { title = "Đơn hàng" }));
        (await owner.PostAsJsonAsync($"/api/v1/containers/{list}/content-types", new { contentTypeId = type, kind = "list", isDefault = true })).IsSuccessStatusCode.Should().BeTrue();
        var item = await (await owner.PostAsJsonAsync($"/api/v1/lists/{list}/items", new { values = new { title = "Đơn 1", qty = 2, price = 5 } })).ReadJsonAsync();
        item.GetProperty("values").GetProperty("amount").GetDecimal().Should().Be(10);

        // A new formula reaches the list (a site's own type at once) and recomputes the items there.
        (await owner.PutAsJsonAsync($"/api/v1/content-types/{type}", new { scope = "site", scopeId = siteId, name = "Đơn hàng", columns = Columns("=[qty]*[price]*2") }))
            .IsSuccessStatusCode.Should().BeTrue();
        var items = await (await owner.PostAsJsonAsync($"/api/v1/lists/{list}/items/query", new { })).ReadJsonAsync();
        items.GetProperty("items")[0].GetProperty("values").GetProperty("amount").GetDecimal().Should().Be(20);

        // Formulas use the type's columns only, without cycles; lookups stay on lists.
        foreach (var bad in new object[][]
        {
            [new { key = "amount", name = "Thành tiền", type = "calculated", formula = "=[khong_co]*2", resultType = "number" }],
            [new { key = "a", name = "A", type = "calculated", formula = "=[b]", resultType = "number" }, new { key = "b", name = "B", type = "calculated", formula = "=[a]", resultType = "number" }],
            [new { key = "amount", name = "Thành tiền", type = "calculated", resultType = "number" }],
            [new { key = "ref", name = "Tham chiếu", type = "lookup" }],
        })
            (await owner.PostAsJsonAsync("/api/v1/content-types", new { scope = "site", scopeId = siteId, name = "Sai", columns = bad })).StatusCode.Should().Be(HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task Content_types_inherit_attach_and_published_versions_reach_their_lists()
    {
        await SiteTests.EnableSitesAsync(factory);
        var admin = await factory.AdminClientAsync();
        var (owner, _, _) = await factory.CreateUserClientAsync("bien_tap");
        var site = await SiteTests.CreateSiteAsync(owner, "Hợp đồng");
        var siteId = site.GetProperty("id").GetGuid();
        (await owner.PostAsJsonAsync("/api/v1/content-types", new { scope = "tenant", name = "Tài liệu", columns = Array.Empty<object>() })).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        var parent = await IdAsync(await admin.PostAsJsonAsync("/api/v1/content-types", new
        {
            scope = "tenant", name = $"Tài liệu {Guid.NewGuid():N}"[..16], columns = new object[] { new { key = "doc_no", name = "Số hiệu", type = "text", required = true } },
        }));
        var contract = await IdAsync(await admin.PostAsJsonAsync("/api/v1/content-types", new
        {
            scope = "tenant", parentId = parent, name = $"Hợp đồng {Guid.NewGuid():N}"[..16],
            columns = new object[] { new { key = "value", name = "Giá trị", type = "currency", currency = "VND" } },
        }));
        var list = await IdAsync(await owner.PostAsJsonAsync($"/api/v1/sites/{siteId}/lists", new { title = "Hợp đồng" }));
        (await owner.PostAsJsonAsync($"/api/v1/containers/{list}/content-types", new { contentTypeId = contract, kind = "list" })).StatusCode.Should().Be(HttpStatusCode.BadRequest, "not published yet");
        (await admin.PostAsync($"/api/v1/content-types/{contract}/publish", null)).IsSuccessStatusCode.Should().BeTrue();
        (await owner.PostAsJsonAsync($"/api/v1/containers/{list}/content-types", new { contentTypeId = contract, kind = "list", isDefault = true })).IsSuccessStatusCode.Should().BeTrue();
        var keys = (await (await owner.GetAsync($"/api/v1/lists/{list}/columns")).ReadJsonAsync()).EnumerateArray().Select(c => c.GetProperty("key").GetString()).ToList();
        keys.Should().Contain(["doc_no", "value"], "the parent's columns come with the child");

        // A new version reaches the list once published and synced by the Worker job.
        (await admin.PutAsJsonAsync($"/api/v1/content-types/{contract}", new
        {
            scope = "tenant", parentId = parent, name = "Hợp đồng mới", columns = new object[] { new { key = "value", name = "Giá trị", type = "currency", currency = "VND" }, new { key = "signed", name = "Ngày ký", type = "date_time" } },
        })).IsSuccessStatusCode.Should().BeTrue();
        (await (await admin.PostAsync($"/api/v1/content-types/{contract}/publish", null)).ReadJsonAsync()).GetProperty("pending").GetInt32().Should().Be(1);
        using (var scope = factory.Services.CreateScope())
            (await scope.ServiceProvider.GetRequiredService<ContentTypeSync>().SyncDueAsync(CancellationToken.None)).Should().BeGreaterThanOrEqualTo(1);
        var after = (await (await owner.GetAsync($"/api/v1/lists/{list}/columns")).ReadJsonAsync()).EnumerateArray().Select(c => c.GetProperty("key").GetString()).ToList();
        after.Should().Contain("signed");
        var linked = await (await owner.GetAsync($"/api/v1/containers/{list}/content-types?kind=list")).ReadJsonAsync();
        linked[0].GetProperty("syncedVersion").GetInt32().Should().Be(linked[0].GetProperty("publishedVersion").GetInt32());

        // A site's own type inherits from the organisation's and reaches its lists at once.
        var local = await IdAsync(await owner.PostAsJsonAsync("/api/v1/content-types", new { scope = "site", scopeId = siteId, parentId = parent, name = "Biên bản", columns = new object[] { new { key = "room", name = "Phòng", type = "text" } } }));
        var types = await (await owner.GetAsync($"/api/v1/content-types?siteId={siteId}")).ReadJsonAsync();
        types.EnumerateArray().Single(t => t.GetProperty("id").GetGuid() == local).GetProperty("inheritedColumns").EnumerateArray().Select(c => c.GetProperty("key").GetString()).Should().Contain("doc_no");
    }

    [Fact]
    public async Task Translations_start_as_copies_follow_the_source_and_audiences_filter_news()
    {
        await SiteTests.EnableSitesAsync(factory);
        var admin = await factory.AdminClientAsync();
        var (owner, ownerId, _) = await factory.CreateUserClientAsync("bien_tap");
        var (reader, readerId, _) = await factory.CreateUserClientAsync("chi_xem");
        var site = await SiteTests.CreateSiteAsync(owner, "Đa ngôn ngữ", type: "communication", privacy: "public");
        var siteId = site.GetProperty("id").GetGuid();
        var regional = site.GetProperty("regional");
        (await owner.PutAsJsonAsync($"/api/v1/sites/{siteId}/regional", new { regional, languages = new { @default = "en", translations = new[] { "vi" } } })).IsSuccessStatusCode.Should().BeTrue();
        // The site's title in a translation language (S-208): only for a language the site is translated into, at most 255 characters.
        (await owner.PutAsJsonAsync($"/api/v1/sites/{siteId}/regional", new { regional, languages = new { @default = "en", translations = new[] { "vi" }, titles = new { fr = "Multilingue" } } }))
            .StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await owner.PutAsJsonAsync($"/api/v1/sites/{siteId}/regional", new { regional, languages = new { @default = "en", translations = new[] { "vi" }, titles = new { vi = new string('a', 256) } } }))
            .StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await owner.PutAsJsonAsync($"/api/v1/sites/{siteId}/regional", new { regional, languages = new { @default = "en", translations = new[] { "vi" }, titles = new { vi = "  Đa ngôn ngữ (VI) " } } }))
            .IsSuccessStatusCode.Should().BeTrue();
        var titled = await (await reader.GetAsync($"/api/v1/sites/by-alias/{site.GetProperty("alias").GetString()}")).ReadJsonAsync();
        titled.GetProperty("site").GetProperty("languages").GetProperty("titles").GetProperty("vi").GetString().Should().Be("Đa ngôn ngữ (VI)");
        var source = await NewsTests.PublishNewsAsync(owner, siteId, "Annual report");
        (await owner.PostAsJsonAsync($"/api/v1/pages/{source}/translations", new { language = "fr" })).StatusCode.Should().Be(HttpStatusCode.BadRequest, "French is not enabled");
        var vi = await IdAsync(await owner.PostAsJsonAsync($"/api/v1/pages/{source}/translations", new { language = "vi", translatorId = ownerId }));
        var draft = await (await owner.GetAsync($"/api/v1/pages/{vi}")).ReadJsonAsync();
        draft.GetProperty("translationOfId").GetGuid().Should().Be(source);
        // Readers in Vietnamese get the source until the translation is published.
        var slug = draft.GetProperty("summary").GetProperty("slug").GetString();
        (await (await reader.GetAsync($"/api/v1/sites/{siteId}/pages/by-slug/{slug}?language=vi")).ReadJsonAsync()).GetProperty("summary").GetProperty("id").GetGuid().Should().Be(source);
        (await owner.PutAsJsonAsync($"/api/v1/pages/{vi}/translation", new { status = "done", translatorId = ownerId })).IsSuccessStatusCode.Should().BeTrue();
        // Publishing the source again marks finished translations for an update.
        (await owner.PostAsync($"/api/v1/pages/{source}/checkout", null)).IsSuccessStatusCode.Should().BeTrue();
        (await owner.PostAsJsonAsync($"/api/v1/pages/{source}/publish", new { comment = "v2" })).IsSuccessStatusCode.Should().BeTrue();
        var page = await (await owner.GetAsync($"/api/v1/pages/{source}")).ReadJsonAsync();
        page.GetProperty("translations").EnumerateArray().Single().GetProperty("status").GetString().Should().Be("needs_update");

        // Audiences: a targeted news post is filtered out for people outside the audience (on the server).
        var group = await factory.CreateGroupAsync($"Đội {Guid.NewGuid():N}"[..18]);
        (await owner.PutAsJsonAsync($"/api/v1/pages/{source}/audiences", new { audiences = new[] { group } })).StatusCode.Should().Be(HttpStatusCode.NoContent);
        var forReader = await (await reader.GetAsync($"/api/v1/news?source=site&siteIds={siteId}")).ReadJsonAsync();
        forReader.EnumerateArray().Should().NotContain(n => n.GetProperty("pageId").GetGuid() == source);
        var forOwner = await (await owner.GetAsync($"/api/v1/news?source=site&siteIds={siteId}")).ReadJsonAsync();
        forOwner.EnumerateArray().Should().Contain(n => n.GetProperty("pageId").GetGuid() == source, "the author still sees it");
        _ = readerId;
    }

    [Fact]
    public async Task A_term_set_imports_from_SharePoints_csv_layout()
    {
        await SiteTests.EnableSitesAsync(factory);
        var admin = await factory.AdminClientAsync();
        var (manager, managerId, _) = await factory.CreateUserClientAsync("bien_tap");
        var (other, _, _) = await factory.CreateUserClientAsync("bien_tap");
        var group = await IdAsync(await admin.PostAsJsonAsync("/api/v1/term-groups", new { name = $"Nhập {Guid.NewGuid():N}"[..20], managerIds = new[] { managerId } }));
        // SharePoint's sample file: the set's name on the first row, each row repeating the upper levels of its term.
        const string csv = "\uFEFF\"Term Set Name\",\"Term Set Description\",\"LCID\",\"Available for Tagging\",\"Term Description\",\"Level 1 Term\",\"Level 2 Term\",\"Level 3 Term\"\r\n"
            + "\"Địa bàn\",\"Tỉnh và huyện\",,TRUE,,\"Miền Bắc\",\"Hà Nội\",\"Ba Đình\"\r\n"
            + ",,1033,TRUE,,\"Miền Bắc\",\"Hà Nội\",\"Hoàn Kiếm\"\r\n"
            + ",,1033,TRUE,,\"Miền Bắc\",\"Hải Phòng\",\r\n"
            + ",,1033,TRUE,,\"Miền Nam, Tây Nam Bộ\",,\r\n";
        var url = $"/api/v1/term-groups/{group}/import";
        (await other.PostAsJsonAsync(url, new { csv })).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await manager.PostAsJsonAsync(url, new { csv = "Name,Code\r\nA,B" })).StatusCode.Should().Be(HttpStatusCode.BadRequest);
        var imported = await (await manager.PostAsJsonAsync(url, new { csv })).ReadJsonAsync();
        imported.GetProperty("name").GetString().Should().Be("Địa bàn");
        imported.GetProperty("terms").GetInt32().Should().Be(6);

        var set = await (await manager.GetAsync($"/api/v1/term-sets/{imported.GetProperty("setId").GetGuid()}")).ReadJsonAsync();
        var terms = set.GetProperty("terms").EnumerateArray().ToList();
        Guid IdOf(string name) => terms.Single(t => t.GetProperty("name").GetString() == name).GetProperty("id").GetGuid();
        Guid? ParentOf(string name) => terms.Single(t => t.GetProperty("name").GetString() == name).GetProperty("parentId") is { ValueKind: JsonValueKind.String } p ? p.GetGuid() : null;
        ParentOf("Miền Bắc").Should().BeNull();
        ParentOf("Hà Nội").Should().Be(IdOf("Miền Bắc"));
        ParentOf("Ba Đình").Should().Be(IdOf("Hà Nội"));
        ParentOf("Hoàn Kiếm").Should().Be(IdOf("Hà Nội"));
        ParentOf("Hải Phòng").Should().Be(IdOf("Miền Bắc"));
        ParentOf("Miền Nam, Tây Nam Bộ").Should().BeNull();
        set.GetProperty("set").GetProperty("description").GetString().Should().Be("Tỉnh và huyện");
    }

    [Fact]
    public async Task Site_columns_are_added_to_lists_and_libraries_and_their_changes_pushed()
    {
        // SP-246: Site settings › Site columns; "Add a column › From site columns" in a list and in a library.
        await SiteTests.EnableSitesAsync(factory);
        var (owner, _, _) = await factory.CreateUserClientAsync("bien_tap");
        var (member, memberId, _) = await factory.CreateUserClientAsync("bien_tap");
        var site = await SiteTests.CreateSiteAsync(owner, "Cột dùng chung");
        var siteId = site.GetProperty("id").GetGuid();
        var spaceId = site.GetProperty("spaceId").GetGuid();
        (await owner.PostAsJsonAsync($"/api/v1/workspaces/{spaceId}/members", new { userIds = new[] { memberId }, role = "viewer" })).IsSuccessStatusCode.Should().BeTrue();
        object Column(string name, params string[] choices) => new { key = "trang_thai", name, type = "choice", required = true, choices };

        (await member.PostAsJsonAsync("/api/v1/site-columns", new { scope = "site", scopeId = siteId, column = Column("Trạng thái", "Mới") }))
            .StatusCode.Should().Be(HttpStatusCode.Forbidden, "only who manages the site's lists (Edit and above, as SharePoint's Manage Lists) makes site columns");
        (await owner.PostAsJsonAsync("/api/v1/site-columns", new { scope = "site", scopeId = siteId, column = new { key = "x", name = "Tính", type = "calculated", formula = "=1", resultType = "number" } }))
            .StatusCode.Should().Be(HttpStatusCode.BadRequest);
        var status = await IdAsync(await owner.PostAsJsonAsync("/api/v1/site-columns", new { scope = "site", scopeId = siteId, group = "Hồ sơ", column = Column("Trạng thái", "Mới", "Đã duyệt") }));
        // Same code in the same scope: a second column gets its own.
        var second = await IdAsync(await owner.PostAsJsonAsync("/api/v1/site-columns", new { scope = "site", scopeId = siteId, column = Column("Trạng thái 2", "A") }));

        var list = await IdAsync(await owner.PostAsJsonAsync($"/api/v1/sites/{siteId}/lists", new { title = "Hồ sơ" }));
        await IdAsync(await owner.PostAsJsonAsync($"/api/v1/containers/{list}/site-columns", new { siteColumnId = status, kind = "list" }));
        (await (await owner.GetAsync($"/api/v1/containers/{list}/site-columns?kind=list")).ReadJsonAsync()).EnumerateArray().Select(c => c.GetProperty("id").GetGuid())
            .Should().Equal([second], "what the list already has is not offered again");
        (await owner.PostAsJsonAsync($"/api/v1/containers/{list}/site-columns", new { siteColumnId = status, kind = "list" })).StatusCode.Should().Be(HttpStatusCode.Conflict);
        await IdAsync(await owner.PostAsJsonAsync($"/api/v1/containers/{list}/site-columns", new { siteColumnId = second, kind = "list" }));
        var library = (await (await owner.GetAsync($"/api/v1/sites/{siteId}/contents")).ReadJsonAsync()).GetProperty("libraries").EnumerateArray().First().GetProperty("id").GetGuid();
        await IdAsync(await owner.PostAsJsonAsync($"/api/v1/containers/{library}/site-columns", new { siteColumnId = status, kind = "library", workspaceId = spaceId }));

        var columns = (await (await owner.GetAsync("/api/v1/site-columns?siteId=" + siteId)).ReadJsonAsync()).EnumerateArray().ToList();
        var listed = columns.Single(c => c.GetProperty("id").GetGuid() == status);
        listed.GetProperty("used").GetInt32().Should().Be(2);
        listed.GetProperty("group").GetString().Should().Be("Hồ sơ");
        columns.Single(c => c.GetProperty("id").GetGuid() == second).GetProperty("column").GetProperty("key").GetString().Should().Be("trang_thai_2");

        // A change is pushed to every list and library using it; the type of a column in use stays.
        (await owner.PutAsJsonAsync($"/api/v1/site-columns/{status}", new { scope = "site", scopeId = siteId, group = "Hồ sơ", column = Column("Tình trạng", "Mới", "Đã duyệt", "Lưu trữ") }))
            .IsSuccessStatusCode.Should().BeTrue();
        var inList = (await (await owner.GetAsync($"/api/v1/lists/{list}/columns")).ReadJsonAsync()).EnumerateArray().Single(c => c.GetProperty("key").GetString() == "trang_thai");
        inList.GetProperty("name").GetString().Should().Be("Tình trạng");
        inList.GetProperty("choices").EnumerateArray().Select(c => c.GetString()).Should().Equal("Mới", "Đã duyệt", "Lưu trữ");
        (await (await owner.GetAsync($"/api/v1/workspaces/{spaceId}/libraries/{library}/columns")).ReadJsonAsync()).EnumerateArray()
            .Select(c => c.GetProperty("name").GetString()).Should().Contain("Tình trạng");
        (await owner.PutAsJsonAsync($"/api/v1/site-columns/{status}", new { scope = "site", scopeId = siteId, column = new { key = "trang_thai", name = "Tình trạng", type = "text" } }))
            .StatusCode.Should().Be(HttpStatusCode.Conflict);

        // Deleting it leaves the list's column (it holds data), no longer linked.
        (await owner.DeleteAsync($"/api/v1/site-columns/{status}")).StatusCode.Should().Be(HttpStatusCode.NoContent);
        (await (await owner.GetAsync($"/api/v1/lists/{list}/columns")).ReadJsonAsync()).EnumerateArray().Select(c => c.GetProperty("key").GetString()).Should().Contain("trang_thai");
        (await (await owner.GetAsync("/api/v1/site-columns?siteId=" + siteId)).ReadJsonAsync()).EnumerateArray().Select(c => c.GetProperty("id").GetGuid()).Should().NotContain(status);
    }
}
