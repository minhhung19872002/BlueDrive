using System.Net.Http.Json;
using BlueDrive.Application.Features.Storage;
using BlueDrive.IntegrationTests.Infrastructure;
using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;

namespace BlueDrive.IntegrationTests;

/// <summary>OD-178: many items deleted from someone's own files within an hour → one notice (app + email unless turned off), at most once a day.</summary>
[Collection(ApiCollection.Name)]
public class MassDeleteNoticeTests(ApiFactory factory)
{
    private async Task RunAsync()
    {
        using var scope = factory.Services.CreateScope();
        await scope.ServiceProvider.GetRequiredService<MassDeleteNoticeRunner>().RunAsync(DateTime.UtcNow, CancellationToken.None);
    }

    private static async Task DeleteFoldersAsync(HttpClient c, int count)
    {
        var ws = await StorageTests.PersonalWorkspaceAsync(c);
        var ids = new List<Guid>();
        for (var i = 0; i < count; i++)
            ids.Add((await (await c.PostAsJsonAsync("/api/v1/folders", new { workspaceId = ws, name = $"Xoá {i:D2}" })).ReadJsonAsync()).GetProperty("id").GetGuid());
        (await c.PostAsJsonAsync("/api/v1/items/delete", new { items = ids.Select(id => new { type = "folder", id }) })).EnsureSuccessStatusCode();
    }

    private static async Task<int> NoticesAsync(HttpClient c) =>
        (await (await c.GetAsync("/api/v1/notifications")).ReadJsonAsync()).GetProperty("items").EnumerateArray()
            .Count(n => n.GetProperty("type").GetString() == MassDeleteNoticeRunner.NotificationType);

    [Fact]
    public async Task Deleting_many_items_tells_the_owner_once_and_respects_the_email_choice()
    {
        var mail = factory.Services.GetRequiredService<RecordingUserEmailQueue>();
        var (many, manyId, _) = await factory.CreateUserClientAsync("bien_tap");
        var (quiet, quietId, _) = await factory.CreateUserClientAsync("bien_tap");
        var (few, fewId, _) = await factory.CreateUserClientAsync("bien_tap");
        (await (await quiet.PutAsJsonAsync("/api/v1/auth/me/notification-preferences", new { emailOnShare = true, emailOnMassDelete = false })).ReadJsonAsync())
            .GetProperty("emailOnMassDelete").GetBoolean().Should().BeFalse();

        await DeleteFoldersAsync(many, 50);
        await DeleteFoldersAsync(quiet, 50);
        await DeleteFoldersAsync(few, 10);
        await RunAsync();

        (await NoticesAsync(many)).Should().Be(1);
        mail.Queued.Where(m => m.UserId == manyId).Should().ContainSingle(m => m.Subject.StartsWith("50 items were deleted"));
        (await NoticesAsync(quiet)).Should().Be(1, "the in-app notice stays when the email is turned off");
        mail.Queued.Should().NotContain(m => m.UserId == quietId);
        (await NoticesAsync(few)).Should().Be(0);
        mail.Queued.Should().NotContain(m => m.UserId == fewId);

        // More deletions the same day do not repeat the notice.
        await DeleteFoldersAsync(many, 50);
        await RunAsync();
        (await NoticesAsync(many)).Should().Be(1);
        mail.Queued.Count(m => m.UserId == manyId).Should().Be(1);
    }
}
