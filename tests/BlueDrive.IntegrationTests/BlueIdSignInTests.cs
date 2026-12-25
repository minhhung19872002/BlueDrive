using System.Text.Json;
using System.Net;
using System.Net.Http.Json;
using BlueDrive.Infrastructure.Persistence;
using BlueDrive.IntegrationTests.Infrastructure;
using FluentAssertions;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace BlueDrive.IntegrationTests;

/// <summary>
/// Step B1 of the move to BlueID (docs/chuyen-sang-blueid.md): the API trusts BlueID access tokens and the web BFF cookie, serves one
/// tenant, keeps a local copy of each person, maps BlueID app roles and licences, and no longer offers its own sign-in.
/// </summary>
[Collection(BlueIdApiCollection.Name)]
public class BlueIdSignInTests(BlueIdApiFactory factory)
{
    private FakeBlueId BlueId => factory.BlueId;

    [Fact]
    public async Task A_BlueID_access_token_signs_in_and_creates_the_local_person_with_a_personal_drive()
    {
        var who = FakeBlueId.Person.Member();
        var me = await factory.BearerClient(who).GetAsync("/api/v1/auth/me");
        me.StatusCode.Should().Be(HttpStatusCode.OK, await me.Content.ReadAsStringAsync());
        (await me.ReadJsonAsync()).GetProperty("id").GetGuid().Should().Be(who.Sub, "the local person is keyed by the BlueID sub");

        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var user = await db.Users.Include(u => u.UserRoles).ThenInclude(r => r.Role).SingleAsync(u => u.Id == who.Sub);
        user.Username.Should().Be(who.Upn);
        user.FullName.Should().Be(who.Name);
        user.Licenses.Should().Equal("drive.standard");
        user.UserRoles.Select(r => r.Role!.Code).Should().Equal("bien_tap");
        (await db.Workspaces.AnyAsync(w => w.OwnerId == who.Sub && w.Type == BlueDrive.Domain.Enums.WorkspaceType.Personal)).Should().BeTrue();
    }

    [Fact]
    public async Task Drive_Admin_maps_to_the_administrator_role_and_losing_it_takes_the_role_away()
    {
        var plain = FakeBlueId.Person.Member();
        (await factory.BearerClient(plain).GetAsync("/api/v1/users")).StatusCode.Should().Be(HttpStatusCode.Forbidden);

        var admin = FakeBlueId.Person.Member(roles: ["Drive.Admin"]);
        (await factory.BearerClient(admin).GetAsync("/api/v1/users")).StatusCode.Should().Be(HttpStatusCode.OK);
        var demoted = admin with { Roles = [] };
        (await factory.BearerClient(demoted).GetAsync("/api/v1/users")).StatusCode.Should().Be(HttpStatusCode.Forbidden, "the role follows the token");
    }

    [Fact]
    public async Task Tokens_of_another_audience_or_without_a_licence_are_refused()
    {
        // Until step B8c a token of another tenant was refused here too (one served tenant); every licensed tenant is served since
        // (BlueIdTenantTests.Every_licensed_tenant_is_served_and_sees_only_its_own_data).
        var who = FakeBlueId.Person.Member();
        (await factory.BearerClient(who, BlueId.AccessToken(who, audience: "https://api.mail.blue.test")).GetAsync("/api/v1/auth/me"))
            .StatusCode.Should().Be(HttpStatusCode.Unauthorized, "aud must be BlueDrive (contract 5.2)");

        var unlicensed = FakeBlueId.Person.Member(licenses: []);
        var refused = await factory.BearerClient(unlicensed).GetAsync("/api/v1/auth/me");
        refused.StatusCode.Should().Be(HttpStatusCode.Forbidden);
        JsonDocument.Parse(await refused.Content.ReadAsStringAsync()).RootElement.GetProperty("code").GetString().Should().Be("not_licensed");

        using var anonymous = factory.CreateClient();
        (await anonymous.GetAsync("/api/v1/auth/me")).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task Signing_in_on_the_web_without_a_licence_ends_on_a_page_that_says_so()
    {
        using var browser = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false, BaseAddress = new Uri("https://localhost") });
        var authorize = (await browser.GetAsync("/api/v1/auth/signin?returnUrl=%2Fshared%3Fa%3D1")).Headers.Location!;
        var query = System.Web.HttpUtility.ParseQueryString(authorize.Query);
        query["prompt"].Should().BeNull();
        var callback = await browser.PostAsync(new Uri(query["redirect_uri"]!).AbsolutePath, new FormUrlEncodedContent(new Dictionary<string, string>
            { ["code"] = BlueId.Authorize(authorize, FakeBlueId.Person.Member(licenses: [])), ["state"] = query["state"]! }));
        callback.StatusCode.Should().Be(HttpStatusCode.Redirect, await callback.Content.ReadAsStringAsync());
        callback.Headers.Location!.OriginalString.Should().Be("/login?error=not_licensed&returnUrl=%2Fshared%3Fa%3D1");
        (await browser.GetAsync("/api/v1/auth/me")).StatusCode.Should().Be(HttpStatusCode.Unauthorized);

        // "Use another account": chosen at BlueID within the same sign-in, so that the person comes back here (it used to sign out and
        // leave them at BlueID's portal).
        authorize = (await browser.GetAsync("/api/v1/auth/signin?returnUrl=%2Fshared%3Fa%3D1&otherAccount=true")).Headers.Location!;
        query = System.Web.HttpUtility.ParseQueryString(authorize.Query);
        query["prompt"].Should().Be("select_account");
        callback = await browser.PostAsync(new Uri(query["redirect_uri"]!).AbsolutePath, new FormUrlEncodedContent(new Dictionary<string, string>
            { ["code"] = BlueId.Authorize(authorize, FakeBlueId.Person.Member()), ["state"] = query["state"]! }));
        callback.Headers.Location!.OriginalString.Should().Be("/shared?a=1");
        (await browser.GetAsync("/api/v1/auth/me")).StatusCode.Should().Be(HttpStatusCode.OK);
    }

    [Fact]
    public async Task BlueSite_follows_the_site_standard_licence()
    {
        var driveOnly = FakeBlueId.Person.Member();
        var closed = await factory.BearerClient(driveOnly).GetAsync("/api/v1/sites");
        closed.IsSuccessStatusCode.Should().BeFalse("no site.standard licence");
        JsonDocument.Parse(await closed.Content.ReadAsStringAsync()).RootElement.GetProperty("code").GetString().Should().Be("product_not_licensed");

        var withSites = FakeBlueId.Person.Member(licenses: ["drive.standard", "site.standard"]);
        var ok = await factory.BearerClient(withSites).GetAsync("/api/v1/sites");
        ok.StatusCode.Should().Be(HttpStatusCode.OK, await ok.Content.ReadAsStringAsync());

        // The licence removed at BlueID (next token without it): BlueSite closes again.
        (await factory.BearerClient(withSites with { Licenses = ["drive.standard"] }).GetAsync("/api/v1/sites")).IsSuccessStatusCode.Should().BeFalse();
    }

    [Fact]
    public async Task The_built_in_sign_in_is_gone()
    {
        using var c = factory.CreateClient();
        (await c.PostAsJsonAsync("/api/v1/auth/login", new { username = "admin", password = "Admin@12345" })).StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await c.PostAsJsonAsync("/api/v1/auth/forgot-password", new { email = "a@b.c" })).StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await c.PostAsJsonAsync("/api/v1/auth/guest/code", new { email = "a@b.c" })).StatusCode.Should().Be(HttpStatusCode.NotFound);
        var who = FakeBlueId.Person.Member();
        (await factory.BearerClient(who).GetAsync("/api/v1/sessions/mine")).StatusCode.Should().Be(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task The_web_signs_in_through_the_BFF_holds_only_a_cookie_and_must_send_the_CSRF_header()
    {
        using var browser = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false, BaseAddress = new Uri("https://localhost"), HandleCookies = true });
        var who = FakeBlueId.Person.Member();

        // 1. Sign in: the BFF sends the browser to BlueID with code + PKCE, resource and the cp1 capability.
        var challenge = await browser.GetAsync("/api/v1/auth/signin?returnUrl=%2Fdrive");
        challenge.StatusCode.Should().Be(HttpStatusCode.Redirect);
        var authorize = challenge.Headers.Location!;
        authorize.GetLeftPart(UriPartial.Path).Should().Be(FakeBlueId.Issuer + "connect/authorize");
        var query = System.Web.HttpUtility.ParseQueryString(authorize.Query);
        query["client_id"].Should().Be(FakeBlueId.ClientId);
        query["claims"].Should().Contain("cp1");

        // 2. BlueID sends the code back (form_post); the BFF redeems it with private_key_jwt and keeps the tokens on the server.
        var code = BlueId.Authorize(authorize, who);
        var callback = await browser.PostAsync(new Uri(query["redirect_uri"]!).AbsolutePath,
            new FormUrlEncodedContent(new Dictionary<string, string> { ["code"] = code, ["state"] = query["state"]! }));
        callback.StatusCode.Should().Be(HttpStatusCode.Redirect, await callback.Content.ReadAsStringAsync());
        callback.Headers.Location!.OriginalString.Should().Be("/drive");
        var cookies = callback.Headers.GetValues("Set-Cookie").ToList();
        cookies.Should().Contain(c => c.StartsWith("__Host-bd_session", StringComparison.Ordinal) && c.Contains("httponly", StringComparison.OrdinalIgnoreCase) && c.Contains("secure", StringComparison.OrdinalIgnoreCase));
        // No token reaches the browser: nothing shaped like a JWT (header.payload.signature) in any cookie; the session cookie is an
        // encrypted ticket (which can contain "eyJ" by chance, so the whole shape is checked).
        cookies.Should().NotContain(c => System.Text.RegularExpressions.Regex.IsMatch(c, @"eyJ[\w-]+\.eyJ[\w-]+\.[\w-]+"), "no token reaches the browser");

        // 3. The cookie is the session: reads work, writes need the CSRF header.
        var me = await browser.GetAsync("/api/v1/auth/me");
        me.StatusCode.Should().Be(HttpStatusCode.OK);
        (await me.ReadJsonAsync()).GetProperty("id").GetGuid().Should().Be(who.Sub);
        (await browser.PostAsJsonAsync("/api/v1/workspaces", new { name = "Không có dấu CSRF", type = "group" })).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        using var write = new HttpRequestMessage(HttpMethod.Post, "/api/v1/workspaces") { Content = JsonContent.Create(new { name = "Có dấu CSRF", type = "group" }) };
        write.Headers.Add("X-BlueDrive-Csrf", "1");
        (await browser.SendAsync(write)).StatusCode.Should().NotBe(HttpStatusCode.Forbidden);

        // 4. Sign out ends the local session and goes to BlueID's end-session endpoint.
        var signOut = await browser.GetAsync("/api/v1/auth/signout");
        signOut.Headers.Location!.GetLeftPart(UriPartial.Path).Should().Be(FakeBlueId.Issuer + "connect/logout");
        (await browser.GetAsync("/api/v1/auth/me")).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    /// <summary>
    /// BlueID contract 9: another product's exchanged token (<c>act.client_id</c>) is limited to the scopes BlueID's exchange rule granted —
    /// drive.write to change, drive.read to read — and what it does is audited with the acting product.
    /// </summary>
    [Fact]
    public async Task Another_products_exchanged_token_is_held_to_its_scopes_and_audited()
    {
        var who = FakeBlueId.Person.Member();
        (await factory.BearerClient(who).GetAsync("/api/v1/auth/me")).EnsureSuccessStatusCode();
        var reader = factory.BearerClient(who, BlueId.AccessToken(who, scope: "drive.read", act: new Dictionary<string, object> { ["sub"] = Guid.NewGuid().ToString(), ["client_id"] = "bluemail" }));
        (await reader.GetAsync("/api/v1/auth/me")).StatusCode.Should().Be(HttpStatusCode.OK);
        var refused = await reader.PostAsync("/api/v1/me/special-folders/email-attachments", null);
        refused.StatusCode.Should().Be(HttpStatusCode.Forbidden);
        JsonDocument.Parse(await refused.Content.ReadAsStringAsync()).RootElement.GetProperty("code").GetString().Should().Be("insufficient_scope");
        var nothing = factory.BearerClient(who, BlueId.AccessToken(who, scope: "mail.read", act: new Dictionary<string, object> { ["sub"] = Guid.NewGuid().ToString(), ["client_id"] = "bluemail" }));
        (await nothing.GetAsync("/api/v1/auth/me")).StatusCode.Should().Be(HttpStatusCode.Forbidden);

        var writer = factory.BearerClient(who, BlueId.AccessToken(who, scope: "drive.write", act: new Dictionary<string, object> { ["sub"] = Guid.NewGuid().ToString(), ["client_id"] = "bluemail" }));
        var folder = await (await writer.PostAsync("/api/v1/me/special-folders/email-attachments", null)).ReadJsonAsync();
        var saved = await (await writer.PutAsync($"/api/v1/folders/{folder.GetProperty("id").GetGuid()}/content?name=dinh-kem.txt",
            new ByteArrayContent("noi dung"u8.ToArray()))).ReadJsonAsync();
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var fileId = saved.GetProperty("fileId").GetGuid();
        (await db.AuditLogs.AsNoTracking().Where(a => a.ResourceId == fileId && a.Action == BlueDrive.Domain.Enums.AuditAction.Upload).Select(a => a.Detail).SingleAsync())
            .Should().MatchRegex(@"""actingClient"":\s*""bluemail""");

        // A support session of the platform operator acts as the person: not limited to scopes.
        var support = factory.BearerClient(who, BlueId.AccessToken(who, scope: "drive.read", act: new Dictionary<string, object> { ["sub"] = Guid.NewGuid().ToString(), ["bid_support"] = true }));
        (await support.PostAsync("/api/v1/me/special-folders/email-attachments", null)).StatusCode.Should().Be(HttpStatusCode.OK);
    }
}
