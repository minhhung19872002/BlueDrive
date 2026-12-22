using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using BlueDrive.Infrastructure.Persistence;
using BlueDrive.IntegrationTests.Infrastructure;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace BlueDrive.IntegrationTests;

/// <summary>OD-009, OD-011: the photos of "My files" by date taken, by month, and of this day in earlier years.</summary>
[Collection(ApiCollection.Name)]
public class PhotoTests(ApiFactory factory)
{
    [Fact]
    public async Task Photos_of_my_files_come_by_date_taken_newest_first()
    {
        var (me, _, _) = await factory.CreateUserClientAsync("bien_tap");
        var (other, _, _) = await factory.CreateUserClientAsync("bien_tap");
        static async Task<Guid> DriveOf(HttpClient who) => (await (await who.GetAsync("/api/v1/auth/me")).ReadJsonAsync()).GetProperty("personalWorkspaceId").GetGuid();
        var (drive, otherDrive) = (await DriveOf(me), await DriveOf(other));
        async Task<Guid> Photo(HttpClient who, Guid space, string name, DateTime? taken, string? path = null)
        {
            var id = (await StorageTests.UploadAsync(who, space, null, name, StorageTests.Png, path)).GetProperty("fileId").GetGuid();
            using var scope = factory.Services.CreateScope();
            await scope.ServiceProvider.GetRequiredService<AppDbContext>().Files.Where(f => f.Id == id).ExecuteUpdateAsync(u => u.SetProperty(f => f.TakenAt, taken));
            return id;
        }
        static DateTime At(int y, int m, int d, int h = 9) => new(y, m, d, h, 0, 0, DateTimeKind.Utc);

        var old = await Photo(me, drive, "old.png", At(2023, 5, 20));
        var same1 = await Photo(me, drive, "b1.png", At(2024, 5, 20), "Trip/Day 1/b1.png");
        var same2 = await Photo(me, drive, "b2.png", At(2024, 5, 20));
        var june = await Photo(me, drive, "june.png", At(2024, 6, 1, 0));
        var uploaded = await Photo(me, drive, "no-exif.png", null);
        var trashed = await Photo(me, drive, "gone.png", At(2024, 5, 21));
        (await me.PostAsJsonAsync("/api/v1/items/delete", new { items = new[] { new { type = "file", id = trashed } } })).IsSuccessStatusCode.Should().BeTrue();
        await StorageTests.UploadAsync(me, drive, null, "notes.txt", "text"u8.ToArray());
        await Photo(other, otherDrive, "theirs.png", At(2024, 5, 20));

        // Page by page: nothing twice, nothing missed, also between photos of the same second.
        var seen = new List<Guid>();
        string? cursor = null;
        for (var i = 0; i < 10; i++)
        {
            var page = await (await me.GetAsync($"/api/v1/photos?take=2{(cursor is null ? "" : "&cursor=" + cursor)}")).ReadJsonAsync();
            seen.AddRange(Ids(page.GetProperty("items")));
            cursor = page.GetProperty("nextCursor").GetString();
            if (cursor is null) break;
        }
        seen.Should().HaveCount(5).And.OnlyHaveUniqueItems();
        seen[0].Should().Be(uploaded, "without a date taken the day of the upload counts");
        seen[1].Should().Be(june);
        seen.Skip(2).Take(2).Should().BeEquivalentTo(new[] { same1, same2 });
        seen[4].Should().Be(old);

        var may = await (await me.GetAsync("/api/v1/photos?month=2024-05")).ReadJsonAsync();
        Ids(may.GetProperty("items")).Should().HaveCount(3).And.NotContain(june);
        var first = may.GetProperty("items")[0];
        first.GetProperty("takenAt").GetString().Should().Be("2024-05-20T09:00:00", "the camera's clock, without a zone");

        var months = await (await me.GetAsync("/api/v1/photos/months")).ReadJsonAsync();
        months.EnumerateArray().Skip(1).Select(m => (m.GetProperty("year").GetInt32(), m.GetProperty("month").GetInt32(), m.GetProperty("count").GetInt32()))
            .Should().Equal((2024, 6, 1), (2024, 5, 2), (2023, 5, 1));

        var day = await (await me.GetAsync("/api/v1/photos/on-this-day?date=2025-05-20")).ReadJsonAsync();
        Ids(day).Should().BeEquivalentTo(new[] { same1, same2, old });
        Ids(await (await me.GetAsync("/api/v1/photos/on-this-day?date=2024-05-20")).ReadJsonAsync()).Should().Equal(old);

        (await me.GetAsync("/api/v1/photos?month=2024-13")).StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await me.GetAsync("/api/v1/photos?cursor=1_x")).StatusCode.Should().Be(HttpStatusCode.BadRequest);
    }

    private static List<Guid> Ids(JsonElement photos) => photos.EnumerateArray().Select(p => p.GetProperty("item").GetProperty("id").GetGuid()).ToList();
}
