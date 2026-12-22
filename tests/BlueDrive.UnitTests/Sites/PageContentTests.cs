using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using BlueDrive.Application.Common;
using BlueDrive.Application.Features.Pages;
using BlueDrive.Domain.Enums;
using BlueDrive.Infrastructure.Content;
using FluentAssertions;

namespace BlueDrive.UnitTests.Sites;

/// <summary>Page content (spec 2.2) and content filtering (spec 0.2.4, 8, 9: "bộ mẫu XSS").</summary>
public class PageContentTests
{
    private static readonly ContentSanitizer S = new();
    private static readonly WebPartContext Ctx = new(["youtube.com", "player.vimeo.com"]);

    /// <summary>Classic XSS payloads: none of them may keep a script, an event handler, a javascript: link or a foreign frame.</summary>
    public static readonly TheoryData<string> Xss = new()
    {
        "<script>alert(1)</script>",
        "<img src=x onerror=alert(1)>",
        "<a href=\"javascript:alert(1)\">x</a>",
        "<a href=\"JaVaScRiPt:alert(1)\">x</a>",
        "<a href=\"&#106;avascript:alert(1)\">x</a>",
        "<svg><script>alert(1)</script></svg>",
        "<svg onload=alert(1)>",
        "<iframe src=\"https://evil.example\"></iframe>",
        "<p style=\"background:url(javascript:alert(1))\">x</p>",
        "<p style=\"width: expression(alert(1))\">x</p>",
        "<div onclick=\"alert(1)\">x</div>",
        "<math><mtext><table><mglyph><style><img src=x onerror=alert(1)>",
        "<object data=\"data:text/html,<script>alert(1)</script>\"></object>",
        "<form action=\"https://evil.example\"><input name=x></form>",
        "<p id=\"x onmouseover=alert(1)\">y</p>",
        "<base href=\"https://evil.example/\">",
        "<meta http-equiv=\"refresh\" content=\"0;url=https://evil.example\">",
    };

    /// <summary>Parsed as a browser would: no executable element, no event handler, no script URL. (Escaped text such as "&lt;img onerror&gt;" is harmless.)</summary>
    private static void Safe(string html)
    {
        var doc = new AngleSharp.Html.Parser.HtmlParser().ParseDocument("<body>" + html);
        foreach (var el in doc.Body!.QuerySelectorAll("*"))
        {
            new[] { "script", "iframe", "object", "embed", "form", "input", "base", "meta", "style", "svg", "math", "img" }.Should().NotContain(el.LocalName, "in " + html);
            foreach (var attr in el.Attributes)
            {
                attr.Name.Should().NotStartWith("on", "event handlers are dropped: " + html);
                if (attr.Name is "href" or "src" or "action" or "formaction" or "xlink:href")
                    attr.Value.Trim().ToLowerInvariant().Should().NotStartWith("javascript:").And.NotStartWith("data:").And.NotStartWith("vbscript:");
                if (attr.Name == "style") attr.Value.ToLowerInvariant().Should().NotContain("url(").And.NotContain("expression(");
            }
        }
    }

    [Theory, MemberData(nameof(Xss))]
    public void Rich_text_keeps_nothing_executable(string payload) => Safe(S.Html(payload));

    [Theory, MemberData(nameof(Xss))]
    public void Markdown_keeps_nothing_executable(string payload)
    {
        Safe(S.Markdown(payload));
        Safe(S.Markdown($"[link](javascript:alert(1)) {payload}"));
    }

    [Theory, MemberData(nameof(Xss))]
    public void Titles_are_plain_text(string payload) => S.Text(payload, 255).Should().NotContain("<");

    [Fact]
    public void Rich_text_keeps_formatting()
    {
        var html = S.Html("<h2 id=\"intro\">Intro</h2><p style=\"text-align:center;color:#c00\"><strong>a</strong> <a href=\"https://example.com\">b</a></p><table><tr><td colspan=\"2\">c</td></tr></table>");
        html.Should().Contain("<h2 id=\"intro\">").And.Contain("text-align: center").And.Contain("<strong>a</strong>").And.Contain("colspan=\"2\"")
            .And.Contain("rel=\"noopener noreferrer\"");
    }

    [Theory]
    [InlineData("https://www.youtube.com/embed/abc", "https://www.youtube.com/embed/abc")]
    [InlineData("<iframe src=\"https://player.vimeo.com/video/1\" onload=\"x()\"></iframe>", "https://player.vimeo.com/video/1")]
    [InlineData("http://www.youtube.com/embed/abc", null)]
    [InlineData("https://evil.example/embed", null)]
    [InlineData("https://youtube.com.evil.example/x", null)]
    [InlineData("<script src=\"https://youtube.com/x.js\"></script>", null)]
    [InlineData("<iframe src=\"https://youtube.com/a\"></iframe><iframe src=\"https://youtube.com/b\"></iframe>", null)]
    [InlineData("javascript:alert(1)", null)]
    public void Embeds_only_frame_https_pages_of_allowed_hosts(string source, string? expected) =>
        S.EmbedSource(source, Ctx.EmbedHosts).Should().Be(expected);

    private static JsonObject Page(params JsonObject[] webParts) =>
        PageContent.New(null, [PageContent.Section("one", [webParts])]);

    [Fact]
    public void Content_is_cleaned_on_the_server()
    {
        var content = Page(PageContent.WebPart("text", new JsonObject { ["html"] = "<p>ok</p><script>alert(1)</script>" }),
            PageContent.WebPart("markdown", new JsonObject { ["source"] = "# Title\n<img src=x onerror=alert(1)>" }),
            PageContent.WebPart("button", new JsonObject { ["label"] = "<b>Go</b>", ["url"] = "/sites/x" }));
        var clean = PageContent.Validate(content, S, Ctx);
        var parts = clean["sections"]![0]!["columns"]![0]!["webParts"]!.AsArray();
        parts[0]!["props"]!["html"]!.GetValue<string>().Should().Be("<p>ok</p>");
        var md = parts[1]!["props"]!["html"]!.GetValue<string>();
        md.Should().Contain("<h1");
        Safe(md);
        parts[2]!["props"]!["label"]!.GetValue<string>().Should().Be("Go");
    }

    [Fact]
    public void Unknown_types_unsafe_links_bad_layouts_and_foreign_embeds_are_refused()
    {
        FluentActions.Invoking(() => PageContent.Validate(Page(PageContent.WebPart("script", new JsonObject())), S, Ctx)).Should().Throw<AppException>().WithMessage("*không tồn tại*");
        FluentActions.Invoking(() => PageContent.Validate(Page(PageContent.WebPart("button", new JsonObject { ["label"] = "x", ["url"] = "javascript:alert(1)" })), S, Ctx))
            .Should().Throw<AppException>();
        FluentActions.Invoking(() => PageContent.Validate(Page(PageContent.WebPart("embed", new JsonObject { ["source"] = "https://evil.example", ["title"] = "x" })), S, Ctx))
            .Should().Throw<AppException>().WithMessage("*miền được phép*");
        FluentActions.Invoking(() => PageContent.Validate(Page(PageContent.WebPart("image", new JsonObject { ["fileId"] = "nope" })), S, Ctx))
            .Should().Throw<AppException>().WithMessage("*mã định danh*");
        FluentActions.Invoking(() => PageContent.Validate(Page(PageContent.WebPart("text", new JsonObject { ["html"] = "x", ["onload"] = "y" })), S, Ctx))
            .Should().Throw<AppException>().WithMessage("*không được hỗ trợ*");
        var badLayout = PageContent.New(null, [PageContent.Section("two", [[]])]);
        FluentActions.Invoking(() => PageContent.Validate(badLayout, S, Ctx)).Should().Throw<AppException>().WithMessage("*cần 2 cột*");
        var fullWidth = PageContent.New(null, [PageContent.Section("fullWidth", [[PageContent.WebPart("documentLibrary", new JsonObject { ["libraryId"] = Guid.NewGuid().ToString() })]])]);
        FluentActions.Invoking(() => PageContent.Validate(fullWidth, S, Ctx)).Should().Throw<AppException>().WithMessage("*toàn chiều rộng*");
        var twoVertical = PageContent.New(null, [PageContent.Section("one", [[]], vertical: true), PageContent.Section("one", [[]], vertical: true)]);
        FluentActions.Invoking(() => PageContent.Validate(twoVertical, S, Ctx)).Should().Throw<AppException>().WithMessage("*một phần dọc*");
    }

    /// <summary>SP-065: web parts anywhere on 12 columns; overlaps left by two editors are arranged, not refused.</summary>
    [Fact]
    public void A_flexible_section_gives_every_part_its_own_place_in_reading_order()
    {
        JsonObject Part(string id, JsonNode? grid)
        {
            var wp = PageContent.WebPart("text", new JsonObject { ["html"] = $"<p>{id}</p>" });
            wp["id"] = id;
            if (grid is not null) wp["grid"] = grid;
            return wp;
        }
        JsonObject At(int x, int y, int w, int h) => new() { ["x"] = x, ["y"] = y, ["w"] = w, ["h"] = h };
        List<string> Places(string layout, params JsonObject[] parts) =>
            PageContent.Validate(PageContent.New(null, [PageContent.Section(layout, [parts])]), S, Ctx)["sections"]![0]!["columns"]![0]!["webParts"]!.AsArray()
                .Select(w => $"{w!["id"]} {w["grid"]?["x"]},{w["grid"]?["y"]} {w["grid"]?["w"]}x{w["grid"]?["h"]}").ToList();

        Places("flexible", Part("right", At(6, 0, 6, 4)), Part("none", null), Part("left", At(0, 0, 6, 8)), Part("over", At(4, 2, 4, 3)), Part("wide", At(9, 20, 8, 2)))
            .Should().Equal("left 0,0 6x8", "right 6,0 6x4", "over 4,8 4x3", "wide 4,20 8x2", "none 0,22 6x6");
        Places("flexible").Should().BeEmpty();
        Places("one", Part("a", At(1, 1, 1, 1))).Should().Equal("a , x");
        FluentActions.Invoking(() => Places("flexible", Part("a", At(12, 0, 1, 1)))).Should().Throw<AppException>().WithMessage("*grid*");
        FluentActions.Invoking(() => Places("flexible", Part("a", "x"))).Should().Throw<AppException>().WithMessage("*grid*");
    }

    [Fact]
    public void An_events_part_reads_a_list_or_the_site_hub()
    {
        JsonObject Events(JsonObject props) { props["layout"] = "cards"; props["count"] = 4; return Page(PageContent.WebPart("events", props)); }
        PageContent.Validate(Events(new JsonObject { ["source"] = "hub" }), S, Ctx);
        PageContent.Validate(Events(new JsonObject { ["listId"] = Guid.NewGuid().ToString() }), S, Ctx);
        PageContent.Validate(Events(new JsonObject { ["source"] = "list", ["listId"] = Guid.NewGuid().ToString() }), S, Ctx);
        FluentActions.Invoking(() => PageContent.Validate(Events(new JsonObject()), S, Ctx)).Should().Throw<AppException>().WithMessage("*danh sách Sự kiện*");
        FluentActions.Invoking(() => PageContent.Validate(Events(new JsonObject { ["source"] = "list" }), S, Ctx)).Should().Throw<AppException>();
        FluentActions.Invoking(() => PageContent.Validate(Events(new JsonObject { ["source"] = "site" }), S, Ctx)).Should().Throw<AppException>();
        PageContent.Validate(Page(PageContent.WebPart("news", new JsonObject { ["source"] = "hub", ["layout"] = "list", ["count"] = 4 })), S, Ctx);
        PageContent.Validate(Page(PageContent.WebPart("news", new JsonObject { ["source"] = "site", ["layout"] = "filmstrip", ["count"] = 8 })), S, Ctx);
        JsonObject Pinned(int n) => Page(PageContent.WebPart("news", new JsonObject
        {
            ["source"] = "site", ["layout"] = "list", ["count"] = 4, ["pinnedIds"] = new JsonArray(Enumerable.Range(0, n).Select(_ => (JsonNode?)Guid.NewGuid().ToString()).ToArray()),
        }));
        PageContent.Validate(Pinned(10), S, Ctx);
        PageContent.Validate(Page(PageContent.WebPart("highlightedContent", new JsonObject
        {
            ["scope"] = "site", ["kinds"] = new JsonArray("page", "file"), ["layout"] = "cards", ["count"] = 6, ["sort"] = "views",
        })), S, Ctx);
        PageContent.Validate(Page(PageContent.WebPart("highlightedContent", new JsonObject
        {
            ["scope"] = "all", ["kinds"] = new JsonArray("news"), ["layout"] = "list", ["count"] = 6, ["sort"] = "trending",
        })), S, Ctx);
        // Up to 200 items, like SharePoint.
        JsonObject Highlighted(int count) => Page(PageContent.WebPart("highlightedContent", new JsonObject
        {
            ["scope"] = "site", ["kinds"] = new JsonArray("file"), ["layout"] = "cards", ["count"] = count,
        }));
        PageContent.Validate(Highlighted(200), S, Ctx);
        // Quick stats as a chart (SharePoint's Quick chart): bar or pie, nothing else.
        JsonObject Stats(string display) => Page(PageContent.WebPart("quickStats", new JsonObject { ["listId"] = Guid.NewGuid().ToString(), ["groupBy"] = "status", ["display"] = display }));
        PageContent.Validate(Stats("pie"), S, Ctx);
        PageContent.Validate(Stats("bar"), S, Ctx);
        FluentActions.Invoking(() => PageContent.Validate(Stats("line"), S, Ctx)).Should().Throw<AppException>();
        FluentActions.Invoking(() => PageContent.Validate(Highlighted(201), S, Ctx)).Should().Throw<AppException>();
        PageContent.Validate(Page(PageContent.WebPart("news", new JsonObject
        {
            ["source"] = "all", ["layout"] = "list", ["count"] = 4, ["search"] = "dân số", ["withinDays"] = 30, ["propertyKey"] = "chu_de", ["propertyValue"] = "Sức khỏe", ["propertyKey2"] = "khu_vuc", ["propertyValue2"] = "Bắc",
        })), S, Ctx);
        FluentActions.Invoking(() => PageContent.Validate(Page(PageContent.WebPart("news", new JsonObject
        {
            ["source"] = "all", ["layout"] = "list", ["count"] = 4, ["withinDays"] = 0,
        })), S, Ctx)).Should().Throw<AppException>();
        FluentActions.Invoking(() => PageContent.Validate(Pinned(11), S, Ctx)).Should().Throw<AppException>("at most 10 pinned news");
        PageContent.Validate(Page(PageContent.WebPart("sites", new JsonObject { ["source"] = "hub", ["layout"] = "cards", ["count"] = 6 })), S, Ctx);
    }

    [Fact]
    public void Every_layout_has_valid_default_content()
    {
        foreach (var layout in Enum.GetValues<PageLayout>())
            PageContent.Validate(PageContent.Default(layout, "T"), S, Ctx)["schemaVersion"]!.GetValue<int>().Should().Be(PageContent.CurrentVersion);
    }

    [Fact]
    public void Older_content_is_upgraded_to_the_current_schema()
    {
        var v0 = JsonNode.Parse("""{ "sections": [ { "id": "a", "layout": "two", "columns": [ [ { "id": "w", "type": "text", "props": { "html": "<p>x</p>" } } ], [] ] } ] }""")!.AsObject();
        var up = PageContent.Validate(v0, S, Ctx);
        up["schemaVersion"]!.GetValue<int>().Should().Be(1);
        up["sections"]![0]!["columns"]![0]!["webParts"]![0]!["props"]!["html"]!.GetValue<string>().Should().Be("<p>x</p>");
        FluentActions.Invoking(() => PageContent.Upgrade(JsonNode.Parse("""{ "schemaVersion": 99, "sections": [] }""")!.AsObject())).Should().Throw<AppException>();
    }

    [Fact]
    public void Viewers_only_get_what_their_audiences_allow()
    {
        var group = Guid.NewGuid();
        var hidden = PageContent.WebPart("text", new JsonObject { ["html"] = "secret" });
        hidden["audiences"] = new JsonArray(group.ToString());
        var section = PageContent.Section("one", [[PageContent.WebPart("text", new JsonObject { ["html"] = "open" }), hidden]]);
        var content = PageContent.New(null, [section]);
        PageContent.ForViewer(content, []).ToJsonString().Should().Contain("open").And.NotContain("secret");
        PageContent.ForViewer(content, [group]).ToJsonString().Should().Contain("secret");
    }

    [Fact]
    public void File_ids_of_images_galleries_and_heroes_are_found()
    {
        var a = Guid.NewGuid();
        var b = Guid.NewGuid();
        var c = Guid.NewGuid();
        var content = Page(PageContent.WebPart("image", new JsonObject { ["fileId"] = a.ToString() }),
            PageContent.WebPart("imageGallery", new JsonObject { ["layout"] = "grid", ["images"] = new JsonArray(new JsonObject { ["fileId"] = b.ToString() }) }),
            PageContent.WebPart("hero", new JsonObject { ["layout"] = "tiles", ["items"] = new JsonArray(new JsonObject { ["title"] = "t", ["fileId"] = c.ToString() }) }));
        PageContent.FileIds(content).Should().BeEquivalentTo([a, b, c]);
    }

    [Fact]
    public void The_browser_registry_lists_the_same_web_parts_as_the_server()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "BlueDrive.slnx"))) dir = dir.Parent;
        var file = Path.Combine(dir!.FullName, "web", "src", "features", "pages", "webparts", "registry.tsx");
        var keys = Regex.Matches(File.ReadAllText(file), @"^\s{2}(\w+): \{", RegexOptions.Multiline).Select(m => m.Groups[1].Value).ToList();
        keys.Should().BeEquivalentTo(WebPartRegistry.All.Select(t => t.Key), "every web part has a server schema and a browser component");
    }
}
