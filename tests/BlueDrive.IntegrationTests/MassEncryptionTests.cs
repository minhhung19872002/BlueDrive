using System.Net.Http.Json;
using System.Text;
using BlueDrive.Application.Features.Storage;
using BlueDrive.IntegrationTests.Infrastructure;
using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;

namespace BlueDrive.IntegrationTests;

/// <summary>OD-184: many files encrypted within an hour → the owner and the administrators are told once, with the way to restore to the moment before.</summary>
[Collection(ApiCollection.Name)]
public class MassEncryptionTests(ApiFactory factory)
{
    private async Task RunAsync()
    {
        using var scope = factory.Services.CreateScope();
        await scope.ServiceProvider.GetRequiredService<MassEncryptionRunner>().RunAsync(DateTime.UtcNow, CancellationToken.None);
    }

    private static async Task<List<string>> LinksAsync(HttpClient c) =>
        (await (await c.GetAsync("/api/v1/notifications")).ReadJsonAsync()).GetProperty("items").EnumerateArray()
            .Where(n => n.GetProperty("type").GetString() == MassEncryptionRunner.NotificationType).Select(n => n.GetProperty("link").GetString()!).ToList();

    /// <summary>What a cipher leaves: no signature, control characters all over, no zero byte (a text file with one is refused before).</summary>
    private static byte[] Encrypted(int seed)
    {
        var bytes = new byte[200];
        new Random(seed).NextBytes(bytes);
        for (var i = 0; i < bytes.Length; i++) if (bytes[i] == 0 || i % 7 == 3) bytes[i] = 0x01;
        bytes[0] = 0xEE;
        return bytes;
    }

    [Fact]
    public async Task Many_encrypted_files_raise_one_alarm_that_leads_to_the_moment_before()
    {
        var mail = factory.Services.GetRequiredService<RecordingUserEmailQueue>();
        var (victim, victimId, _) = await factory.CreateUserClientAsync("bien_tap");
        var (normal, normalId, _) = await factory.CreateUserClientAsync("bien_tap");
        var ws = await StorageTests.PersonalWorkspaceAsync(victim);
        var normalWs = await StorageTests.PersonalWorkspaceAsync(normal);
        var texts = new List<(Guid Id, string Name)>();
        for (var i = 0; i < 12; i++)
            texts.Add(((await StorageTests.UploadAsync(victim, ws, null, $"note-{i}.txt", Encoding.UTF8.GetBytes($"Ghi chú số {i}, tiếng Việt có dấu"))).GetProperty("fileId").GetGuid(), $"note-{i}.txt"));
        var pictures = new List<(Guid Id, string Name)>();
        for (var i = 0; i < 8; i++)
            pictures.Add(((await StorageTests.UploadAsync(victim, ws, null, $"photo-{i}.png", StorageTests.Png)).GetProperty("fileId").GetGuid(), $"photo-{i}.png"));
        var began = DateTime.UtcNow;

        foreach (var (id, name) in texts) await StorageTests.UploadAsync(victim, ws, null, name, Encrypted(name.Length), target: id);
        // The encrypted picture is refused (no PNG signature); it counts all the same — once, however often the computer tries.
        foreach (var (id, name) in pictures.Take(7))
            for (var tries = 0; tries < 2; tries++)
                (await FluentActions.Awaiting(() => StorageTests.UploadAsync(victim, ws, null, name, Encrypted(3), target: id)).Should().ThrowAsync<Exception>()).Which.Should().NotBeNull();
        await RunAsync();
        (await LinksAsync(victim)).Should().BeEmpty("19 files are under the threshold");

        (await FluentActions.Awaiting(() => StorageTests.UploadAsync(victim, ws, null, "photo-7.png.locked", Encrypted(4))).Should().ThrowAsync<Exception>()).Which.Should().NotBeNull();
        // A normal day: many new versions of real text, one damaged picture.
        for (var i = 0; i < 25; i++)
        {
            var id = (await StorageTests.UploadAsync(normal, normalWs, null, $"báo cáo {i}.txt", "một"u8.ToArray())).GetProperty("fileId").GetGuid();
            await StorageTests.UploadAsync(normal, normalWs, null, $"báo cáo {i}.txt", Encoding.UTF8.GetBytes("đã sửa\tcột\r\n日本語"), target: id);
        }
        await RunAsync();
        await RunAsync();

        var link = (await LinksAsync(victim)).Should().ContainSingle().Subject;
        link.Should().StartWith($"/restore?workspace={ws}&reason=ransomware&at=");
        var at = DateTime.Parse(link[(link.IndexOf("at=", StringComparison.Ordinal) + 3)..]).ToUniversalTime();
        at.Should().BeCloseTo(began, TimeSpan.FromSeconds(10)).And.BeBefore(DateTime.UtcNow);
        mail.Queued.Should().ContainSingle(m => m.UserId == victimId && m.Subject == "Signs of ransomware in your files");
        (await LinksAsync(normal)).Should().BeEmpty();
        mail.Queued.Should().NotContain(m => m.UserId == normalId && m.Subject.StartsWith("Signs of"));
        var admin = await factory.AdminClientAsync();
        var alerts = (await (await admin.PostAsJsonAsync("/api/v1/alerts/search?pageSize=50", new { type = "mass_encryption" })).ReadJsonAsync()).GetProperty("items").EnumerateArray().ToList();
        alerts.Should().ContainSingle(a => a.GetProperty("relatedUserId").GetGuid() == victimId).Which.GetProperty("severity").GetString().Should().Be("critical");

        // The way back works.
        var run = await (await victim.PostAsJsonAsync($"/api/v1/workspaces/{ws}/point-restore", new { at = began })).ReadJsonAsync();
        run.GetProperty("failed").GetInt32().Should().Be(0);
        run.GetProperty("done").GetInt32().Should().Be(12);
    }
}
