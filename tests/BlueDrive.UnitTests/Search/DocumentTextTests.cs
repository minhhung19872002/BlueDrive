using System.IO.Compression;
using System.Text;
using BlueDrive.Infrastructure.Media;
using FluentAssertions;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using QuestPDF.Fluent;

namespace BlueDrive.UnitTests.Search;

/// <summary>Text read from documents for searching inside them.</summary>
public class DocumentTextTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "bd-doctext-" + Guid.NewGuid().ToString("N"));

    public DocumentTextTests() => Directory.CreateDirectory(_dir);

    public void Dispose() => Directory.Delete(_dir, true);

    private string Package(string name, params (string Part, string Xml)[] parts)
    {
        var path = Path.Combine(_dir, name);
        using var zip = ZipFile.Open(path, ZipArchiveMode.Create);
        foreach (var (part, xml) in parts)
        {
            using var w = new StreamWriter(zip.CreateEntry(part).Open(), new UTF8Encoding(false));
            w.Write(xml);
        }
        return path;
    }

    private const string W = "xmlns:w=\"http://schemas.openxmlformats.org/wordprocessingml/2006/main\"";
    private const string A = "xmlns:a=\"http://schemas.openxmlformats.org/drawingml/2006/main\"";

    [Fact]
    public async Task Word_paragraphs_headers_and_tables_are_read_with_spaces_between_them()
    {
        var docx = Package("bien-ban.docx",
            ("word/document.xml", $"<w:document {W}><w:body><w:p><w:r><w:t>BIÊN BẢN</w:t></w:r><w:r><w:t xml:space=\"preserve\"> BÀN GIAO</w:t></w:r></w:p>" +
                                  "<w:tbl><w:tr><w:tc><w:p><w:r><w:t>Bên</w:t></w:r><w:r><w:tab/><w:t>A</w:t></w:r></w:p></w:tc></w:tr></w:tbl>" +
                                  "<w:p><w:r><w:t>Trung tâm Dự báo</w:t></w:r></w:p></w:body></w:document>"),
            ("word/header1.xml", $"<w:hdr {W}><w:p><w:r><w:t>Cộng hòa xã hội chủ nghĩa Việt Nam</w:t></w:r></w:p></w:hdr>"),
            ("word/styles.xml", $"<w:styles {W}><w:style><w:name w:val=\"Không phải nội dung\"/></w:style></w:styles>"));
        var text = await DocumentText.ExtractAsync(docx, "docx", default);
        text.Should().Be("BIÊN BẢN BÀN GIAO Bên A Trung tâm Dự báo Cộng hòa xã hội chủ nghĩa Việt Nam");
    }

    [Fact]
    public async Task Excel_cells_are_read_from_a_real_workbook()
    {
        var path = Path.Combine(_dir, "ke-hoach.xlsx");
        using (var wb = new ClosedXML.Excel.XLWorkbook())
        {
            var ws = wb.AddWorksheet("Kế hoạch");
            ws.Cell(1, 1).Value = "Hạng mục";
            ws.Cell(2, 1).Value = "Tờ rơi dân số";
            ws.Cell(2, 2).Value = 1500;
            wb.AddWorksheet("Phụ lục").Cell(1, 1).Value = "Ngân sách Quảng Trị";
            wb.SaveAs(path);
        }
        var text = await DocumentText.ExtractAsync(path, "xlsx", default);
        text.Should().Contain("Hạng mục").And.Contain("Tờ rơi dân số").And.Contain("Ngân sách Quảng Trị");
    }

    [Fact]
    public async Task PowerPoint_slides_come_in_slide_order_and_open_document_text_is_read()
    {
        var pptx = Package("trinh-chieu.pptx",
            ("ppt/slides/slide10.xml", $"<p:sld {A} xmlns:p=\"p\"><a:p><a:r><a:t>Mười</a:t></a:r></a:p></p:sld>"),
            ("ppt/slides/slide2.xml", $"<p:sld {A} xmlns:p=\"p\"><a:p><a:r><a:t>Hai</a:t></a:r></a:p></p:sld>"));
        (await DocumentText.ExtractAsync(pptx, "pptx", default)).Should().Be("Hai Mười");

        var odt = Package("van-ban.odt", ("content.xml",
            "<office:document-content xmlns:office=\"o\" xmlns:text=\"t\"><office:body><office:text>" +
            "<text:h>Tiêu đề</text:h><text:p>Nội dung <text:span>có định dạng</text:span></text:p></office:text></office:body></office:document-content>"));
        (await DocumentText.ExtractAsync(odt, "odt", default)).Should().Be("Tiêu đề Nội dung có định dạng");
    }

    [Fact]
    public async Task Text_files_and_damaged_or_unknown_files()
    {
        var txt = Path.Combine(_dir, "ghi-chu.txt");
        await File.WriteAllTextAsync(txt, "dòng 1\r\n\r\n\tdòng\u0001 2  ");
        (await DocumentText.ExtractAsync(txt, "TXT", default)).Should().Be("dòng 1 dòng 2");

        var broken = Path.Combine(_dir, "hong.docx");
        await File.WriteAllTextAsync(broken, "không phải zip");
        (await DocumentText.ExtractAsync(broken, "docx", default)).Should().BeNull();
        (await DocumentText.ExtractAsync(txt, "mp4", default)).Should().BeNull();
        DocumentText.Supports("PDF").Should().BeTrue();
        DocumentText.Supports("exe").Should().BeFalse();
    }

    [Fact]
    public async Task Rich_text_is_read_without_its_control_words_fonts_or_pictures()
    {
        // As Word saves it: Vietnamese as \uN with a one-character fallback, accents of the code page as \'hh, a font table and a picture.
        var rtf = Path.Combine(_dir, "cong-van.rtf");
        await File.WriteAllTextAsync(rtf,
            @"{\rtf1\ansi\ansicpg1252\deff0{\fonttbl{\f0\fswiss Arial;}}{\colortbl;\red0\green0\blue0;}" +
            @"{\*\generator Riched20;}\uc1\pard\b C\u244?ng v\u259?n\b0  s\u7889? 12\par " +
            @"Caf\'e9 {\pict\pngblip 89504e47}\tab Qu\u7843?ng Tr\u7883?\par {\*\fldinst HYPERLINK ""x""}{\fldrslt li\u234?n k\u7871?t}\cell \{a\}}",
            Encoding.ASCII);
        (await DocumentText.ExtractAsync(rtf, "RTF", default)).Should().Be("Công văn số 12 Café Quảng Trị liên kết {a}");

        var notRtf = Path.Combine(_dir, "gia.rtf");
        await File.WriteAllTextAsync(notRtf, "chỉ là chữ");
        (await DocumentText.ExtractAsync(notRtf, "rtf", default)).Should().BeNull();
    }

    [Fact]
    public async Task Web_pages_are_read_without_markup_scripts_or_styles()
    {
        var html = Path.Combine(_dir, "trang.html");
        await File.WriteAllTextAsync(html,
            "<html><head><title>Bản tin</title><style>.a{color:red}</style></head><body><h1>Dân số</h1><p>Kế hoạch <b>2026</b></p>" +
            "<script>var secret = 1;</script><ul><li>một</li><li>hai</li></ul></body></html>");
        (await DocumentText.ExtractAsync(html, "html", default)).Should().Be("Bản tin Dân số Kế hoạch 2026 một hai");
    }

    [Fact]
    public async Task Pdf_text_is_read_through_pdftotext()
    {
        // poppler-utils is in the worker image and on the CI runner; a development machine without it gets no text, not an error.
        BlueDrive.Infrastructure.Reporting.PdfFonts.EnsureRegistered();
        var pdf = Path.Combine(_dir, "bao-cao.pdf");
        Document.Create(d => d.Page(page => page.Content().Text("Báo cáo dân số tỉnh Quảng Trị năm 2026"))).GeneratePdf(pdf);
        var text = await DocumentText.ExtractAsync(pdf, "pdf", default);
        if (!PdftotextInstalled()) { text.Should().BeNull(); return; }
        text.Should().Be("Báo cáo dân số tỉnh Quảng Trị năm 2026");
    }

    [Fact]
    public async Task Text_in_pictures_and_scanned_documents_is_recognised()
    {
        const string sentence = "Kế hoạch triển khai công tác dân số năm 2026";
        var ocr = new Ocr(Options.Create(new OcrOptions()), NullLogger<Ocr>.Instance);
        // Tesseract is in the worker image and on the CI runner.
        if (!Installed("tesseract")) { (await ocr.AvailableAsync(default)).Should().BeFalse(); return; }
        BlueDrive.Infrastructure.Reporting.PdfFonts.EnsureRegistered();
        var picture = Document.Create(d => d.Page(page => { page.Size(500, 200); page.Margin(40); page.Content().Text(sentence); }))
            .GenerateImages(new QuestPDF.Infrastructure.ImageGenerationSettings { RasterDpi = 144 }).Single();
        var png = Path.Combine(_dir, "anh.png");
        await File.WriteAllBytesAsync(png, picture);
        (await ocr.ReadAsync(png, "PNG", default)).Should().Be(sentence);

        // A scan: two pages that are only pictures, the second one upside down (some lines are needed to tell which way is up).
        string[] lines = ["Căn cứ quyết định của Bộ trưởng Bộ Y tế", "Giao các đơn vị phối hợp thực hiện", "Báo cáo kết quả trước ngày 30 tháng 11", "Kinh phí lấy từ nguồn ngân sách nhà nước"];
        var turned = Document.Create(d => d.Page(page => { page.Size(500, 300); page.Margin(40); page.Content().Column(col => { foreach (var l in lines) col.Item().Text(l); }); }))
            .GenerateImages(new QuestPDF.Infrastructure.ImageGenerationSettings { RasterDpi = 144 }).Single();
        var pdf = Path.Combine(_dir, "quet.pdf");
        Document.Create(d =>
        {
            d.Page(page => page.Content().Image(picture));
            d.Page(page => page.Content().RotateRight().RotateRight().Image(turned));
        }).GeneratePdf(pdf);
        (await DocumentText.ExtractAsync(pdf, "pdf", default))!.Length.Should().BeLessThan(Ocr.ScannedPdfChars);
        (await ocr.ReadAsync(pdf, "pdf", default)).Should().Be($"{sentence} {string.Join(' ', lines)}");

        await File.WriteAllTextAsync(png, "not a picture");
        (await ocr.ReadAsync(png, "png", default)).Should().BeEmpty();
    }

    [Fact]
    public void Words_the_recogniser_is_not_sure_about_are_dropped()
    {
        static string Row(int level, double confidence, string text) => $"{level}\t1\t1\t1\t1\t1\t0\t0\t9\t9\t{confidence.ToString(System.Globalization.CultureInfo.InvariantCulture)}\t{text}";
        Ocr.Words(string.Join('\n', "level\tpage_num", Row(4, -1, ""), Row(5, 96.2, "Hóa"), Row(5, 93, "-"), Row(5, 41.7, "Qs"), Row(5, 60, "đơn")))
            .Should().Be("Hóa đơn");
        // A 6 at the end of a number comes back as "ó"; a word keeps its letters.
        Ocr.Words(string.Join('\n', new[] { "1823200ó", "24/12/202ó.", "2ó", "có", "A4ó", "2026" }.Select(w => Row(5, 90, w)))).Should().Be("18232006 24/12/2026. 26 có A4ó 2026");
    }

    private static bool PdftotextInstalled() => Installed("pdftotext");

    private static bool Installed(string tool) =>
        (Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator)
            .Any(d => File.Exists(Path.Combine(d, tool)) || File.Exists(Path.Combine(d, tool + ".exe")));

    [Fact]
    public async Task Output_is_capped_however_large_the_document()
    {
        var huge = string.Concat(Enumerable.Repeat("<w:p><w:r><w:t>dân số kế hoạch hóa gia đình</w:t></w:r></w:p>", 20_000));
        var docx = Package("dai.docx", ("word/document.xml", $"<w:document {W}><w:body>{huge}</w:body></w:document>"));
        (await DocumentText.ExtractAsync(docx, "docx", default))!.Length.Should().BeLessThanOrEqualTo(DocumentText.MaxChars);
    }
}
