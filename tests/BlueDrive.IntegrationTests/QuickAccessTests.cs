using System.Net;
using System.Net.Http.Json;
using BlueDrive.IntegrationTests.Infrastructure;
using FluentAssertions;

namespace BlueDrive.IntegrationTests;

/// <summary>OD-167: groups pinned to Quick access, in pin order, only while the person can still open them.</summary>
[Collection(ApiCollection.Name)]
public class QuickAccessTests(ApiFactory factory)
{
    private static async Task<List<(Guid Id, string Name)>> ListAsync(HttpClient c) =>
        (await (await c.GetAsync("/api/v1/workspaces/quick-access")).ReadJsonAsync()).EnumerateArray()
            .Select(x => (x.GetProperty("workspaceId").GetGuid(), x.GetProperty("name").GetString()!)).ToList();

    [Fact]
    public async Task Pinned_groups_stay_in_order_and_drop_out_when_access_is_lost()
    {
        var (owner, _, _) = await factory.CreateUserClientAsync("bien_tap");
        var (member, memberId, _) = await factory.CreateUserClientAsync("bien_tap");
        var (outsider, _, _) = await factory.CreateUserClientAsync("bien_tap");
        var a = (await (await owner.PostAsJsonAsync("/api/v1/workspaces", new { name = "Nhóm truy cập nhanh A", type = "group" })).ReadJsonAsync()).GetProperty("id").GetGuid();
        var b = (await (await owner.PostAsJsonAsync("/api/v1/workspaces", new { name = "Nhóm truy cập nhanh B", type = "group" })).ReadJsonAsync()).GetProperty("id").GetGuid();
        foreach (var ws in new[] { a, b })
            (await owner.PostAsJsonAsync($"/api/v1/workspaces/{ws}/members", new { userIds = new[] { memberId }, role = "editor" })).IsSuccessStatusCode.Should().BeTrue();

        (await ListAsync(member)).Should().BeEmpty();
        (await member.PutAsJsonAsync($"/api/v1/workspaces/{b}/quick-access", new { pinned = true })).StatusCode.Should().Be(HttpStatusCode.NoContent);
        (await member.PutAsJsonAsync($"/api/v1/workspaces/{a}/quick-access", new { pinned = true })).StatusCode.Should().Be(HttpStatusCode.NoContent);
        // Pinning twice changes nothing.
        (await member.PutAsJsonAsync($"/api/v1/workspaces/{b}/quick-access", new { pinned = true })).StatusCode.Should().Be(HttpStatusCode.NoContent);
        (await ListAsync(member)).Select(x => x.Id).Should().Equal(b, a);
        (await ListAsync(owner)).Should().BeEmpty("pins are each person's own");

        // Someone outside a group cannot pin it (nor learn that it exists).
        (await outsider.PutAsJsonAsync($"/api/v1/workspaces/{a}/quick-access", new { pinned = true })).StatusCode.Should().Be(HttpStatusCode.NotFound);

        // Leaving a group takes it off the list; unpinning still works.
        (await owner.DeleteAsync($"/api/v1/workspaces/{b}/members/{memberId}")).IsSuccessStatusCode.Should().BeTrue();
        (await ListAsync(member)).Select(x => x.Id).Should().Equal(a);
        (await member.PutAsJsonAsync($"/api/v1/workspaces/{b}/quick-access", new { pinned = false })).StatusCode.Should().Be(HttpStatusCode.NoContent);
        (await member.PutAsJsonAsync($"/api/v1/workspaces/{a}/quick-access", new { pinned = false })).StatusCode.Should().Be(HttpStatusCode.NoContent);
        (await ListAsync(member)).Should().BeEmpty();
    }
}
