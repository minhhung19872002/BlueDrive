using BlueDrive.Application.Features.Analytics;
using FluentAssertions;

namespace BlueDrive.UnitTests.Sites;

/// <summary>BlueSite Phase 8: reading-time buckets, time zones and local days of analytics.</summary>
public class AnalyticsPeriodTests
{
    [Theory]
    [InlineData(-5, 0)]
    [InlineData(9, 0)]
    [InlineData(95, 9)]
    [InlineData(5000, 100)]
    public void Reading_time_is_stored_in_ten_second_buckets(int seconds, int bucket) => AnalyticsPeriod.Bucket(seconds).Should().Be(bucket);

    [Fact]
    public void Windows_zone_ids_are_given_to_postgres_as_iana_names()
    {
        var zone = TimeZoneInfo.FindSystemTimeZoneById("Asia/Ho_Chi_Minh");
        AnalyticsPeriod.Iana(zone).Should().Be("Asia/Ho_Chi_Minh");
        AnalyticsPeriod.Iana(TimeZoneInfo.Utc).Should().Be("UTC");
    }

    [Fact]
    public void Today_is_the_local_date_of_the_site()
    {
        var zone = TimeZoneInfo.FindSystemTimeZoneById("Asia/Ho_Chi_Minh");
        AnalyticsPeriod.Today(new DateTime(2026, 11, 30, 18, 30, 0, DateTimeKind.Utc), zone).Should().Be(new DateOnly(2026, 12, 1));
    }
}
