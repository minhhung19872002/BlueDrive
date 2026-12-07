using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using BlueDrive.Application.Features.M365;
using BlueDrive.Infrastructure.Persistence;
using BlueDrive.IntegrationTests.Infrastructure;
using FluentAssertions;
using MediatR;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace BlueDrive.IntegrationTests;

/// <summary>
/// Moving content from Microsoft 365 (docs/chuyen-tu-microsoft365.md) against the in-memory Graph (<see cref="FakeGraph"/>): connections and their
/// secret, Sites.Selected access, the scan (inventory) with paging and throttling.
/// </summary>
[Collection(BlueIdApiCollection.Name)]
public class M365MigrationTests(BlueIdApiFactory factory)
{
    private FakeGraph Graph => factory.Graph;

    private static async Task<JsonElement> Ok(HttpResponseMessage r)
    {
        var body = await r.Content.ReadAsStringAsync();
        r.IsSuccessStatusCode.Should().BeTrue(body);
        return JsonDocument.Parse(body).RootElement;
    }

    private static async Task<string> Problem(HttpResponseMessage r, HttpStatusCode status)
    {
        var body = await r.Content.ReadAsStringAsync();
        r.StatusCode.Should().Be(status, body);
        return JsonDocument.Parse(body).RootElement.GetProperty("detail").GetString() ?? "";
    }

    private static Task<HttpResponseMessage> Connect(HttpClient admin, FakeGraph.Tenant t, string? secret = null) =>
        admin.PostAsJsonAsync("/api/v1/migrations/m365/connections", new { name = $"M365 {t.Host}", directoryId = t.DirectoryId, clientId = t.ClientId, secret = secret ?? t.Secret });

    [Fact]
    public async Task A_connection_keeps_its_secret_to_itself_and_reports_what_it_can_read()
    {
        var admin = await factory.AdminClientAsync();
        var t = Graph.AddTenant();
        (await Problem(await admin.PostAsJsonAsync("/api/v1/migrations/m365/connections", new { name = "x", directoryId = "contoso", clientId = t.ClientId, secret = "s" }),
            HttpStatusCode.BadRequest)).Should().Contain("Directory (tenant) ID");

        var wrong = await Ok(await Connect(admin, t, "not-the-secret"));
        var id = wrong.GetProperty("id").GetGuid();
        wrong.GetProperty("hasSecret").GetBoolean().Should().BeTrue();
        wrong.ToString().Should().NotContain("not-the-secret", "the secret never goes back to the browser");
        var failed = await Ok(await admin.PostAsync($"/api/v1/migrations/m365/connections/{id}/check", null));
        failed.GetProperty("check").GetProperty("signedIn").GetBoolean().Should().BeFalse();
        failed.GetProperty("check").GetProperty("signInError").GetString().Should().Be("AADSTS7000215: Invalid client secret provided.");

        // The stored secret is protected, not the plain text.
        await using (var scope = factory.Services.CreateAsyncScope())
            (await scope.ServiceProvider.GetRequiredService<AppDbContext>().M365Connections.AsNoTracking().SingleAsync(c => c.Id == id)).ProtectedSecret
                .Should().NotContain("not-the-secret");

        var fixedUp = await Ok(await admin.PutAsJsonAsync($"/api/v1/migrations/m365/connections/{id}",
            new { name = "Contoso", directoryId = t.DirectoryId, clientId = t.ClientId, secret = t.Secret }));
        fixedUp.GetProperty("check").ValueKind.Should().Be(JsonValueKind.Null, "a new secret needs a new check");
        var check = (await Ok(await admin.PostAsync($"/api/v1/migrations/m365/connections/{id}/check", null))).GetProperty("check");
        check.GetProperty("signedIn").GetBoolean().Should().BeTrue();
        check.GetProperty("canReadUsers").GetBoolean().Should().BeTrue();
        check.GetProperty("canListSites").GetBoolean().Should().BeFalse("Sites.Selected only");
        Graph.UserAgents.Should().Contain(ua => ua.StartsWith("ISV|BlueStar|BlueDrive/"));

        // Updating without a secret keeps it; removing it leaves the connection.
        (await Ok(await admin.PutAsJsonAsync($"/api/v1/migrations/m365/connections/{id}", new { name = "Contoso 2", directoryId = t.DirectoryId, clientId = t.ClientId })))
            .GetProperty("hasSecret").GetBoolean().Should().BeTrue();
        (await Ok(await admin.DeleteAsync($"/api/v1/migrations/m365/connections/{id}/secret"))).GetProperty("hasSecret").GetBoolean().Should().BeFalse();
        (await Problem(await admin.PostAsync($"/api/v1/migrations/m365/connections/{id}/check", null), HttpStatusCode.BadRequest)).Should().Contain("client secret");
        (await admin.DeleteAsync($"/api/v1/migrations/m365/connections/{id}")).StatusCode.Should().Be(HttpStatusCode.NoContent);

        // BlueSite administrators only.
        var member = factory.BearerClient(FakeBlueId.Person.Member(["drive.standard", "site.standard"]));
        (await member.GetAsync("/api/v1/migrations/m365/connections")).StatusCode.Should().Be(HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task The_scan_counts_libraries_lists_pages_and_people_through_paging_and_throttling()
    {
        var admin = await factory.AdminClientAsync();
        var t = Graph.AddTenant();
        var site = t.AddSite("/sites/hr", "Nhân sự");
        t.AddSite("/sites/secret", "Không được cấp", granted: false);
        var docs = site.Drives[0];
        var policies = docs.Folder("Quy định");
        for (var i = 0; i < 7; i++) docs.File($"qd-{i}.docx", new byte[100 + i], policies);
        docs.File("ghi-chu.txt", new byte[50]);
        docs.Delete(docs.File("da-xoa.txt", new byte[10]));
        var archive = site.AddDrive("Lưu trữ");
        archive.File("2020.zip", new byte[1000]);
        var tasks = site.AddList("Công việc");
        for (var i = 0; i < 5; i++) tasks.AddItem(new System.Text.Json.Nodes.JsonObject { ["Title"] = $"Việc {i}" });
        site.AddList("Ẩn", hidden: true);
        site.AddList("Hệ thống", system: true);
        site.AddPage("Trang chủ");
        site.AddPage("Giới thiệu");
        site.AddPage("Tin mới", news: true);

        // One person of this BlueDrive tenant (matched by sign-in name), one who is not here.
        var (_, knownId, knownUpn) = await factory.CreateUserClientAsync("chi_xem");
        var known = t.AddUser(knownUpn);
        known.Drive.File("cv.pdf", new byte[300]);
        t.AddUser("nobody@contoso.test");

        var connection = (await Ok(await Connect(admin, t))).GetProperty("id").GetGuid();
        (await Problem(await admin.PostAsJsonAsync("/api/v1/migrations/m365", new { connectionId = connection, name = "Lượt 1", siteUrls = new[] { $"https://{t.Host}/sites/secret" } }),
            HttpStatusCode.BadRequest)).Should().Contain("chưa được cấp quyền");
        (await Problem(await admin.PostAsJsonAsync("/api/v1/migrations/m365", new { connectionId = connection, name = "Lượt 1", siteUrls = new[] { "https://example.com/sites/hr" } }),
            HttpStatusCode.BadRequest)).Should().Contain("SharePoint Online");
        // A page address is enough: the site is found from it.
        var created = await Ok(await admin.PostAsJsonAsync("/api/v1/migrations/m365", new
        {
            connectionId = connection, name = "Lượt 1", siteUrls = new[] { $"https://{t.Host}/sites/hr/SitePages/Home.aspx" }, oneDrives = new[] { knownUpn, "nobody@contoso.test" },
        }));
        var id = created.GetProperty("id").GetGuid();
        created.GetProperty("scope").GetProperty("sites")[0].GetProperty("name").GetString().Should().Be("Nhân sự");

        (await Ok(await admin.PostAsync($"/api/v1/migrations/m365/{id}/scan", null))).GetProperty("status").GetString().Should().Be("scanning");
        (await admin.PostAsync($"/api/v1/migrations/m365/{id}/scan", null)).StatusCode.Should().Be(HttpStatusCode.Conflict);
        Graph.Throttle(1, retryAfterSeconds: 1);
        Graph.Throttle(1, retryAfterSeconds: null, status: 503);
        await using (var scope = factory.Services.CreateAsyncScope())
            await scope.ServiceProvider.GetRequiredService<ISender>().Send(new RunM365ScanCommand(id));

        var m = await Ok(await admin.GetAsync($"/api/v1/migrations/m365/{id}"));
        m.GetProperty("status").GetString().Should().Be("scanned", m.GetProperty("error").ToString());
        var inv = m.GetProperty("inventory");
        inv.GetProperty("throttled").GetInt32().Should().Be(2);
        var s = inv.GetProperty("sites")[0];
        s.GetProperty("errors").GetArrayLength().Should().Be(0);
        var drives = s.GetProperty("drives").EnumerateArray().ToDictionary(d => d.GetProperty("name").GetString()!);
        drives["Documents"].GetProperty("files").GetInt32().Should().Be(8, "the deleted file is not counted");
        drives["Documents"].GetProperty("folders").GetInt32().Should().Be(1);
        drives["Documents"].GetProperty("bytes").GetInt64().Should().Be(Enumerable.Range(0, 7).Sum(i => 100 + i) + 50);
        drives["Lưu trữ"].GetProperty("files").GetInt32().Should().Be(1);
        s.GetProperty("lists").EnumerateArray().Select(l => (l.GetProperty("name").GetString(), l.GetProperty("items").GetInt32())).Should().Equal(("Công việc", 5));
        s.GetProperty("pages").GetInt32().Should().Be(2);
        s.GetProperty("news").GetInt32().Should().Be(1);

        var oneDrives = inv.GetProperty("oneDrives").EnumerateArray().ToDictionary(o => o.GetProperty("upn").GetString()!);
        oneDrives[knownUpn.ToLowerInvariant()].GetProperty("targetUserId").GetGuid().Should().Be(knownId);
        oneDrives[knownUpn.ToLowerInvariant()].GetProperty("files").GetInt32().Should().Be(1);
        oneDrives["nobody@contoso.test"].GetProperty("targetUserId").ValueKind.Should().Be(JsonValueKind.Null);
        var people = inv.GetProperty("people");
        people.GetProperty("total").GetInt32().Should().Be(2);
        people.GetProperty("matched").GetInt32().Should().Be(1);
        people.GetProperty("unmatched").EnumerateArray().Select(u => u.GetString()).Should().Equal("nobody@contoso.test");
    }

    [Fact]
    public async Task Without_people_or_OneDrive_rights_the_scan_says_so_instead_of_failing()
    {
        var admin = await factory.AdminClientAsync();
        var t = Graph.AddTenant();
        t.UserReadAll = false;
        t.FilesReadAll = false;
        t.AddSite("/sites/a", "A");
        t.AddUser("someone@contoso.test");
        var connection = (await Ok(await Connect(admin, t))).GetProperty("id").GetGuid();
        var id = (await Ok(await admin.PostAsJsonAsync("/api/v1/migrations/m365", new
        {
            connectionId = connection, name = "Lượt 2", siteUrls = new[] { $"https://{t.Host}/sites/a" }, oneDrives = new[] { "someone@contoso.test" },
        }))).GetProperty("id").GetGuid();
        await admin.PostAsync($"/api/v1/migrations/m365/{id}/scan", null);
        await using (var scope = factory.Services.CreateAsyncScope())
            await scope.ServiceProvider.GetRequiredService<ISender>().Send(new RunM365ScanCommand(id));
        var inv = (await Ok(await admin.GetAsync($"/api/v1/migrations/m365/{id}"))).GetProperty("inventory");
        inv.GetProperty("people").GetProperty("error").GetString().Should().Contain("User.Read.All");
        inv.GetProperty("oneDrives")[0].GetProperty("error").GetString().Should().Contain("Files.Read.All");
    }
}
