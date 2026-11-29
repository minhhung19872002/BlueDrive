using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using BlueDrive.Application.Features.Extensibility;
using BlueDrive.IntegrationTests.Infrastructure;
using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;

namespace BlueDrive.IntegrationTests;

/// <summary>BlueSite Phase 10: public API with tokens, third-party web parts, list webhooks.</summary>
[Collection(ApiCollection.Name)]
public class ExtensibilityTests(ApiFactory factory)
{
    private HttpClient WithToken(string token)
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
    public async Task Personal_tokens_carry_only_their_scopes_and_sites()
    {
        await SiteTests.EnableSitesAsync(factory);
        var (owner, _, _) = await factory.CreateUserClientAsync("bien_tap");
        var site = (await SiteTests.CreateSiteAsync(owner, "API thử")).GetProperty("id").GetGuid();
        var other = (await SiteTests.CreateSiteAsync(owner, "API khác")).GetProperty("id").GetGuid();
        var list = await ListAsync(owner, site, "Yêu cầu");
        var otherList = await ListAsync(owner, other, "Khác");
        await owner.PostAsJsonAsync($"/api/v1/lists/{list}/items", new { values = new { title = "Một" } });

        (await owner.PostAsJsonAsync("/api/v1/app-tokens", new { name = "x", scopes = new[] { "everything" } })).StatusCode.Should().Be(HttpStatusCode.BadRequest);
        var created = await (await owner.PostAsJsonAsync("/api/v1/app-tokens", new { name = "Đọc danh sách", scopes = new[] { "sites.read", "lists.read" }, siteIds = new[] { site }, days = 30 }))
            .ReadJsonAsync();
        var token = created.GetProperty("token").GetString()!;
        token.Should().StartWith("bsa_");
        var api = WithToken(token);

        var sites = await (await api.GetAsync("/api/v1/public/sites")).ReadJsonAsync();
        sites.EnumerateArray().Select(s => s.GetProperty("id").GetGuid()).Should().Equal(site);
        var items = await (await api.GetAsync($"/api/v1/public/lists/{list}/items")).ReadJsonAsync();
        items.GetProperty("items").EnumerateArray().Should().ContainSingle();
        (await api.GetAsync($"/api/v1/public/lists/{otherList}/items")).StatusCode.Should().Be(HttpStatusCode.NotFound, "the token is limited to one site");
        (await api.PostAsJsonAsync($"/api/v1/public/lists/{list}/items", new { values = new { title = "Hai" } })).StatusCode.Should().Be(HttpStatusCode.Forbidden, "no lists.write");
        (await api.GetAsync("/api/v1/sites")).StatusCode.Should().Be(HttpStatusCode.Unauthorized, "tokens only open the public API");
        (await api.GetAsync("/api/v1/app-tokens")).StatusCode.Should().Be(HttpStatusCode.Unauthorized, "a token cannot manage tokens");

        // A session reaches the public API with every scope.
        (await owner.PostAsJsonAsync($"/api/v1/public/lists/{list}/items", new { values = new { title = "Hai" } })).IsSuccessStatusCode.Should().BeTrue();
        // CORS: any origin, no credentials.
        var preflight = new HttpRequestMessage(HttpMethod.Options, $"/api/v1/public/lists/{list}/items");
        preflight.Headers.Add("Origin", "null");
        preflight.Headers.Add("Access-Control-Request-Method", "GET");
        preflight.Headers.Add("Access-Control-Request-Headers", "authorization");
        var cors = await factory.CreateClient().SendAsync(preflight);
        cors.Headers.GetValues("Access-Control-Allow-Origin").Should().Contain("*");

        var id = created.GetProperty("id").GetGuid();
        (await owner.DeleteAsync($"/api/v1/app-tokens/{id}")).StatusCode.Should().Be(HttpStatusCode.NoContent);
        (await api.GetAsync("/api/v1/public/sites")).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        (await WithToken("bsa_nonsense").GetAsync("/api/v1/public/sites")).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task Web_parts_are_approved_run_sandboxed_and_get_a_short_token_with_declared_scopes()
    {
        await SiteTests.EnableSitesAsync(factory);
        var admin = await factory.AdminClientAsync();
        var (owner, _, _) = await factory.CreateUserClientAsync("bien_tap");
        var site = (await SiteTests.CreateSiteAsync(owner, "Khối thử")).GetProperty("id").GetGuid();
        var list = await ListAsync(owner, site, "Dữ liệu khối");
        var key = $"com.test.w{Guid.NewGuid():N}"[..24];
        var manifest = new { id = key, name = "Thời tiết", version = "1.0.0", scopes = new[] { "lists.read" }, properties = new[] { new { key = "city", label = "Thành phố", type = "text" } }, height = 240 };
        const string html = "<!doctype html><html><body><script>addEventListener('message', e => {})</script></body></html>";

        (await owner.PostAsJsonAsync("/api/v1/webparts", new { manifest = manifest with { }, html = "" })).StatusCode.Should().Be(HttpStatusCode.BadRequest);
        var id = (await (await owner.PostAsJsonAsync("/api/v1/webparts", new { manifest, html })).ReadJsonAsync()).GetProperty("id").GetGuid();
        (await owner.PostAsJsonAsync("/api/v1/webparts", new { manifest, html })).StatusCode.Should().Be(HttpStatusCode.Conflict);
        (await (await owner.GetAsync("/api/v1/webparts")).ReadJsonAsync()).EnumerateArray().Should().NotContain(w => w.GetProperty("key").GetString() == key, "not approved yet");
        (await owner.PostAsJsonAsync("/api/v1/webparts/session", new { key, siteId = site })).StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await owner.PutAsJsonAsync($"/api/v1/webparts/{id}/decision", new { status = "approved" })).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await admin.PutAsJsonAsync($"/api/v1/webparts/{id}/decision", new { status = "approved", note = "ok" })).StatusCode.Should().Be(HttpStatusCode.NoContent);
        (await (await owner.GetAsync("/api/v1/webparts")).ReadJsonAsync()).EnumerateArray().Should().Contain(w => w.GetProperty("key").GetString() == key);

        var session = await (await owner.PostAsJsonAsync("/api/v1/webparts/session", new { key, siteId = site })).ReadJsonAsync();
        var token = session.GetProperty("token").GetString()!;
        token.Should().StartWith("bsw_");
        session.GetProperty("height").GetInt32().Should().Be(240);
        var frameUrl = session.GetProperty("frameUrl").GetString()!;
        var anonymous = factory.CreateClient();
        var frame = await anonymous.GetAsync(frameUrl);
        frame.StatusCode.Should().Be(HttpStatusCode.OK);
        frame.Headers.GetValues("Content-Security-Policy").Single().Should().StartWith("sandbox allow-scripts").And.NotContain("allow-same-origin");
        (await frame.Content.ReadAsStringAsync()).Should().Be(html);
        (await anonymous.GetAsync(frameUrl.Replace("sig=", "sig=x"))).StatusCode.Should().Be(HttpStatusCode.NotFound);

        var part = WithToken(token);
        (await part.GetAsync($"/api/v1/public/lists/{list}/items")).IsSuccessStatusCode.Should().BeTrue();
        (await part.GetAsync($"/api/v1/public/sites/{site}")).StatusCode.Should().Be(HttpStatusCode.Forbidden, "sites.read was not declared");
        (await part.PostAsJsonAsync($"/api/v1/public/lists/{list}/items", new { values = new { title = "x" } })).StatusCode.Should().Be(HttpStatusCode.Forbidden);

        // A page keeps a custom web part with flat properties only.
        var page = (await (await owner.PostAsJsonAsync($"/api/v1/sites/{site}/pages", new { title = "Trang có khối", layout = "article" })).ReadJsonAsync()).GetProperty("id").GetGuid();
        (await owner.PostAsync($"/api/v1/pages/{page}/checkout", null)).IsSuccessStatusCode.Should().BeTrue();
        object Content(object props) => new
        {
            schemaVersion = 1,
            sections = new[] { new { id = "s1", layout = "one", background = "none", columns = new[] { new { id = "c1", webParts = new[] { new { id = "w1", type = "custom", version = 1, props } } } } } },
        };
        (await owner.PutAsJsonAsync($"/api/v1/pages/{page}/content", new { content = Content(new { key, properties = new { city = "Hà Nội", days = 3, metric = true } }) }))
            .IsSuccessStatusCode.Should().BeTrue();
        (await owner.PutAsJsonAsync($"/api/v1/pages/{page}/content", new { content = Content(new { key, properties = new { nested = new { a = 1 } } }) }))
            .StatusCode.Should().Be(HttpStatusCode.BadRequest);

        // Disabled: outstanding tokens stop at once.
        (await admin.PutAsJsonAsync($"/api/v1/webparts/{id}/decision", new { status = "disabled" })).StatusCode.Should().Be(HttpStatusCode.NoContent);
        (await part.GetAsync($"/api/v1/public/lists/{list}/items")).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        (await anonymous.GetAsync(frameUrl)).StatusCode.Should().Be(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task Webhooks_are_validated_signed_and_carry_no_item_data()
    {
        await SiteTests.EnableSitesAsync(factory);
        var (owner, _, _) = await factory.CreateUserClientAsync("bien_tap");
        var (reader, _, _) = await factory.CreateUserClientAsync("chi_xem");
        var site = (await SiteTests.CreateSiteAsync(owner, "Webhook thử")).GetProperty("id").GetGuid();
        var list = await ListAsync(owner, site, "Theo dõi");
        var host = $"hooks{Guid.NewGuid():N}"[..14] + ".test";

        (await owner.PostAsJsonAsync($"/api/v1/public/lists/{list}/webhooks", new { url = $"http://{host}/in" })).StatusCode.Should().Be(HttpStatusCode.BadRequest, "https only");
        (await owner.PostAsJsonAsync($"/api/v1/public/lists/{list}/webhooks", new { url = $"https://silent{host}/in" })).StatusCode.Should().Be(HttpStatusCode.BadRequest, "no echo");
        (await reader.PostAsJsonAsync($"/api/v1/public/lists/{list}/webhooks", new { url = $"https://{host}/in" })).StatusCode.Should().BeOneOf(HttpStatusCode.Forbidden, HttpStatusCode.NotFound);
        var created = await (await owner.PostAsJsonAsync($"/api/v1/public/lists/{list}/webhooks", new { url = $"https://{host}/in", clientState = "abc" })).ReadJsonAsync();
        var subId = created.GetProperty("id").GetGuid();
        var secret = created.GetProperty("secret").GetString()!;
        (await owner.PostAsJsonAsync($"/api/v1/public/lists/{list}/webhooks", new { url = $"https://{host}/in", expirationDateTime = DateTime.UtcNow.AddDays(200) }))
            .StatusCode.Should().Be(HttpStatusCode.BadRequest, "at most 180 days");

        var queue = factory.Services.GetRequiredService<RecordingWebhookQueue>();
        queue.Queued.Clear();
        await owner.PostAsJsonAsync($"/api/v1/lists/{list}/items", new { values = new { title = "Bí mật trong mục" } });
        var (queuedSub, payload) = queue.Queued.Single(q => q.SubscriptionId == subId);
        payload.Should().NotContain("Bí mật", "notifications carry no item data");
        var change = JsonDocument.Parse(payload).RootElement.GetProperty("value")[0];
        change.GetProperty("changeType").GetString().Should().Be("added");
        change.GetProperty("clientState").GetString().Should().Be("abc");

        var receiver = factory.Services.GetRequiredService<FakeWebhookReceiver>();
        using (var scope = factory.Services.CreateScope())
            (await scope.ServiceProvider.GetRequiredService<ListWebhookDelivery>().DeliverAsync(queuedSub, payload, CancellationToken.None)).Should().BeTrue();
        var received = receiver.Requests.Last(r => r.Url.Host == host && !r.Url.Query.Contains("validationToken"));
        var expected = "sha256=" + Convert.ToHexStringLower(HMACSHA256.HashData(Encoding.UTF8.GetBytes(secret), Encoding.UTF8.GetBytes(payload)));
        received.Headers["X-BlueSite-Signature"].Should().Be(expected);

        receiver.Failing[host] = true;
        using (var scope = factory.Services.CreateScope())
            (await scope.ServiceProvider.GetRequiredService<ListWebhookDelivery>().DeliverAsync(queuedSub, payload, CancellationToken.None)).Should().BeFalse();
        var hooks = await (await owner.GetAsync($"/api/v1/public/lists/{list}/webhooks")).ReadJsonAsync();
        hooks.EnumerateArray().Single().GetProperty("consecutiveFailures").GetInt32().Should().Be(1);
        (await owner.DeleteAsync($"/api/v1/public/webhooks/{subId}")).StatusCode.Should().Be(HttpStatusCode.NoContent);
        queue.Queued.Clear();
        await owner.PostAsJsonAsync($"/api/v1/lists/{list}/items", new { values = new { title = "Sau khi xoá" } });
        queue.Queued.Should().NotContain(q => q.SubscriptionId == subId);
    }
}
