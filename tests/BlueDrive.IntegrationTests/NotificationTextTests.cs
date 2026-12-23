using System.Net.Http.Json;
using System.Text;
using System.Text.RegularExpressions;
using BlueDrive.Application.Localization;
using BlueDrive.IntegrationTests.Infrastructure;
using FluentAssertions;

namespace BlueDrive.IntegrationTests;

/// <summary>Notifications are written in Vietnamese and read in the person's language (NotificationText.en.json).</summary>
public sealed partial class NotificationTextCatalogueTests
{
    [Fact]
    public void Every_notification_the_code_writes_has_an_English_text()
    {
        var root = new DirectoryInfo(AppContext.BaseDirectory);
        while (!File.Exists(Path.Combine(root!.FullName, "BlueDrive.slnx"))) root = root.Parent;
        var missing = new List<string>();
        var calls = 0;
        foreach (var file in Directory.EnumerateFiles(Path.Combine(root.FullName, "src", "BlueDrive.Application"), "*.cs", SearchOption.AllDirectories))
        {
            if (file.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}")) continue;
            var code = File.ReadAllText(file);
            var kindConstant = Regex.Match(code, "NotificationType = \"([a-z_]+)\"").Groups[1].Value;
            foreach (Match call in Call().Matches(code))
            {
                var (literals, end) = Literals(code, call.Index + call.Length);
                var kind = Regex.Match(code[(call.Index + call.Length)..end], "^[^,]+,\\s*\"([a-z_]+)\"").Groups[1].Value;
                if (kind == "") kind = kindConstant;
                if (kind == "") continue; // the interface
                calls++;
                var known = NotificationText.Known(kind);
                missing.AddRange(literals.Where(l => Vietnamese().IsMatch(l) && !known.Contains(l)).Select(l => $"{Path.GetFileName(file)} [{kind}]: {l}"));
            }
        }
        calls.Should().BeGreaterThan(50);
        string.Join("\n", missing).Should().BeEmpty("each text needs its English in src/BlueDrive.Application/Localization/NotificationText.en.json");
    }

    /// <summary>Texts put together before the call, which the scan above cannot see.</summary>
    [Theory]
    [InlineData("library_rule", "Theo dõi: \"a.docx\" được thêm trong \"Tài liệu\"", null, "Theo dõi: \"a.docx\" was added in \"Tài liệu\"", null)]
    [InlineData("library_rule", "Theo dõi: 3 tệp đổi \"Trạng thái\" thành \"Xong\" trong \"Tài liệu\"", null, "Theo dõi: 3 files had \"Trạng thái\" changed to \"Xong\" in \"Tài liệu\"", null)]
    [InlineData("list_rule", "Lan đã xoá \"Mua ghế\" khỏi Yêu cầu", "Báo khi xoá", "Lan deleted \"Mua ghế\" from Yêu cầu", "Báo khi xoá")]
    [InlineData("folder_alert", "2 tệp đã thay đổi trong \"Kế toán\"", "a.txt: Lan đã thêm · b.txt: đã xoá", "2 files changed in \"Kế toán\"", "a.txt: Lan added · b.txt: deleted")]
    [InlineData("ticket", "Yêu cầu HT-1 được cập nhật", "Trạng thái: Đang xử lý; Đổi mức độ: Khẩn cấp; Đã gọi lại cho anh Nam", "Request HT-1 was updated", "Status: In progress; Priority: Urgent; Đã gọi lại cho anh Nam")]
    [InlineData("quota", "Dung lượng đã dùng 90%", "Dung lượng cá nhân \"Lan\" đã dùng 90,5% hạn mức (9 GB/10 GB).", "90% of the storage is used", "The personal storage \"Lan\" has used 90,5% of its quota (9 GB/10 GB).")]
    [InlineData("alert", "Cảnh báo: Tải xuống bất thường", "Tài khoản 'lan' đã tải xuống 201 tệp trong 1 giờ qua (ngưỡng 200) từ IP không xác định.", "Alert: Unusual downloads", "The account 'lan' downloaded 201 files in the last hour (threshold 200) from the IP address unknown.")]
    [InlineData("share", "Lan đã chia sẻ \"Kế hoạch\" với bạn (Chỉnh sửa)", "Lan đã chia sẻ \"Kế hoạch\" với bạn", "Lan shared \"Kế hoạch\" with you (Can edit)", "Lan đã chia sẻ \"Kế hoạch\" với bạn")]
    public void Texts_made_of_parts_read_in_English_and_what_people_wrote_stays(string kind, string title, string? body, string titleEn, string? bodyEn) =>
        NotificationText.ToEnglish(kind, title, body).Should().Be((titleEn, bodyEn));

    /// <summary>The string literals from <paramref name="i"/> to the end of the call, holes numbered as the catalogue writes them; and that end.</summary>
    private static (List<string> Texts, int End) Literals(string code, int i)
    {
        var found = new List<string>();
        for (var depth = 1; depth > 0; i++)
        {
            if (code[i] == '(') depth++;
            else if (code[i] == ')') depth--;
            else if (code[i] == '"')
            {
                var (text, next) = Literal(code, i, code[i - 1] == '$', found);
                found.Add(text);
                i = next;
            }
        }
        return (found, i);
    }

    private static (string Text, int Last) Literal(string code, int i, bool interpolated, List<string> found)
    {
        var text = new StringBuilder();
        var holes = 0;
        for (i++; code[i] != '"'; i++)
        {
            if (code[i] == '\\') { text.Append(code[++i]); continue; }
            if (!interpolated || code[i] != '{') { text.Append(code[i]); continue; }
            text.Append('{').Append(holes++).Append('}');
            for (var depth = 1; depth > 0;)
            {
                i++;
                if (code[i] == '{') depth++;
                else if (code[i] == '}') depth--;
                else if (code[i] == '"') (_, i) = Literal(code, i, code[i - 1] == '$', found);
            }
        }
        return (text.ToString(), i);
    }

    [GeneratedRegex(@"Notify(User|Permission)Async\(")]
    private static partial Regex Call();

    [GeneratedRegex("[ăâđêôơưạảấầẩẫậắằẳẵặẹẻẽếềểễệỉịọỏốồổỗộớờởỡợụủứừửữựỳỵỷỹĐ]")]
    private static partial Regex Vietnamese();
}

[Collection(ApiCollection.Name)]
public sealed class NotificationLanguageTests(ApiFactory factory)
{
    [Fact]
    public async Task The_same_notification_reads_in_the_language_of_each_reader()
    {
        var (owner, _, _) = await factory.CreateUserClientAsync("bien_tap");
        var (reader, readerId, _) = await factory.CreateUserClientAsync("bien_tap");
        var drive = await StorageTests.PersonalWorkspaceAsync(owner);
        var folder = (await (await owner.PostAsJsonAsync("/api/v1/folders", new { workspaceId = drive, name = "Kế hoạch" })).ReadJsonAsync()).GetProperty("id").GetGuid();
        (await owner.PostAsJsonAsync($"/api/v1/items/{folder}/permissions", new
        {
            targets = new[] { new { kind = "user", id = readerId } }, levelId = "0193f000-0000-7000-8000-000000000006", notify = true, message = "Xem giúp mình",
        })).IsSuccessStatusCode.Should().BeTrue();

        async Task<(string? Title, string? Body)> Newest(string language)
        {
            reader.DefaultRequestHeaders.AcceptLanguage.Clear();
            reader.DefaultRequestHeaders.AcceptLanguage.ParseAdd(language);
            var n = (await (await reader.GetAsync("/api/v1/notifications")).ReadJsonAsync()).GetProperty("items")[0];
            return (n.GetProperty("title").GetString(), n.GetProperty("body").GetString());
        }
        var vi = await Newest("vi");
        vi.Title.Should().EndWith("đã chia sẻ \"Kế hoạch\" với bạn (Chỉ xem)");
        var en = await Newest("en");
        en.Title.Should().EndWith("shared \"Kế hoạch\" with you (Can view)");
        en.Body.Should().Be("Xem giúp mình");
    }
}
