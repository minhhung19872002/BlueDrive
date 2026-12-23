using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using BlueDrive.IntegrationTests.Infrastructure;
using FluentAssertions;
using Microsoft.AspNetCore.SignalR.Client;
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
    public async Task A_page_sent_by_email_reaches_the_person_with_a_link_that_opens()
    {
        var (owner, _, _, visitor, visitorId, site) = await SiteAsync(factory);
        (await visitor.PutAsJsonAsync("/api/v1/auth/me", new { fullName = "Người nhận", email = $"{visitorId:N}@nhan.test" })).EnsureSuccessStatusCode();
        var home = site.GetProperty("homePageId").GetGuid();
        (await (await owner.PostAsJsonAsync($"/api/v1/pages/{home}/email", new { userIds = new[] { visitorId }, message = "Đọc giúp mình" })).Content.ReadAsStringAsync()).Should().Be("1");
        var mail = factory.Services.GetRequiredService<FakeEmailSender>().Sent.Single(m => m.To == $"{visitorId:N}@nhan.test");
        mail.Body.Should().MatchRegex("href=\"https?://[^\"]+/sites/[^\"]+/pages/" + home);
        System.Net.WebUtility.HtmlDecode(mail.Body).Should().Contain("Đọc giúp mình");

        // "Manage access" names the person by the address, not by its encrypted form.
        var access = await (await owner.GetAsync($"/api/v1/items/{site.GetProperty("spaceId").GetGuid()}/permissions")).ReadJsonAsync();
        access.GetProperty("entries").EnumerateArray().Single(e => e.GetProperty("principalId").GetGuid() == visitorId).GetProperty("detail").GetString()
            .Should().Be($"{visitorId:N}@nhan.test");
        access.ToString().Should().NotContain("dp:");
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

    /// <summary>S-201: a private draft is seen by its author only — not by the site's owner or other editors — until it is first published.</summary>
    [Fact]
    public async Task A_private_draft_is_its_authors_until_published()
    {
        var (owner, member, _, visitor, _, site) = await SiteAsync(factory);
        var siteId = site.GetProperty("id").GetGuid();
        var page = await (await member.PostAsJsonAsync($"/api/v1/sites/{siteId}/pages", new { title = "Ý tưởng riêng", layout = "article", privateDraft = true })).ReadJsonAsync();
        var id = page.GetProperty("id").GetGuid();
        page.GetProperty("privateDraft").GetBoolean().Should().BeTrue();
        var shared = await (await member.PostAsJsonAsync($"/api/v1/sites/{siteId}/pages", new { title = "Nháp chung", layout = "article" })).ReadJsonAsync();

        async Task<List<Guid>> ListAsync(HttpClient c) =>
            (await (await c.GetAsync($"/api/v1/sites/{siteId}/pages")).ReadJsonAsync()).EnumerateArray().Select(p => p.GetProperty("id").GetGuid()).ToList();
        (await ListAsync(member)).Should().Contain(id);
        (await member.GetAsync($"/api/v1/pages/{id}?mode=edit")).IsSuccessStatusCode.Should().BeTrue();
        foreach (var other in new[] { owner, _approver!, visitor })
        {
            (await ListAsync(other)).Should().NotContain(id, "a private draft is not listed for anyone else");
            (await other.GetAsync($"/api/v1/pages/{id}")).StatusCode.Should().Be(HttpStatusCode.NotFound);
            (await other.PostAsync($"/api/v1/pages/{id}/checkout", null)).StatusCode.Should().Be(HttpStatusCode.NotFound);
        }
        (await ListAsync(owner)).Should().Contain(shared.GetProperty("id").GetGuid(), "an ordinary draft stays visible to the site's editors");

        (await member.PostAsync($"/api/v1/pages/{id}/checkout", null)).IsSuccessStatusCode.Should().BeTrue();
        var published = await (await member.PostAsJsonAsync($"/api/v1/pages/{id}/publish", new { comment = "Xong" })).ReadJsonAsync();
        published.GetProperty("privateDraft").GetBoolean().Should().BeFalse();
        (await visitor.GetAsync($"/api/v1/pages/{id}")).IsSuccessStatusCode.Should().BeTrue();
        (await ListAsync(owner)).Should().Contain(id);
        // Unpublished again: an ordinary draft, the site's editors keep seeing it.
        (await owner.PostAsync($"/api/v1/pages/{id}/unpublish", null)).IsSuccessStatusCode.Should().BeTrue();
        (await owner.GetAsync($"/api/v1/pages/{id}")).IsSuccessStatusCode.Should().BeTrue();
        (await visitor.GetAsync($"/api/v1/pages/{id}")).StatusCode.Should().Be(HttpStatusCode.NotFound);
    }

    /// <summary>Phase 11 (Z7 changed on 2026-12-06): several editors work on a page at once through the live session's update log.</summary>
    [Fact]
    public async Task Editors_edit_a_page_together_through_the_live_session()
    {
        var (owner, member, _, visitor, _, site) = await SiteAsync(factory);
        var siteId = site.GetProperty("id").GetGuid();
        var id = (await (await owner.PostAsJsonAsync($"/api/v1/sites/{siteId}/pages", new { title = "Soạn chung", layout = "article" })).ReadJsonAsync()).GetProperty("id").GetGuid();
        // Both open the editor at the same time: no one is turned away.
        var opened = await Task.WhenAll(owner.PostAsync($"/api/v1/pages/{id}/checkout", null), member.PostAsync($"/api/v1/pages/{id}/checkout", null));
        opened.Should().OnlyContain(r => r.IsSuccessStatusCode);
        var joins = await Task.WhenAll(owner.PostAsync($"/api/v1/pages/{id}/live", null), member.PostAsync($"/api/v1/pages/{id}/live", null));
        var state = await joins[0].ReadJsonAsync();
        var epoch = state.GetProperty("epoch").GetInt32();
        state.GetProperty("updates").GetArrayLength().Should().Be(0, "a new session: the first editors build the shared document from the working copy");
        state.GetProperty("title").GetString().Should().Be("Soạn chung");
        // A reader cannot join, push or follow the session (a draft: its existence is not even shown).
        (await visitor.PostAsync($"/api/v1/pages/{id}/live", null)).StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await visitor.PostAsJsonAsync($"/api/v1/pages/{id}/live/updates", new { epoch, data = "AQ==" })).StatusCode.Should().Be(HttpStatusCode.NotFound);
        await using var readerHub = await ConnectHubAsync(visitor);
        var refused = async () => await readerHub.InvokeAsync("JoinPage", id);
        await refused.Should().ThrowAsync<Microsoft.AspNetCore.SignalR.HubException>();

        // The member follows the page; the owner's change reaches them with its number, and their own comes back to the owner.
        await using var memberHub = await ConnectHubAsync(member);
        var received = new System.Collections.Concurrent.ConcurrentQueue<JsonElement>();
        memberHub.On<JsonElement>("pageUpdate", e => received.Enqueue(e));
        await memberHub.InvokeAsync("JoinPage", id);
        var small = Convert.ToBase64String([1, 2, 3]);
        var pushes = await Task.WhenAll(
            owner.PostAsJsonAsync($"/api/v1/pages/{id}/live/updates", new { epoch, data = small, origin = "tab-owner" }),
            member.PostAsJsonAsync($"/api/v1/pages/{id}/live/updates", new { epoch, data = Convert.ToBase64String([4, 5]), origin = "tab-member" }));
        var seqs = new List<int>();
        foreach (var r in pushes) seqs.Add((await r.ReadJsonAsync()).GetProperty("seq").GetInt32());
        seqs.Order().Should().Equal(1, 2);
        await WaitUntilAsync(() => received.Count >= 2);
        received.Should().Contain(e => e.GetProperty("origin").GetString() == "tab-owner" && e.GetProperty("data").GetString() == small);
        // A large change travels by number only; the editor fetches it.
        var big = new byte[20_000];
        Random.Shared.NextBytes(big);
        var bigSeq = (await (await owner.PostAsJsonAsync($"/api/v1/pages/{id}/live/updates", new { epoch, data = Convert.ToBase64String(big) })).ReadJsonAsync()).GetProperty("seq").GetInt32();
        await WaitUntilAsync(() => received.Any(e => e.GetProperty("seq").GetInt32() == bigSeq));
        received.Single(e => e.GetProperty("seq").GetInt32() == bigSeq).GetProperty("data").ValueKind.Should().Be(JsonValueKind.Null);
        var pulled = await (await member.GetAsync($"/api/v1/pages/{id}/live/updates?epoch={epoch}&after=2")).ReadJsonAsync();
        Convert.FromBase64String(pulled.EnumerateArray().Single().GetProperty("data").GetString()!).Should().Equal(big);

        // A late editor catches up with the whole log; compacting keeps the numbers.
        var late = await (await member.PostAsync($"/api/v1/pages/{id}/live", null)).ReadJsonAsync();
        late.GetProperty("updates").EnumerateArray().Select(u => u.GetProperty("seq").GetInt32()).Should().Equal(1, 2, 3);
        (await owner.PostAsJsonAsync($"/api/v1/pages/{id}/live/compact", new { epoch, upTo = 2, data = Convert.ToBase64String([9]) })).StatusCode.Should().Be(HttpStatusCode.NoContent);
        late = await (await member.PostAsync($"/api/v1/pages/{id}/live", null)).ReadJsonAsync();
        late.GetProperty("updates").EnumerateArray().Select(u => u.GetProperty("seq").GetInt32()).Should().Equal(2, 3);

        // Either editor auto-saves the merged content; discarding starts a new generation and the old one is refused.
        (await member.PutAsJsonAsync($"/api/v1/pages/{id}/content", new { content = Content("<p>Cùng soạn</p>"), liveEpoch = epoch, liveSeq = 3 })).IsSuccessStatusCode.Should().BeTrue();
        (await owner.PutAsJsonAsync($"/api/v1/pages/{id}/content", new { content = Content("<p>Cùng soạn thêm</p>"), liveEpoch = epoch, liveSeq = 3 })).IsSuccessStatusCode.Should().BeTrue();
        var resets = new System.Collections.Concurrent.ConcurrentQueue<JsonElement>();
        memberHub.On<JsonElement>("pageReset", e => resets.Enqueue(e));
        (await owner.PostAsync($"/api/v1/pages/{id}/discard", null)).StatusCode.Should().Be(HttpStatusCode.NoContent);
        await WaitUntilAsync(() => !resets.IsEmpty);
        resets.Single().GetProperty("epoch").GetInt32().Should().Be(epoch + 1);
        (await member.PostAsJsonAsync($"/api/v1/pages/{id}/live/updates", new { epoch, data = small })).StatusCode.Should().Be(HttpStatusCode.Conflict);
        var again = await (await member.PostAsync($"/api/v1/pages/{id}/live", null)).ReadJsonAsync();
        again.GetProperty("epoch").GetInt32().Should().Be(epoch + 1);
        again.GetProperty("updates").GetArrayLength().Should().Be(0);
        again.GetProperty("content").ToString().Should().NotContain("Cùng soạn");
    }

    private async Task<Microsoft.AspNetCore.SignalR.Client.HubConnection> ConnectHubAsync(HttpClient who)
    {
        var token = who.DefaultRequestHeaders.Authorization!.Parameter;
        var hub = new Microsoft.AspNetCore.SignalR.Client.HubConnectionBuilder()
            .WithUrl(new Uri(factory.Server.BaseAddress, "/hubs/notifications"), o =>
            {
                o.HttpMessageHandlerFactory = _ => factory.Server.CreateHandler();
                o.AccessTokenProvider = () => Task.FromResult(token);
                o.Transports = Microsoft.AspNetCore.Http.Connections.HttpTransportType.LongPolling;
            }).Build();
        await hub.StartAsync();
        return hub;
    }

    private static async Task WaitUntilAsync(Func<bool> done)
    {
        for (var i = 0; i < 100 && !done(); i++) await Task.Delay(100);
        done().Should().BeTrue();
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
        // Every version names its author, the first one ("page created") too.
        versions.Should().OnlyContain(v => v.GetProperty("createdByName").ValueKind == System.Text.Json.JsonValueKind.String);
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
