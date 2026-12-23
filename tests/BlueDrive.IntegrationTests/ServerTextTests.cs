using System.Net;
using System.Text.RegularExpressions;
using BlueDrive.Application.Localization;
using BlueDrive.IntegrationTests.Infrastructure;
using FluentAssertions;
using Xunit;

namespace BlueDrive.IntegrationTests;

/// <summary>
/// API messages are English unless the app asks for Vietnamese (docs/00 "Tiếng Anh là ngôn ngữ mặc định"). The code writes them in
/// Vietnamese; <c>ServerText.en.json</c> must know every one, or an English user reads Vietnamese.
/// </summary>
public sealed partial class ServerTextCatalogueTests
{
    internal static readonly Regex VietnameseLetter = VietnameseLetterRegex();
    private static readonly Regex Literal = LiteralRegex();
    // Lines that build a message sent back to the client (same rule as the script that built the catalogue).
    private static readonly Regex MessageLine = MessageLineRegex();

    [Fact]
    public void Every_message_the_code_sends_back_has_an_English_entry()
    {
        var root = RepoRoot();
        var missing = new List<string>();
        foreach (var file in Directory.EnumerateFiles(Path.Combine(root, "src"), "*.cs", SearchOption.AllDirectories))
        {
            var rel = Path.GetRelativePath(root, file);
            if (rel.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}") || rel.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}")
                || rel.Contains("Migrations")) continue;
            var n = 0;
            foreach (var line in File.ReadLines(file))
            {
                n++;
                if (line.TrimStart().StartsWith("//") || !MessageLine.IsMatch(line)) continue;
                foreach (Match m in Literal.Matches(line))
                {
                    var body = m.Groups[2].Value;
                    if (!VietnameseLetter.IsMatch(body)) continue;
                    if (m.Groups[1].Value.Contains('$'))
                    {
                        body = Holes(body)!;
                        if (body is null) continue; // an interpolation with nested quotes: its parts are separate literals
                    }
                    body = body.Replace("\\\"", "\"").Replace("\\n", "\n");
                    if (!ServerText.Known.Contains(body)) missing.Add($"{rel}:{n}: {body}");
                }
            }
        }
        string.Join("\n", missing).Should().BeEmpty("each Vietnamese message needs its English in src/BlueDrive.Application/Localization/ServerText.en.json");
    }

    /// <summary>
    /// The scan above reads line by line; this one reads whole messages: written over several lines, handed to a check that throws
    /// ("DemandWriteAsync(…, "Bạn không có quyền…")"), or put into another message.
    /// </summary>
    [Fact]
    public void Every_message_handed_to_a_check_or_written_over_several_lines_has_one_too()
    {
        var root = Path.Combine(RepoRoot(), "src");
        var missing = new List<string>();
        var read = 0;
        foreach (var file in Directory.EnumerateFiles(root, "*.cs", SearchOption.AllDirectories))
        {
            var rel = Path.GetRelativePath(root, file).Replace('\\', '/');
            // BlueAdmin's screens carry both languages themselves.
            if (rel.Contains("/obj/") || rel.Contains("/bin/") || rel.Contains("Migrations") || rel.EndsWith("BlueAdminText.cs")) continue;
            foreach (var text in CSharpTexts.Read(File.ReadAllText(file)))
            {
                if (!VietnameseLetter.IsMatch(text.Value) || !ErrorCall().IsMatch(text.Call)) continue;
                read++;
                if (!ServerText.Known.Contains(text.Value)) missing.Add($"{rel}:{text.Line}: {text.Value}");
            }
        }
        read.Should().BeGreaterThan(800);
        string.Join("\n", missing).Should().BeEmpty("each Vietnamese message needs its English in src/BlueDrive.Application/Localization/ServerText.en.json");
    }

    /// <summary>The settings page shows names and groups the server sends.</summary>
    [Fact]
    public void Every_setting_has_an_English_name()
    {
        var texts = BlueDrive.Application.Settings.SettingKeys.All.SelectMany(d => new[] { d.Group, d.Label }).Distinct();
        texts.Where(t => VietnameseLetter.IsMatch(t) && !ServerText.Known.Contains(t)).Should().BeEmpty();
    }

    [Fact]
    public void Templates_translate_their_values_too()
    {
        ServerText.ToEnglish("Bạn không có quyền thực hiện thao tác này.").Should().Be("You don't have permission to do this.");
        ServerText.IsVietnamese("vi-VN,vi;q=0.9,en;q=0.8").Should().BeTrue();
        ServerText.IsVietnamese("en-US,vi;q=0.5").Should().BeFalse();
        ServerText.IsVietnamese("").Should().BeFalse();
        ServerText.ToEnglish("Không đủ dung lượng: nhóm \"Kế toán\" còn trống 1 MB, cần 5 MB. Vui lòng dọn thùng rác hoặc liên hệ quản trị viên để tăng hạn mức.")
            .Should().Be("Not enough storage: the group \"Kế toán\" has 1 MB left, 5 MB is needed. Empty the recycle bin, or ask an administrator for a higher quota.");
        // "Check permissions" (SP-038): the restriction that lists rights reads as one English sentence.
        ServerText.ToEnglish("Vai trò hệ thống giới hạn quyền có được nhờ là thành viên Space/nhóm (không gồm: sửa, xóa). Quyền được chia sẻ trực tiếp và Tài liệu của tôi không bị giới hạn.")
            .Should().StartWith("Their system role limits");
    }

    /// <summary>An interpolated string with each hole as {0}, {1}… (as the catalogue writes it); null when a hole cannot be read.</summary>
    private static string? Holes(string body)
    {
        var sb = new System.Text.StringBuilder();
        var index = 0;
        for (var k = 0; k < body.Length;)
        {
            if (body.AsSpan(k).StartsWith("{{")) { sb.Append('{'); k += 2; continue; }
            if (body.AsSpan(k).StartsWith("}}")) { sb.Append('}'); k += 2; continue; }
            if (body[k] == '{')
            {
                var depth = 1;
                var j = k + 1;
                for (; depth > 0 && j < body.Length; j++) depth += body[j] == '{' ? 1 : body[j] == '}' ? -1 : 0;
                if (depth > 0) return null;
                sb.Append('{').Append(index++).Append('}');
                k = j;
                continue;
            }
            sb.Append(body[k++]);
        }
        return sb.ToString();
    }

    private static string RepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "BlueDrive.slnx"))) dir = dir.Parent;
        return dir?.FullName ?? throw new InvalidOperationException("BlueDrive.slnx not found above the test directory.");
    }

    [GeneratedRegex("[ăâđêôơưạảấầẩẫậắằẳẵặẹẻẽếềểễệỉịọỏốồổỗộớờởỡợụủứừửữựỳỵỷỹĐ]")]
    private static partial Regex VietnameseLetterRegex();

    [GeneratedRegex("(\\$@|@\\$|\\$|@)?\"((?:[^\"\\\\]|\\\\.)*)\"")]
    private static partial Regex LiteralRegex();

    [GeneratedRegex(@"Exception\(|WithMessage\(|ProblemFactory\.Create\(|Problem\(|BadRequest\(|Conflict\(|NotFound\(|Forbid|Unauthorized|errors|Errors|Fail\(|throw ")]
    private static partial Regex MessageLineRegex();

    [GeneratedRegex(@"^(throw|\w*Exception|Demand\w*Async|Ensure\w*|Require\w*|Fail\w*|[pP]roblem|\w*AddModelError|WithMessage)$")]
    private static partial Regex ErrorCall();
}

/// <summary>Without <c>Accept-Language: vi</c> the same error reads in English.</summary>
[Collection(ApiCollection.Name)]
public sealed class ServerLanguageTests(ApiFactory factory)
{
    [Fact]
    public async Task Errors_are_English_by_default_and_Vietnamese_on_request()
    {
        await factory.AdminClientAsync();
        var admin = factory.BearerClient(factory.Admin);
        var missing = $"/api/v1/files/{Guid.NewGuid()}";

        admin.DefaultRequestHeaders.AcceptLanguage.Clear();
        var english = await admin.GetAsync(missing);
        english.StatusCode.Should().Be(HttpStatusCode.NotFound);
        var en = System.Text.Json.JsonDocument.Parse(await english.Content.ReadAsStringAsync()).RootElement;
        en.GetProperty("title").GetString().Should().Be("Not found");
        en.GetProperty("detail").GetString().Should().MatchRegex("^[ -~]+$", "no Vietnamese letters");

        (await SettingLabelAsync(admin)).Should().Be("Largest upload (MB)");

        admin.DefaultRequestHeaders.AcceptLanguage.ParseAdd("vi");
        var vi = System.Text.Json.JsonDocument.Parse(await (await admin.GetAsync(missing)).Content.ReadAsStringAsync()).RootElement;
        vi.GetProperty("title").GetString().Should().Be("Không tìm thấy");
        (await SettingLabelAsync(admin)).Should().Be("Kích thước tải lên tối đa (MB)");
    }

    private static async Task<string?> SettingLabelAsync(HttpClient client)
    {
        var settings = System.Text.Json.JsonDocument.Parse(await client.GetStringAsync("/api/v1/settings")).RootElement;
        return settings.EnumerateArray().Single(s => s.GetProperty("key").GetString() == "upload.max_size_mb").GetProperty("label").GetString();
    }
}
