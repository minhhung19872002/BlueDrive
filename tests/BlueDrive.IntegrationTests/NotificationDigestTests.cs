using System.Net.Http.Json;
using BlueDrive.Application.Abstractions;
using BlueDrive.Application.Features.Settings;
using BlueDrive.IntegrationTests.Infrastructure;
using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;

namespace BlueDrive.IntegrationTests;

/// <summary>OD-171: a morning email of the notifications not read yet, for the people who turned it on.</summary>
[Collection(ApiCollection.Name)]
public class NotificationDigestTests(ApiFactory factory)
{
    private async Task<int> RunAsync(DateTime now)
    {
        using var scope = factory.Services.CreateScope();
        return await scope.ServiceProvider.GetRequiredService<NotificationDigestRunner>().RunAsync(now, CancellationToken.None);
    }

    private async Task NotifyAsync(Guid user, string title, string? link = null)
    {
        using var scope = factory.Services.CreateScope();
        await scope.ServiceProvider.GetRequiredService<IUserNotifier>().NotifyUserAsync(user, "test", title, null, link, CancellationToken.None);
    }

    [Fact]
    public async Task People_who_turned_it_on_get_one_summary_of_what_they_have_not_read()
    {
        var mail = factory.Services.GetRequiredService<RecordingUserEmailQueue>();
        var (reader, readerId, _) = await factory.CreateUserClientAsync("bien_tap");
        var (_, quietId, _) = await factory.CreateUserClientAsync("bien_tap");

        var prefs = await (await reader.GetAsync("/api/v1/auth/me/notification-preferences")).ReadJsonAsync();
        prefs.GetProperty("dailyDigest").GetBoolean().Should().BeFalse("the summary is off until the person turns it on");
        (await (await reader.PutAsJsonAsync("/api/v1/auth/me/notification-preferences",
                new { emailOnShare = true, emailOnMassDelete = true, emailOnSharedEdit = true, dailyDigest = true })).ReadJsonAsync())
            .GetProperty("dailyDigest").GetBoolean().Should().BeTrue();
        // A client that does not know the setting leaves it as it is.
        (await (await reader.PutAsJsonAsync("/api/v1/auth/me/notification-preferences", new { emailOnShare = true })).ReadJsonAsync())
            .GetProperty("dailyDigest").GetBoolean().Should().BeTrue();

        await NotifyAsync(readerId, "Lan đã chia sẻ \"Kế hoạch 2026.docx\"", "/files/" + Guid.NewGuid());
        await NotifyAsync(readerId, "Đã đọc rồi");
        await NotifyAsync(quietId, "Không ai hỏi");
        var notes = (await (await reader.GetAsync("/api/v1/notifications")).ReadJsonAsync()).GetProperty("items").EnumerateArray().ToList();
        var read = notes.Single(n => n.GetProperty("title").GetString() == "Đã đọc rồi").GetProperty("id").GetGuid();
        (await reader.PostAsJsonAsync("/api/v1/notifications/mark-read", new[] { read })).EnsureSuccessStatusCode();

        var now = DateTime.UtcNow.AddSeconds(5);
        await RunAsync(now);
        var digest = mail.Queued.Where(m => m.UserId == readerId && m.Subject.StartsWith("Your BlueDrive summary")).Should().ContainSingle().Subject;
        digest.Subject.Should().EndWith("1 new notification");
        digest.Body.Should().Contain("Kế hoạch 2026.docx").And.Contain("/files/").And.NotContain("Đã đọc rồi");
        mail.Queued.Should().NotContain(m => m.UserId == quietId && m.Subject.StartsWith("Your BlueDrive summary"));

        // Run again the same morning: nothing more. The next day, nothing new to say: no email.
        await RunAsync(now.AddMinutes(30));
        await RunAsync(now.AddDays(1));
        mail.Queued.Count(m => m.UserId == readerId && m.Subject.StartsWith("Your BlueDrive summary")).Should().Be(1);
    }
}
