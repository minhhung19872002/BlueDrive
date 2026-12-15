using System.Net.Http.Json;
using System.Text;
using BlueDrive.Application.Features.Storage;
using BlueDrive.IntegrationTests.Infrastructure;
using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;

namespace BlueDrive.IntegrationTests;

/// <summary>OD-170: someone else saves a new version of a file in my files → I hear about it (app + email unless turned off), once a day per file.</summary>
[Collection(ApiCollection.Name)]
public class SharedEditNoticeTests(ApiFactory factory)
{
    private async Task RunAsync()
    {
        using var scope = factory.Services.CreateScope();
        await scope.ServiceProvider.GetRequiredService<SharedEditNoticeRunner>().RunAsync(DateTime.UtcNow, CancellationToken.None);
    }

    private static async Task<List<string>> NoticesAsync(HttpClient c) =>
        (await (await c.GetAsync("/api/v1/notifications")).ReadJsonAsync()).GetProperty("items").EnumerateArray()
            .Where(n => n.GetProperty("type").GetString() == SharedEditNoticeRunner.NotificationType).Select(n => n.GetProperty("title").GetString()!).ToList();

    [Fact]
    public async Task An_edit_by_someone_else_is_told_to_the_owner_once()
    {
        var mail = factory.Services.GetRequiredService<RecordingUserEmailQueue>();
        var (owner, ownerId, _) = await factory.CreateUserClientAsync("bien_tap");
        var (editor, editorId, _) = await factory.CreateUserClientAsync("bien_tap");
        var ws = await StorageTests.PersonalWorkspaceAsync(owner);
        var file = (await StorageTests.UploadAsync(owner, ws, null, "ke-hoach-chung.txt", Encoding.UTF8.GetBytes("v1"))).GetProperty("fileId").GetGuid();
        var levels = (await (await owner.GetAsync("/api/v1/permission-levels")).ReadJsonAsync()).EnumerateArray().ToDictionary(l => l.GetProperty("code").GetString()!, l => l.GetProperty("id").GetGuid());
        (await owner.PostAsJsonAsync($"/api/v1/items/{file}/permissions", new { targets = new[] { new { kind = "user", id = editorId } }, levelId = levels["editor"], notify = false }))
            .EnsureSuccessStatusCode();

        // The owner's own new version is not news to them.
        await StorageTests.UploadAsync(owner, ws, null, "ke-hoach-chung.txt", Encoding.UTF8.GetBytes("v2"), target: file);
        await RunAsync();
        (await NoticesAsync(owner)).Should().BeEmpty();

        var v3 = await StorageTests.UploadAsync(editor, ws, null, "ke-hoach-chung.txt", Encoding.UTF8.GetBytes("v3"), target: file);
        v3.GetProperty("fileId").GetGuid().Should().Be(file);
        await RunAsync();
        (await NoticesAsync(owner)).Should().ContainSingle().Which.Should().Contain("ke-hoach-chung.txt");
        mail.Queued.Where(m => m.UserId == ownerId).Should().ContainSingle(m => m.Subject.Contains("edited \"ke-hoach-chung.txt\""));
        (await NoticesAsync(editor)).Should().BeEmpty();

        // Another edit the same day: no second notice.
        await StorageTests.UploadAsync(editor, ws, null, "ke-hoach-chung.txt", Encoding.UTF8.GetBytes("v4"), target: file);
        await RunAsync();
        (await NoticesAsync(owner)).Should().ContainSingle();
        mail.Queued.Count(m => m.UserId == ownerId && m.Subject.Contains("ke-hoach-chung.txt")).Should().Be(1);
    }
}
