using System.Net;
using System.Net.Http.Json;
using System.Text;
using BlueDrive.IntegrationTests.Infrastructure;
using FluentAssertions;

namespace BlueDrive.IntegrationTests;

/// <summary>OD-038: before uploading, the web asks which names are taken in the folder (Replace / Keep both / Skip).</summary>
[Collection(ApiCollection.Name)]
public class UploadConflictTests(ApiFactory factory)
{
    [Fact]
    public async Task Taken_names_are_reported_case_insensitively_and_replace_adds_a_version()
    {
        var (c, _, _) = await factory.CreateUserClientAsync("bien_tap");
        var ws = await StorageTests.PersonalWorkspaceAsync(c);
        var folder = (await (await c.PostAsJsonAsync("/api/v1/folders", new { workspaceId = ws, name = "Trùng tên" })).ReadJsonAsync()).GetProperty("id").GetGuid();
        var existing = (await StorageTests.UploadAsync(c, ws, folder, "Báo cáo.txt", Encoding.UTF8.GetBytes("v1"))).GetProperty("fileId").GetGuid();
        // A file of the same name elsewhere (the root) is no conflict for this folder.
        await StorageTests.UploadAsync(c, ws, null, "khac.txt", Encoding.UTF8.GetBytes("x"));

        var res = await c.PostAsJsonAsync($"/api/v1/workspaces/{ws}/upload-conflicts", new { folderId = folder, names = new[] { "BÁO CÁO.txt", "khac.txt", "mới.txt" } });
        res.StatusCode.Should().Be(HttpStatusCode.OK, await res.Content.ReadAsStringAsync());
        var conflicts = (await res.ReadJsonAsync()).EnumerateArray().ToList();
        conflicts.Should().ContainSingle();
        conflicts[0].GetProperty("name").GetString().Should().Be("Báo cáo.txt");
        conflicts[0].GetProperty("fileId").GetGuid().Should().Be(existing);
        conflicts[0].GetProperty("canReplace").GetBoolean().Should().BeTrue();

        // "Replace" = a new version of that file (same id), not a "Báo cáo (1).txt".
        var replaced = await StorageTests.UploadAsync(c, ws, folder, "Báo cáo.txt", Encoding.UTF8.GetBytes("v2"), target: existing);
        replaced.GetProperty("fileId").GetGuid().Should().Be(existing);
        (await (await c.GetAsync($"/api/v1/files/{existing}/versions")).ReadJsonAsync()).GetArrayLength().Should().Be(2);
    }

    [Fact]
    public async Task Only_people_who_may_upload_there_can_ask()
    {
        var (owner, _, _) = await factory.CreateUserClientAsync("bien_tap");
        var ws = await StorageTests.PersonalWorkspaceAsync(owner);
        var (other, _, _) = await factory.CreateUserClientAsync("bien_tap");
        var res = await other.PostAsJsonAsync($"/api/v1/workspaces/{ws}/upload-conflicts", new { folderId = (Guid?)null, names = new[] { "a.txt" } });
        res.StatusCode.Should().Be(HttpStatusCode.NotFound);
        var tooMany = await owner.PostAsJsonAsync($"/api/v1/workspaces/{ws}/upload-conflicts", new { folderId = (Guid?)null, names = Enumerable.Range(0, 1001).Select(i => $"{i}.txt") });
        tooMany.StatusCode.Should().Be(HttpStatusCode.BadRequest);
    }
}
