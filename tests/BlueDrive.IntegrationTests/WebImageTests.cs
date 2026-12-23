using System.Net;
using System.Text.Json;
using BlueDrive.Application.Abstractions;
using BlueDrive.Application.Settings;
using BlueDrive.IntegrationTests.Infrastructure;
using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;

namespace BlueDrive.IntegrationTests;

/// <summary>SP-092: pictures from the web in the image picker — off until an administrator turns it on, free pictures only.</summary>
[Collection(ApiCollection.Name)]
public class WebImageTests(ApiFactory factory)
{
    private async Task TurnAsync(bool on)
    {
        using var scope = factory.Services.CreateScope();
        await scope.ServiceProvider.GetRequiredService<ISettingsService>().SetAsync(SettingKeys.SitesWebImages, on);
    }

    private static async Task<JsonElement> JsonAsync(HttpClient client, string url)
    {
        var r = await client.GetAsync(url);
        var text = await r.Content.ReadAsStringAsync();
        r.StatusCode.Should().Be(HttpStatusCode.OK, text);
        return JsonDocument.Parse(text).RootElement;
    }

    [Fact]
    public async Task Off_by_default_then_only_free_pictures_and_only_from_the_source()
    {
        var client = await factory.AdminClientAsync();
        var web = factory.WebImages;
        (await JsonAsync(client, "/api/v1/web-images/status")).GetProperty("enabled").GetBoolean().Should().BeFalse();
        (await client.GetAsync("/api/v1/web-images?text=lake")).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await client.GetAsync("/api/v1/web-images/101/content")).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        web.Asked.Should().BeEmpty("nothing leaves the organisation while it is off");

        await TurnAsync(true);
        try
        {
            // "Too busy" is asked again. Restricted, attributed and TIFF pictures are left out; the order is the source's.
            web.Busy = 1;
            var found = await JsonAsync(client, "/api/v1/web-images?text=" + Uri.EscapeDataString("lake -incategory:\"x\""));
            found.GetProperty("items").EnumerateArray().Select(i => i.GetProperty("id").GetInt64()).Should().Equal(101, 102);
            found.GetProperty("items")[0].GetProperty("title").GetString().Should().Be("Sunrise.over the hills");
            found.GetProperty("items")[0].GetProperty("creator").GetString().Should().Be("Lan & Minh");
            found.GetProperty("next").GetInt32().Should().Be(24);
            Uri.UnescapeDataString(web.Asked[^1].Query).Should().Contain("haslicense:unrestricted").And.NotContain("incategory:").And.NotContain("\"");

            var asked = web.Asked.Count;
            var thumbnail = await client.GetAsync("/api/v1/web-images/thumbnail?url=" + Uri.EscapeDataString(found.GetProperty("items")[0].GetProperty("thumbnailUrl").GetString()!));
            (await thumbnail.Content.ReadAsByteArrayAsync()).Should().Equal(FakeWikimedia.Picture);
            web.Asked.Count.Should().Be(asked + 1);
            foreach (var other in new[] { "https://example.com/a.png", "http://upload.wikimedia.org/a.png", "https://upload.wikimedia.org:8443/a.png", "https://upload.wikimedia.org@example.com/a.png", "file:///etc/passwd" })
                (await client.GetAsync("/api/v1/web-images/thumbnail?url=" + Uri.EscapeDataString(other))).StatusCode.Should().Be(HttpStatusCode.NotFound, other);
            web.Asked.Count.Should().Be(asked + 1, "no other address is fetched");

            var picture = await client.GetAsync("/api/v1/web-images/102/content");
            picture.Content.Headers.ContentType!.MediaType.Should().Be("image/png");
            // Not free to use: refused even when its id is asked for directly.
            (await client.GetAsync("/api/v1/web-images/104/content")).StatusCode.Should().Be(HttpStatusCode.ServiceUnavailable);
            (await client.GetAsync("/api/v1/web-images?text=%20")).StatusCode.Should().Be(HttpStatusCode.BadRequest);

            web.Busy = 3;
            (await client.GetAsync("/api/v1/web-images?text=busy")).StatusCode.Should().Be(HttpStatusCode.ServiceUnavailable);
        }
        finally
        {
            web.Busy = 0;
            await TurnAsync(false);
        }
    }
}
