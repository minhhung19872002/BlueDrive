using System.Net;
using System.Net.Http.Json;
using System.Text;
using BlueDrive.Application.Features.Storage;
using BlueDrive.IntegrationTests.Infrastructure;
using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;

namespace BlueDrive.IntegrationTests;

/// <summary>SP-182: "Notify me" on a folder or library — what others change under it, to who may see it, in the app and by email.</summary>
[Collection(ApiCollection.Name)]
public class FolderAlertTests(ApiFactory factory)
{
    private async Task RunAsync(DateTime now)
    {
        using var scope = factory.Services.CreateScope();
        await scope.ServiceProvider.GetRequiredService<FolderAlertRunner>().RunAsync(now, CancellationToken.None);
    }

    [Fact]
    public async Task Changes_by_others_under_the_folder_are_sent_to_who_may_see_them()
    {
        var (owner, ownerId, _) = await factory.CreateUserClientAsync("bien_tap");
        var ws = await StorageTests.PersonalWorkspaceAsync(owner);
        var folder = (await (await owner.PostAsJsonAsync("/api/v1/folders", new { workspaceId = ws, name = "Theo dõi" })).ReadJsonAsync()).GetProperty("id").GetGuid();
        var other = (await (await owner.PostAsJsonAsync("/api/v1/folders", new { workspaceId = ws, name = "Khác" })).ReadJsonAsync()).GetProperty("id").GetGuid();
        var (watcher, watcherId, _) = await factory.CreateUserClientAsync("bien_tap");
        var levels = (await (await owner.GetAsync("/api/v1/permission-levels")).ReadJsonAsync()).EnumerateArray().ToDictionary(l => l.GetProperty("code").GetString()!, l => l.GetProperty("id").GetGuid());
        (await owner.PostAsJsonAsync($"/api/v1/items/{folder}/permissions", new { targets = new[] { new { kind = "user", id = watcherId } }, levelId = levels["viewer"], notify = false }))
            .EnsureSuccessStatusCode();

        (await (await watcher.GetAsync($"/api/v1/workspaces/{ws}/alert?folderId={folder}")).ReadJsonAsync()).GetProperty("on").GetBoolean().Should().BeFalse();
        var on = await watcher.PutAsJsonAsync($"/api/v1/workspaces/{ws}/alert", new { folderId = folder, on = true, frequency = "immediate" });
        on.StatusCode.Should().Be(HttpStatusCode.OK, await on.Content.ReadAsStringAsync());
        // Someone who cannot see a folder cannot watch it.
        (await watcher.PutAsJsonAsync($"/api/v1/workspaces/{ws}/alert", new { folderId = other, on = true, frequency = "immediate" })).StatusCode.Should().Be(HttpStatusCode.NotFound);

        await StorageTests.UploadAsync(owner, ws, folder, "bao-cao-thang.txt", Encoding.UTF8.GetBytes("x"));
        await StorageTests.UploadAsync(owner, ws, other, "khong-lien-quan.txt", Encoding.UTF8.GetBytes("x"));
        await RunAsync(DateTime.UtcNow);

        var notes = (await (await watcher.GetAsync("/api/v1/notifications")).ReadJsonAsync()).GetProperty("items").EnumerateArray()
            .Where(n => n.GetProperty("type").GetString() == "folder_alert").ToList();
        notes.Should().ContainSingle();
        notes[0].GetProperty("title").GetString().Should().Contain("bao-cao-thang.txt");
        var mail = factory.Services.GetRequiredService<RecordingUserEmailQueue>().Queued.Where(m => m.UserId == watcherId).ToList();
        mail.Should().ContainSingle();
        mail[0].Subject.Should().Contain("bao-cao-thang.txt");
        mail[0].Body.Should().NotContain("khong-lien-quan");

        // Nothing new, nothing sent; one's own changes are not news to oneself.
        await RunAsync(DateTime.UtcNow);
        factory.Services.GetRequiredService<RecordingUserEmailQueue>().Queued.Count(m => m.UserId == watcherId).Should().Be(1);
        (await owner.PutAsJsonAsync($"/api/v1/workspaces/{ws}/alert", new { folderId = folder, on = true, frequency = "immediate" })).EnsureSuccessStatusCode();
        await StorageTests.UploadAsync(owner, ws, folder, "cua-toi.txt", Encoding.UTF8.GetBytes("x"));
        await RunAsync(DateTime.UtcNow);
        factory.Services.GetRequiredService<RecordingUserEmailQueue>().Queued.Should().NotContain(m => m.UserId == ownerId && m.Subject.Contains("cua-toi"));

        // Turned off: no more.
        (await watcher.PutAsJsonAsync($"/api/v1/workspaces/{ws}/alert", new { folderId = folder, on = false, frequency = "immediate" })).EnsureSuccessStatusCode();
        await StorageTests.UploadAsync(owner, ws, folder, "sau-khi-tat.txt", Encoding.UTF8.GetBytes("x"));
        await RunAsync(DateTime.UtcNow);
        factory.Services.GetRequiredService<RecordingUserEmailQueue>().Queued.Should().NotContain(m => m.UserId == watcherId && m.Subject.Contains("sau-khi-tat"));
    }

    [Fact]
    public async Task A_daily_summary_waits_a_day_and_then_lists_every_change()
    {
        var (owner, _, _) = await factory.CreateUserClientAsync("bien_tap");
        var ws = await StorageTests.PersonalWorkspaceAsync(owner);
        var folder = (await (await owner.PostAsJsonAsync("/api/v1/folders", new { workspaceId = ws, name = "Hằng ngày" })).ReadJsonAsync()).GetProperty("id").GetGuid();
        var (watcher, watcherId, _) = await factory.CreateUserClientAsync("bien_tap");
        var levels = (await (await owner.GetAsync("/api/v1/permission-levels")).ReadJsonAsync()).EnumerateArray().ToDictionary(l => l.GetProperty("code").GetString()!, l => l.GetProperty("id").GetGuid());
        (await owner.PostAsJsonAsync($"/api/v1/items/{folder}/permissions", new { targets = new[] { new { kind = "user", id = watcherId } }, levelId = levels["viewer"], notify = false }))
            .EnsureSuccessStatusCode();
        (await watcher.PutAsJsonAsync($"/api/v1/workspaces/{ws}/alert", new { folderId = folder, on = true, frequency = "daily" })).EnsureSuccessStatusCode();

        await StorageTests.UploadAsync(owner, ws, folder, "mot.txt", Encoding.UTF8.GetBytes("x"));
        await StorageTests.UploadAsync(owner, ws, folder, "hai.txt", Encoding.UTF8.GetBytes("x"));
        await RunAsync(DateTime.UtcNow);
        factory.Services.GetRequiredService<RecordingUserEmailQueue>().Queued.Should().NotContain(m => m.UserId == watcherId, "a daily summary goes once a day");

        await RunAsync(DateTime.UtcNow.AddDays(1));
        var mail = factory.Services.GetRequiredService<RecordingUserEmailQueue>().Queued.Where(m => m.UserId == watcherId).ToList();
        mail.Should().ContainSingle();
        mail[0].Subject.Should().Contain("2 files");
        mail[0].Body.Should().Contain("mot.txt").And.Contain("hai.txt");
    }
}
