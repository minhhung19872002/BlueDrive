using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using BlueDrive.Infrastructure.Persistence;
using BlueDrive.IntegrationTests.Infrastructure;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace BlueDrive.IntegrationTests;

/// <summary>
/// Step B6 of the move to BlueID: applications of the tenant (client credentials, <c>idtyp = app</c>) call the BlueSite public API with their
/// app roles Site.Read.All / Site.ReadWrite.All / Lists.ReadWrite.All (contract 1.19, R6). Their reach is a system ACL entry of the
/// application roles on every site (decision of 2026-12-01).
/// </summary>
[Collection(BlueIdApiCollection.Name)]
public class BlueIdApplicationTests(BlueIdApiFactory factory)
{
    private FakeBlueId BlueId => factory.BlueId;

    private HttpClient App(string token)
    {
        var c = factory.CreateClient();
        c.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return c;
    }

    private static async Task<Guid> ListAsync(HttpClient owner, Guid siteId, string title)
    {
        var r = await owner.PostAsJsonAsync($"/api/v1/sites/{siteId}/lists", new { title });
        r.IsSuccessStatusCode.Should().BeTrue(await r.Content.ReadAsStringAsync());
        return (await r.ReadJsonAsync()).GetProperty("id").GetGuid();
    }

    [Fact]
    public async Task An_application_reaches_every_site_through_the_public_API_by_its_app_roles_and_nothing_else()
    {
        var owner = factory.BearerClient(FakeBlueId.Person.Member(licenses: ["drive.standard", "site.standard"]));
        var site = (await SiteTests.CreateSiteAsync(owner, "Ứng dụng đọc " + Guid.NewGuid().ToString()[..6])).GetProperty("id").GetGuid();
        var list = await ListAsync(owner, site, "Yêu cầu");
        (await owner.PostAsJsonAsync($"/api/v1/lists/{list}/items", new { values = new { title = "Một" } })).IsSuccessStatusCode.Should().BeTrue();

        // Site.Read.All: every site, read only — the site was never shared with the application.
        var readerId = Guid.NewGuid();
        var reader = App(BlueId.AppToken(readerId, "bao-cao", ["Site.Read.All"]));
        var sites = await (await reader.GetAsync("/api/v1/public/sites")).ReadJsonAsync();
        sites.EnumerateArray().Select(s => s.GetProperty("id").GetGuid()).Should().Contain(site);
        (await (await reader.GetAsync($"/api/v1/public/lists/{list}/items")).ReadJsonAsync()).GetProperty("items").EnumerateArray().Should().ContainSingle();
        (await reader.PostAsJsonAsync($"/api/v1/public/lists/{list}/items", new { values = new { title = "Hai" } })).StatusCode.Should().Be(HttpStatusCode.Forbidden);

        // Lists.ReadWrite.All: writes list items.
        var writer = App(BlueId.AppToken(Guid.NewGuid(), "dong-bo", ["Lists.ReadWrite.All"]));
        var created = await writer.PostAsJsonAsync($"/api/v1/public/lists/{list}/items", new { values = new { title = "Hai" } });
        created.IsSuccessStatusCode.Should().BeTrue(await created.Content.ReadAsStringAsync());
        (await (await reader.GetAsync($"/api/v1/public/lists/{list}/items")).ReadJsonAsync()).GetProperty("items").EnumerateArray().Should().HaveCount(2);

        // A site created afterwards is reached on the next call.
        var later = (await SiteTests.CreateSiteAsync(owner, "Ứng dụng sau " + Guid.NewGuid().ToString()[..6])).GetProperty("id").GetGuid();
        (await (await reader.GetAsync("/api/v1/public/sites")).ReadJsonAsync()).EnumerateArray().Select(s => s.GetProperty("id").GetGuid()).Should().Contain(later);

        // Only the public API; no app role; another tenant.
        (await reader.GetAsync("/api/v1/sites")).StatusCode.Should().Be(HttpStatusCode.Forbidden, "an application token opens the public API only");
        (await App(BlueId.AppToken(Guid.NewGuid(), "khong-vai-tro", [])).GetAsync("/api/v1/public/sites")).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        // An application of another tenant (served since step B8c) reaches that tenant's sites only.
        var foreign = await App(BlueId.AppToken(Guid.NewGuid(), "tenant-khac", ["Site.Read.All"], Guid.NewGuid().ToString())).GetAsync("/api/v1/public/sites");
        foreign.StatusCode.Should().Be(HttpStatusCode.OK);
        (await foreign.ReadJsonAsync()).EnumerateArray().Select(s => s.GetProperty("id").GetGuid()).Should().NotContain([site, later]);

        // The application is not a person: not listed, not looked up.
        await using var scope = factory.Services.CreateAsyncScope();
        var app = await scope.ServiceProvider.GetRequiredService<AppDbContext>().Users.AsNoTracking().SingleAsync(u => u.Id == readerId);
        app.IsApp.Should().BeTrue();
        var admin = factory.BearerClient(FakeBlueId.Person.Member(roles: ["Drive.Admin"]));
        var lookup = await (await admin.GetAsync("/api/v1/users/lookup?q=bao-cao")).ReadJsonAsync();
        lookup.EnumerateArray().Should().NotContain(u => u.GetProperty("id").GetGuid() == readerId);
    }

    [Fact]
    public async Task BlueSite_personal_tokens_keep_working_when_people_sign_in_through_BlueID()
    {
        var owner = factory.BearerClient(FakeBlueId.Person.Member(licenses: ["drive.standard", "site.standard"]));
        var site = (await SiteTests.CreateSiteAsync(owner, "Thẻ cá nhân " + Guid.NewGuid().ToString()[..6])).GetProperty("id").GetGuid();
        var created = await owner.PostAsJsonAsync("/api/v1/app-tokens", new { name = "Đọc", scopes = new[] { "sites.read" }, siteIds = new[] { site }, days = 1 });
        created.IsSuccessStatusCode.Should().BeTrue(await created.Content.ReadAsStringAsync());
        var token = (await created.ReadJsonAsync()).GetProperty("token").GetString()!;
        var sites = await (await App(token).GetAsync("/api/v1/public/sites")).ReadJsonAsync();
        sites.EnumerateArray().Select(s => s.GetProperty("id").GetGuid()).Should().Equal(site);
        // A person's BlueID token on the public API (the "Bearer" scheme the public API names, step B6 fix).
        (await owner.GetAsync($"/api/v1/public/sites/{site}")).StatusCode.Should().Be(HttpStatusCode.OK);
    }
}
