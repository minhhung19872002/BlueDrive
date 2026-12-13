using System.Net;
using System.Text.Json;
using BlueDrive.IntegrationTests.Infrastructure;
using FluentAssertions;

namespace BlueDrive.IntegrationTests;

/// <summary>
/// The organisation's custom app tiles in the app launcher (P-DRIVE-15, BlueAdmin contract 2.5): read from BlueAdmin with a
/// <c>launcher.read</c> token traded for the member's own (BlueID contract 1.38 section 3.5); guests and failures show nothing.
/// </summary>
[Collection(BlueIdApiCollection.Name)]
public class LauncherTilesTests(BlueIdApiFactory factory)
{
    private FakeBlueId BlueId => factory.BlueId;

    private async Task<JsonElement> TilesAsync(FakeBlueId.Person who)
    {
        var r = await factory.BearerClient(who).GetAsync("/api/v1/launcher/tiles");
        var text = await r.Content.ReadAsStringAsync();
        r.StatusCode.Should().Be(HttpStatusCode.OK, text);
        using var doc = JsonDocument.Parse(text);
        return doc.RootElement.GetProperty("items").Clone();
    }

    [Fact]
    public async Task Members_see_their_organisations_tiles_guests_and_failures_see_none()
    {
        BlueId.LauncherTiles[FakeBlueId.TenantA] =
        [
            new { id = "t1", name = "Cổng nhân sự", url = "https://hr.acme.test/", description = "Nghỉ phép, bảng lương", iconUrl = "https://hr.acme.test/icon.png" },
            new { id = "t2", name = "Không an toàn", url = "http://plain.acme.test/", description = (string?)null, iconUrl = (string?)null },
            new { id = "t3", name = "Wiki", url = "https://wiki.acme.test/", description = (string?)null, iconUrl = "http://wiki.acme.test/i.png" },
        ];
        BlueId.LauncherTiles[FakeBlueId.TenantB] = [new { id = "x", name = "Của tổ chức khác", url = "https://other.test/", description = (string?)null, iconUrl = (string?)null }];

        // A guest gets no launcher.read token: nothing is even asked.
        var before = BlueId.Exchanges.Count;
        var guest = FakeBlueId.Person.Member() with { Guest = true };
        (await TilesAsync(guest)).GetArrayLength().Should().Be(0);
        BlueId.Exchanges.Count.Should().Be(before);

        // BlueAdmin down: no tiles, the page is not blocked.
        BlueId.AdminDown = true;
        try
        {
            (await TilesAsync(FakeBlueId.Person.Member())).GetArrayLength().Should().Be(0);
        }
        finally
        {
            BlueId.AdminDown = false;
        }

        // A member: the organisation's tiles in the administrator's order; only https links.
        var tiles = await TilesAsync(FakeBlueId.Person.Member());
        tiles.EnumerateArray().Select(t => t.GetProperty("name").GetString()).Should().Equal("Cổng nhân sự", "Wiki");
        tiles[0].GetProperty("url").GetString().Should().Be("https://hr.acme.test/");
        tiles[0].GetProperty("iconUrl").GetString().Should().Be("https://hr.acme.test/icon.png");
        tiles[1].GetProperty("iconUrl").ValueKind.Should().Be(JsonValueKind.Null);
        BlueId.Exchanges.Should().Contain((FakeBlueId.AdminResource, "launcher.read"));

        // Same tenant: kept for the hour the contract allows, no new exchange.
        var exchanges = BlueId.Exchanges.Count;
        (await TilesAsync(FakeBlueId.Person.Member())).GetArrayLength().Should().Be(2);
        BlueId.Exchanges.Count.Should().Be(exchanges);
    }

    [Fact]
    public void Only_well_formed_https_tiles_are_kept()
    {
        var tiles = BlueDrive.Api.BlueAdmin.LauncherTiles.Parse("""
            { "items": [
              { "id": "a", "name": "A", "url": "https://a.test/" },
              { "id": "b", "name": "", "url": "https://b.test/" },
              { "id": "c", "name": "C", "url": "javascript:alert(1)" },
              { "name": "D", "url": "https://d.test/" },
              { "id": "e", "name": "E", "url": "https://e.test/", "iconUrl": "data:image/png;base64,AA" }
            ] }
            """);
        tiles.Select(t => t.Id).Should().Equal("a", "e");
        tiles[1].IconUrl.Should().BeNull();
        BlueDrive.Api.BlueAdmin.LauncherTiles.Parse("""{ "items": null }""").Should().BeEmpty();
    }
}
