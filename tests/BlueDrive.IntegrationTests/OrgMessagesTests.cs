using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using BlueDrive.IntegrationTests.Infrastructure;
using FluentAssertions;

namespace BlueDrive.IntegrationTests;

/// <summary>
/// The organisation's messages (P-DRIVE-16, BlueAdmin contract 2.6): read per person and language with a <c>launcher.read</c> token,
/// what the person did with them reported one by one; guests and failures show nothing.
/// </summary>
[Collection(BlueIdApiCollection.Name)]
public class OrgMessagesTests(BlueIdApiFactory factory)
{
    private FakeBlueId BlueId => factory.BlueId;

    private static async Task<JsonElement> ReadAsync(HttpClient client, string language = "en")
    {
        using var req = new HttpRequestMessage(HttpMethod.Get, "/api/v1/launcher/messages");
        req.Headers.AcceptLanguage.ParseAdd(language);
        var r = await client.SendAsync(req);
        var text = await r.Content.ReadAsStringAsync();
        r.StatusCode.Should().Be(HttpStatusCode.OK, text);
        using var doc = JsonDocument.Parse(text);
        return doc.RootElement.GetProperty("items").Clone();
    }

    private static object Message(string id, string title, DateTimeOffset? endAt = null) =>
        new { id, title, body = "Dòng một\nDòng hai", buttonText = "Open", buttonUrl = "https://hr.acme.test/", urgent = false, startAt = DateTimeOffset.UtcNow.AddDays(-1), endAt };

    [Fact]
    public async Task A_person_sees_their_own_messages_and_what_they_do_is_reported()
    {
        var lan = FakeBlueId.Person.Member();
        var minh = FakeBlueId.Person.Member();
        BlueId.OrgMessages[(lan.Sub.ToString(), "en")] = [Message("m1", "New leave form"), Message("m2", "Office closed"), Message("m3", "Over", DateTimeOffset.UtcNow.AddMinutes(-1))];
        BlueId.OrgMessages[(lan.Sub.ToString(), "vi")] = [Message("m1", "Mẫu nghỉ phép mới"), Message("m2", "Nghỉ lễ")];
        var client = factory.BearerClient(lan);

        // One past its time is not shown although BlueAdmin (or the copy kept here) still has it.
        (await ReadAsync(client)).EnumerateArray().Select(m => m.GetProperty("title").GetString()).Should().Equal("New leave form", "Office closed");
        (await ReadAsync(client, "vi"))[0].GetProperty("title").GetString().Should().Be("Mẫu nghỉ phép mới");
        (await ReadAsync(factory.BearerClient(minh))).GetArrayLength().Should().Be(0, "messages are the person's, never kept for the whole organisation");

        // Kept five minutes for this person: no new exchange.
        var exchanges = BlueId.Exchanges.Count;
        (await ReadAsync(client)).GetArrayLength().Should().Be(2);
        BlueId.Exchanges.Count.Should().Be(exchanges);

        foreach (var name in new[] { "SHOWN", "CLICKED", "DISMISSED" })
            (await client.PostAsJsonAsync("/api/v1/launcher/messages/m1/events", new { @event = name })).StatusCode.Should().Be(HttpStatusCode.NoContent);
        var mine = BlueId.OrgMessageEvents.Where(e => e.Sub == lan.Sub.ToString()).ToList();
        mine.Select(e => e.Id).Should().Equal("m1", "m1", "m1");
        mine.Select(e => JsonDocument.Parse(e.Body).RootElement).Select(b => (b.GetProperty("product").GetString(), b.GetProperty("event").GetString()))
            .Should().Equal(("DRIVE", "SHOWN"), ("DRIVE", "CLICKED"), ("DRIVE", "DISMISSED"));

        // Closed: gone at once in both languages, without waiting for the copy to run out.
        (await ReadAsync(client)).EnumerateArray().Select(m => m.GetProperty("id").GetString()).Should().Equal("m2");
        (await ReadAsync(client, "vi")).EnumerateArray().Select(m => m.GetProperty("id").GetString()).Should().Equal("m2");

        (await client.PostAsJsonAsync("/api/v1/launcher/messages/m2/events", new { @event = "SHOWN 100 TIMES" })).StatusCode.Should().Be(HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task Guests_and_failures_show_nothing_and_never_an_error()
    {
        var before = BlueId.Exchanges.Count;
        var guest = factory.BearerClient(FakeBlueId.Person.Member() with { Guest = true });
        (await ReadAsync(guest)).GetArrayLength().Should().Be(0);
        BlueId.Exchanges.Count.Should().Be(before);

        var person = FakeBlueId.Person.Member();
        BlueId.OrgMessages[(person.Sub.ToString(), "en")] = [Message("m1", "Hello")];
        BlueId.AdminDown = true;
        try
        {
            var client = factory.BearerClient(person);
            (await ReadAsync(client)).GetArrayLength().Should().Be(0);
            (await client.PostAsJsonAsync("/api/v1/launcher/messages/m1/events", new { @event = "DISMISSED" })).StatusCode.Should().Be(HttpStatusCode.NoContent);
        }
        finally
        {
            BlueId.AdminDown = false;
        }
    }

    [Fact]
    public void Only_well_formed_messages_are_kept()
    {
        var messages = BlueDrive.Api.BlueAdmin.OrgMessages.Parse("""
            { "items": [
              { "id": "a", "title": "A", "body": "<b>text</b>", "buttonText": "Go", "buttonUrl": "javascript:alert(1)", "urgent": true, "endAt": "2026-12-31T00:00:00Z" },
              { "id": "b", "title": " " },
              { "title": "C" },
              { "id": "d", "title": "D", "buttonText": null, "buttonUrl": "https://d.test/", "endAt": null },
              { "id": "e", "title": "E" }, { "id": "f", "title": "F" }, { "id": "g", "title": "G" }, { "id": "h", "title": "H" }
            ] }
            """);
        messages.Select(m => m.Id).Should().Equal("a", "d", "e", "f", "g");
        messages[0].Should().Be(new BlueDrive.Api.BlueAdmin.OrgMessage("a", "A", "<b>text</b>", null, null, true, DateTimeOffset.Parse("2026-12-31T00:00:00Z")));
        messages[1].ButtonUrl.Should().BeNull();
        BlueDrive.Api.BlueAdmin.OrgMessages.Parse("""{ "items": null }""").Should().BeEmpty();
    }
}
