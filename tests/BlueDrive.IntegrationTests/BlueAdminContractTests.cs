using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using BlueDrive.Domain.Entities;
using BlueDrive.Infrastructure.Persistence;
using BlueDrive.IntegrationTests.Infrastructure;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace BlueDrive.IntegrationTests;

/// <summary>
/// The BlueAdmin administration contract 1.0 (BlueAdmin docs/05) served under <c>/blueadmin/v1</c>: who may call (section 2), the envelope and
/// header (3.1, 1), the person card with ETag writes (5, 3.4), summary (4), links (12), health (13).
/// </summary>
[Collection(BlueIdApiCollection.Name)]
public class BlueAdminContractTests(BlueIdApiFactory factory)
{
    private FakeBlueId BlueId => factory.BlueId;

    private HttpClient Client(string? token, string language = "vi")
    {
        var c = factory.CreateClient();
        if (token is not null) c.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        c.DefaultRequestHeaders.AcceptLanguage.Clear(); // the factory's default ("vi") would come first
        c.DefaultRequestHeaders.AcceptLanguage.ParseAdd(language);
        return c;
    }

    private HttpClient Admin(string[]? roles = null, string[]? adminRoles = null, object? act = null, string language = "vi") =>
        Client(BlueId.AccessToken(FakeBlueId.Person.Member(roles: roles ?? ["Drive.Admin"]), scope: "openid drive.admin", adminRoles: adminRoles, act: act), language);

    private static async Task<JsonElement> Envelope(HttpResponseMessage r, HttpStatusCode status)
    {
        var text = await r.Content.ReadAsStringAsync();
        r.StatusCode.Should().Be(status, text);
        r.Headers.GetValues("BlueAdmin-Contract").Should().Equal("1.0");
        using var doc = JsonDocument.Parse(text);
        var root = doc.RootElement.Clone();
        root.GetProperty("success").GetBoolean().Should().Be((int)status < 400);
        return root;
    }

    private static string Code(JsonElement envelope) => envelope.GetProperty("errors")[0].GetProperty("code").GetString()!;

    [Fact]
    public async Task Only_an_administrator_s_drive_admin_token_or_BlueAdmin_s_reader_app_gets_in()
    {
        var anonymous = await Envelope(await Client(null).GetAsync("/blueadmin/v1/links"), HttpStatusCode.Unauthorized);
        Code(anonymous).Should().Be("unauthorized");
        anonymous.GetProperty("message").GetString().Should().NotBeNullOrEmpty();

        // The ordinary token of the web, desktop and mobile apps (drive.read drive.write) is not an administration token, even an administrator's.
        var ordinary = BlueId.AccessToken(FakeBlueId.Person.Member(roles: ["Drive.Admin"]));
        Code(await Envelope(await Client(ordinary).GetAsync("/blueadmin/v1/links"), HttpStatusCode.Forbidden)).Should().Be("insufficient_scope");

        // drive.admin for someone who administers nothing.
        Code(await Envelope(await Admin(roles: []).GetAsync("/blueadmin/v1/links"), HttpStatusCode.Forbidden)).Should().Be("forbidden");

        // BlueDrive, BlueSite and global administrators.
        var drive = await Envelope(await Admin().GetAsync("/blueadmin/v1/links"), HttpStatusCode.OK);
        drive.GetProperty("data").GetProperty("items").EnumerateArray().Select(i => i.GetProperty("key").GetString())
            .Should().Contain(["admin_center", "user_settings", "security", "reports"]).And.NotContain("site_admin");
        var site = await Envelope(await Admin(roles: ["Site.Admin"]).GetAsync("/blueadmin/v1/links"), HttpStatusCode.OK);
        site.GetProperty("data").GetProperty("items").EnumerateArray().Select(i => i.GetProperty("key").GetString()).Should().BeEquivalentTo(["admin_center", "site_admin"]);
        var global = await Envelope(await Admin(roles: [], adminRoles: ["GLOBAL_ADMIN"]).GetAsync("/blueadmin/v1/links"), HttpStatusCode.OK);
        global.GetProperty("data").GetProperty("items").EnumerateArray().Select(i => i.GetProperty("key").GetString()).Should().Contain(["admin_center", "site_admin"]);

        // BlueID's own role for this product (BlueID contract 1.27) counts as Drive.Admin, on every page (P-DRIVE-20); another product's does not.
        var product = Admin(roles: [], adminRoles: ["DRIVE_ADMIN"]);
        foreach (var page in new[] { "links", "settings", "sites", "summary" }) await Envelope(await product.GetAsync("/blueadmin/v1/" + page), HttpStatusCode.OK);
        Code(await Envelope(await Admin(roles: [], adminRoles: ["CHAT_ADMIN", "USER_ADMIN"]).GetAsync("/blueadmin/v1/links"), HttpStatusCode.Forbidden)).Should().Be("forbidden");

        // The administration token is for the contract only, not for the person's files.
        (await Admin().GetAsync("/api/v1/auth/me")).StatusCode.Should().Be(HttpStatusCode.Forbidden);

        // BlueAdmin's own application: AdminCenter.Read, GET of health, summary and reports only.
        var reader = Client(BlueId.AppToken(Guid.NewGuid(), "blueadmin", ["AdminCenter.Read"]));
        await Envelope(await reader.GetAsync("/blueadmin/v1/summary"), HttpStatusCode.OK);
        await Envelope(await reader.GetAsync("/blueadmin/v1/health"), HttpStatusCode.OK);
        Code(await Envelope(await reader.GetAsync("/blueadmin/v1/links"), HttpStatusCode.Forbidden)).Should().Be("insufficient_scope");
        var other = Client(BlueId.AppToken(Guid.NewGuid(), "bao-cao", ["Site.Read.All"]));
        Code(await Envelope(await other.GetAsync("/blueadmin/v1/summary"), HttpStatusCode.Forbidden)).Should().Be("insufficient_scope");

        // A path the contract does not have: 404 without a contract code ("not supported", section 3.5), still with the header.
        var missing = await Admin().GetAsync("/blueadmin/v1/no-such-thing");
        missing.StatusCode.Should().Be(HttpStatusCode.NotFound);
        missing.Headers.GetValues("BlueAdmin-Contract").Should().Equal("1.0");
    }

    [Fact]
    public async Task Summary_and_health_speak_the_caller_s_language()
    {
        var vi = await Envelope(await Admin(language: "vi-VN").GetAsync("/blueadmin/v1/summary"), HttpStatusCode.OK);
        var data = vi.GetProperty("data");
        data.GetProperty("product").GetString().Should().Be("DRIVE");
        var metrics = data.GetProperty("metrics").EnumerateArray().ToDictionary(m => m.GetProperty("key").GetString()!);
        metrics.Keys.Should().Contain(["storageUsed", "licensedUsers", "sites", "anyoneLinks"]);
        metrics["storageUsed"].GetProperty("unit").GetString().Should().Be("bytes");
        metrics["storageUsed"].GetProperty("label").GetString().Should().Be("Dung lượng đã dùng");
        var en = await Envelope(await Admin(language: "en").GetAsync("/blueadmin/v1/summary"), HttpStatusCode.OK);
        en.GetProperty("data").GetProperty("metrics")[0].GetProperty("label").GetString().Should().Be("Storage used");

        var health = (await Envelope(await Admin().GetAsync("/blueadmin/v1/health"), HttpStatusCode.OK)).GetProperty("data");
        health.GetProperty("components").EnumerateArray().Select(c => c.GetProperty("key").GetString())
            .Should().Contain(["files", "storage", "onlineEditing", "bluesite", "desktopSync"]);
        health.GetProperty("status").GetString().Should().BeOneOf("OPERATIONAL", "DEGRADED", "INTERRUPTED");
    }

    /// <summary>Section 11.1: feedback sent in the app, newest first; the sender only when they allowed contact (BlueDrive does not keep it otherwise).</summary>
    [Fact]
    public async Task Product_feedback_reaches_BlueAdmin_with_the_sender_only_when_they_allowed_contact()
    {
        var marker = Guid.NewGuid().ToString("N")[..8];
        var open = FakeBlueId.Person.Member();
        var quiet = FakeBlueId.Person.Member();
        async Task Send(FakeBlueId.Person p, object body) =>
            (await factory.BearerClient(p).PostAsJsonAsync("/api/v1/feedback", body)).EnsureSuccessStatusCode();
        await Send(open, new { kind = "problem", rating = 2, text = $"Không mở được tệp lớn {marker}", area = "files", platform = "web", appVersion = "2026.12.1", contactAllowed = true });
        await Send(quiet, new { kind = "praise", rating = (int?)null, text = $"Rất tiện {marker}", area = "sharing", platform = "android", appVersion = (string?)null, contactAllowed = false });
        // The app's own checks: kind, rating, text length.
        (await factory.BearerClient(open).PostAsJsonAsync("/api/v1/feedback", new { kind = "rant", text = "x", area = "files", platform = "web", contactAllowed = false }))
            .StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await factory.BearerClient(open).PostAsJsonAsync("/api/v1/feedback", new { kind = "problem", rating = 6, text = new string('x', 4001), area = "files", platform = "web", contactAllowed = false }))
            .StatusCode.Should().Be(HttpStatusCode.BadRequest);

        var now = DateTime.UtcNow;
        var range = $"from={now.AddHours(-1):O}&to={now.AddMinutes(1):O}";
        var data = (await Envelope(await Admin().GetAsync($"/blueadmin/v1/feedback?{range}"), HttpStatusCode.OK)).GetProperty("data");
        var mine = data.GetProperty("items").EnumerateArray().Where(i => i.GetProperty("text").GetString()!.EndsWith(marker, StringComparison.Ordinal)).ToList();
        mine.Should().HaveCount(2);
        // Newest first.
        var praise = mine[0];
        praise.GetProperty("kind").GetString().Should().Be("PRAISE");
        praise.GetProperty("rating").ValueKind.Should().Be(JsonValueKind.Null);
        praise.GetProperty("platform").GetString().Should().Be("android");
        praise.GetProperty("contactAllowed").GetBoolean().Should().BeFalse();
        praise.GetProperty("user").ValueKind.Should().Be(JsonValueKind.Null);
        var problem = mine[1];
        problem.GetProperty("kind").GetString().Should().Be("PROBLEM");
        problem.GetProperty("rating").GetInt32().Should().Be(2);
        problem.GetProperty("area").GetString().Should().Be("files");
        problem.GetProperty("areaLabel").GetString().Should().Be("Tệp và thư mục");
        problem.GetProperty("appVersion").GetString().Should().Be("2026.12.1");
        problem.GetProperty("id").GetString().Should().StartWith("f_");
        problem.GetProperty("user").GetProperty("id").GetString().Should().Be(open.Sub.ToString());
        problem.GetProperty("user").GetProperty("displayName").GetString().Should().Be(open.Name);
        // Without contact BlueDrive keeps no sender at all.
        await using (var scope = factory.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<Application.Abstractions.IAppDbContext>();
            (await db.ProductFeedback.AnyAsync(f => f.UserId == quiet.Sub)).Should().BeFalse();
        }

        // Filter, paging, English labels.
        var kinds = (await Envelope(await Admin().GetAsync($"/blueadmin/v1/feedback?{range}&kind=PROBLEM"), HttpStatusCode.OK)).GetProperty("data");
        kinds.GetProperty("items").EnumerateArray().Should().OnlyContain(i => i.GetProperty("kind").GetString() == "PROBLEM");
        var first = (await Envelope(await Admin().GetAsync($"/blueadmin/v1/feedback?{range}&top=1"), HttpStatusCode.OK)).GetProperty("data");
        var cursor = first.GetProperty("nextCursor").GetString();
        cursor.Should().NotBeNull();
        var second = (await Envelope(await Admin().GetAsync($"/blueadmin/v1/feedback?{range}&top=1&cursor={cursor}"), HttpStatusCode.OK)).GetProperty("data");
        second.GetProperty("items")[0].GetProperty("id").GetString().Should().NotBe(first.GetProperty("items")[0].GetProperty("id").GetString());
        var english = (await Envelope(await Admin(language: "en").GetAsync($"/blueadmin/v1/feedback?{range}&kind=problem"), HttpStatusCode.OK)).GetProperty("data");
        english.GetProperty("items").EnumerateArray().First(i => i.GetProperty("text").GetString()!.EndsWith(marker, StringComparison.Ordinal))
            .GetProperty("areaLabel").GetString().Should().Be("Files and folders");

        Code(await Envelope(await Admin().GetAsync("/blueadmin/v1/feedback?from=2026-01-01T00:00:00Z&to=2026-06-01T00:00:00Z"), HttpStatusCode.BadRequest)).Should().Be("range_too_large");
        Code(await Envelope(await Admin().GetAsync("/blueadmin/v1/feedback?to=2026-06-01T00:00:00Z"), HttpStatusCode.BadRequest)).Should().Be("validation_failed");
        Code(await Envelope(await Admin().GetAsync($"/blueadmin/v1/feedback?{range}&top=500"), HttpStatusCode.BadRequest)).Should().Be("validation_failed");
        Code(await Envelope(await Admin().GetAsync($"/blueadmin/v1/feedback?{range}&cursor=%25%25"), HttpStatusCode.BadRequest)).Should().Be("cursor_invalid");
        Code(await Envelope(await Admin(roles: ["Site.Admin"]).GetAsync($"/blueadmin/v1/feedback?{range}"), HttpStatusCode.Forbidden)).Should().Be("forbidden");
    }

    /// <summary>Section 10.5: asked at most once in 90 days and not in the first 14, never a guest; the answer keeps no person.</summary>
    [Fact]
    public async Task The_recommendation_survey_asks_seldom_and_reports_answers_without_names()
    {
        var (person, other, guest) = (FakeBlueId.Person.Member(), FakeBlueId.Person.Member(), FakeBlueId.Person.Member() with { Guest = true });
        async Task<bool> Ask(FakeBlueId.Person p) =>
            (await (await factory.BearerClient(p).PostAsync("/api/v1/feedback/nps/ask", null)).EnsureSuccessStatusCode().Content.ReadFromJsonAsync<JsonElement>()).GetProperty("ask").GetBoolean();
        async Task<HttpStatusCode> Answer(FakeBlueId.Person p, object body) => (await factory.BearerClient(p).PostAsJsonAsync("/api/v1/feedback/nps", body)).StatusCode;
        async Task Days(FakeBlueId.Person p, int firstSeen, int? asked)
        {
            await using var scope = factory.Services.CreateAsyncScope();
            var today = DateOnly.FromDateTime(DateTime.UtcNow);
            DateOnly? askedOn = asked is { } days ? today.AddDays(-days) : null;
            var row = await scope.ServiceProvider.GetRequiredService<AppDbContext>().NpsPeople.IgnoreQueryFilters().Where(x => x.UserId == p.Sub)
                .ExecuteUpdateAsync(s => s.SetProperty(x => x.FirstSeenOn, today.AddDays(-firstSeen)).SetProperty(x => x.AskedOn, askedOn));
            row.Should().Be(1);
        }
        async Task Survey(bool on)
        {
            var get = await Admin().GetAsync("/blueadmin/v1/settings");
            var doc = (await Envelope(get, HttpStatusCode.OK)).GetProperty("data");
            doc.GetProperty("fields").EnumerateArray().Single(f => f.GetProperty("key").GetString() == "npsSurvey").GetProperty("value").GetBoolean().Should().Be(!on);
            (await Patch(Admin(), "/blueadmin/v1/settings", doc.GetProperty("etag").GetString(), new { values = new { npsSurvey = on } })).StatusCode.Should().Be(HttpStatusCode.OK);
        }

        (await Ask(person)).Should().BeFalse("the first visit is only noted");
        await Days(person, 30, null);
        await Survey(false);
        try
        {
            (await Ask(person)).Should().BeFalse("the organisation turned the survey off");
        }
        finally
        {
            await Survey(true);
        }
        (await Answer(person, new { score = 9 })).Should().Be(HttpStatusCode.Conflict, "nobody asked");
        await Days(person, 13, null);
        (await Ask(person)).Should().BeFalse("still in the first 14 days");
        await Days(person, 14, null);
        var tabs = await Task.WhenAll(Enumerable.Range(0, 4).Select(_ => Ask(person)));
        tabs.Count(t => t).Should().Be(1, "of several tabs one shows it");
        (await Ask(guest)).Should().BeFalse();
        (await Ask(guest)).Should().BeFalse();
        await Days(person, 120, 89);
        (await Ask(person)).Should().BeFalse();
        await Days(person, 120, 90);
        (await Ask(person)).Should().BeTrue();

        var marker = Guid.NewGuid().ToString("N")[..8];
        (await Answer(person, new { score = 11 })).Should().Be(HttpStatusCode.BadRequest);
        (await Answer(person, new { score = 5, area = "weather" })).Should().Be(HttpStatusCode.BadRequest);
        (await Answer(person, new { score = 3, area = "sync", comment = $" Chậm quá {marker} " })).Should().Be(HttpStatusCode.NoContent);
        (await Answer(person, new { score = 10 })).Should().Be(HttpStatusCode.Conflict, "one answer each time");
        (await Ask(other)).Should().BeFalse();
        await Days(other, 20, null);
        (await Ask(other)).Should().BeTrue();
        (await Answer(other, new { score = 9 })).Should().Be(HttpStatusCode.NoContent);

        // The comment is ordinary feedback, without the sender.
        var now = DateTime.UtcNow;
        var comment = (await Envelope(await Admin().GetAsync($"/blueadmin/v1/feedback?from={now.AddHours(-1):O}&to={now.AddMinutes(1):O}"), HttpStatusCode.OK)).GetProperty("data")
            .GetProperty("items").EnumerateArray().Single(i => i.GetProperty("text").GetString() == $"Chậm quá {marker}");
        comment.GetProperty("kind").GetString().Should().Be("PROBLEM");
        comment.GetProperty("area").GetString().Should().Be("sync");
        comment.GetProperty("user").ValueKind.Should().Be(JsonValueKind.Null);

        // Reports end yesterday: the answers of today are moved there.
        var yesterday = DateOnly.FromDateTime(DateTime.UtcNow).AddDays(-1);
        await using (var scope = factory.Services.CreateAsyncScope())
            (await scope.ServiceProvider.GetRequiredService<AppDbContext>().NpsAnswers.IgnoreQueryFilters().ExecuteUpdateAsync(s => s.SetProperty(a => a.AnsweredOn, yesterday))).Should().Be(2);
        var report = (await Envelope(await Admin(language: "en").GetAsync("/blueadmin/v1/reports/nps?period=D90"), HttpStatusCode.OK)).GetProperty("data");
        report.GetProperty("rows").EnumerateArray().Select(r => (r.GetProperty("date").GetString(), r.GetProperty("topic").GetString(), r.GetProperty("promoters").GetInt32(),
            r.GetProperty("passives").GetInt32(), r.GetProperty("detractors").GetInt32())).Should().BeEquivalentTo([
                (yesterday.ToString("yyyy-MM-dd"), "Desktop sync", 0, 0, 1), (yesterday.ToString("yyyy-MM-dd"), (string?)null, 1, 0, 0)]);
    }

    [Fact]
    public async Task The_person_card_shows_storage_and_changes_the_quota_with_an_ETag()
    {
        var person = FakeBlueId.Person.Member();
        (await factory.BearerClient(person).GetAsync("/api/v1/auth/me")).EnsureSuccessStatusCode(); // first sign-in: the personal drive
        var admin = Admin();
        var url = $"/blueadmin/v1/users/{person.Sub}/card";

        var get = await admin.GetAsync(url);
        var card = (await Envelope(get, HttpStatusCode.OK)).GetProperty("data");
        card.GetProperty("status").GetProperty("state").GetString().Should().Be("PROVISIONED");
        var etag = card.GetProperty("etag").GetString()!;
        get.Headers.ETag!.Tag.Should().Be(etag);
        var fields = card.GetProperty("fields").EnumerateArray().ToDictionary(f => f.GetProperty("key").GetString()!);
        fields["quotaBytes"].GetProperty("editable").GetBoolean().Should().BeTrue();
        fields["usedBytes"].GetProperty("editable").GetBoolean().Should().BeFalse();
        fields["ownedSites"].GetProperty("type").GetString().Should().Be("list");

        // Section 3.4: If-Match required and checked; unknown and read-only keys refused, all or nothing.
        Code(await Envelope(await Patch(admin, url, null, new { values = new { quotaBytes = 5L << 30 } }), HttpStatusCode.PreconditionFailed)).Should().Be("if_match_required");
        Code(await Envelope(await Patch(admin, url, "\"nope\"", new { values = new { quotaBytes = 5L << 30 } }), HttpStatusCode.PreconditionFailed)).Should().Be("etag_mismatch");
        var invalid = await Envelope(await Patch(admin, url, etag, new { values = new { quotaBytes = 5L << 30, usedBytes = 1, colour = "blue" } }), HttpStatusCode.BadRequest);
        Code(invalid).Should().Be("validation_failed");
        invalid.GetProperty("errors").EnumerateArray().Skip(1).Select(e => (e.GetProperty("code").GetString(), e.GetProperty("field").GetString()))
            .Should().BeEquivalentTo([("field_read_only", "usedBytes"), ("field_unknown", "colour")]);
        Code(await Envelope(await Patch(admin, url, etag, new { values = new { quotaBytes = -1 } }), HttpStatusCode.BadRequest)).Should().Be("validation_failed");

        var patched = await Patch(admin, url, etag, new { values = new { quotaBytes = 5L << 30 } });
        var updated = (await Envelope(patched, HttpStatusCode.OK)).GetProperty("data");
        updated.GetProperty("fields").EnumerateArray().Single(f => f.GetProperty("key").GetString() == "quotaBytes").GetProperty("value").GetInt64().Should().Be(5L << 30);
        updated.GetProperty("etag").GetString().Should().NotBe(etag);
        await using (var scope = factory.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            (await db.Workspaces.AsNoTracking().SingleAsync(w => w.OwnerId == person.Sub && w.Type == Domain.Enums.WorkspaceType.Personal)).QuotaBytes.Should().Be(5L << 30);
            (await db.AuditLogs.AsNoTracking().Where(a => a.ResourceId == person.Sub).Select(a => a.Detail).ToListAsync())
                .Should().Contain(d => d != null && d.Contains("blueadmin"), "every write is audited");
        }

        // A support session reads but does not write; a BlueSite-only administrator does not change storage.
        var support = Admin(act: new Dictionary<string, object> { ["sub"] = Guid.NewGuid().ToString(), ["bid_support"] = true });
        var current = updated.GetProperty("etag").GetString();
        Code(await Envelope(await Patch(support, url, current, new { values = new { quotaBytes = 1L << 30 } }), HttpStatusCode.Forbidden)).Should().Be("support_session_read_only");
        var siteAdmin = (await Envelope(await Admin(roles: ["Site.Admin"]).GetAsync(url), HttpStatusCode.OK)).GetProperty("data");
        siteAdmin.GetProperty("fields").EnumerateArray().Single(f => f.GetProperty("key").GetString() == "quotaBytes").GetProperty("editable").GetBoolean().Should().BeFalse();
    }

    [Fact]
    public async Task Unknown_or_foreign_people_are_not_found_and_unlicensed_people_are_reported()
    {
        var admin = Admin();
        Code(await Envelope(await admin.GetAsync($"/blueadmin/v1/users/{Guid.NewGuid()}/card"), HttpStatusCode.NotFound)).Should().Be("user_not_found");
        Code(await Envelope(await admin.GetAsync("/blueadmin/v1/users/not-a-sub/card"), HttpStatusCode.NotFound)).Should().Be("user_not_found");

        // A person of another tenant does not exist for this tenant's administrator.
        var foreign = FakeBlueId.Person.Member(tenant: Guid.NewGuid().ToString());
        (await factory.BearerClient(foreign).GetAsync("/api/v1/auth/me")).EnsureSuccessStatusCode();
        Code(await Envelope(await admin.GetAsync($"/blueadmin/v1/users/{foreign.Sub}/card"), HttpStatusCode.NotFound)).Should().Be("user_not_found");

        // Known from the directory, without a BlueDrive or BlueSite licence.
        var unlicensed = Guid.NewGuid();
        await using (var scope = factory.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            db.Users.Add(new User { Id = unlicensed, Username = $"u{unlicensed:N}"[..13] + "@acme.test", FullName = "Chưa cấp phép", FromBlueId = true });
            await db.SaveChangesAsync();
        }
        var prov = (await Envelope(await admin.GetAsync($"/blueadmin/v1/users/{unlicensed}/provisioning"), HttpStatusCode.OK)).GetProperty("data");
        prov.GetProperty("state").GetString().Should().Be("NOT_LICENSED");
        var card = (await Envelope(await admin.GetAsync($"/blueadmin/v1/users/{unlicensed}/card"), HttpStatusCode.OK)).GetProperty("data");
        card.GetProperty("status").GetProperty("state").GetString().Should().Be("NOT_LICENSED");
    }

    /// <summary>P-DRIVE-19: guests and people BlueDrive has not copied yet are found; only someone BlueID does not have is not.</summary>
    [Fact]
    public async Task Guests_and_people_not_copied_yet_have_a_card_a_state_and_no_offboarding_steps()
    {
        var admin = Admin();
        async Task Check(Guid sub, string state)
        {
            var url = $"/blueadmin/v1/users/{sub}";
            var get = await admin.GetAsync(url + "/card");
            var card = (await Envelope(get, HttpStatusCode.OK)).GetProperty("data");
            card.GetProperty("product").GetString().Should().Be("DRIVE");
            card.GetProperty("title").GetString().Should().NotBeNullOrEmpty();
            card.GetProperty("status").GetProperty("state").GetString().Should().Be(state);
            card.GetProperty("status").GetProperty("label").GetString().Should().NotBeNullOrEmpty().And.NotStartWith("drive.");
            foreach (var list in new[] { "groups", "fields", "links" }) card.GetProperty(list).GetArrayLength().Should().Be(0);
            get.Headers.ETag!.Tag.Should().Be(card.GetProperty("etag").GetString());
            (await Envelope(await admin.GetAsync(url + "/provisioning"), HttpStatusCode.OK)).GetProperty("data").GetProperty("state").GetString().Should().Be(state);
            (await Envelope(await admin.GetAsync(url + "/offboarding"), HttpStatusCode.OK)).GetProperty("data").GetProperty("steps").GetArrayLength().Should().Be(0);
            // Nothing to change, no step to run.
            Code(await Envelope(await Patch(admin, url + "/card", card.GetProperty("etag").GetString(), new { values = new { quotaBytes = 1L << 30 } }), HttpStatusCode.BadRequest))
                .Should().Be("validation_failed");
            Code(await Envelope(await admin.PostAsJsonAsync(url + "/offboarding", new { steps = new[] { new { id = "transferFiles" } }, dryRun = true }), HttpStatusCode.NotFound))
                .Should().Be("step_not_found");
        }

        // A guest BlueDrive has copied, without a licence.
        var guest = Guid.NewGuid();
        await using (var scope = factory.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            db.Users.Add(new User { Id = guest, Username = $"g{guest:N}"[..13] + "@partner.test", FullName = "Khách", FromBlueId = true, IsGuest = true });
            await db.SaveChangesAsync();
        }
        await Check(guest, "NOT_LICENSED");

        // In BlueID's directory only. The background round may copy them at any time, so the directory answers for a tenant of its own.
        var tenant = Guid.NewGuid().ToString();
        admin = Client(BlueId.AccessToken(FakeBlueId.Person.Member(tenant: tenant, roles: ["Drive.Admin"]), scope: "openid drive.admin"));
        await Envelope(await admin.GetAsync("/blueadmin/v1/links"), HttpStatusCode.OK);
        var directory = BlueId.DirectoryOf(tenant);
        var member = FakeBlueId.Person.Member(tenant: tenant);
        directory.PutUser(member);
        var state = (await Envelope(await admin.GetAsync($"/blueadmin/v1/users/{member.Sub}/provisioning"), HttpStatusCode.OK)).GetProperty("data").GetProperty("state").GetString();
        state.Should().BeOneOf(["PENDING", "PROVISIONED"], "waiting for the copy, or just copied by the background round");
        var unlicensed = FakeBlueId.Person.Member(tenant: tenant) with { Licenses = [], Guest = true };
        directory.PutUser(unlicensed, accountType: "GUEST");
        await Check(unlicensed.Sub, "NOT_LICENSED");
        // Another tenant's person stays unknown here.
        Code(await Envelope(await Admin().GetAsync($"/blueadmin/v1/users/{member.Sub}/card"), HttpStatusCode.NotFound)).Should().Be("user_not_found");
    }

    /// <summary>P-DRIVE-21 (contract 3.3): a field declares <c>required</c> exactly when writing <c>null</c> to it is refused.</summary>
    [Fact]
    public async Task Fields_that_refuse_null_say_required()
    {
        var admin = Admin(roles: ["Drive.Admin", "Site.Admin"]);
        var doc = (await Envelope(await admin.GetAsync("/blueadmin/v1/settings"), HttpStatusCode.OK)).GetProperty("data");
        var fields = doc.GetProperty("fields").EnumerateArray().ToDictionary(f => f.GetProperty("key").GetString()!);
        fields.Values.Where(f => f.GetProperty("type").GetString() == "enum").Should().NotBeEmpty().And.OnlyContain(f => f.GetProperty("required").ValueKind == JsonValueKind.True);
        fields.Where(f => f.Value.GetProperty("required").ValueKind != JsonValueKind.True).Select(f => f.Key)
            .Should().BeEquivalentTo(["guestAllowedDomains", "guestBlockedDomains", "logoUrl"]);
        var required = fields.Where(f => f.Value.GetProperty("required").ValueKind == JsonValueKind.True).Select(f => f.Key).ToList();
        var refused = await Envelope(await Patch(admin, "/blueadmin/v1/settings", doc.GetProperty("etag").GetString(),
            new { values = required.ToDictionary(k => k, _ => (object?)null) }), HttpStatusCode.BadRequest);
        refused.GetProperty("errors").EnumerateArray().Skip(1).Select(e => e.GetProperty("field").GetString()).Should().BeEquivalentTo(required);

        var person = FakeBlueId.Person.Member();
        (await factory.BearerClient(person).GetAsync("/api/v1/auth/me")).EnsureSuccessStatusCode();
        var card = (await Envelope(await admin.GetAsync($"/blueadmin/v1/users/{person.Sub}/card"), HttpStatusCode.OK)).GetProperty("data");
        card.GetProperty("fields").EnumerateArray().Where(f => f.GetProperty("editable").GetBoolean())
            .Should().OnlyContain(f => f.GetProperty("required").ValueKind == JsonValueKind.True);
    }

    /// <summary>
    /// Section 9 with the guest settings BlueDrive has (proposal 2 of docs/doi-chieu-sharepoint-admin.md): domains as <c>text</c>, one per line,
    /// the guest access limit as <c>int</c>, resharing by guests as <c>bool</c> — read and written through the same settings BlueDrive obeys.
    /// </summary>
    [Fact]
    public async Task Guest_settings_are_offered_to_BlueAdmin_and_written_back()
    {
        var admin = Admin();
        async Task<JsonElement> Doc() => (await Envelope(await admin.GetAsync("/blueadmin/v1/settings"), HttpStatusCode.OK)).GetProperty("data");
        static JsonElement Field(JsonElement doc, string key) => doc.GetProperty("fields").EnumerateArray().Single(f => f.GetProperty("key").GetString() == key);
        var doc = await Doc();
        Field(doc, "guestAllowedDomains").GetProperty("type").GetString().Should().Be("text");
        Field(doc, "guestAccessExpireDays").GetProperty("type").GetString().Should().Be("int");
        Field(doc, "guestsCanShare").GetProperty("type").GetString().Should().Be("bool");
        Field(doc, "guestBlockedDomains").GetProperty("tags").EnumerateArray().Select(t => t.GetString()).Should().Equal("security");

        Code(await Envelope(await Patch(admin, "/blueadmin/v1/settings", doc.GetProperty("etag").GetString(), new { values = new { guestBlockedDomains = "not a domain!" } }),
            HttpStatusCode.BadRequest)).Should().Be("validation_failed");
        var changed = (await Envelope(await Patch(admin, "/blueadmin/v1/settings", doc.GetProperty("etag").GetString(),
            new { values = new { guestBlockedDomains = "Doi-Thu.example\n@spam.test", guestAccessExpireDays = 60 } }), HttpStatusCode.OK)).GetProperty("data");
        try
        {
            Field(changed, "guestBlockedDomains").GetProperty("value").GetString().Should().Be("doi-thu.example\nspam.test");
            await using var scope = factory.Services.CreateAsyncScope();
            var settings = scope.ServiceProvider.GetRequiredService<Application.Abstractions.ISettingsService>();
            (await settings.GetAsync("guest.blocked_domains", Array.Empty<string>())).Should().Equal("doi-thu.example", "spam.test");
            (await settings.GetAsync("guest.access_expire_days", 0)).Should().Be(60);
            // Proposal 7: the storage of a new site, in bytes on the wire and GB where BlueSite reads it.
            var quota = Field(changed, "siteDefaultQuotaBytes");
            quota.GetProperty("type").GetString().Should().Be("bytes");
            var before = quota.GetProperty("value").GetInt64();
            (await Envelope(await Patch(admin, "/blueadmin/v1/settings", changed.GetProperty("etag").GetString(), new { values = new { siteDefaultQuotaBytes = 20L << 30 } }),
                HttpStatusCode.OK)).GetProperty("data").GetProperty("etag").GetString().Should().NotBeNull();
            (await settings.GetAsync("bluesite.default_quota_gb", 0d)).Should().Be(20);
            await Envelope(await Patch(admin, "/blueadmin/v1/settings", (await Doc()).GetProperty("etag").GetString(), new { values = new { siteDefaultQuotaBytes = before } }),
                HttpStatusCode.OK);
        }
        finally
        {
            await Envelope(await Patch(admin, "/blueadmin/v1/settings", (await Doc()).GetProperty("etag").GetString(),
                new { values = new { guestBlockedDomains = "", guestAccessExpireDays = 0 } }), HttpStatusCode.OK);
        }
    }

    [Fact]
    public async Task Settings_are_BlueDrive_s_own_and_changes_are_audited()
    {
        var admin = Admin();
        var get = await admin.GetAsync("/blueadmin/v1/settings");
        var doc = (await Envelope(get, HttpStatusCode.OK)).GetProperty("data");
        get.Headers.ETag!.Tag.Should().Be(doc.GetProperty("etag").GetString());
        var fields = doc.GetProperty("fields").EnumerateArray().ToDictionary(f => f.GetProperty("key").GetString()!);
        fields.Keys.Should().Contain(["externalSharing", "anyoneLinkMaxDays", "guestsEnabled", "defaultQuotaBytes", "siteCreation", "organizationName", "logoUrl"]);
        fields["externalSharing"].GetProperty("tags").EnumerateArray().Select(t => t.GetString()).Should().Equal("security");
        fields["logoUrl"].GetProperty("tags").EnumerateArray().Select(t => t.GetString()).Should().Equal("branding");
        fields["externalSharing"].GetProperty("constraints").GetProperty("options").EnumerateArray().Select(o => o.GetProperty("value").GetString())
            .Should().Equal("ONLY_ORG", "EXISTING_GUESTS", "NEW_AND_EXISTING_GUESTS", "ANYONE");
        // Proposal 3: the default link type and permission.
        fields["defaultLinkScope"].GetProperty("constraints").GetProperty("options").EnumerateArray().Select(o => o.GetProperty("value").GetString())
            .Should().Equal("EXISTING", "ORGANIZATION", "ANYONE");
        fields["defaultLinkLevel"].GetProperty("constraints").GetProperty("options").EnumerateArray().Select(o => o.GetProperty("value").GetString())
            .Should().Equal("VIEW", "EDIT");
        var original = fields["siteCreation"].GetProperty("value").GetString()!;
        var etag = doc.GetProperty("etag").GetString();

        // A BlueSite administrator changes BlueSite's settings only.
        var siteAdmin = Admin(roles: ["Site.Admin"]);
        var seen = (await Envelope(await siteAdmin.GetAsync("/blueadmin/v1/settings"), HttpStatusCode.OK)).GetProperty("data")
            .GetProperty("fields").EnumerateArray().ToDictionary(f => f.GetProperty("key").GetString()!, f => f.GetProperty("editable").GetBoolean());
        seen["siteCreation"].Should().BeTrue();
        seen["siteDefaultQuotaBytes"].Should().BeTrue();
        seen["externalSharing"].Should().BeFalse();
        Code(await Envelope(await Patch(admin, "/blueadmin/v1/settings", etag, new { values = new { siteCreation = "SOMETIMES" } }), HttpStatusCode.BadRequest))
            .Should().Be("validation_failed");
        Code(await Envelope(await Patch(admin, "/blueadmin/v1/settings", etag, new { values = new { logoUrl = "http://insecure.example/logo.png" } }), HttpStatusCode.BadRequest))
            .Should().Be("validation_failed");

        var target = original == "APPROVAL" ? "ADMINS" : "APPROVAL";
        var changed = (await Envelope(await Patch(siteAdmin, "/blueadmin/v1/settings", etag, new { values = new { siteCreation = target } }), HttpStatusCode.OK))
            .GetProperty("data");
        try
        {
            changed.GetProperty("fields").EnumerateArray().Single(f => f.GetProperty("key").GetString() == "siteCreation").GetProperty("value").GetString().Should().Be(target);
            // The value is the one BlueSite obeys.
            await using (var scope = factory.Services.CreateAsyncScope())
                (await scope.ServiceProvider.GetRequiredService<Application.Abstractions.ISettingsService>().GetAsync("bluesite.site_creation", "")).Should().Be(target.ToLowerInvariant());

            // Section 11: the write is in the audit trail, found by action and by paging.
            var now = DateTime.UtcNow;
            var range = $"from={now.AddHours(-1):O}&to={now.AddMinutes(1):O}";
            var audit = (await Envelope(await admin.GetAsync($"/blueadmin/v1/audit?{range}&action=drive.config_change"), HttpStatusCode.OK)).GetProperty("data");
            var item = audit.GetProperty("items").EnumerateArray().First();
            item.GetProperty("action").GetString().Should().Be("drive.config_change");
            item.GetProperty("actionLabel").GetString().Should().Be("Thay đổi cài đặt");
            item.GetProperty("actor").GetProperty("type").GetString().Should().Be("user");
            item.GetProperty("result").GetString().Should().Be("SUCCESS");
            // A second audited change, so there are two pages of one.
            var again = changed.GetProperty("etag").GetString();
            await Envelope(await Patch(admin, "/blueadmin/v1/settings", again, new { values = new { siteCreation = original } }), HttpStatusCode.OK);
            var first = (await Envelope(await admin.GetAsync($"/blueadmin/v1/audit?{range}&top=1"), HttpStatusCode.OK)).GetProperty("data");
            var cursor = first.GetProperty("nextCursor").GetString();
            cursor.Should().NotBeNull();
            var second = (await Envelope(await admin.GetAsync($"/blueadmin/v1/audit?{range}&top=1&cursor={cursor}"), HttpStatusCode.OK)).GetProperty("data");
            second.GetProperty("items")[0].GetProperty("id").GetString().Should().NotBe(first.GetProperty("items")[0].GetProperty("id").GetString());
        }
        finally
        {
            var now = (await Envelope(await admin.GetAsync("/blueadmin/v1/settings"), HttpStatusCode.OK)).GetProperty("data").GetProperty("etag").GetString();
            await Envelope(await Patch(admin, "/blueadmin/v1/settings", now, new { values = new { siteCreation = original } }), HttpStatusCode.OK);
        }

        Code(await Envelope(await admin.GetAsync("/blueadmin/v1/audit?from=2026-01-01T00:00:00Z&to=2026-06-01T00:00:00Z"), HttpStatusCode.BadRequest)).Should().Be("range_too_large");
        Code(await Envelope(await admin.GetAsync("/blueadmin/v1/audit?to=2026-06-01T00:00:00Z"), HttpStatusCode.BadRequest)).Should().Be("validation_failed");
        Code(await Envelope(await admin.GetAsync("/blueadmin/v1/audit?from=2026-05-01T00:00:00Z&to=2026-05-02T00:00:00Z&cursor=%25%25"), HttpStatusCode.BadRequest))
            .Should().Be("cursor_invalid");
        Code(await Envelope(await siteAdmin.GetAsync("/blueadmin/v1/audit?from=2026-05-01T00:00:00Z&to=2026-05-02T00:00:00Z"), HttpStatusCode.Forbidden)).Should().Be("forbidden");
    }

    [Fact]
    public async Task Reports_count_activity_by_day_and_storage_per_person_and_site()
    {
        var admin = Admin(language: "en");
        var list = (await Envelope(await admin.GetAsync("/blueadmin/v1/reports"), HttpStatusCode.OK)).GetProperty("data").GetProperty("items");
        list.EnumerateArray().Select(r => r.GetProperty("name").GetString()).Should().BeEquivalentTo(["activeUsers", "fileActivity", "storagePerUser", "storagePerSite", "adoption", "groupActivity", "nps"]);

        var active = (await Envelope(await admin.GetAsync("/blueadmin/v1/reports/activeUsers?period=D7"), HttpStatusCode.OK)).GetProperty("data");
        active.GetProperty("rows").GetArrayLength().Should().Be(7);
        active.GetProperty("to").GetString().Should().Be(DateTime.UtcNow.Date.AddDays(-1).ToString("yyyy-MM-dd"));
        (await Envelope(await admin.GetAsync("/blueadmin/v1/reports/fileActivity?period=D30"), HttpStatusCode.OK)).GetProperty("data").GetProperty("rows")[0]
            .EnumerateObject().Select(p => p.Name).Should().BeEquivalentTo(["date", "viewed", "edited", "uploaded", "shared"]);

        (await factory.BearerClient(FakeBlueId.Person.Member()).GetAsync("/api/v1/auth/me")).EnsureSuccessStatusCode();
        (await factory.BearerClient(FakeBlueId.Person.Member()).GetAsync("/api/v1/auth/me")).EnsureSuccessStatusCode();
        var page = (await Envelope(await admin.GetAsync("/blueadmin/v1/reports/storagePerUser?top=1"), HttpStatusCode.OK)).GetProperty("data");
        page.GetProperty("rows").GetArrayLength().Should().Be(1);
        page.GetProperty("rows")[0].GetProperty("user").GetProperty("id").GetString().Should().NotBeNullOrEmpty();
        var next = page.GetProperty("nextCursor").GetString();
        next.Should().NotBeNull();
        (await Envelope(await admin.GetAsync($"/blueadmin/v1/reports/storagePerUser?top=1&cursor={next}"), HttpStatusCode.OK)).GetProperty("data")
            .GetProperty("rows")[0].GetProperty("user").GetProperty("id").GetString().Should().NotBe(page.GetProperty("rows")[0].GetProperty("user").GetProperty("id").GetString());
        await Envelope(await admin.GetAsync("/blueadmin/v1/reports/storagePerSite"), HttpStatusCode.OK);

        var csvRequest = new HttpRequestMessage(HttpMethod.Get, "/blueadmin/v1/reports/storagePerUser");
        csvRequest.Headers.Accept.ParseAdd("text/csv");
        var csv = await admin.SendAsync(csvRequest);
        csv.StatusCode.Should().Be(HttpStatusCode.OK);
        csv.Content.Headers.ContentType!.MediaType.Should().Be("text/csv");
        var bytes = await csv.Content.ReadAsByteArrayAsync();
        bytes.Take(3).Should().Equal(0xEF, 0xBB, 0xBF);
        System.Text.Encoding.UTF8.GetString(bytes, 3, bytes.Length - 3).Should().StartWith("Person,Storage used,Limit,Files");

        Code(await Envelope(await admin.GetAsync("/blueadmin/v1/reports/activeUsers?period=D3"), HttpStatusCode.BadRequest)).Should().Be("period_unsupported");
        Code(await Envelope(await admin.GetAsync("/blueadmin/v1/reports/mailActivity"), HttpStatusCode.NotFound)).Should().Be("report_not_found");
        // BlueAdmin's reader application runs reports on a schedule.
        await Envelope(await Client(BlueId.AppToken(Guid.NewGuid(), "blueadmin", ["AdminCenter.Read"])).GetAsync("/blueadmin/v1/reports/activeUsers?period=D30"), HttpStatusCode.OK);

        // Section 7: BlueDrive needs no DNS record.
        (await Envelope(await admin.GetAsync("/blueadmin/v1/domains/acme.vn/records?check=true"), HttpStatusCode.OK)).GetProperty("data").GetProperty("items")
            .GetArrayLength().Should().Be(0);
        Code(await Envelope(await admin.GetAsync("/blueadmin/v1/domains/Not_A_Domain/records"), HttpStatusCode.NotFound)).Should().Be("domain_not_found");
    }

    [Fact]
    public async Task Offboarding_moves_the_drive_in_a_long_operation_once_per_request()
    {
        var leaver = FakeBlueId.Person.Member();
        var manager = FakeBlueId.Person.Member();
        var leaverClient = factory.BearerClient(leaver);
        (await leaverClient.GetAsync("/api/v1/auth/me")).EnsureSuccessStatusCode();
        (await factory.BearerClient(manager).GetAsync("/api/v1/auth/me")).EnsureSuccessStatusCode();
        Guid drive;
        await using (var scope = factory.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            drive = await db.Workspaces.Where(w => w.OwnerId == leaver.Sub && w.Type == Domain.Enums.WorkspaceType.Personal).Select(w => w.Id).SingleAsync();
            await db.Users.Where(u => u.Id == leaver.Sub).ExecuteUpdateAsync(u => u.SetProperty(x => x.ManagerId, manager.Sub));
        }
        await StorageTests.UploadAsync(leaverClient, drive, null, "bao-cao.txt", "nội dung"u8.ToArray());
        var admin = Admin();
        var url = $"/blueadmin/v1/users/{leaver.Sub}/offboarding";

        // 6.1: the steps, the manager proposed as the recipient.
        var declared = (await Envelope(await admin.GetAsync(url), HttpStatusCode.OK)).GetProperty("data").GetProperty("steps").EnumerateArray()
            .ToDictionary(s => s.GetProperty("id").GetString()!);
        declared.Keys.Should().Equal("transferFiles", "grantDriveAccess", "transferSiteOwnership", "revokeSharingLinks");
        declared["transferFiles"].GetProperty("parameters")[0].GetProperty("value").GetProperty("id").GetString().Should().Be(manager.Sub.ToString());
        declared["transferFiles"].GetProperty("conflicts").EnumerateArray().Select(c => c.GetString()).Should().Equal("grantDriveAccess");
        declared["transferFiles"].GetProperty("title").GetString().Should().Be("Bàn giao tệp cho người khác");

        // 6.2: refused requests change nothing.
        Code(await Envelope(await admin.PostAsJsonAsync(url, new { steps = new[] { new { id = "deleteMailbox" } }, dryRun = true }), HttpStatusCode.NotFound))
            .Should().Be("step_not_found");
        Code(await Envelope(await admin.PostAsJsonAsync(url, new { steps = new[] { new { id = "transferFiles" }, new { id = "grantDriveAccess" } }, dryRun = true }),
            HttpStatusCode.Conflict)).Should().Be("step_conflict");
        Code(await Envelope(await admin.PostAsJsonAsync(url, new { steps = new[] { new { id = "transferFiles" } }, dryRun = false }), HttpStatusCode.BadRequest))
            .Should().Be("validation_failed");
        var toThemselves = new { id = "transferFiles", parameters = new Dictionary<string, object?> { ["user"] = leaver.Sub.ToString() } };
        var badUser = await Envelope(await admin.PostAsJsonAsync(url, new { steps = new[] { toThemselves }, dryRun = false, requestId = Guid.NewGuid() }), HttpStatusCode.BadRequest);
        badUser.GetProperty("errors")[1].GetProperty("field").GetString().Should().Be("steps[0].parameters.user");

        // P-DRIVE-22: a dry run says which step would fail and why, and still tries the others.
        async Task<List<(string? Id, string? Status, string? Key, string? Message)>> Dry(params object[] steps) =>
            (await Envelope(await admin.PostAsJsonAsync(url, new { steps, dryRun = true }), HttpStatusCode.OK)).GetProperty("data").GetProperty("results").EnumerateArray()
                .Select(r => (r.GetProperty("id").GetString(), r.GetProperty("status").GetString(), r.GetProperty("messageKey").GetString(), r.GetProperty("message").GetString())).ToList();
        var mixed = await Dry(toThemselves, new { id = "transferSiteOwnership", parameters = new Dictionary<string, object?> { ["user"] = null } }, new { id = "revokeSharingLinks" });
        mixed.Select(r => (r.Id, r.Status, r.Key)).Should().Equal(
            ("transferFiles", "WOULD_FAIL", "drive.off.dry.recipientInvalid"), ("transferSiteOwnership", "WOULD_FAIL", "drive.off.dry.chooseRecipient"),
            ("revokeSharingLinks", "WOULD_SUCCEED", "drive.off.dry.revokeSharingLinks"));
        mixed[1].Message.Should().Be("Chọn người nhận.");
        (await Dry(new { id = "grantDriveAccess", parameters = new Dictionary<string, object?> { ["days"] = 0 } })).Single().Key.Should().Be("drive.off.dry.daysInvalid");

        // The dry run tells what would happen.
        var dry = (await Envelope(await admin.PostAsJsonAsync(url, new { steps = new[] { new { id = "transferFiles" } }, dryRun = true }), HttpStatusCode.OK))
            .GetProperty("data").GetProperty("results")[0];
        dry.GetProperty("status").GetString().Should().Be("WOULD_SUCCEED");
        dry.GetProperty("message").GetString().Should().StartWith("1 tệp sẽ chuyển cho");

        // The run: 202 and an operation; the Worker moves the drive (run here in place of Hangfire).
        var requestId = Guid.NewGuid();
        var body = new { steps = new object[] { new { id = "transferFiles" }, new { id = "revokeSharingLinks" } }, dryRun = false, requestId };
        var accepted = (await Envelope(await admin.PostAsJsonAsync(url, body), HttpStatusCode.Accepted)).GetProperty("data");
        var operation = accepted.GetProperty("operation");
        var opId = operation.GetProperty("id").GetString()!;
        operation.GetProperty("status").GetString().Should().Be("RUNNING");
        accepted.GetProperty("results").EnumerateArray().Select(r => r.GetProperty("status").GetString()).Should().AllBe("RUNNING");
        await using (var scope = factory.Services.CreateAsyncScope())
            await scope.ServiceProvider.GetRequiredService<MediatR.ISender>().Send(new Application.Features.Users.RunAdminOperationCommand(Guid.ParseExact(opId[3..], "N")));

        var done = (await Envelope(await admin.GetAsync($"/blueadmin/v1/operations/{opId}"), HttpStatusCode.OK)).GetProperty("data");
        done.GetProperty("status").GetString().Should().Be("SUCCEEDED");
        done.GetProperty("progress").GetInt32().Should().Be(100);
        var results = done.GetProperty("results").EnumerateArray().ToDictionary(r => r.GetProperty("id").GetString()!);
        results["transferFiles"].GetProperty("status").GetString().Should().Be("SUCCEEDED");
        results["revokeSharingLinks"].GetProperty("status").GetString().Should().Be("SKIPPED");
        await using (var scope = factory.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var file = await db.Files.AsNoTracking().SingleAsync(f => f.Name == "bao-cao.txt" && f.Workspace!.OwnerId == manager.Sub);
            file.FolderId.Should().NotBeNull("it lands in \"Dữ liệu từ …\"");
            (await db.Files.CountAsync(f => f.WorkspaceId == drive && !f.IsDeleted)).Should().Be(0);
        }

        // The same request again: the same operation, nothing runs again.
        var again = (await Envelope(await admin.PostAsJsonAsync(url, body), HttpStatusCode.Accepted)).GetProperty("data").GetProperty("operation");
        again.GetProperty("id").GetString().Should().Be(opId);
        again.GetProperty("status").GetString().Should().Be("SUCCEEDED");
        await using (var scope = factory.Services.CreateAsyncScope())
            (await scope.ServiceProvider.GetRequiredService<AppDbContext>().AdminOperations.CountAsync(o => o.RequestId == requestId)).Should().Be(1);

        Code(await Envelope(await admin.GetAsync($"/blueadmin/v1/operations/op_{Guid.NewGuid():N}"), HttpStatusCode.NotFound)).Should().Be("operation_not_found");
        Code(await Envelope(await Admin(roles: ["Site.Admin"]).GetAsync($"/blueadmin/v1/operations/{opId}"), HttpStatusCode.Forbidden)).Should().Be("forbidden");
    }

    [Fact]
    public async Task Offboarding_lets_the_manager_into_the_drive_for_some_days()
    {
        var leaver = FakeBlueId.Person.Member();
        var manager = FakeBlueId.Person.Member();
        (await factory.BearerClient(leaver).GetAsync("/api/v1/auth/me")).EnsureSuccessStatusCode();
        (await factory.BearerClient(manager).GetAsync("/api/v1/auth/me")).EnsureSuccessStatusCode();
        var admin = Admin(language: "en");
        var answer = (await Envelope(await admin.PostAsJsonAsync($"/blueadmin/v1/users/{leaver.Sub}/offboarding", new
        {
            steps = new[] { new { id = "grantDriveAccess", parameters = new Dictionary<string, object> { ["user"] = new { id = manager.Sub.ToString() }, ["days"] = 14 } } },
            dryRun = false, requestId = Guid.NewGuid(),
        }), HttpStatusCode.OK)).GetProperty("data");
        answer.GetProperty("operation").ValueKind.Should().Be(JsonValueKind.Null);
        var result = answer.GetProperty("results")[0];
        result.GetProperty("status").GetString().Should().Be("SUCCEEDED");
        result.GetProperty("message").GetString().Should().EndWith("manages the drive for 14 days.");

        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var drive = await db.Workspaces.Where(w => w.OwnerId == leaver.Sub && w.Type == Domain.Enums.WorkspaceType.Personal).Select(w => w.Id).SingleAsync();
        var entry = await db.AclEntries.AsNoTracking().SingleAsync(e => e.ScopeId == drive && e.PrincipalId == manager.Sub);
        entry.ExpiresAt.Should().BeCloseTo(DateTime.UtcNow.AddDays(14), TimeSpan.FromMinutes(5));
        // The access is real: the manager lists the drive.
        (await factory.BearerClient(manager).GetAsync($"/api/v1/workspaces/{drive}/libraries")).StatusCode.Should().Be(HttpStatusCode.OK);
    }

    [Fact]
    public async Task Sites_are_listed_created_changed_and_deleted_P_DRIVE_12()
    {
        var owner = FakeBlueId.Person.Member();
        var other = FakeBlueId.Person.Member();
        (await factory.BearerClient(owner).GetAsync("/api/v1/auth/me")).EnsureSuccessStatusCode();
        (await factory.BearerClient(other).GetAsync("/api/v1/auth/me")).EnsureSuccessStatusCode();
        var adminPerson = FakeBlueId.Person.Member(roles: ["Drive.Admin", "Site.Admin"]);
        var admin = Client(BlueId.AccessToken(adminPerson, scope: "openid drive.admin"));
        var name = "Phòng Kế toán " + Guid.NewGuid().ToString("N")[..6];

        // Create: a private team site, the owners exactly the ones asked for (the primary first).
        Code(await Envelope(await admin.PostAsJsonAsync("/blueadmin/v1/sites", new { name, owners = Array.Empty<string>() }), HttpStatusCode.BadRequest))
            .Should().Be("validation_failed");
        var created = await admin.PostAsJsonAsync("/blueadmin/v1/sites", new { name, owners = new[] { owner.Sub.ToString() } });
        var site = (await Envelope(created, HttpStatusCode.Created)).GetProperty("data");
        var id = site.GetProperty("id").GetString()!;
        created.Headers.Location!.ToString().Should().Be($"/blueadmin/v1/sites/{id}");
        site.GetProperty("name").GetString().Should().Be(name);
        site.GetProperty("url").GetString().Should().Contain("/sites/phong-ke-toan");
        site.GetProperty("owners").EnumerateArray().Select(o => o.GetString()).Should().Equal(owner.Sub.ToString());
        // A new site follows the organization: no level of its own, the effective one is the organization's.
        site.GetProperty("externalSharing").ValueKind.Should().Be(JsonValueKind.Null);
        site.GetProperty("effectiveExternalSharing").GetString().Should().BeOneOf("ONLY_ORG", "EXISTING_GUESTS", "NEW_AND_EXISTING_GUESTS", "ANYONE");

        // List and search.
        var list = (await Envelope(await admin.GetAsync($"/blueadmin/v1/sites?search={Uri.EscapeDataString(name)}&top=10"), HttpStatusCode.OK)).GetProperty("data");
        list.GetProperty("items").EnumerateArray().Select(i => i.GetProperty("id").GetString()).Should().Contain(id);
        Code(await Envelope(await admin.GetAsync("/blueadmin/v1/sites?cursor=x"), HttpStatusCode.BadRequest)).Should().Be("cursor_invalid");

        // Change: If-Match, all or nothing, audited.
        var url = $"/blueadmin/v1/sites/{id}";
        var get = await admin.GetAsync(url);
        var etag = (await Envelope(get, HttpStatusCode.OK)).GetProperty("data").GetProperty("etag").GetString()!;
        get.Headers.ETag!.Tag.Should().Be(etag);
        Code(await Envelope(await Patch(admin, url, null, new { name = "X" }), HttpStatusCode.PreconditionFailed)).Should().Be("if_match_required");
        var invalid = await Envelope(await Patch(admin, url, etag, new { name = "Mới", externalSharing = "EVERYONE", storageQuotaBytes = 1 }), HttpStatusCode.BadRequest);
        invalid.GetProperty("errors").EnumerateArray().Skip(1).Select(e => e.GetProperty("field").GetString()).Should().BeEquivalentTo(["externalSharing", "storageQuotaBytes"]);
        var renamed = name + " (mới)";
        var patched = (await Envelope(await Patch(admin, url, etag, new
        {
            name = renamed, storageQuotaBytes = 3L << 30, externalSharing = "ONLY_ORG", owners = new[] { other.Sub.ToString(), owner.Sub.ToString() },
        }), HttpStatusCode.OK)).GetProperty("data");
        patched.GetProperty("name").GetString().Should().Be(renamed);
        patched.GetProperty("storageQuotaBytes").GetInt64().Should().Be(3L << 30);
        patched.GetProperty("externalSharing").GetString().Should().Be("ONLY_ORG");
        patched.GetProperty("owners").EnumerateArray().Select(o => o.GetString()).Should().Equal(other.Sub.ToString(), owner.Sub.ToString());
        patched.GetProperty("etag").GetString().Should().NotBe(etag);
        Code(await Envelope(await Patch(admin, url, etag, new { name = "Cũ" }), HttpStatusCode.PreconditionFailed)).Should().Be("etag_mismatch");
        patched.GetProperty("effectiveExternalSharing").GetString().Should().Be("ONLY_ORG");
        // null: back to the organization's level; a key left out stays.
        var reset = (await Envelope(await Patch(admin, url, patched.GetProperty("etag").GetString(), new { externalSharing = (string?)null }), HttpStatusCode.OK))
            .GetProperty("data");
        reset.GetProperty("externalSharing").ValueKind.Should().Be(JsonValueKind.Null);
        reset.GetProperty("name").GetString().Should().Be(renamed);
        reset.GetProperty("storageQuotaBytes").GetInt64().Should().Be(3L << 30);

        // A support session reads but does not write.
        var support = Admin(roles: ["Drive.Admin", "Site.Admin"], act: new Dictionary<string, object> { ["sub"] = Guid.NewGuid().ToString(), ["bid_support"] = true });
        Code(await Envelope(await support.DeleteAsync(url), HttpStatusCode.Forbidden)).Should().Be("support_session_read_only");

        // Delete (soft): gone from the list, still in BlueSite's deleted sites.
        await Envelope(await admin.DeleteAsync(url), HttpStatusCode.OK);
        Code(await Envelope(await admin.GetAsync(url), HttpStatusCode.NotFound)).Should().Be("site_not_found");
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        (await db.Sites.IgnoreQueryFilters().AsNoTracking().SingleAsync(s => s.Id == Guid.Parse(id))).DeletedAt.Should().NotBeNull();
        (await db.AuditLogs.AsNoTracking().CountAsync(a => a.ResourceId == Guid.Parse(id))).Should().BeGreaterThanOrEqualTo(4, "create, rename, quota, sharing, owners, delete");

        // Proposal 1: the deleted sites are listed with when, and come back with "restore" (support sessions still read only).
        Code(await Envelope(await admin.GetAsync("/blueadmin/v1/sites?status=archived"), HttpStatusCode.BadRequest)).Should().Be("validation_failed");
        var deleted = (await Envelope(await admin.GetAsync($"/blueadmin/v1/sites?status=deleted&search={Uri.EscapeDataString(renamed)}"), HttpStatusCode.OK))
            .GetProperty("data").GetProperty("items").EnumerateArray().Single(i => i.GetProperty("id").GetString() == id);
        deleted.GetProperty("deletedAt").GetDateTime().Should().BeCloseTo(DateTime.UtcNow, TimeSpan.FromMinutes(5));
        // P-DRIVE-23: who deleted it and until when it comes back.
        deleted.GetProperty("deletedBy").GetString().Should().Be(adminPerson.Sub.ToString());
        deleted.GetProperty("restoreUntil").GetDateTime().Should().Be(deleted.GetProperty("deletedAt").GetDateTime().AddDays(93));
        (await Envelope(await admin.GetAsync($"/blueadmin/v1/sites?search={Uri.EscapeDataString(renamed)}"), HttpStatusCode.OK))
            .GetProperty("data").GetProperty("items").EnumerateArray().Should().NotContain(i => i.GetProperty("id").GetString() == id);
        Code(await Envelope(await support.PostAsync($"{url}/restore", null), HttpStatusCode.Forbidden)).Should().Be("support_session_read_only");
        var restored = (await Envelope(await admin.PostAsync($"{url}/restore", null), HttpStatusCode.OK)).GetProperty("data");
        restored.GetProperty("name").GetString().Should().Be(renamed);
        restored.GetProperty("deletedAt").ValueKind.Should().Be(JsonValueKind.Null);
        Code(await Envelope(await admin.PostAsync($"{url}/restore", null), HttpStatusCode.NotFound)).Should().Be("site_not_found", "it is not deleted any more");
        await Envelope(await admin.GetAsync(url), HttpStatusCode.OK);

        // P-DRIVE-23: for good, only from the trash, and not while a hold keeps it.
        Code(await Envelope(await admin.PostAsync($"{url}/purge", null), HttpStatusCode.NotFound)).Should().Be("site_not_found", "it is in use");
        await Envelope(await admin.DeleteAsync(url), HttpStatusCode.OK);
        var space = await db.Sites.IgnoreQueryFilters().Where(s => s.Id == Guid.Parse(id)).Select(s => s.SpaceId).SingleAsync();
        var hold = new LegalHold { Name = "Vụ việc", Reason = "Thanh tra", ScopeKind = Domain.Enums.HoldScope.Workspace, ScopeId = space, CreatedAt = DateTime.UtcNow, CreatedBy = adminPerson.Sub };
        db.LegalHolds.Add(hold);
        await db.SaveChangesAsync();
        async Task<JsonElement?> Trashed() => (await Envelope(await admin.GetAsync($"/blueadmin/v1/sites?status=deleted&search={Uri.EscapeDataString(renamed)}"), HttpStatusCode.OK))
            .GetProperty("data").GetProperty("items").EnumerateArray().Where(i => i.GetProperty("id").GetString() == id).Select(i => (JsonElement?)i).SingleOrDefault();
        (await Trashed())!.Value.GetProperty("restoreUntil").ValueKind.Should().Be(JsonValueKind.Null, "a hold keeps it");
        Code(await Envelope(await admin.PostAsync($"{url}/purge", null), HttpStatusCode.Conflict)).Should().Be("site_on_hold");
        hold.ReleasedAt = DateTime.UtcNow;
        await db.SaveChangesAsync();
        Code(await Envelope(await support.PostAsync($"{url}/purge", null), HttpStatusCode.Forbidden)).Should().Be("support_session_read_only");
        var purged = (await Envelope(await admin.PostAsync($"{url}/purge", null), HttpStatusCode.OK)).GetProperty("data");
        purged.GetProperty("id").GetString().Should().Be(id);
        purged.GetProperty("purged").GetBoolean().Should().BeTrue();
        (await Trashed()).Should().BeNull();
        Code(await Envelope(await admin.PostAsync($"{url}/purge", null), HttpStatusCode.NotFound)).Should().Be("site_not_found");
    }

    private static Task<HttpResponseMessage> Patch(HttpClient c, string url, string? ifMatch, object body)
    {
        var req = new HttpRequestMessage(HttpMethod.Patch, url) { Content = JsonContent.Create(body) };
        if (ifMatch is not null) req.Headers.TryAddWithoutValidation("If-Match", ifMatch);
        return c.SendAsync(req);
    }

    [Fact]
    public async Task Adoption_counts_days_of_collaboration_teamwork_and_mobile_use_per_person()
    {
        var admin = Admin(language: "en");
        var described = (await Envelope(await admin.GetAsync("/blueadmin/v1/reports"), HttpStatusCode.OK)).GetProperty("data").GetProperty("items")
            .EnumerateArray().Single(r => r.GetProperty("name").GetString() == "adoption");
        described.GetProperty("kind").GetString().Should().Be("PER_USER");
        described.GetProperty("periods").EnumerateArray().Select(p => p.GetString()).Should().Equal("D7", "D30");
        described.GetProperty("columns").EnumerateArray().Select(c => c.GetProperty("key").GetString())
            .Should().Equal("user", "contentCollaboration", "teamwork", "mobility", "lastActivityDate");
        Code(await Envelope(await admin.GetAsync("/blueadmin/v1/reports/adoption?period=D90"), HttpStatusCode.BadRequest)).Should().Be("period_unsupported");
        var report = (await Envelope(await admin.GetAsync("/blueadmin/v1/reports/adoption?period=D7"), HttpStatusCode.OK)).GetProperty("data");
        foreach (var row in report.GetProperty("rows").EnumerateArray())
            string.CompareOrdinal(row.GetProperty("lastActivityDate").GetString(), report.GetProperty("to").GetString()).Should().BeLessThanOrEqualTo(0);
        foreach (var row in report.GetProperty("rows").EnumerateArray())
            (row.GetProperty("contentCollaboration").GetInt32() + row.GetProperty("teamwork").GetInt32() + row.GetProperty("mobility").GetInt32()).Should().BePositive();

        // Reports end yesterday, so today's activity is counted through the same query over today.
        var phone = FakeBlueId.Person.Member();
        var mobile = factory.BearerClient(phone);
        mobile.DefaultRequestHeaders.UserAgent.ParseAdd("BlueDriveMobile/1.4.0 (Android 14)");
        var me = await (await mobile.GetAsync("/api/v1/auth/me")).ReadJsonAsync();
        var uploaded = await StorageTests.UploadAsync(mobile, me.GetProperty("personalWorkspaceId").GetGuid(), null, "adoption.txt", "x"u8.ToArray());
        (await mobile.PutAsJsonAsync($"/api/v1/files/{uploaded.GetProperty("fileId").GetGuid()}/name", new { name = "adoption-2.txt" })).EnsureSuccessStatusCode();
        var idle = FakeBlueId.Person.Member();
        var idleMe = await (await factory.BearerClient(idle).GetAsync("/api/v1/auth/me")).ReadJsonAsync();

        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<BlueDrive.Application.Abstractions.IAppDbContext>();
        var today = DateTime.UtcNow.Date;
        var rows = await BlueDrive.Api.BlueAdmin.BlueAdminReportsController.AdoptionAsync(db, today, today.AddDays(1), CancellationToken.None);
        var mine = rows.Single(r => r.User == me.GetProperty("id").GetGuid());
        mine.ContentCollaboration.Should().Be(1, "a rename is an edit of a file");
        mine.Teamwork.Should().Be(0);
        mine.Mobility.Should().Be(1);
        mine.LastActivity.Should().Be(today);
        rows.Should().NotContain(r => r.User == idleMe.GetProperty("id").GetGuid(), "only people with a value > 0 get a row");
    }
}
