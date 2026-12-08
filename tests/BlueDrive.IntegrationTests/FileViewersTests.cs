using System.Net;
using System.Net.Http.Json;
using BlueDrive.IntegrationTests.Infrastructure;
using FluentAssertions;

namespace BlueDrive.IntegrationTests;

/// <summary>OneDrive's "file viewers": people who may edit a file see who opened it; administrators can hide the names.</summary>
[Collection(ApiCollection.Name)]
public class FileViewersTests(ApiFactory factory)
{
    [Fact]
    public async Task Editors_see_who_opened_a_file_readers_may_not_and_the_setting_hides_names()
    {
        var admin = await factory.AdminClientAsync();
        var (owner, _, _) = await factory.CreateUserClientAsync("bien_tap");
        var (editor, editorId, _) = await factory.CreateUserClientAsync("bien_tap");
        var (reader, readerId, _) = await factory.CreateUserClientAsync("bien_tap");
        var ws = await StorageTests.PersonalWorkspaceAsync(owner);
        var file = (await StorageTests.UploadAsync(owner, ws, null, "ai-da-xem.png", StorageTests.Png)).GetProperty("fileId").GetGuid();
        var levels = (await (await owner.GetAsync("/api/v1/permission-levels")).ReadJsonAsync()).EnumerateArray()
            .ToDictionary(l => l.GetProperty("code").GetString()!, l => l.GetProperty("id").GetGuid());
        foreach (var (id, level) in new[] { (editorId, "editor"), (readerId, "viewer") })
            await (await owner.PostAsJsonAsync($"/api/v1/items/{file}/permissions",
                new { targets = new[] { new { kind = "user", id } }, levelId = levels[level], notify = false })).ReadJsonAsync();

        // Opening (recordView) counts; reading the info panel does not.
        (await reader.GetAsync($"/api/v1/files/{file}?recordView=true")).StatusCode.Should().Be(HttpStatusCode.OK);
        (await editor.GetAsync($"/api/v1/files/{file}")).StatusCode.Should().Be(HttpStatusCode.OK);

        var seen = await (await editor.GetAsync($"/api/v1/files/{file}/viewers")).ReadJsonAsync();
        seen.GetProperty("shown").GetBoolean().Should().BeTrue();
        var ids = seen.GetProperty("viewers").EnumerateArray().Select(v => v.GetProperty("userId").GetGuid()).ToList();
        ids.Should().Contain(readerId).And.NotContain(editorId);
        ids.IndexOf(readerId).Should().Be(0, "the reader opened it last");
        seen.GetProperty("total").GetInt32().Should().Be(ids.Count);

        (await reader.GetAsync($"/api/v1/files/{file}/viewers")).StatusCode.Should().Be(HttpStatusCode.Forbidden);

        // The organisation hides viewer names: the editor sees nothing.
        (await admin.PutAsJsonAsync("/api/v1/settings", new Dictionary<string, object> { ["share.show_file_viewers"] = false })).EnsureSuccessStatusCode();
        try
        {
            var hidden = await (await editor.GetAsync($"/api/v1/files/{file}/viewers")).ReadJsonAsync();
            hidden.GetProperty("shown").GetBoolean().Should().BeFalse();
            hidden.GetProperty("viewers").GetArrayLength().Should().Be(0);
        }
        finally
        {
            (await admin.PutAsJsonAsync("/api/v1/settings", new Dictionary<string, object> { ["share.show_file_viewers"] = true })).EnsureSuccessStatusCode();
        }
    }
}
