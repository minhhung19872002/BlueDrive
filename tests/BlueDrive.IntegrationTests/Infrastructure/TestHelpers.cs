using System.Collections.Concurrent;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using BlueDrive.Application.Abstractions;
using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;

namespace BlueDrive.IntegrationTests.Infrastructure;

public sealed class FakeEmailSender : IEmailSender
{
    public ConcurrentQueue<(string To, string Subject, string Body)> Sent { get; } = new();

    public Task SendAsync(string to, string subject, string htmlBody, CancellationToken ct = default)
    {
        Sent.Enqueue((to, subject, htmlBody));
        return Task.CompletedTask;
    }
}

public static class TestHelpers
{
    public static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public static async Task<JsonElement> ReadJsonAsync(this HttpResponseMessage res)
    {
        var text = await res.Content.ReadAsStringAsync();
        res.IsSuccessStatusCode.Should().BeTrue($"request should succeed but returned {(int)res.StatusCode}: {text}");
        return JsonDocument.Parse(string.IsNullOrEmpty(text) ? "{}" : text).RootElement.Clone();
    }

    public static HttpClient WithToken(this HttpClient client, string accessToken)
    {
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);
        return client;
    }

    /// <summary>The administrator of the served tenant (BlueID Drive.Admin + Site.Admin), signed in with a fresh token.</summary>
    public static async Task<HttpClient> AdminClientAsync(this ApiFactory factory)
    {
        var admin = factory.BearerClient(factory.Admin);
        // The first call copies the administrator into BlueDrive (the gate).
        await (await admin.GetAsync("/api/v1/auth/me")).ReadJsonAsync();
        return admin;
    }

    /// <summary>A security group at BlueID with these people, copied into BlueDrive by a directory round (groups are BlueID's since B3).</summary>
    public static async Task<Guid> CreateGroupAsync(this ApiFactory factory, string name, params Guid[] members)
    {
        var id = Guid.NewGuid();
        factory.BlueId.Directory.PutGroup(id, name);
        foreach (var m in members) factory.BlueId.Directory.AddMember(id, "user", m);
        await factory.SyncDirectoryAsync();
        return id;
    }

    /// <summary>Adds people to a BlueID group (then a directory round).</summary>
    public static async Task AddToGroupAsync(this ApiFactory factory, Guid group, params Guid[] members)
    {
        foreach (var m in members) factory.BlueId.Directory.AddMember(group, "user", m);
        await factory.SyncDirectoryAsync();
    }

    /// <summary>An organisational unit at BlueID, under a parent unit or at the top (then a directory round).</summary>
    public static async Task<Guid> CreateUnitAsync(this ApiFactory factory, string name, Guid? parent = null)
    {
        var id = Guid.NewGuid();
        factory.BlueId.Directory.PutUnit(id, parent, name);
        await factory.SyncDirectoryAsync();
        return id;
    }

    /// <summary>Places a person in a BlueID unit (then a directory round).</summary>
    public static async Task MoveToUnitAsync(this ApiFactory factory, Guid userId, Guid unit)
    {
        factory.BlueId.Directory.MoveUser(userId, unit);
        await factory.SyncDirectoryAsync();
    }

    public static Task SyncDirectoryAsync(this ApiFactory factory) =>
        factory.Services.GetRequiredService<BlueDrive.Api.Infrastructure.BlueIdDirectorySync>().RunOnceAsync(CancellationToken.None);

    /// <summary>
    /// A person of the served tenant with the given BlueDrive roles (step B9a): a BlueID member with both licences, copied into BlueDrive by
    /// their first call; the administrator gives the roles (step B3b). Returns their client, id and user name.
    /// </summary>
    public static async Task<(HttpClient Client, Guid UserId, string Username)> CreateUserClientAsync(this ApiFactory factory, params string[] roleCodes)
    {
        var member = FakeBlueId.Person.Member(["drive.standard", "site.standard"]);
        // Named as people created here used to be ("Người dùng <user name>"), which tests compare with.
        var person = member with { Name = "Người dùng " + member.Upn };
        var client = factory.BearerClient(person);
        await (await client.GetAsync("/api/v1/auth/me")).ReadJsonAsync();
        if (roleCodes.Length > 0)
        {
            var admin = await factory.AdminClientAsync();
            var roles = await (await admin.GetAsync("/api/v1/roles")).ReadJsonAsync();
            var roleIds = roles.EnumerateArray().Where(r => roleCodes.Contains(r.GetProperty("code").GetString())).Select(r => r.GetProperty("id").GetGuid()).ToList();
            roleIds.Should().HaveCount(roleCodes.Length, "every role code passed must exist ({0})", string.Join(", ", roleCodes));
            await (await admin.PutAsJsonAsync($"/api/v1/users/{person.Sub}/roles", new { roleIds })).ReadJsonAsync();
        }
        return (client, person.Sub, person.Upn);
    }
}
