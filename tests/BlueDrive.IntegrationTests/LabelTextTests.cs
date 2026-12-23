using System.Net.Http.Json;
using System.Text.Json;
using BlueDrive.Application.Features.Monitoring;
using BlueDrive.Application.Localization;
using BlueDrive.IntegrationTests.Infrastructure;
using ClosedXML.Excel;
using FluentAssertions;
using MediatR;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace BlueDrive.IntegrationTests;

/// <summary>
/// Every Vietnamese text in the server's code is in a catalogue (messages, labels or notifications), or is one of the kinds below that no reader
/// of English is shown. A new text shows up here first.
/// </summary>
public sealed class LabelTextCatalogueTests
{
    /// <summary>Texts nobody reads on a screen: the log, and names in the audit trail (kept as written).</summary>
    private static readonly HashSet<string> Unseen =
        ["LogInformation", "LogWarning", "LogError", "LogCritical", "LogDebug", "Warning", "Fatal", "AuditEntry", "AddOrUpdate"];

    private static readonly Dictionary<string, string> Allowed = new()
    {
        ["BlueAdminText.cs"] = "carries both languages",
        ["SiteTemplateDesigns.cs"] = "carries both languages",
        ["ListTemplates.cs"] = "carries both languages",
        ["SiteCreation.cs"] = "both languages, by the language of the site",
        ["SiteTemplates.cs"] = "both languages, by the language of the site",
        ["SpaceFeatures.cs"] = "both languages, by the language of the person",
        ["OfficeFeatures.cs"] = "both languages, by the language of the person",
        ["ListFeatures.cs"] = "both languages, by the language of the site",
        ["DemoData.cs"] = "demonstration data",
        ["DemoSites.cs"] = "demonstration data",
        ["ReferenceDataSeeder.cs"] = "catalogs a new organisation starts with, theirs to rename",
        ["ApiSetup.cs"] = "title of the API description, start-up log",
        ["ListImportExport.cs"] = "words for yes and no an imported file may use",
        ["SettingKeys.cs"] = "default names of the organisation",
        ["SettingFeatures.cs"] = "default names of the organisation, change log",
        ["ExcelReader.cs"] = "sheet of an import template",
    };

    /// <summary>Single texts, with why they stay.</summary>
    private static readonly HashSet<string> Fine =
    [
        // Parts of a text whose whole is in a catalogue.
        "Vai trò hệ thống giới hạn quyền có được nhờ là thành viên Space/nhóm (không gồm: ", "). Quyền được chia sẻ trực tiếp và Tài liệu của tôi không bị giới hạn.",
        " (gồm đơn vị con)", "cột tính toán chuyển thành giá trị tĩnh (công thức SharePoint: {0})", ", sửa bởi {0}", "Phiên bản {0} từ Microsoft 365{1}",
        "Chuyển từ Microsoft 365{0}", " từ cảnh báo: {0}", "Cập nhật {0}", "tiêu đề", "mô tả", "phạm vi ảnh hưởng", "nguyên nhân", "đơn vị phối hợp",
        "biện pháp khắc phục", "kết luận", "Thư viện \"Tài liệu\" — ", "Thư viện \"", "Danh mục \"", "Thư mục \"", "Toàn bộ tệp của ", "Nhãn \"",
        " Không dùng cho thông tin bí mật nhà nước (hệ thống không lưu trữ thông tin mật).", "Được phép công bố rộng rãi.",
        "Dùng trong đơn vị; không tạo liên kết cho bất kỳ ai.",
        "Chỉ những người cần biết; không chia sẻ ra ngoài, người ngoài Space chỉ xem, có hình mờ, không đồng bộ xuống máy.",
        // Parts of notifications and alerts (NotificationTextCatalogueTests has the whole ones).
        "đã thêm", "đã sửa", "đã đổi tên", "đã chuyển", "đã xoá", "đã khôi phục", "hôm nay", "{0} ngày nữa", "{0} ngày trước", "đổi \"{0}\"",
        "{0}: {1} tệp {2} trong \"{3}\"", "Dung lượng cá nhân \"{0}\"", "{0} đã dùng {1}% hạn mức ({2}/{3}).",
        " Không tải lên và tạo phiên bản mới được nữa (vẫn xem, tải xuống được).", "Toàn hệ thống đã dùng {0}% dung lượng ({1}/{2}).",
        // Both languages stand side by side in the code.
        "gửi bạn trang", "[BlueDrive] {0} đã chia sẻ \"{1}\" với bạn",
        // Why a permission was given, kept with it and not shown.
        "Truy cập khẩn cấp: {0}", "Chuyển từ {0}", "Chủ sở hữu trước", "Bàn giao khi nghỉ việc: {0}",
        // Names and texts that are stored, in the language of the organisation: files, folders, Drives (DriveNames), applications, announcements.
        "Không tên", "Tài liệu của {0}", "Dữ liệu từ {0}", "Ứng dụng BlueID (Site.Read.All / Site.ReadWrite.All / Lists.ReadWrite.All)", "Ứng dụng ",
        "Phần web", "Chuyển từ SharePoint: {0}", "Cập nhật hệ thống phiên bản {0}", "Đề nghị gia hạn quyền (hết hạn {0}).",
        // The motto, over Vietnamese reports only; the time zone; the organisation until it sets its name.
        "CỘNG HÒA XÃ HỘI CHỦ NGHĨA VIỆT NAM", "Độc lập - Tự do - Hạnh phúc", "Giờ Việt Nam", "Trung tâm Thông tin, Chuyển đổi số và Dịch vụ dân số", "CỤC DÂN SỐ - BỘ Y TẾ",
    ];

    [Fact]
    public void Every_text_of_the_server_has_its_English()
    {
        var root = Path.Combine(RepoRoot(), "src");
        var notifications = File.ReadAllText(Path.Combine(root, "BlueDrive.Application", "Localization", "NotificationText.en.json"));
        var missing = new List<string>();
        var read = 0;
        foreach (var file in Directory.EnumerateFiles(root, "*.cs", SearchOption.AllDirectories))
        {
            var rel = Path.GetRelativePath(root, file).Replace('\\', '/');
            if (rel.Contains("/obj/") || rel.Contains("/bin/") || rel.Contains("Migrations") || Allowed.ContainsKey(Path.GetFileName(file))) continue;
            foreach (var text in CSharpTexts.Read(File.ReadAllText(file)))
            {
                if (!ServerTextCatalogueTests.VietnameseLetter.IsMatch(text.Value) || Unseen.Contains(text.Call)) continue;
                read++;
                if (ServerText.Known.Contains(text.Value) || LabelText.Knows(text.Value) || Fine.Contains(text.Value)
                    || notifications.Contains(JsonSerializer.Serialize(text.Value, Relaxed), StringComparison.Ordinal)) continue;
                missing.Add($"{rel}:{text.Line} ({text.Call}): {text.Value}");
            }
        }
        read.Should().BeGreaterThan(1500);
        string.Join("\n", missing).Should().BeEmpty("each Vietnamese text needs its English in src/BlueDrive.Application/Localization");
    }

    private static readonly JsonSerializerOptions Relaxed = new() { Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    [Theory]
    [InlineData("Chỉnh sửa", "Can edit")]
    [InlineData("Kế thừa từ \"Hợp đồng\"", "Inherited from \"Hợp đồng\"")]
    [InlineData("Lập hồ sơ sự cố (Mã độc, mức độ Cao) từ cảnh báo: abc", "Incident opened (Malware, severity High) from the alert: abc")]
    [InlineData("Trạng thái: Đang điều tra; Cập nhật mô tả; gọi lại sau", "Status: Investigating; Changed the description; gọi lại sau")]
    [InlineData("Cột thư viện \"Ảnh\": cột ảnh chuyển thành cột liên kết tới ảnh.", "Library column \"Ảnh\": the picture column becomes a column of links to the pictures.")]
    [InlineData("Cột \"Hạn\" của tệp \"a.docx\": không phải ngày", "Column \"Hạn\" of the file \"a.docx\": is not a date")]
    [InlineData("Bản sửa của anh Hùng", "Bản sửa của anh Hùng")]
    public void A_label_reads_in_English_and_what_people_wrote_stays(string vi, string en) => LabelText.ToEnglish(vi).Should().Be(en);

    private static string RepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "BlueDrive.slnx"))) dir = dir.Parent;
        return dir?.FullName ?? throw new InvalidOperationException("BlueDrive.slnx not found above the test directory.");
    }
}

/// <summary>The same screens read in English and in Vietnamese: labels, reports, exports, the reports the Worker builds, and a Space's folders.</summary>
[Collection(ApiCollection.Name)]
public sealed class LabelLanguageTests(ApiFactory factory)
{
    [Fact]
    public async Task Labels_and_exports_read_in_the_language_of_the_person()
    {
        await factory.AdminClientAsync();
        var vi = factory.BearerClient(factory.Admin);
        var en = factory.BearerClient(factory.Admin);
        en.DefaultRequestHeaders.AcceptLanguage.Clear();
        en.DefaultRequestHeaders.AcceptLanguage.ParseAdd("en");

        async Task<string> EditorAsync(HttpClient c) => (await (await c.GetAsync("/api/v1/permission-levels")).ReadJsonAsync()).EnumerateArray()
            .Single(l => l.GetProperty("code").GetString() == "editor").GetProperty("name").GetString()!;
        (await EditorAsync(en)).Should().Be("Can edit");
        (await EditorAsync(vi)).Should().Be("Chỉnh sửa");

        // An access report and its export.
        var report = await (await en.GetAsync("/api/v1/admin/reports/links")).ReadJsonAsync();
        report.GetProperty("title").GetString().Should().Be("Active links");
        report.GetProperty("columns").EnumerateArray().Select(c => c.GetString()).Should().StartWith(["Item", "Space / Drive", "Who can use it"]);
        (await FirstCellAsync(await en.GetAsync("/api/v1/admin/reports/links/export?format=xlsx"))).Should().Be("ACTIVE LINKS");
        (await FirstCellAsync(await vi.GetAsync("/api/v1/admin/reports/links/export?format=xlsx"))).Should().Be("LIÊN KẾT ĐANG HIỆU LỰC");

        // A report the Worker builds later, with no request of its own: in the language it was asked for.
        foreach (var (client, title, action) in new[] { (en, "ACTIVITY LOG REPORT", "Sign in"), (vi, "BÁO CÁO NHẬT KÝ HOẠT ĐỘNG", "Đăng nhập") })
        {
            var job = (await (await client.PostAsJsonAsync("/api/v1/reports/export", new { reportType = "audit_logs", format = "xlsx", parameters = new { actions = new[] { "login" } } }))
                .ReadJsonAsync()).GetProperty("id").GetGuid();
            using (var scope = factory.Services.CreateScope())
                await scope.ServiceProvider.GetRequiredService<ISender>().Send(new RunReportJobCommand(job));
            var url = (await (await client.GetAsync($"/api/v1/reports/{job}/download-url")).ReadJsonAsync()).GetProperty("url").GetString()!;
            using var book = new XLWorkbook(new MemoryStream(await factory.CreateClient().GetByteArrayAsync(url)));
            book.Worksheet(1).Cell(1, 1).GetString().Should().Be(title);
            book.Worksheet(1).Cell(3, 1).GetString().Should().EndWith(": " + action);
        }

        // The folders of a Space template are made in the language of the person making it; somebody's Drive goes by name in English.
        var space = (await (await en.PostAsJsonAsync("/api/v1/workspaces", new { name = $"EN {Guid.NewGuid():N}", type = "group", template = "project" })).ReadJsonAsync()).GetProperty("id").GetGuid();
        var folders = (await (await en.GetAsync($"/api/v1/storage/folders?workspaceId={space}")).ReadJsonAsync()).GetProperty("items").GetProperty("items").EnumerateArray()
            .Select(i => i.GetProperty("item").GetProperty("name").GetString());
        folders.Should().BeEquivalentTo(["Plans", "Design documents", "Meeting minutes", "Progress reports", "Contracts"]);
        var drive = await StorageTests.PersonalWorkspaceAsync(vi);
        async Task<string> DriveAsync(HttpClient c) => (await (await c.GetAsync($"/api/v1/workspaces/{drive}")).ReadJsonAsync()).GetProperty("name").GetString()!;
        (await DriveAsync(vi)).Should().Be("Tài liệu của " + await DriveAsync(en));
    }

    private static async Task<string> FirstCellAsync(HttpResponseMessage response)
    {
        response.EnsureSuccessStatusCode();
        using var book = new XLWorkbook(new MemoryStream(await response.Content.ReadAsByteArrayAsync()));
        return book.Worksheet(1).Cell(1, 1).GetString();
    }
}
