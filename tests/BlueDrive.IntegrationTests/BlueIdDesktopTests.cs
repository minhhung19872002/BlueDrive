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
/// Step B4 of the move to BlueID (docs/chuyen-sang-blueid.md "Thiết kế B4"): BlueDrive Desktop signs in at BlueID as its public client and
/// enrols its installation at BlueDrive; every call names the device, which BlueDrive checks.
/// </summary>
[Collection(BlueIdApiCollection.Name)]
public class BlueIdDesktopTests(BlueIdApiFactory factory)
{
    private FakeBlueId BlueId => factory.BlueId;

    [Fact]
    public async Task The_desktop_learns_where_to_sign_in_and_the_servers_sign_in_page_sends_it_to_BlueID()
    {
        using var anonymous = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        var cfg = await (await anonymous.GetAsync("/api/v1/auth/desktop")).ReadJsonAsync();
        cfg.GetProperty("issuer").GetString().Should().Be(FakeBlueId.Issuer);
        cfg.GetProperty("clientId").GetString().Should().Be("bluedrive-desktop");
        cfg.GetProperty("resource").GetString().Should().Be(FakeBlueId.Resource);

        const string challenge = "E9Melhoa2OwvFrEMTJguCHaoeK1t8URWbuGJSstw-cM";
        var res = await anonymous.GetAsync("/api/v1/auth/desktop/authorize?redirect_uri=" + Uri.EscapeDataString("http://127.0.0.1:53111/oauth/callback") +
            $"&code_challenge={challenge}&code_challenge_method=S256&state=s1&claims=" +
            "eyJhY2Nlc3NfdG9rZW4iOnsibmJmIjp7ImVzc2VudGlhbCI6dHJ1ZSwidmFsdWUiOiIxNzk1MDAwMDAwIn19fQ");
        res.StatusCode.Should().Be(HttpStatusCode.Redirect);
        var to = res.Headers.Location!;
        to.GetLeftPart(UriPartial.Path).Should().Be(FakeBlueId.Issuer + "connect/authorize");
        var q = System.Web.HttpUtility.ParseQueryString(to.Query);
        q["client_id"].Should().Be("bluedrive-desktop", "the desktop's own public client, not the server's");
        q["redirect_uri"].Should().Be("http://127.0.0.1:53111/oauth/callback");
        q["resource"].Should().Be(FakeBlueId.Resource);
        q["scope"].Should().Contain("offline_access");
        q["code_challenge"].Should().Be(challenge);
        q["state"].Should().Be("s1");
        q["claims"].Should().Contain("cp1").And.Contain("1795000000");
        q["max_age"].Should().BeNull();

        // To open the Personal Vault: a new sign-in with two steps.
        var again = System.Web.HttpUtility.ParseQueryString((await anonymous.GetAsync("/api/v1/auth/desktop/authorize?twoSteps=true&redirect_uri=" +
            Uri.EscapeDataString("http://127.0.0.1:53111/oauth/callback") + $"&code_challenge={challenge}&code_challenge_method=S256")).Headers.Location!.Query);
        again["acr_values"].Should().Be("urn:blueid:acr:mfa");
        again["max_age"].Should().Be("0");

        // Only the loopback address BlueID registered for the desktop, only PKCE S256.
        foreach (var bad in new[] { "http://localhost:53111/oauth/callback", "https://evil.example/oauth/callback", "http://127.0.0.1:53111/callback" })
            (await anonymous.GetAsync($"/api/v1/auth/desktop/authorize?redirect_uri={Uri.EscapeDataString(bad)}&code_challenge={challenge}&code_challenge_method=S256"))
                .StatusCode.Should().Be(HttpStatusCode.BadRequest, bad);
        (await anonymous.GetAsync("/api/v1/auth/desktop/authorize?redirect_uri=" + Uri.EscapeDataString("http://127.0.0.1:53111/oauth/callback") +
            $"&code_challenge={challenge}&code_challenge_method=plain")).StatusCode.Should().Be(HttpStatusCode.BadRequest);
    }

    /// <summary>Step B5: the mobile app signs in at BlueID as its own public client, with the redirect registered for it (docs/12 4).</summary>
    [Fact]
    public async Task The_mobile_app_learns_its_BlueID_public_client()
    {
        using var anonymous = factory.CreateClient();
        var cfg = await (await anonymous.GetAsync("/api/v1/auth/mobile")).ReadJsonAsync();
        cfg.GetProperty("issuer").GetString().Should().Be(FakeBlueId.Issuer);
        cfg.GetProperty("clientId").GetString().Should().Be("bluedrive-mobile");
        cfg.GetProperty("resource").GetString().Should().Be(FakeBlueId.Resource);
        cfg.GetProperty("redirectUri").GetString().Should().Be("vn.bluestar.bluedrive:/oauth");
        cfg.GetProperty("scopes").GetString().Should().Contain("offline_access").And.Contain("drive.read");
    }

    [Fact]
    public async Task An_enrolled_device_is_named_on_every_call_and_a_revoked_one_is_refused()
    {
        var who = FakeBlueId.Person.Member();
        var client = factory.BearerClient(who);
        var enrolled = await (await client.PostAsJsonAsync("/api/v1/sync/devices/enroll", new { name = "PC-Lan", os = "Windows 11", appVersion = "2.0.0", machineId = "m-lan" })).ReadJsonAsync();
        var deviceId = enrolled.GetProperty("deviceId").GetGuid();
        enrolled.GetProperty("deviceSecret").GetString().Should().NotBeNullOrEmpty();

        // The same installation signing in again keeps its registration (one device per installation).
        var again = await (await client.PostAsJsonAsync("/api/v1/sync/devices/enroll", new { name = "PC-Lan", os = "Windows 11", appVersion = "2.0.1", machineId = "m-lan" })).ReadJsonAsync();
        again.GetProperty("deviceId").GetGuid().Should().Be(deviceId);

        client.DefaultRequestHeaders.Add("X-BlueDrive-Device", deviceId.ToString());
        var current = await (await client.GetAsync("/api/v1/sync/devices/current")).ReadJsonAsync();
        current.ValueKind.Should().Be(System.Text.Json.JsonValueKind.Object, "the call is the device's");

        // Someone else's device is not mine to name.
        var other = factory.BearerClient(FakeBlueId.Person.Member());
        other.DefaultRequestHeaders.Add("X-BlueDrive-Device", deviceId.ToString());
        (await other.GetAsync("/api/v1/sync/roots")).StatusCode.Should().Be(HttpStatusCode.Forbidden);

        // Revoked (as from "Thiết bị đã kết nối"): refused with the status the desktop stops on.
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            await db.Devices.Where(d => d.Id == deviceId).ExecuteUpdateAsync(d => d.SetProperty(x => x.Status, BlueDrive.Domain.Enums.DeviceStatus.Revoked));
        }
        await Task.Delay(TimeSpan.FromSeconds(11)); // the device state is cached 10 seconds
        var refused = await client.GetAsync("/api/v1/sync/roots");
        refused.StatusCode.Should().Be(HttpStatusCode.Forbidden);
        refused.Headers.GetValues("X-BlueDrive-Device-Status").Should().Contain("revoked");
    }
}
