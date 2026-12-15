using System.Net.Http.Json;
using BlueDrive.IntegrationTests.Infrastructure;
using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;

namespace BlueDrive.IntegrationTests;

/// <summary>OD-077: people of the organisation get an email when something is shared with them (not only the in-app notification).</summary>
[Collection(ApiCollection.Name)]
public class ShareEmailTests(ApiFactory factory)
{
    [Fact]
    public async Task Sharing_with_a_person_queues_an_english_email_unless_notify_is_off()
    {
        var admin = await factory.AdminClientAsync();
        var levels = (await (await admin.GetAsync("/api/v1/permission-levels")).ReadJsonAsync()).EnumerateArray()
            .ToDictionary(l => l.GetProperty("code").GetString()!, l => l.GetProperty("id").GetGuid());
        var (owner, _, _) = await factory.CreateUserClientAsync("bien_tap");
        var (_, readerId, _) = await factory.CreateUserClientAsync("bien_tap");
        var (_, quietId, _) = await factory.CreateUserClientAsync("bien_tap");
        var ws = await StorageTests.PersonalWorkspaceAsync(owner);
        var file = (await StorageTests.UploadAsync(owner, ws, null, "ke-hoach-chia-se.png", StorageTests.Png)).GetProperty("fileId").GetGuid();
        var queue = factory.Services.GetRequiredService<RecordingUserEmailQueue>();

        await (await owner.PostAsJsonAsync($"/api/v1/items/{file}/permissions",
            new { targets = new[] { new { kind = "user", id = readerId } }, levelId = levels["viewer"], notify = true, message = "Xem giúp <b>nhé</b>" })).ReadJsonAsync();
        await (await owner.PostAsJsonAsync($"/api/v1/items/{file}/permissions",
            new { targets = new[] { new { kind = "user", id = quietId } }, levelId = levels["editor"], notify = false })).ReadJsonAsync();

        var mail = queue.Queued.Should().ContainSingle(m => m.UserId == readerId).Subject;
        mail.Subject.Should().EndWith("shared the file \"ke-hoach-chia-se.png\" with you");
        mail.Body.Should().Contain("can view").And.Contain($"/files/{file}").And.Contain("&lt;b&gt;", "the message is HTML-encoded").And.NotContain("<b>nh");
        queue.Queued.Should().NotContain(m => m.UserId == quietId);
    }
}
