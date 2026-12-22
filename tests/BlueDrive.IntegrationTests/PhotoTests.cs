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
    public async Task An_album_shows_its_photos_to_the_people_it_is_shared_with_and_takes_the_access_back()
    {
        // OD-010.
        var (me, _, _) = await factory.CreateUserClientAsync("bien_tap");
        var (friend, friendId, _) = await factory.CreateUserClientAsync("bien_tap");
        var (stranger, _, _) = await factory.CreateUserClientAsync("bien_tap");
        var drive = await StorageTests.PersonalWorkspaceAsync(me);
        async Task<Guid> Photo(HttpClient who, Guid ws, string name) => (await StorageTests.UploadAsync(who, ws, null, name, StorageTests.Png)).GetProperty("fileId").GetGuid();
        var (a, b, c) = (await Photo(me, drive, "a.png"), await Photo(me, drive, "b.png"), await Photo(me, drive, "c.png"));
        var foreign = await Photo(stranger, await StorageTests.PersonalWorkspaceAsync(stranger), "theirs.png");
        var note = (await StorageTests.UploadAsync(me, drive, null, "note.txt", "x"u8.ToArray())).GetProperty("fileId").GetGuid();

        async Task<Guid> CreateAsync(string name, params Guid[] files) =>
            (await (await me.PostAsJsonAsync("/api/v1/photos/albums", new { name, fileIds = files })).ReadJsonAsync()).GetProperty("id").GetGuid();
        async Task<JsonElement> AlbumAsync(HttpClient who, Guid id) => await (await who.GetAsync($"/api/v1/photos/albums/{id}")).ReadJsonAsync();
        async Task<HttpStatusCode> OpenAsync(HttpClient who, Guid file) => (await who.GetAsync($"/api/v1/files/{file}")).StatusCode;
        async Task ShareAsync(Guid id, params Guid[] users)
        {
            var r = await (await me.PutAsJsonAsync($"/api/v1/photos/albums/{id}/members", new { userIds = users })).ReadJsonAsync();
            r.GetProperty("more").GetBoolean().Should().BeFalse();
            r.GetProperty("refused").GetInt32().Should().Be(0);
        }

        foreach (var bad in new[] { foreign, note })
            (await me.PostAsJsonAsync("/api/v1/photos/albums", new { name = "x", fileIds = new[] { bad } })).StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await me.PostAsJsonAsync("/api/v1/photos/albums", new { name = " " })).StatusCode.Should().Be(HttpStatusCode.BadRequest);
        var trip = await CreateAsync("Đà Lạt", a, b);
        (await friend.GetAsync($"/api/v1/photos/albums/{trip}")).StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await me.PutAsJsonAsync($"/api/v1/photos/albums/{trip}", new { name = "Đà Lạt 2026", coverFileId = a })).StatusCode.Should().Be(HttpStatusCode.NoContent);
        (await me.PutAsJsonAsync($"/api/v1/photos/albums/{trip}", new { coverFileId = c })).StatusCode.Should().Be(HttpStatusCode.BadRequest);

        // Shared: the friend sees the album and opens its photos, nothing else of the drive.
        await ShareAsync(trip, friendId);
        var seen = await AlbumAsync(friend, trip);
        seen.GetProperty("album").GetProperty("name").GetString().Should().Be("Đà Lạt 2026");
        seen.GetProperty("album").GetProperty("isMine").GetBoolean().Should().BeFalse();
        Ids(seen.GetProperty("photos")).Should().BeEquivalentTo([a, b]);
        seen.GetProperty("members").GetArrayLength().Should().Be(0, "who else sees it is the owner's to know");
        (await OpenAsync(friend, a)).Should().Be(HttpStatusCode.OK);
        (await OpenAsync(friend, c)).Should().Be(HttpStatusCode.NotFound);
        (await friend.PostAsJsonAsync($"/api/v1/photos/albums/{trip}/photos", new { fileIds = new[] { c } })).StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await (await friend.GetAsync("/api/v1/photos/albums")).ReadJsonAsync()).EnumerateArray().Single().GetProperty("count").GetInt32().Should().Be(2);

        // Photos added later are shared too; a photo taken out is closed again.
        await (await me.PostAsJsonAsync($"/api/v1/photos/albums/{trip}/photos", new { fileIds = new[] { a, c } })).ReadJsonAsync();
        (await OpenAsync(friend, c)).Should().Be(HttpStatusCode.OK);
        await (await me.PostAsJsonAsync($"/api/v1/photos/albums/{trip}/photos/remove", new { fileIds = new[] { a } })).ReadJsonAsync();
        (await OpenAsync(friend, a)).Should().Be(HttpStatusCode.NotFound);
        Ids((await AlbumAsync(me, trip)).GetProperty("photos")).Should().BeEquivalentTo([b, c]);

        // A photo shared by hand before stays shared after the album; one in another shared album too, until that one ends.
        var levels = (await (await me.GetAsync("/api/v1/permission-levels")).ReadJsonAsync()).EnumerateArray().ToDictionary(l => l.GetProperty("code").GetString()!, l => l.GetProperty("id").GetGuid());
        (await me.PostAsJsonAsync($"/api/v1/items/{a}/permissions", new { targets = new[] { new { kind = "user", id = friendId } }, levelId = levels["viewer"], notify = false })).IsSuccessStatusCode.Should().BeTrue();
        var second = await CreateAsync("Khác", a, b);
        await ShareAsync(second, friendId);
        (await me.DeleteAsync($"/api/v1/photos/albums/{trip}")).IsSuccessStatusCode.Should().BeTrue();
        (await OpenAsync(friend, b)).Should().Be(HttpStatusCode.OK);
        (await OpenAsync(friend, c)).Should().Be(HttpStatusCode.NotFound);
        await ShareAsync(second);
        (await OpenAsync(friend, b)).Should().Be(HttpStatusCode.NotFound);
        (await OpenAsync(friend, a)).Should().Be(HttpStatusCode.OK);
        (await OpenAsync(me, b)).Should().Be(HttpStatusCode.OK, "albums never touch the files");
        (await (await me.GetAsync("/api/v1/photos/albums")).ReadJsonAsync()).EnumerateArray().Select(x => x.GetProperty("id").GetGuid()).Should().Equal(second);
        (await (await friend.GetAsync("/api/v1/photos/albums")).ReadJsonAsync()).GetArrayLength().Should().Be(0);
    }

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
