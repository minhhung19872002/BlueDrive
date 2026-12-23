using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using BlueDrive.IntegrationTests.Infrastructure;
using FluentAssertions;
using Microsoft.AspNetCore.Mvc.Testing;
using Xunit;

namespace BlueDrive.IntegrationTests;

/// <summary>
/// OD-086 / SP-296: devices BlueID does not know as the organisation's (claim <c>managed_device</c>) get the web without downloading, or nothing.
/// The organisation's rule is tried in tenant B, so the other tests' tenant stays open; a site's in tenant A.
/// </summary>
[Collection(ApiCollection.Name)]
public class UnmanagedDeviceTests(ApiFactory factory)
{
    private static async Task<string?> CodeAsync(HttpResponseMessage res) =>
        JsonDocument.Parse(await res.Content.ReadAsStringAsync()).RootElement.TryGetProperty("code", out var c) ? c.GetString() : null;

    /// <summary>The web: a cookie session made by signing in at BlueID from such a device.</summary>
    private async Task<HttpClient> BrowserAsync(FakeBlueId.Person who)
    {
        var browser = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false, BaseAddress = new Uri("https://localhost"), HandleCookies = true });
        browser.DefaultRequestHeaders.Add("X-BlueDrive-Csrf", "1");
        browser.DefaultRequestHeaders.AcceptLanguage.ParseAdd("vi");
        var authorize = (await browser.GetAsync("/api/v1/auth/signin")).Headers.Location!;
        var query = System.Web.HttpUtility.ParseQueryString(authorize.Query);
        var back = await browser.PostAsync(new Uri(query["redirect_uri"]!).AbsolutePath,
            new FormUrlEncodedContent(new Dictionary<string, string> { ["code"] = factory.BlueId.Authorize(authorize, who), ["state"] = query["state"]! }));
        back.StatusCode.Should().Be(HttpStatusCode.Redirect, await back.Content.ReadAsStringAsync());
        return browser;
    }

    [Fact]
    public async Task The_organisation_limits_or_blocks_devices_that_are_not_its_own()
    {
        var admin = FakeBlueId.Person.Member(roles: ["Drive.Admin"], tenant: FakeBlueId.TenantB);
        var own = factory.BearerClient(admin with { ManagedDevice = true });
        Task<HttpResponseMessage> Save(HttpClient c, string value) =>
            c.PutAsJsonAsync("/api/v1/settings", new Dictionary<string, object> { ["access.unmanaged_devices"] = value });

        // Nobody shuts themselves out, or everybody where BlueID does not check devices.
        (await Save(own, "sometimes")).StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await Save(factory.BearerClient(admin), "web_only")).StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await Save(factory.BearerClient(admin with { ManagedDevice = false }), "blocked")).StatusCode.Should().Be(HttpStatusCode.BadRequest);

        var person = FakeBlueId.Person.Member(tenant: FakeBlueId.TenantB);
        var office = factory.BearerClient(person with { ManagedDevice = true });
        var ws = await StorageTests.PersonalWorkspaceAsync(office);
        var file = (await StorageTests.UploadAsync(office, ws, null, "anh.png", StorageTests.Png)).GetProperty("fileId").GetGuid();
        var (home, unknown, desk) = (await BrowserAsync(person with { ManagedDevice = false }), await BrowserAsync(person), await BrowserAsync(person with { ManagedDevice = true }));
        async Task<HttpStatusCode> DownloadAsync(HttpClient c) => (await c.GetAsync($"/api/v1/files/{file}/download-url")).StatusCode;
        async Task<bool> LimitedAsync(HttpClient c) => (await (await c.GetAsync("/api/v1/auth/me")).ReadJsonAsync()).GetProperty("webOnlyDevice").GetBoolean();
        (await DownloadAsync(home)).Should().Be(HttpStatusCode.OK, "nothing is limited until the administrator says so");

        try
        {
            (await Save(own, "web_only")).StatusCode.Should().Be(HttpStatusCode.OK);
            foreach (var browser in new[] { home, unknown })
            {
                (await LimitedAsync(browser)).Should().BeTrue();
                (await browser.GetAsync($"/api/v1/files/{file}")).StatusCode.Should().Be(HttpStatusCode.OK);
                (await DownloadAsync(browser)).Should().Be(HttpStatusCode.Forbidden);
            }
            // The same person at the same moment on a device of the organisation: a kept decision is not mixed up.
            (await LimitedAsync(desk)).Should().BeFalse();
            (await DownloadAsync(desk)).Should().Be(HttpStatusCode.OK);
            (await DownloadAsync(home)).Should().Be(HttpStatusCode.Forbidden);

            // Apps keep copies: not on this device. The desktop app is told to wait, its files stay.
            var app = await factory.BearerClient(person with { ManagedDevice = false }).GetAsync("/api/v1/auth/me");
            app.StatusCode.Should().Be(HttpStatusCode.Forbidden);
            (await CodeAsync(app)).Should().Be("unmanaged_device");
            var device = (await DesktopSessions.EnrollAsync(factory, office, "PC-NHA")).DeviceId;
            var desktop = factory.BearerClient(person with { ManagedDevice = false });
            desktop.DefaultRequestHeaders.Add("X-BlueDrive-Device", device.ToString());
            (await desktop.GetAsync("/api/v1/sync/roots")).StatusCode.Should().Be(HttpStatusCode.ServiceUnavailable);
            (await office.GetAsync("/api/v1/auth/me")).StatusCode.Should().Be(HttpStatusCode.OK);

            (await Save(own, "blocked")).StatusCode.Should().Be(HttpStatusCode.OK);
            var refused = await home.GetAsync("/api/v1/auth/me");
            refused.StatusCode.Should().Be(HttpStatusCode.Forbidden);
            (await CodeAsync(refused)).Should().Be("unmanaged_device");
            (await home.GetAsync("/api/v1/auth/branding")).StatusCode.Should().Be(HttpStatusCode.OK, "signing in and out stays possible");
            (await DownloadAsync(desk)).Should().Be(HttpStatusCode.OK);
            // Another organisation is not concerned.
            (await factory.BearerClient(FakeBlueId.Person.Member()).GetAsync("/api/v1/auth/me")).StatusCode.Should().Be(HttpStatusCode.OK);
        }
        finally
        {
            (await Save(own, "full")).StatusCode.Should().Be(HttpStatusCode.OK);
        }
        (await DownloadAsync(home)).Should().Be(HttpStatusCode.OK);
    }

    [Fact]
    public async Task A_site_is_stricter_than_the_organisation()
    {
        await factory.AdminClientAsync();
        var (home, desk) = (factory.BearerClient(factory.Admin with { ManagedDevice = false }), factory.BearerClient(factory.Admin with { ManagedDevice = true }));
        var site = await SiteTests.CreateSiteAsync(desk, "Thiết bị " + Guid.NewGuid().ToString("N")[..8]);
        var (id, space) = (site.GetProperty("id").GetGuid(), site.GetProperty("spaceId").GetGuid());
        var file = (await StorageTests.UploadAsync(desk, space, null, "mat.png", StorageTests.Png)).GetProperty("fileId").GetGuid();
        Task<HttpResponseMessage> Save(HttpClient c, string access) => c.PutAsJsonAsync($"/api/v1/sites/admin/sites/{id}/unmanaged-devices", new { access });

        (await Save(home, "blocked")).StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await Save(desk, "web_only")).StatusCode.Should().Be(HttpStatusCode.NoContent);
        (await home.GetAsync($"/api/v1/files/{file}")).StatusCode.Should().Be(HttpStatusCode.OK);
        (await home.GetAsync($"/api/v1/files/{file}/download-url")).StatusCode.Should().Be(HttpStatusCode.Forbidden, "even for who manages the site");
        (await desk.GetAsync($"/api/v1/files/{file}/download-url")).StatusCode.Should().Be(HttpStatusCode.OK);

        (await Save(desk, "blocked")).StatusCode.Should().Be(HttpStatusCode.NoContent);
        var refused = await home.GetAsync($"/api/v1/sites/{id}");
        refused.StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await CodeAsync(refused)).Should().Be("unmanaged_device");
        (await home.GetAsync($"/api/v1/files/{file}")).IsSuccessStatusCode.Should().BeFalse();
        (await (await home.GetAsync("/api/v1/search?q=mat.png")).Content.ReadAsStringAsync()).Should().NotContain(file.ToString());
        (await desk.GetAsync($"/api/v1/sites/{id}")).StatusCode.Should().Be(HttpStatusCode.OK);
        (await Save(home, "full")).StatusCode.Should().Be(HttpStatusCode.NoContent, "loosening needs no check");
    }
}
