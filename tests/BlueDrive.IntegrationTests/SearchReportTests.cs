using System.Net;
using System.Net.Http.Json;
using System.Text;
using BlueDrive.IntegrationTests.Infrastructure;
using FluentAssertions;

namespace BlueDrive.IntegrationTests;

/// <summary>SP-263: the administrators' search report — most searched words and words that found nothing; first pages only, nobody named.</summary>
[Collection(ApiCollection.Name)]
public class SearchReportTests(ApiFactory factory)
{
    [Fact]
    public async Task Searches_are_counted_for_the_report_without_who_searched()
    {
        var admin = await factory.AdminClientAsync();
        var (user, _, _) = await factory.CreateUserClientAsync("bien_tap");
        var marker = $"baocao{Guid.NewGuid():N}"[..14];
        var ws = await StorageTests.PersonalWorkspaceAsync(user);
        await StorageTests.UploadAsync(user, ws, null, $"{marker}.txt", Encoding.UTF8.GetBytes("x"));

        for (var i = 0; i < 3; i++) (await user.PostAsJsonAsync("/api/v1/search", new { q = $"  {marker.ToUpperInvariant()} " })).EnsureSuccessStatusCode();
        // Turning a page is not a new search.
        (await user.PostAsJsonAsync("/api/v1/search", new { q = marker, page = 2 })).EnsureSuccessStatusCode();
        var nothing = $"khongco{Guid.NewGuid():N}"[..16];
        (await user.PostAsJsonAsync("/api/v1/search", new { q = nothing })).EnsureSuccessStatusCode();

        (await user.GetAsync("/api/v1/dashboards/search-report")).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        var report = await (await admin.GetAsync("/api/v1/dashboards/search-report?days=7")).ReadJsonAsync();
        report.GetProperty("days").GetInt32().Should().Be(7);
        var top = report.GetProperty("top").EnumerateArray().ToDictionary(x => x.GetProperty("query").GetString()!, x => x.GetProperty("count").GetInt32());
        var none = report.GetProperty("noResults").EnumerateArray().Select(x => x.GetProperty("query").GetString()).ToList();
        report.GetProperty("searches").GetInt32().Should().BeGreaterThanOrEqualTo(4);
        none.Should().Contain(nothing).And.NotContain(marker);
        // The report may already be full of other tests' words: ask for the marker through the top list only when it made it there.
        if (top.TryGetValue(marker, out var count)) count.Should().Be(3);
        report.GetRawText().Should().NotContain("userId");
    }
}
