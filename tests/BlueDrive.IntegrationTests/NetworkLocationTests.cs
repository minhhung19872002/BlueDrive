using System.Net.Http.Json;
using System.Text.Json;
using BlueDrive.IntegrationTests.Infrastructure;
using FluentAssertions;
using Microsoft.AspNetCore.Http;

namespace BlueDrive.IntegrationTests;

/// <summary>SP-297: an organisation answers only to the networks it lists (tenant B, so the other tests' tenant stays open).</summary>
[Collection(ApiCollection.Name)]
public class NetworkLocationTests(ApiFactory factory)
{
    private const string Office = "203.0.113.9", Home = "198.51.100.4";

    [Fact]
    public async Task Only_the_listed_networks_reach_the_organisation()
    {
        var admin = FakeBlueId.Person.Member(roles: ["Drive.Admin"], tenant: FakeBlueId.TenantB);
        var token = factory.BlueId.AccessToken(admin);
        Task<(int Status, JsonElement Body)> Save(params string[] ranges) =>
            CallAsync(Office, "PUT", "/api/v1/settings", token, new Dictionary<string, object> { ["access.allowed_networks"] = ranges });

        (await Save("office")).Status.Should().Be(400);
        var locked = await Save("192.0.2.0/24");
        locked.Status.Should().Be(400, "the administrator would lock themselves out");
        locked.Body.GetRawText().Should().Contain(Office);

        // A link for anyone, made while the organisation is open.
        var owner = factory.BearerClient(admin);
        var ws = await StorageTests.PersonalWorkspaceAsync(owner);
        var file = (await StorageTests.UploadAsync(owner, ws, null, "cong-khai.png", StorageTests.Png)).GetProperty("fileId").GetGuid();
        var viewer = (await (await owner.GetAsync("/api/v1/permission-levels")).ReadJsonAsync()).EnumerateArray().First(l => l.GetProperty("code").GetString() == "viewer").GetProperty("id").GetGuid();
        var url = (await (await owner.PostAsJsonAsync("/api/v1/share-links", new { resourceType = "file", resourceId = file, scope = "anyone", levelId = viewer, allowDownload = true, expiresAt = DateTime.UtcNow.AddDays(3) }))
            .ReadJsonAsync()).GetProperty("url").GetString()!;
        var link = "/api/v1/public/s/" + url[(url.LastIndexOf('/') + 1)..];
        (await CallAsync(Home, "GET", link, null)).Status.Should().Be(200);

        var device = (await DesktopSessions.EnrollAsync(factory, owner, "PC-NHA")).DeviceId;
        (await Save("203.0.113.0/24", "2001:db8::/32")).Status.Should().Be(200);
        try
        {
            (await CallAsync(Office, "GET", "/api/v1/auth/me", token)).Status.Should().Be(200);
            var refused = await CallAsync(Home, "GET", "/api/v1/auth/me", token);
            refused.Status.Should().Be(403);
            refused.Body.GetProperty("code").GetString().Should().Be("network_location");
            (await CallAsync(Home, "GET", "/api/v1/workspaces", token)).Status.Should().Be(403);
            (await CallAsync(Home, "GET", "/api/v1/auth/branding", null)).Status.Should().Be(200, "signing in and out stays possible");

            // The desktop app is told to wait (503), not that each file is refused: it goes on by itself back in the network.
            var waiting = await CallAsync(Home, "GET", "/api/v1/workspaces", token, device: device);
            waiting.Status.Should().Be(503);
            waiting.Body.GetProperty("code").GetString().Should().Be("network_location");
            (await CallAsync(Office, "GET", "/api/v1/workspaces", token, device: device)).Status.Should().Be(200);

            // Its public links follow; in the network they still open.
            (await CallAsync(Home, "GET", link, null)).Status.Should().Be(403);
            (await CallAsync(Office, "GET", link, null)).Status.Should().Be(200);

            // Another organisation is not concerned.
            (await CallAsync(Home, "GET", "/api/v1/auth/me", factory.BlueId.AccessToken(FakeBlueId.Person.Member()))).Status.Should().Be(200);
        }
        finally
        {
            (await Save()).Status.Should().Be(200);
        }
        (await CallAsync(Home, "GET", "/api/v1/auth/me", token)).Status.Should().Be(200);
    }

    private async Task<(int Status, JsonElement Body)> CallAsync(string ip, string method, string path, string? token, object? body = null, Guid? device = null)
    {
        var ctx = await factory.Server.SendAsync(c =>
        {
            c.Connection.RemoteIpAddress = System.Net.IPAddress.Parse(ip);
            c.Request.Method = method;
            c.Request.Scheme = "https";
            c.Request.Path = path;
            if (token is not null) c.Request.Headers.Authorization = "Bearer " + token;
            if (device is { } d) c.Request.Headers["X-BlueDrive-Device"] = d.ToString();
            if (body is null) return;
            c.Request.ContentType = "application/json";
            c.Request.Body = new MemoryStream(JsonSerializer.SerializeToUtf8Bytes(body));
        });
        using var reader = new StreamReader(ctx.Response.Body);
        var text = await reader.ReadToEndAsync();
        return (ctx.Response.StatusCode, text.Length > 0 ? JsonDocument.Parse(text).RootElement : default);
    }
}
