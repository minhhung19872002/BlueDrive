using System.Net;
using System.Net.Http.Json;
using BlueDrive.Application.Features.Pages;
using BlueDrive.Infrastructure.Persistence;
using BlueDrive.IntegrationTests.Infrastructure;
using FluentAssertions;
using MediatR;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace BlueDrive.IntegrationTests;

/// <summary>SP-149: the automatic news digest — sent when due with the news since the last one, each person only what they can open.</summary>
[Collection(ApiCollection.Name)]
public class NewsDigestScheduleTests(ApiFactory factory)
{
    private const string ReaderLevel = "0193f000-0000-7000-8000-000000000006";

    private async Task<int> RunDueAsync(Guid siteId)
    {
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        await db.NewsDigestSchedules.Where(s => s.SiteId == siteId).ExecuteUpdateAsync(u => u.SetProperty(s => s.NextRunAt, DateTime.UtcNow.AddMinutes(-1)));
        return await scope.ServiceProvider.GetRequiredService<ISender>().Send(new RunNewsDigestSchedulesCommand());
    }

    [Fact]
    public void Digests_go_out_at_eight_in_the_morning_Vietnam_time()
    {
        // 2026-12-16 is a Wednesday. 01:00 UTC is 08:00 in Vietnam.
        var wednesdayNoon = new DateTime(2026, 12, 16, 5, 0, 0, DateTimeKind.Utc);
        NewsDigestTiming.NextRun(wednesdayNoon, "daily", 1).Should().Be(new DateTime(2026, 12, 17, 1, 0, 0, DateTimeKind.Utc));
        NewsDigestTiming.NextRun(wednesdayNoon, "weekly", 1).Should().Be(new DateTime(2026, 12, 21, 1, 0, 0, DateTimeKind.Utc));
        NewsDigestTiming.NextRun(new DateTime(2026, 12, 16, 0, 30, 0, DateTimeKind.Utc), "daily", 1).Should().Be(new DateTime(2026, 12, 16, 1, 0, 0, DateTimeKind.Utc));
    }

    [Fact]
    public async Task A_scheduled_digest_sends_new_news_once_and_only_to_those_who_can_open_it()
    {
        await SiteTests.EnableSitesAsync(factory);
        var (owner, _, _) = await factory.CreateUserClientAsync("bien_tap");
        var (reader, readerId, readerName) = await factory.CreateUserClientAsync("chi_xem");
        var (_, outsiderId, outsiderName) = await factory.CreateUserClientAsync("chi_xem");
        var site = await SiteTests.CreateSiteAsync(owner, "Bản tin tự động");
        var siteId = site.GetProperty("id").GetGuid();
        (await owner.PostAsJsonAsync($"/api/v1/items/{site.GetProperty("spaceId").GetGuid()}/permissions",
            new { targets = new[] { new { kind = "user", id = readerId } }, levelId = ReaderLevel, notify = false })).IsSuccessStatusCode.Should().BeTrue();
        var url = $"/api/v1/sites/{siteId}/news-digest-schedule";

        (await owner.GetAsync(url)).StatusCode.Should().Be(HttpStatusCode.NoContent);
        var body = new { enabled = true, frequency = "weekly", dayOfWeek = 1, subject = "Tin trong tuần", intro = "Chào cả nhà", userIds = new[] { readerId, outsiderId } };
        (await reader.PutAsJsonAsync(url, body)).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await owner.PutAsJsonAsync(url, body with { frequency = "hourly" })).StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await owner.PutAsJsonAsync(url, body with { userIds = Array.Empty<Guid>() })).StatusCode.Should().Be(HttpStatusCode.BadRequest);
        var saved = await (await owner.PutAsJsonAsync(url, body)).ReadJsonAsync();
        saved.GetProperty("nextRunAt").GetDateTime().Should().BeAfter(DateTime.UtcNow);
        saved.GetProperty("users").EnumerateArray().Select(u => u.GetProperty("username").GetString()).Should().BeEquivalentTo(readerName, outsiderName);
        (await owner.GetAsync(url)).StatusCode.Should().Be(HttpStatusCode.OK);

        var mail = factory.Services.GetRequiredService<FakeEmailSender>();
        await NewsTests.PublishNewsAsync(owner, siteId, "Lịch trực Tết");
        var before = mail.Sent.Count;
        (await RunDueAsync(siteId)).Should().BeGreaterThanOrEqualTo(1);
        var sent = mail.Sent.Skip(before).Where(m => m.Subject == "Tin trong tuần").ToList();
        sent.Should().ContainSingle(m => m.To == readerName).Which.Body.Should().Contain("Lịch trực Tết").And.Contain("Ch&#224;o c");
        sent.Should().NotContain(m => m.To == outsiderName);

        // Nothing new since: due again, but no mail.
        before = mail.Sent.Count;
        await RunDueAsync(siteId);
        mail.Sent.Skip(before).Should().NotContain(m => m.Subject == "Tin trong tuần");
        var after = await (await owner.GetAsync(url)).ReadJsonAsync();
        after.GetProperty("lastSentAt").ValueKind.Should().NotBe(System.Text.Json.JsonValueKind.Null);
        after.GetProperty("nextRunAt").GetDateTime().Should().BeAfter(DateTime.UtcNow);

        // Turned off: no more digests.
        (await owner.PutAsJsonAsync(url, body with { enabled = false })).EnsureSuccessStatusCode();
        await NewsTests.PublishNewsAsync(owner, siteId, "Tin sau khi tắt");
        before = mail.Sent.Count;
        await RunDueAsync(siteId);
        mail.Sent.Skip(before).Should().NotContain(m => m.Subject == "Tin trong tuần");
    }
}
