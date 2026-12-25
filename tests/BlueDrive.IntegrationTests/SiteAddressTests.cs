using System.Net;
using System.Text.RegularExpressions;
using BlueDrive.Api.Infrastructure;
using BlueDrive.Application.Abstractions;
using BlueDrive.IntegrationTests.Infrastructure;
using FluentAssertions;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;

namespace BlueDrive.IntegrationTests;

/// <summary>
/// BlueSite at addresses of its own: {organisation}.bluesite.test beside BlueDrive's (localhost here). The host names the organisation; only
/// its own people get in, with a session of that host alone.
/// </summary>
[Collection(BlueIdApiCollection.Name)]
public class SiteAddressTests(BlueIdApiFactory factory)
{
    private const string A = "https://acme-a.bluesite.test", B = "https://beta-b.bluesite.test", Root = "https://bluesite.test";
    private static readonly string[] Licences = ["drive.standard", "site.standard"];

    private async Task NamesAsync()
    {
        var addresses = factory.Services.GetRequiredService<ISiteAddresses>();
        (await addresses.FollowAsync(Guid.Parse(FakeBlueId.TenantA), "acme-a", [], default)).Should().BeTrue();
        (await addresses.FollowAsync(Guid.Parse(FakeBlueId.TenantB), "beta-b", [], default)).Should().BeTrue();
    }

    /// <summary>A browser: cookies by host, redirects followed by the test.</summary>
    private HttpClient Browser() => factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false, BaseAddress = new Uri(A) });

    /// <summary>From BlueID's authorization request to where the browser is sent after BlueID's form post.</summary>
    private async Task<string> AtBlueIdAsync(HttpClient browser, Uri authorize, FakeBlueId.Person who)
    {
        var query = System.Web.HttpUtility.ParseQueryString(authorize.Query);
        query["redirect_uri"].Should().Be(Root + "/signin-oidc", "BlueID knows one address for every organisation's BlueSite");
        var callback = await browser.PostAsync(query["redirect_uri"]!, new FormUrlEncodedContent(new Dictionary<string, string>
            { ["code"] = factory.BlueId.Authorize(authorize, who), ["state"] = query["state"]! }));
        var html = await callback.Content.ReadAsStringAsync();
        callback.StatusCode.Should().Be(HttpStatusCode.OK, "a redirect to another host after a form post is stopped by the posting page's form-action: " + html);
        callback.Headers.TryGetValues("Set-Cookie", out var cookies);
        (cookies ?? []).Should().NotContain(c => c.StartsWith("__Host-bd_session="), "the common address never holds a session");
        return WebUtility.HtmlDecode(Regex.Match(html, "content=\"0;url=([^\"]+)\"").Groups[1].Value);
    }

    private async Task<string> SignInAsync(HttpClient browser, string site, FakeBlueId.Person who, string returnUrl = "/")
    {
        var start = (await browser.GetAsync($"{site}/api/v1/auth/signin?returnUrl={Uri.EscapeDataString(returnUrl)}")).Headers.Location!;
        start.GetLeftPart(UriPartial.Authority).Should().Be(Root);
        return await AtBlueIdAsync(browser, (await browser.GetAsync(start)).Headers.Location!, who);
    }

    [Fact]
    public async Task Signing_in_at_an_organisations_address_starts_a_session_there_and_only_there()
    {
        await NamesAsync();
        using var browser = Browser();
        var who = FakeBlueId.Person.Member(Licences);
        var next = await SignInAsync(browser, A, who, "/sites/news?x=1");
        next.Should().StartWith(A + "/api/v1/auth/site-session?code=");
        var done = await browser.GetAsync(next);
        done.Headers.Location!.OriginalString.Should().Be("/sites/news?x=1");
        done.Headers.GetValues("Set-Cookie").Single(c => c.StartsWith("__Host-bd_session=")).Should().NotContainEquivalentOf("domain=");

        (await (await browser.GetAsync(A + "/api/v1/auth/me")).ReadJsonAsync()).GetProperty("id").GetGuid().Should().Be(who.Sub);
        (await (await browser.GetAsync(A + "/api/v1/me/entitlements")).ReadJsonAsync()).GetProperty("sitesUrl").GetString().Should().Be(A);
        (await browser.GetAsync("https://localhost/api/v1/auth/me")).StatusCode.Should().Be(HttpStatusCode.Unauthorized, "the cookie is of one host");
        (await browser.GetAsync(next)).Headers.Location!.OriginalString.Should().StartWith("/login?error=signin_failed", "a code works once");

        // Sign-out passes through BlueID by way of the common address and comes back.
        var signOut = System.Web.HttpUtility.ParseQueryString((await browser.GetAsync(A + "/api/v1/auth/signout")).Headers.Location!.Query);
        signOut["post_logout_redirect_uri"].Should().Be(Root + "/signout-callback-oidc");
        signOut["id_token_hint"].Should().NotBeNullOrEmpty();
        (await browser.GetAsync($"{Root}/signout-callback-oidc?state={Uri.EscapeDataString(signOut["state"]!)}")).Headers.Location!.OriginalString.Should().Be(A + "/");
        (await browser.GetAsync(A + "/api/v1/auth/me")).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task Another_organisations_person_does_not_get_in()
    {
        await NamesAsync();
        var stranger = FakeBlueId.Person.Member(Licences, tenant: FakeBlueId.TenantB);
        using var browser = Browser();
        (await SignInAsync(browser, A, stranger, "/sites/news")).Should().Be(A + "/login?error=wrong_tenant&returnUrl=%2Fsites%2Fnews");
        (await browser.GetAsync(A + "/api/v1/auth/me")).StatusCode.Should().Be(HttpStatusCode.Unauthorized);

        // The same with a token: any call, at the other organisation's address.
        using var api = factory.BearerClient(stranger);
        foreach (var path in new[] { "/api/v1/auth/me", "/api/v1/sites", "/api/v1/me/entitlements", "/hubs/notifications/negotiate?negotiateVersion=1" })
        {
            var refused = path.StartsWith("/hubs") ? await api.PostAsync(A + path, null) : await api.GetAsync(A + path);
            refused.StatusCode.Should().Be(HttpStatusCode.Forbidden, path);
            System.Text.Json.JsonDocument.Parse(await refused.Content.ReadAsStringAsync()).RootElement.GetProperty("code").GetString().Should().Be("wrong_tenant", path);
        }
        (await api.GetAsync(B + "/api/v1/auth/me")).StatusCode.Should().Be(HttpStatusCode.OK, "at their own organisation's address they do");
        (await api.GetAsync("https://localhost/api/v1/auth/me")).StatusCode.Should().Be(HttpStatusCode.OK);
    }

    [Fact]
    public async Task A_sign_in_somebody_else_started_signs_nobody_in()
    {
        await NamesAsync();
        using var attacker = Browser();
        var code = await SignInAsync(attacker, A, FakeBlueId.Person.Member(Licences));
        using var victim = Browser();
        // The attacker's finished sign-in, opened in the victim's browser: with no cookie, and with the victim's own.
        (await victim.GetAsync(code)).Headers.Location!.OriginalString.Should().StartWith("/login?error=signin_failed");
        await victim.GetAsync(A + "/api/v1/auth/signin");
        (await victim.GetAsync(code)).Headers.Location!.OriginalString.Should().StartWith("/login?error=signin_failed");
        (await victim.GetAsync(A + "/api/v1/auth/me")).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        // Nor at another organisation's address, in the right browser.
        (await attacker.GetAsync(code.Replace(A, B))).Headers.Location!.OriginalString.Should().StartWith("/login?error=signin_failed");
        (await attacker.GetAsync(code)).Headers.Location!.OriginalString.Should().Be("/", "and none of that used the code up");
    }

    [Fact]
    public async Task The_common_address_leads_everyone_to_their_own_organisation()
    {
        await NamesAsync();
        using var browser = Browser();
        var authorize = (await browser.GetAsync(Root + "/api/v1/auth/signin?returnUrl=%2Fsites%2Fnews")).Headers.Location!;
        (await AtBlueIdAsync(browser, authorize, FakeBlueId.Person.Member(Licences, tenant: FakeBlueId.TenantB))).Should().Be(B + "/sites/news");
        (await browser.GetAsync(Root + "/api/v1/auth/me")).StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await browser.GetAsync(Root + "/api/v1/sites")).StatusCode.Should().Be(HttpStatusCode.NotFound);

        // Without a licence: said at the address the person came from.
        var next = await SignInAsync(browser, A, FakeBlueId.Person.Member(licenses: []), "/sites/x");
        next.Should().Be(A + "/login?error=not_licensed&returnUrl=%2Fsites%2Fx");
    }

    [Fact]
    public async Task Unknown_and_reserved_names_are_not_found_and_tell_nothing()
    {
        await NamesAsync();
        using var browser = Browser();
        var bodies = new List<string>();
        foreach (var host in new[] { "nobody", "admin", "xn--abc-def", "a.acme-a" })
        {
            var at = $"https://{host}.bluesite.test";
            (await browser.GetAsync(at + "/api/v1/auth/signin")).StatusCode.Should().Be(HttpStatusCode.NotFound, host);
            (await browser.GetAsync(at + "/api/v1/auth/branding")).StatusCode.Should().Be(HttpStatusCode.NotFound, host);
            bodies.Add(await (await browser.GetAsync(at + "/api/v1/auth/mode")).Content.ReadAsStringAsync());
            (await browser.GetAsync($"https://localhost/internal/site-domain?domain={host}.bluesite.test")).StatusCode.Should().Be(HttpStatusCode.NotFound, host);
        }
        bodies.Distinct().Should().ContainSingle().Which.Should().Contain("\"host\":\"unknown\"");
        (await browser.GetAsync($"{Root}/api/v1/auth/site-signin?site=nobody.bluesite.test&nonce={new string('a', 64)}")).StatusCode.Should().Be(HttpStatusCode.NotFound);
        foreach (var known in new[] { "bluesite.test", "acme-a.bluesite.test" })
            (await browser.GetAsync("https://localhost/internal/site-domain?domain=" + known)).StatusCode.Should().Be(HttpStatusCode.OK, known);
        foreach (var foreign in new[] { "localhost", "evil.test", "bluesite.test.evil.test", "" })
            (await browser.GetAsync("https://localhost/internal/site-domain?domain=" + foreign)).StatusCode.Should().Be(HttpStatusCode.NotFound, foreign);
        // Calls of other servers belong to BlueDrive's address.
        foreach (var path in new[] { "/blueid/events", "/blueadmin/v1/health", "/internal/site-domain?domain=bluesite.test", "/signin-oidc" })
            (await browser.GetAsync(A + path)).StatusCode.Should().Be(HttpStatusCode.NotFound, path);
    }

    [Fact]
    public async Task A_changed_name_leads_to_the_new_one_and_goes_to_nobody_else()
    {
        await NamesAsync();
        var addresses = factory.Services.GetRequiredService<ISiteAddresses>();
        var (a, b) = (Guid.Parse(FakeBlueId.TenantA), Guid.Parse(FakeBlueId.TenantB));
        (await addresses.FollowAsync(a, "acme-new", [], default)).Should().BeTrue();
        try
        {
            using var browser = Browser();
            var mode = await (await browser.GetAsync(A + "/api/v1/auth/mode")).ReadJsonAsync();
            mode.GetProperty("host").GetString().Should().Be("moved");
            mode.GetProperty("siteUrl").GetString().Should().Be("https://acme-new.bluesite.test");
            (await addresses.FollowAsync(b, "acme-a", [], default)).Should().BeFalse();
            (await addresses.UrlAsync(b, default)).Should().Be(B, "a refused change leaves the organisation its name");
        }
        finally
        {
            await addresses.FollowAsync(a, "acme-a", [], default);
        }
        (await addresses.ResolveAsync("ACME-A.BlueSite.test.", default)).Kind.Should().Be(SiteHostKind.Site, "host names have no case, and may end with a dot");
    }

    [Fact]
    public async Task BlueAdmin_links_to_the_callers_organisation()
    {
        await NamesAsync();
        async Task<Dictionary<string, string?>> LinksAsync(string tenant)
        {
            using var client = factory.CreateClient();
            client.DefaultRequestHeaders.Authorization = new("Bearer", factory.BlueId.AccessToken(
                FakeBlueId.Person.Member(roles: ["Drive.Admin", "Site.Admin"], tenant: tenant), scope: "openid drive.admin"));
            var body = await (await client.GetAsync("/blueadmin/v1/links")).ReadJsonAsync();
            return body.GetProperty("data").GetProperty("items").EnumerateArray()
                .ToDictionary(i => i.GetProperty("key").GetString()!, i => i.TryGetProperty("url", out var url) ? url.GetString() : null);
        }
        var links = await LinksAsync(FakeBlueId.TenantA);
        links["site_admin"].Should().Be(A + "/sites/admin/sites");
        links["admin_center"].Should().NotContain("bluesite").And.EndWith("/admin/dashboard");
        (await LinksAsync(FakeBlueId.TenantB))["site_admin"].Should().Be(B + "/sites/admin/sites");
    }

    [Fact]
    public async Task Names_come_from_BlueID()
    {
        await NamesAsync();
        var addresses = factory.Services.GetRequiredService<ISiteAddresses>();
        var b = Guid.Parse(FakeBlueId.TenantB);
        async Task SlugAsync(string slug, string previous)
        {
            var set = factory.BlueId.SecurityEvent("tenant.slug_changed", "tenant", FakeBlueId.TenantB, BlueIdEventTests.NextTenantSeq(),
                new() { ["slug"] = slug, ["previousSlug"] = previous }, tenant: FakeBlueId.TenantB);
            using var client = factory.CreateClient();
            (await client.PostAsync("/blueid/events", new StringContent(set, new System.Net.Http.Headers.MediaTypeHeaderValue("application/secevent+jwt")))).StatusCode
                .Should().Be(HttpStatusCode.Accepted);
        }
        await SlugAsync("beta-two", "beta-b");
        (await addresses.UrlAsync(b, default)).Should().Be("https://beta-two.bluesite.test");
        (await addresses.ResolveAsync("beta-b.bluesite.test", default)).Kind.Should().Be(SiteHostKind.Moved);
        // A name from before BlueID's address rule: no address; then the organisation takes its old name back.
        await SlugAsync("x", "beta-two");
        (await addresses.UrlAsync(b, default)).Should().BeNull();
        await SlugAsync("beta-b", "x");
        (await addresses.UrlAsync(b, default)).Should().Be(B);
        (await addresses.ResolveAsync("beta-two.bluesite.test", default)).Url.Should().Be(B);

        // A missed event: the next round of the directory reads the names, former ones too.
        factory.BlueId.TenantStates[FakeBlueId.TenantB] = "ACTIVE";
        factory.BlueId.TenantSlugs[FakeBlueId.TenantB] = ("beta-three", ["beta-old", "beta-b"]);
        try
        {
            await factory.Services.GetRequiredService<BlueIdDirectorySync>().RunOnceAsync(default);
            (await addresses.UrlAsync(b, default)).Should().Be("https://beta-three.bluesite.test");
            (await addresses.ResolveAsync("beta-old.bluesite.test", default)).Kind.Should().Be(SiteHostKind.Moved);

            // An organisation nobody has signed in from yet: its address works for its first person.
            var fresh = Guid.NewGuid().ToString();
            factory.BlueId.TenantStates[fresh] = "ACTIVE";
            factory.BlueId.TenantSlugs[fresh] = ("fresh-org", []);
            await factory.Services.GetRequiredService<BlueIdDirectorySync>().RunOnceAsync(default);
            factory.BlueId.TenantStates.TryRemove(fresh, out _);
            using var browser = Browser();
            var first = FakeBlueId.Person.Member(Licences, tenant: fresh);
            (await browser.GetAsync(await SignInAsync(browser, "https://fresh-org.bluesite.test", first))).Headers.Location!.OriginalString.Should().Be("/");
            (await browser.GetAsync("https://fresh-org.bluesite.test/api/v1/auth/me")).StatusCode.Should().Be(HttpStatusCode.OK);
        }
        finally
        {
            factory.BlueId.TenantStates.TryRemove(FakeBlueId.TenantB, out _);
            factory.BlueId.TenantSlugs.TryRemove(FakeBlueId.TenantB, out _);
            await addresses.FollowAsync(b, "beta-b", [], default);
        }
    }

    [Fact]
    public async Task A_page_of_one_address_cannot_open_the_realtime_channel_of_another()
    {
        await NamesAsync();
        using var api = factory.BearerClient(FakeBlueId.Person.Member(Licences));
        async Task<HttpStatusCode> Negotiate(string at, string origin)
        {
            using var request = new HttpRequestMessage(HttpMethod.Post, at + "/hubs/notifications/negotiate?negotiateVersion=1");
            request.Headers.Add("Origin", origin);
            return (await api.SendAsync(request)).StatusCode;
        }
        (await Negotiate(A, A)).Should().Be(HttpStatusCode.OK);
        (await Negotiate(A, B)).Should().Be(HttpStatusCode.Forbidden);
        (await Negotiate("https://localhost", B)).Should().Be(HttpStatusCode.Forbidden);
        (await Negotiate("https://localhost", "https://localhost")).Should().Be(HttpStatusCode.OK);
    }
}
