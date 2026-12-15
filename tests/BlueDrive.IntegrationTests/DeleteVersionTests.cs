using System.Net;
using System.Text;
using BlueDrive.IntegrationTests.Infrastructure;
using FluentAssertions;

namespace BlueDrive.IntegrationTests;

/// <summary>OD-094: delete one old version from the history; the current one cannot go, and only editors may.</summary>
[Collection(ApiCollection.Name)]
public class DeleteVersionTests(ApiFactory factory)
{
    [Fact]
    public async Task One_old_version_goes_and_gives_its_space_back()
    {
        var (c, _, _) = await factory.CreateUserClientAsync("bien_tap");
        var ws = await StorageTests.PersonalWorkspaceAsync(c);
        var file = (await StorageTests.UploadAsync(c, ws, null, "ban-thao.txt", Encoding.UTF8.GetBytes("mot"))).GetProperty("fileId").GetGuid();
        await StorageTests.UploadAsync(c, ws, null, "ban-thao.txt", Encoding.UTF8.GetBytes("hai hai"), target: file);
        await StorageTests.UploadAsync(c, ws, null, "ban-thao.txt", Encoding.UTF8.GetBytes("ba ba ba"), target: file);
        var versions = (await (await c.GetAsync($"/api/v1/files/{file}/versions")).ReadJsonAsync()).EnumerateArray().ToList();
        versions.Should().HaveCount(3);
        var current = versions.Single(v => v.GetProperty("isCurrent").GetBoolean()).GetProperty("id").GetGuid();
        var old = versions.Where(v => !v.GetProperty("isCurrent").GetBoolean()).OrderBy(v => v.GetProperty("versionNo").GetInt32()).ToList();
        var used = (await (await c.GetAsync("/api/v1/auth/me")).ReadJsonAsync()).GetProperty("usedBytes").GetInt64();

        // Someone without edit rights on the file cannot delete.
        var (other, _, _) = await factory.CreateUserClientAsync("bien_tap");
        (await other.DeleteAsync($"/api/v1/files/{file}/versions/{old[0].GetProperty("id").GetGuid()}")).IsSuccessStatusCode.Should().BeFalse();

        var r = await c.DeleteAsync($"/api/v1/files/{file}/versions/{old[0].GetProperty("id").GetGuid()}");
        r.StatusCode.Should().Be(HttpStatusCode.OK, await r.Content.ReadAsStringAsync());
        (await r.ReadJsonAsync()).GetProperty("freedBytes").GetInt64().Should().Be(3);
        (await (await c.GetAsync($"/api/v1/files/{file}/versions")).ReadJsonAsync()).EnumerateArray().Select(v => v.GetProperty("id").GetGuid())
            .Should().HaveCount(2).And.NotContain(old[0].GetProperty("id").GetGuid());
        (await (await c.GetAsync("/api/v1/auth/me")).ReadJsonAsync()).GetProperty("usedBytes").GetInt64().Should().Be(used - 3);

        (await c.DeleteAsync($"/api/v1/files/{file}/versions/{current}")).StatusCode.Should().Be(HttpStatusCode.BadRequest, "the current version stays");
        (await c.DeleteAsync($"/api/v1/files/{file}/versions/{Guid.NewGuid()}")).StatusCode.Should().Be(HttpStatusCode.NotFound);
    }
}
