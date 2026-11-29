using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using BlueDrive.Domain.Entities;
using BlueDrive.Domain.Enums;
using BlueDrive.Infrastructure.Persistence;
using BlueDrive.IntegrationTests.Infrastructure;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace BlueDrive.IntegrationTests;

/// <summary>BlueSite Phase 8: analytics (spec 6.9, 6.2.11; S-211, S-901, S-902).</summary>
[Collection(ApiCollection.Name)]
public class AnalyticsTests(ApiFactory factory)
{
    private const string ReaderLevel = "0193f000-0000-7000-8000-000000000006";

    private static async Task<Guid> ViewAsync(HttpClient c, Guid page, string device = "desktop")
    {
        var r = await c.PostAsJsonAsync($"/api/v1/pages/{page}/views", new { device });
        r.StatusCode.Should().Be(HttpStatusCode.OK, await r.Content.ReadAsStringAsync());
        return (await r.ReadJsonAsync()).GetProperty("id").GetGuid();
    }

    [Fact]
    public async Task Site_and_page_usage_is_recomputed_from_raw_views_and_trimmed()
    {
        await SiteTests.EnableSitesAsync(factory);
        var admin = await factory.AdminClientAsync();
        var (owner, _, _) = await factory.CreateUserClientAsync("bien_tap");
        var (reader, readerId, _) = await factory.CreateUserClientAsync("chi_xem");
        var site = await SiteTests.CreateSiteAsync(owner, "Phân tích thử");
        var siteId = site.GetProperty("id").GetGuid();
        var spaceId = site.GetProperty("spaceId").GetGuid();
        (await owner.PostAsJsonAsync($"/api/v1/items/{spaceId}/permissions",
            new { targets = new[] { new { kind = "user", id = readerId } }, levelId = ReaderLevel, notify = false })).IsSuccessStatusCode.Should().BeTrue();
        var news = await NewsTests.PublishNewsAsync(owner, siteId, "Tin đọc nhiều");
        var hidden = await NewsTests.PublishNewsAsync(owner, siteId, "Tin riêng");

        // Today: three views (two people, one on a phone) and a reading time.
        var first = await ViewAsync(reader, news);
        await ViewAsync(reader, news, "mobile");
        await ViewAsync(owner, news);
        await ViewAsync(owner, hidden);
        (await reader.PostAsJsonAsync($"/api/v1/page-views/{first}/read-time", new { seconds = 95 })).StatusCode.Should().Be(HttpStatusCode.NoContent);
        (await reader.PostAsJsonAsync($"/api/v1/page-views/{first}/read-time", new { seconds = 95 })).StatusCode.Should().Be(HttpStatusCode.NotFound, "only once");
        (await owner.PostAsJsonAsync($"/api/v1/page-views/{Guid.NewGuid()}/read-time", new { seconds = 5 })).StatusCode.Should().Be(HttpStatusCode.NotFound);

        // Five days ago: raw views written directly (the API records only now), then the daily rows are recomputed.
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var old = DateTime.UtcNow.AddDays(-5);
            for (var i = 0; i < 4; i++)
                db.PageViews.Add(new PageView { PageId = news, SiteId = siteId, UserId = readerId, ViewedAt = old.AddMinutes(i), Device = ViewDevice.Desktop, DurationBucket = 3 });
            await db.SaveChangesAsync();
        }
        (await owner.PostAsync("/api/v1/sites/analytics/recompute?days=30", null)).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await admin.PostAsync("/api/v1/sites/analytics/recompute?days=30", null)).IsSuccessStatusCode.Should().BeTrue();
        // Recomputing twice gives the same figures (rebuilt, not added up).
        (await admin.PostAsync("/api/v1/sites/analytics/recompute?days=30", null)).IsSuccessStatusCode.Should().BeTrue();

        var a = await (await owner.GetAsync($"/api/v1/sites/{siteId}/analytics?days=30")).ReadJsonAsync();
        var totals = a.GetProperty("totals");
        totals.GetProperty("views").GetInt64().Should().Be(8);
        totals.GetProperty("uniqueViewers").GetInt64().Should().Be(2);
        totals.GetProperty("mobileViews").GetInt64().Should().Be(1);
        totals.GetProperty("averageReadSeconds").GetDouble().Should().BeApproximately((4 * 35 + 95) / 5.0, 0.6);
        a.GetProperty("trend").GetArrayLength().Should().Be(30);
        a.GetProperty("trend").EnumerateArray().Sum(d => d.GetProperty("views").GetInt64()).Should().Be(8);
        a.GetProperty("hours").EnumerateArray().Sum(h => h.GetProperty("views").GetInt64()).Should().Be(8);
        var top = a.GetProperty("topNews").EnumerateArray().ToList();
        top[0].GetProperty("id").GetGuid().Should().Be(news);
        top[0].GetProperty("views").GetInt64().Should().Be(7);

        // Popular content is trimmed for the reader of the report.
        (await owner.PostAsync($"/api/v1/items/{hidden}/inheritance?copy=false", null)).IsSuccessStatusCode.Should().BeTrue();
        (await owner.GetAsync($"/api/v1/sites/{siteId}/analytics?days=7")).IsSuccessStatusCode.Should().BeTrue();
        (await reader.GetAsync($"/api/v1/sites/{siteId}/analytics?days=30")).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await owner.GetAsync($"/api/v1/sites/{siteId}/analytics?days=12")).StatusCode.Should().Be(HttpStatusCode.BadRequest);

        var page = await (await owner.GetAsync($"/api/v1/pages/{news}/analytics?days=7")).ReadJsonAsync();
        page.GetProperty("totals").GetProperty("views").GetInt64().Should().Be(7);
        page.GetProperty("totals").GetProperty("uniqueViewers").GetInt64().Should().Be(2);
        (await reader.GetAsync($"/api/v1/pages/{news}/analytics?days=7")).StatusCode.Should().Be(HttpStatusCode.Forbidden);

        // Files of the site's libraries opened in the viewer are counted as file views.
        var file = await StorageTests.UploadAsync(owner, spaceId, null, "bao-cao.txt", "nội dung"u8.ToArray());
        var fileId = file.GetProperty("fileId").GetGuid();
        (await reader.GetAsync($"/api/v1/files/{fileId}?recordView=true")).IsSuccessStatusCode.Should().BeTrue();
        (await reader.GetAsync($"/api/v1/files/{fileId}?recordView=true")).IsSuccessStatusCode.Should().BeTrue();
        var files = (await (await owner.GetAsync($"/api/v1/sites/{siteId}/analytics?days=7")).ReadJsonAsync()).GetProperty("topFiles").EnumerateArray().ToList();
        files.Should().ContainSingle(f => f.GetProperty("id").GetGuid() == fileId && f.GetProperty("views").GetInt64() == 2 && f.GetProperty("uniqueViewers").GetInt64() == 1);
    }

    [Fact]
    public async Task Counts_only_when_the_tenant_does_not_keep_viewer_names()
    {
        await SiteTests.EnableSitesAsync(factory);
        var admin = await factory.AdminClientAsync();
        var (owner, _, _) = await factory.CreateUserClientAsync("bien_tap");
        var site = await SiteTests.CreateSiteAsync(owner, "Riêng tư thử");
        var siteId = site.GetProperty("id").GetGuid();
        var news = await NewsTests.PublishNewsAsync(owner, siteId, "Tin ẩn danh");
        (await admin.PutAsJsonAsync("/api/v1/settings", new Dictionary<string, object> { ["bluesite.track_viewers"] = false })).IsSuccessStatusCode.Should().BeTrue();
        try
        {
            var view = await ViewAsync(owner, news);
            using (var scope = factory.Services.CreateScope())
                (await scope.ServiceProvider.GetRequiredService<AppDbContext>().PageViews.Where(v => v.Id == view).Select(v => v.UserId).SingleAsync()).Should().BeNull();
            var a = await (await owner.GetAsync($"/api/v1/pages/{news}/analytics?days=7")).ReadJsonAsync();
            a.GetProperty("viewersTracked").GetBoolean().Should().BeFalse();
            a.GetProperty("totals").GetProperty("views").GetInt64().Should().Be(1);
            a.GetProperty("totals").GetProperty("uniqueViewers").ValueKind.Should().Be(JsonValueKind.Null);
        }
        finally
        {
            (await admin.PutAsJsonAsync("/api/v1/settings", new Dictionary<string, object> { ["bluesite.track_viewers"] = true })).IsSuccessStatusCode.Should().BeTrue();
        }
    }
}
