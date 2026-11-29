using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using BlueDrive.IntegrationTests.Infrastructure;
using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;

namespace BlueDrive.IntegrationTests;

/// <summary>BlueSite Phase 2: pages (spec 6.2 steps 1–7, 10; S-201 … S-207, S-210).</summary>
[Collection(ApiCollection.Name)]
public class PageTests(ApiFactory factory)
{
    private static object Content(string html) => new
    {
        schemaVersion = 1,
        titleArea = new { style = "plain", showAuthor = true, showPublishedDate = true },
        sections = new object[]
        {
            new { id = "s1", layout = "one", columns = new object[] { new { webParts = new object[] { new { id = "w1", type = "text", props = new { html } } } } } },
        },
    };

    private static HttpClient? _approver;

    /// <summary>A site with an owner, a member (Edit), a reader with the "Chỉ xem" level, and an approver (role with doc.approve, in the approvers group).</summary>
    private static async Task<(HttpClient Owner, HttpClient Member, Guid MemberId, HttpClient Visitor, Guid VisitorId, JsonElement Site)> SiteAsync(ApiFactory f)
    {
        await SiteTests.EnableSitesAsync(f);
        var (owner, _, _) = await f.CreateUserClientAsync("bien_tap");
        var (member, memberId, _) = await f.CreateUserClientAsync("bien_tap");
        var (visitor, visitorId, _) = await f.CreateUserClientAsync("chi_xem");
        var site = await SiteTests.CreateSiteAsync(owner, "Trang thử");
        var spaceId = site.GetProperty("spaceId").GetGuid();
        (await owner.PostAsJsonAsync($"/api/v1/workspaces/{spaceId}/members", new { userIds = new[] { memberId }, role = "editor" })).IsSuccessStatusCode.Should().BeTrue();
        (await owner.PostAsJsonAsync($"/api/v1/items/{spaceId}/permissions",
            new { targets = new[] { new { kind = "user", id = visitorId } }, levelId = "0193f000-0000-7000-8000-000000000006", notify = false })).IsSuccessStatusCode.Should().BeTrue();
        var (approver, approverId, _) = await f.CreateUserClientAsync("phe_duyet");
        (await owner.PostAsJsonAsync($"/api/v1/workspaces/{spaceId}/members", new { userIds = new[] { approverId }, role = "approver" })).IsSuccessStatusCode.Should().BeTrue();
        _approver = approver;
        return (owner, member, memberId, visitor, visitorId, site);
    }

    [Fact]
    public async Task A_new_site_has_a_published_home_page_and_readers_see_only_published_pages()
    {
        var (owner, _, _, visitor, _, site) = await SiteAsync(factory);
        var siteId = site.GetProperty("id").GetGuid();
        var homeId = site.GetProperty("homePageId").GetGuid();
        var home = await (await visitor.GetAsync($"/api/v1/pages/{homeId}")).ReadJsonAsync();
        home.GetProperty("summary").GetProperty("isHome").GetBoolean().Should().BeTrue();
        home.GetProperty("showsDraft").GetBoolean().Should().BeFalse();

        var page = await (await owner.PostAsJsonAsync($"/api/v1/sites/{siteId}/pages", new { title = "Kế hoạch quý", layout = "article" })).ReadJsonAsync();
        var id = page.GetProperty("id").GetGuid();
        page.GetProperty("slug").GetString().Should().Be("ke-hoach-quy");
        page.GetProperty("version").GetString().Should().Be("0.1");
        // A draft: hidden from readers, in lists and by its address (404, existence not shown).
        (await visitor.GetAsync($"/api/v1/pages/{id}")).StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await (await visitor.GetAsync($"/api/v1/sites/{siteId}/pages")).ReadJsonAsync()).EnumerateArray().Should().NotContain(p => p.GetProperty("id").GetGuid() == id);
        (await visitor.PostAsJsonAsync($"/api/v1/sites/{siteId}/pages", new { title = "X", layout = "article" })).StatusCode.Should().Be(HttpStatusCode.Forbidden);

        (await owner.PostAsync($"/api/v1/pages/{id}/checkout", null)).IsSuccessStatusCode.Should().BeTrue();
        (await owner.PutAsJsonAsync($"/api/v1/pages/{id}/content", new { title = "Kế hoạch quý I", content = Content("<p>Bản một</p><script>x()</script>") })).StatusCode.Should().Be(HttpStatusCode.OK);
        var published = await (await owner.PostAsJsonAsync($"/api/v1/pages/{id}/publish", new { comment = "Lần đầu" })).ReadJsonAsync();
        published.GetProperty("status").GetString().Should().Be("published");
        published.GetProperty("version").GetString().Should().Be("1.0");
        var read = await (await visitor.GetAsync($"/api/v1/pages/{id}")).ReadJsonAsync();
        read.GetProperty("summary").GetProperty("title").GetString().Should().Be("Kế hoạch quý I");
        read.GetProperty("content").ToString().Should().Contain("Bản một").And.NotContain("script");

        // A new draft: readers keep the published version.
        (await owner.PostAsync($"/api/v1/pages/{id}/checkout", null)).IsSuccessStatusCode.Should().BeTrue();
        (await owner.PutAsJsonAsync($"/api/v1/pages/{id}/content", new { content = Content("<p>Bản hai</p>") })).IsSuccessStatusCode.Should().BeTrue();
        (await (await owner.PostAsJsonAsync($"/api/v1/pages/{id}/save-draft", new { comment = "nháp" })).ReadJsonAsync()).GetProperty("version").GetString().Should().Be("1.1");
        (await (await visitor.GetAsync($"/api/v1/pages/{id}")).ReadJsonAsync()).GetProperty("content").ToString().Should().Contain("Bản một");
        (await (await owner.GetAsync($"/api/v1/pages/{id}?mode=edit")).ReadJsonAsync()).GetProperty("content").ToString().Should().Contain("Bản hai");
        (await visitor.GetAsync($"/api/v1/pages/{id}?mode=edit")).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        // Readers see published versions only.
        (await (await visitor.GetAsync($"/api/v1/pages/{id}/versions")).ReadJsonAsync()).EnumerateArray().Select(v => v.GetProperty("version").GetString()).Should().Equal("1.0");
    }

    [Fact]
    public async Task Editing_is_locked_to_one_person_and_the_lock_can_be_lifted()
    {
        var (owner, member, _, _, _, site) = await SiteAsync(factory);
        var siteId = site.GetProperty("id").GetGuid();
        var id = (await (await owner.PostAsJsonAsync($"/api/v1/sites/{siteId}/pages", new { title = "Khoá", layout = "article" })).ReadJsonAsync()).GetProperty("id").GetGuid();
        // Two editors open the page at the same time: one gets the lock.
        var attempts = await Task.WhenAll(owner.PostAsync($"/api/v1/pages/{id}/checkout", null), member.PostAsync($"/api/v1/pages/{id}/checkout", null));
        attempts.Count(r => r.IsSuccessStatusCode).Should().Be(1);
        attempts.Count(r => r.StatusCode == HttpStatusCode.Conflict).Should().Be(1);
        var (holder, other) = attempts[0].IsSuccessStatusCode ? (owner, member) : (member, owner);
        (await other.PutAsJsonAsync($"/api/v1/pages/{id}/content", new { content = Content("<p>x</p>") })).StatusCode.Should().Be(HttpStatusCode.Conflict);
        (await (await other.GetAsync($"/api/v1/pages/{id}")).ReadJsonAsync()).GetProperty("lock").GetProperty("mine").GetBoolean().Should().BeFalse();
        // The site owner (design rights) lifts the lock; a member does not lift the owner's.
        if (holder == owner) (await member.DeleteAsync($"/api/v1/pages/{id}/checkout?force=true")).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        else (await owner.DeleteAsync($"/api/v1/pages/{id}/checkout?force=true")).StatusCode.Should().Be(HttpStatusCode.NoContent);
        if (holder == owner) (await owner.DeleteAsync($"/api/v1/pages/{id}/checkout")).StatusCode.Should().Be(HttpStatusCode.NoContent);
        (await member.PostAsync($"/api/v1/pages/{id}/checkout", null)).IsSuccessStatusCode.Should().BeTrue();
    }

    [Fact]
    public async Task Versions_compare_and_restore()
    {
        var (owner, _, _, _, _, site) = await SiteAsync(factory);
        var siteId = site.GetProperty("id").GetGuid();
        var id = (await (await owner.PostAsJsonAsync($"/api/v1/sites/{siteId}/pages", new { title = "Lịch sử", layout = "article" })).ReadJsonAsync()).GetProperty("id").GetGuid();
        await owner.PostAsync($"/api/v1/pages/{id}/checkout", null);
        await owner.PutAsJsonAsync($"/api/v1/pages/{id}/content", new { content = Content("<p>Một</p>") });
        await (await owner.PostAsJsonAsync($"/api/v1/pages/{id}/publish", new { })).ReadJsonAsync();
        await owner.PostAsync($"/api/v1/pages/{id}/checkout", null);
        await owner.PutAsJsonAsync($"/api/v1/pages/{id}/content", new { title = "Lịch sử mới", content = Content("<p>Hai</p>") });
        await (await owner.PostAsJsonAsync($"/api/v1/pages/{id}/publish", new { })).ReadJsonAsync();
        var versions = (await (await owner.GetAsync($"/api/v1/pages/{id}/versions")).ReadJsonAsync()).EnumerateArray().ToList();
        versions.Select(v => v.GetProperty("version").GetString()).Should().Equal("2.0", "1.0", "0.1");
        var v1 = versions.Single(v => v.GetProperty("version").GetString() == "1.0").GetProperty("id").GetGuid();
        var v2 = versions[0].GetProperty("id").GetGuid();
        var diff = await (await owner.GetAsync($"/api/v1/pages/{id}/compare?from={v1}&to={v2}")).ReadJsonAsync();
        diff.GetProperty("titleChanged").GetBoolean().Should().BeTrue();
        diff.GetProperty("changes").EnumerateArray().Should().ContainSingle(c => c.GetProperty("kind").GetString() == "changed" && c.GetProperty("before").GetString() == "Một");
        (await (await owner.PostAsync($"/api/v1/pages/{id}/versions/{v1}/restore", null)).ReadJsonAsync()).GetProperty("version").GetString().Should().Be("2.1");
        (await (await owner.GetAsync($"/api/v1/pages/{id}?mode=edit")).ReadJsonAsync()).GetProperty("content").ToString().Should().Contain("Một");
    }

    [Fact]
    public async Task Scheduled_and_approved_publishing()
    {
        var (owner, member, memberId, visitor, _, site) = await SiteAsync(factory);
        var siteId = site.GetProperty("id").GetGuid();
        // Scheduled: not visible before its time; the job publishes it once due.
        var id = (await (await member.PostAsJsonAsync($"/api/v1/sites/{siteId}/pages", new { title = "Hẹn giờ", layout = "article" })).ReadJsonAsync()).GetProperty("id").GetGuid();
        await member.PostAsync($"/api/v1/pages/{id}/checkout", null);
        (await (await member.PostAsJsonAsync($"/api/v1/pages/{id}/publish", new { scheduledAt = DateTime.UtcNow.AddHours(2) })).ReadJsonAsync())
            .GetProperty("status").GetString().Should().Be("scheduled");
        (await visitor.GetAsync($"/api/v1/pages/{id}")).StatusCode.Should().Be(HttpStatusCode.NotFound);
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<BlueDrive.Infrastructure.Persistence.AppDbContext>();
            var row = db.Pages.Single(p => p.Id == id);
            row.ScheduledAt = DateTime.UtcNow.AddMinutes(-1);
            db.SaveChanges();
            (await scope.ServiceProvider.GetRequiredService<BlueDrive.Application.Features.Pages.IPageStore>().PublishDueAsync(default)).Should().BeGreaterThan(0);
        }
        (await visitor.GetAsync($"/api/v1/pages/{id}")).StatusCode.Should().Be(HttpStatusCode.OK);

        // Two-step approval: the member submits, the owner (step 1) approves, the member cannot decide step 2 meant for the owner.
        (await owner.PutAsJsonAsync($"/api/v1/sites/{siteId}/approval-flow", new { enabled = true, steps = new[] { new { approverIds = Array.Empty<Guid>() }, new { approverIds = Array.Empty<Guid>() } } }))
            .StatusCode.Should().Be(HttpStatusCode.NoContent);
        var p2 = (await (await member.PostAsJsonAsync($"/api/v1/sites/{siteId}/pages", new { title = "Cần duyệt", layout = "article" })).ReadJsonAsync()).GetProperty("id").GetGuid();
        await member.PostAsync($"/api/v1/pages/{p2}/checkout", null);
        (await (await member.PostAsJsonAsync($"/api/v1/pages/{p2}/publish", new { })).ReadJsonAsync()).GetProperty("status").GetString().Should().Be("pending_approval");
        var approver = _approver!;
        var approval = (await (await approver.GetAsync($"/api/v1/pages/{p2}")).ReadJsonAsync()).GetProperty("approval");
        approval.GetProperty("canDecide").GetBoolean().Should().BeTrue();
        var approvalId = approval.GetProperty("id").GetGuid();
        (await member.PostAsJsonAsync($"/api/v1/pages/approvals/{approvalId}/decision", new { approve = true })).StatusCode.Should().Be(HttpStatusCode.Forbidden, "members cannot approve pages");
        (await approver.PostAsJsonAsync($"/api/v1/pages/approvals/{approvalId}/decision", new { approve = false })).StatusCode.Should().Be(HttpStatusCode.BadRequest, "a rejection needs a reason");
        (await approver.PostAsJsonAsync($"/api/v1/pages/approvals/{approvalId}/decision", new { approve = true })).StatusCode.Should().Be(HttpStatusCode.NoContent);
        (await visitor.GetAsync($"/api/v1/pages/{p2}")).StatusCode.Should().Be(HttpStatusCode.NotFound, "one step is left");
        (await approver.PostAsJsonAsync($"/api/v1/pages/approvals/{approvalId}/decision", new { approve = true })).StatusCode.Should().Be(HttpStatusCode.NoContent);
        (await (await visitor.GetAsync($"/api/v1/pages/{p2}")).ReadJsonAsync()).GetProperty("summary").GetProperty("status").GetString().Should().Be("published");
        _ = memberId;
    }

    [Fact]
    public async Task Likes_comments_views_saved_for_later_and_page_operations()
    {
        var (owner, member, memberId, visitor, _, site) = await SiteAsync(factory);
        var siteId = site.GetProperty("id").GetGuid();
        var id = (await (await owner.PostAsJsonAsync($"/api/v1/sites/{siteId}/pages", new { title = "Tương tác", layout = "article" })).ReadJsonAsync()).GetProperty("id").GetGuid();
        await owner.PostAsync($"/api/v1/pages/{id}/checkout", null);
        await (await owner.PostAsJsonAsync($"/api/v1/pages/{id}/publish", new { })).ReadJsonAsync();

        // The same person liking three times at once: one like.
        var likes = await Task.WhenAll(Enumerable.Range(0, 3).Select(_ => visitor.PostAsync($"/api/v1/pages/{id}/like", null)));
        likes.Should().OnlyContain(r => r.IsSuccessStatusCode);
        (await (await visitor.GetAsync($"/api/v1/pages/{id}")).ReadJsonAsync()).GetProperty("likes").GetInt32().Should().Be(1);
        var comment = await (await visitor.PostAsJsonAsync($"/api/v1/pages/{id}/comments", new { content = "Hay @member", mentions = new[] { memberId } })).ReadJsonAsync();
        comment.GetProperty("content").GetString().Should().Be("Hay @member");
        (await (await owner.GetAsync($"/api/v1/pages/{id}/comments")).ReadJsonAsync()).EnumerateArray().Should().ContainSingle();
        (await visitor.PostAsJsonAsync($"/api/v1/pages/{id}/views", new { device = "mobile" })).StatusCode.Should().Be(HttpStatusCode.OK, "the view id is returned for the reading time");
        (await (await owner.GetAsync($"/api/v1/pages/{id}")).ReadJsonAsync()).GetProperty("views").GetInt64().Should().Be(1);
        (await visitor.PostAsync($"/api/v1/pages/{id}/save-for-later", null)).StatusCode.Should().Be(HttpStatusCode.NoContent);
        (await (await visitor.GetAsync("/api/v1/pages/saved-for-later")).ReadJsonAsync()).EnumerateArray().Should().Contain(s => s.GetProperty("pageId").GetGuid() == id);

        // Comments off on the page.
        (await owner.PutAsJsonAsync($"/api/v1/pages/{id}/details", new { title = "Tương tác", slug = "tuong-tac", commentsEnabled = false })).StatusCode.Should().Be(HttpStatusCode.NoContent);
        (await visitor.PostAsJsonAsync($"/api/v1/pages/{id}/comments", new { content = "Nữa" })).StatusCode.Should().Be(HttpStatusCode.BadRequest);

        // Two pages saved with the same address at the same time: one wins.
        var other = (await (await owner.PostAsJsonAsync($"/api/v1/sites/{siteId}/pages", new { title = "Khác", layout = "article" })).ReadJsonAsync()).GetProperty("id").GetGuid();
        (await owner.PutAsJsonAsync($"/api/v1/pages/{other}/details", new { title = "Khác", slug = "tuong-tac", commentsEnabled = true })).StatusCode.Should().Be(HttpStatusCode.Conflict);

        // Copy, set as home, save as template, delete (owners only), restore.
        var copy = await (await member.PostAsJsonAsync($"/api/v1/pages/{id}/copy", new { targetSiteId = siteId, title = "Bản sao" })).ReadJsonAsync();
        copy.GetProperty("slug").GetString().Should().Be("ban-sao");
        (await member.PostAsync($"/api/v1/pages/{id}/set-home", null)).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await owner.PostAsync($"/api/v1/pages/{id}/set-home", null)).StatusCode.Should().Be(HttpStatusCode.NoContent);
        (await owner.DeleteAsync($"/api/v1/pages/{id}")).StatusCode.Should().Be(HttpStatusCode.BadRequest, "the home page cannot be deleted");
        var template = await (await owner.PostAsJsonAsync($"/api/v1/pages/{other}/save-as-template", new { title = "Mẫu báo cáo" })).ReadJsonAsync();
        template.GetProperty("isTemplate").GetBoolean().Should().BeTrue();
        (await (await owner.GetAsync($"/api/v1/sites/{siteId}/pages?templates=true")).ReadJsonAsync()).EnumerateArray().Should().ContainSingle();
        var copyId = copy.GetProperty("id").GetGuid();
        (await member.DeleteAsync($"/api/v1/pages/{copyId}")).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await owner.DeleteAsync($"/api/v1/pages/{copyId}")).StatusCode.Should().Be(HttpStatusCode.NoContent);
        (await member.GetAsync($"/api/v1/pages/{copyId}")).StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await (await owner.GetAsync($"/api/v1/sites/{siteId}/pages?deleted=true")).ReadJsonAsync()).EnumerateArray().Should().Contain(p => p.GetProperty("id").GetGuid() == copyId);
        (await owner.PostAsync($"/api/v1/pages/{copyId}/restore", null)).StatusCode.Should().Be(HttpStatusCode.NoContent);
        (await member.GetAsync($"/api/v1/pages/{copyId}?mode=edit")).StatusCode.Should().Be(HttpStatusCode.OK);
    }

    [Fact]
    public async Task Embeds_and_unsafe_content_are_refused_on_save()
    {
        var (owner, _, _, _, _, site) = await SiteAsync(factory);
        var siteId = site.GetProperty("id").GetGuid();
        var id = (await (await owner.PostAsJsonAsync($"/api/v1/sites/{siteId}/pages", new { title = "Nhúng", layout = "article" })).ReadJsonAsync()).GetProperty("id").GetGuid();
        await owner.PostAsync($"/api/v1/pages/{id}/checkout", null);
        object Embed(string source) => new
        {
            schemaVersion = 1,
            sections = new object[] { new { layout = "one", columns = new object[] { new { webParts = new object[] { new { type = "embed", props = new { source, title = "Video" } } } } } } },
        };
        (await owner.PutAsJsonAsync($"/api/v1/pages/{id}/content", new { content = Embed("<script src=\"https://youtube.com/x.js\"></script>") })).StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await owner.PutAsJsonAsync($"/api/v1/pages/{id}/content", new { content = Embed("https://evil.example/") })).StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await owner.PutAsJsonAsync($"/api/v1/pages/{id}/content", new { content = Embed("<iframe src=\"https://www.youtube.com/embed/abc\" onload=\"x()\"></iframe>") }))
            .StatusCode.Should().Be(HttpStatusCode.OK);
        (await (await owner.GetAsync($"/api/v1/pages/{id}?mode=edit")).ReadJsonAsync()).GetProperty("content").ToString().Should().Contain("https://www.youtube.com/embed/abc").And.NotContain("onload");
    }
}
