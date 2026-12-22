using System.Net;
using System.Net.Http.Json;
using System.Text;
using BlueDrive.Application.Features.Libraries;
using BlueDrive.IntegrationTests.Infrastructure;
using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;

namespace BlueDrive.IntegrationTests;

/// <summary>SP-181: library rules — who manages the library tells chosen people of files added, deleted, or of a column's new value.</summary>
[Collection(ApiCollection.Name)]
public class LibraryRuleTests(ApiFactory factory)
{
    private async Task RunAsync()
    {
        using var scope = factory.Services.CreateScope();
        await scope.ServiceProvider.GetRequiredService<LibraryRuleRunner>().RunAsync(CancellationToken.None);
    }

    private async Task<List<string>> NotesAsync(HttpClient c) =>
        (await (await c.GetAsync("/api/v1/notifications")).ReadJsonAsync()).GetProperty("items").EnumerateArray()
        .Where(n => n.GetProperty("type").GetString() == "library_rule").Select(n => n.GetProperty("title").GetString()!).ToList();

    [Fact]
    public async Task Rules_tell_the_people_chosen_what_happened_to_files_they_may_see()
    {
        var (owner, _, _) = await factory.CreateUserClientAsync("bien_tap");
        var (member, memberId, _) = await factory.CreateUserClientAsync("bien_tap");
        var (outsider, outsiderId, _) = await factory.CreateUserClientAsync("bien_tap");
        var ws = (await (await owner.PostAsJsonAsync("/api/v1/workspaces", new { name = "Space quy tắc", type = "group" })).ReadJsonAsync()).GetProperty("id").GetGuid();
        await (await owner.PostAsJsonAsync($"/api/v1/workspaces/{ws}/members", new { userIds = new[] { memberId }, role = "editor" })).ReadJsonAsync();
        var lib = (await (await owner.GetAsync($"/api/v1/workspaces/{ws}/libraries")).ReadJsonAsync()).EnumerateArray().Single().GetProperty("id").GetGuid();
        var rules = $"/api/v1/workspaces/{ws}/libraries/{lib}/rules";
        await (await owner.PostAsJsonAsync($"/api/v1/workspaces/{ws}/libraries/{lib}/columns", new { name = "Trạng thái", type = "choice", choices = new[] { "Nháp", "Đã duyệt" } })).ReadJsonAsync();

        // Only who manages the library makes rules; a column rule needs a column of the library.
        (await member.PostAsJsonAsync(rules, new { name = "x", trigger = "file_added", userIds = new[] { memberId } })).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await owner.PostAsJsonAsync(rules, new { name = "x", trigger = "column_changed", columnKey = "khong_co", userIds = new[] { memberId } })).StatusCode.Should().Be(HttpStatusCode.BadRequest);
        var added = await owner.PostAsJsonAsync(rules, new { name = "Tệp mới", trigger = "file_added", userIds = new[] { memberId, outsiderId }, email = true });
        added.StatusCode.Should().Be(HttpStatusCode.OK, await added.Content.ReadAsStringAsync());
        (await owner.PostAsJsonAsync(rules, new { name = "Đã duyệt", trigger = "column_changed", columnKey = "trang_thai", equalsText = "Đã duyệt", userIds = new[] { memberId } }))
            .EnsureSuccessStatusCode();
        (await owner.PostAsJsonAsync(rules, new { name = "Xoá", trigger = "file_deleted", userIds = new[] { memberId } })).EnsureSuccessStatusCode();
        (await (await owner.GetAsync(rules)).ReadJsonAsync()).EnumerateArray().Should().HaveCount(3);

        var file = (await StorageTests.UploadAsync(owner, ws, null, "to-trinh.txt", Encoding.UTF8.GetBytes("x"))).GetProperty("fileId").GetGuid();
        await RunAsync();
        (await NotesAsync(member)).Should().ContainSingle(n => n.Contains("Tệp mới") && n.Contains("to-trinh.txt"));
        (await NotesAsync(outsider)).Should().BeEmpty("the outsider cannot see the Space's files");
        factory.Services.GetRequiredService<RecordingUserEmailQueue>().Queued.Should().Contain(m => m.UserId == memberId && m.Subject.Contains("to-trinh.txt"));

        // The column rule fires on the value asked for only.
        (await owner.PutAsJsonAsync("/api/v1/files/columns", new { fileIds = new[] { file }, values = new { trang_thai = "Nháp" } })).EnsureSuccessStatusCode();
        await RunAsync();
        (await NotesAsync(member)).Should().NotContain(n => n.StartsWith("Đã duyệt"));
        (await owner.PutAsJsonAsync("/api/v1/files/columns", new { fileIds = new[] { file }, values = new { trang_thai = "Đã duyệt" } })).EnsureSuccessStatusCode();
        await RunAsync();
        (await NotesAsync(member)).Should().ContainSingle(n => n.StartsWith("Đã duyệt"));

        (await owner.PostAsJsonAsync("/api/v1/items/delete", new { items = new[] { new { type = "file", id = file } } })).EnsureSuccessStatusCode();
        await RunAsync();
        (await NotesAsync(member)).Should().ContainSingle(n => n.StartsWith("Xoá") && n.Contains("to-trinh.txt"));

        // Each rule tells once: nothing new, nothing sent.
        var before = (await NotesAsync(member)).Count;
        await RunAsync();
        (await NotesAsync(member)).Should().HaveCount(before);
    }

    [Fact]
    public async Task Rules_set_a_column_and_never_chase_each_other()
    {
        var (owner, ownerId, _) = await factory.CreateUserClientAsync("bien_tap");
        var ws = (await (await owner.PostAsJsonAsync("/api/v1/workspaces", new { name = "Space đặt giá trị", type = "group" })).ReadJsonAsync()).GetProperty("id").GetGuid();
        var lib = (await (await owner.GetAsync($"/api/v1/workspaces/{ws}/libraries")).ReadJsonAsync()).EnumerateArray().Single().GetProperty("id").GetGuid();
        var rules = $"/api/v1/workspaces/{ws}/libraries/{lib}/rules";
        async Task ColumnAsync(object body) => (await owner.PostAsJsonAsync($"/api/v1/workspaces/{ws}/libraries/{lib}/columns", body)).EnsureSuccessStatusCode();
        await ColumnAsync(new { name = "Trạng thái", type = "choice", choices = new[] { "Nháp", "Đã duyệt" } });
        await ColumnAsync(new { name = "Giai đoạn", type = "choice", choices = new[] { "Mới", "Xong" } });
        await ColumnAsync(new { name = "Số hiệu", type = "text", unique = true });
        async Task<string?> ValueAsync(Guid file, string key) =>
            (await (await owner.GetAsync($"/api/v1/files/{file}/columns")).ReadJsonAsync()).EnumerateArray()
            .Single(c => c.GetProperty("column").GetProperty("key").GetString() == key).GetProperty("value") is { ValueKind: System.Text.Json.JsonValueKind.String } v ? v.GetString() : null;

        // Nothing to do, a value the column doesn't take, a unique column, the watched column itself, a deleted file: refused.
        foreach (var bad in new object[]
                 {
                     new { name = "x", trigger = "file_added" },
                     new { name = "x", trigger = "file_added", setColumnKey = "trang_thai", setValue = "Lạ" },
                     new { name = "x", trigger = "file_added", setColumnKey = "so_hieu", setValue = "1" },
                     new { name = "x", trigger = "column_changed", columnKey = "trang_thai", setColumnKey = "trang_thai", setValue = "Nháp" },
                     new { name = "x", trigger = "file_deleted", setColumnKey = "trang_thai", setValue = "Nháp" },
                 })
            (await owner.PostAsJsonAsync(rules, bad)).StatusCode.Should().Be(HttpStatusCode.BadRequest);

        var made = await (await owner.PostAsJsonAsync(rules, new { name = "Tệp mới là nháp", trigger = "file_added", setColumnKey = "trang_thai", setValue = "Nháp" })).ReadJsonAsync();
        made.GetProperty("setColumnKey").GetString().Should().Be("trang_thai");
        made.GetProperty("setValue").GetString().Should().Be("Nháp");
        made.GetProperty("people").GetArrayLength().Should().Be(0);
        (await owner.PostAsJsonAsync(rules, new { name = "Duyệt là xong", trigger = "column_changed", columnKey = "trang_thai", equalsText = "Đã duyệt", setColumnKey = "giai_doan", setValue = "Xong" })).EnsureSuccessStatusCode();
        // The other way round: with the rule above these two would change the file for ever.
        (await owner.PostAsJsonAsync(rules, new { name = "Xong về nháp", trigger = "column_changed", columnKey = "giai_doan", equalsText = "Xong", userIds = new[] { ownerId }, setColumnKey = "trang_thai", setValue = "Nháp" })).EnsureSuccessStatusCode();

        var file = (await StorageTests.UploadAsync(owner, ws, null, "moi.txt", Encoding.UTF8.GetBytes("x"))).GetProperty("fileId").GetGuid();
        await RunAsync();
        (await ValueAsync(file, "trang_thai")).Should().Be("Nháp");
        (await ValueAsync(file, "giai_doan")).Should().BeNull();

        (await owner.PutAsJsonAsync("/api/v1/files/columns", new { fileIds = new[] { file }, values = new { trang_thai = "Đã duyệt" } })).EnsureSuccessStatusCode();
        await RunAsync();
        await RunAsync();
        (await ValueAsync(file, "giai_doan")).Should().Be("Xong");
        (await ValueAsync(file, "trang_thai")).Should().Be("Đã duyệt", "a value set by a rule does not make another rule set values");
        (await NotesAsync(owner)).Should().ContainSingle(n => n.StartsWith("Xong về nháp"), "but it is still told to people");
    }
}
