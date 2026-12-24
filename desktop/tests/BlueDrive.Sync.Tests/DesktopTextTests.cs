using System.Globalization;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;
using BlueDrive.Sync.Agent;
using BlueDrive.Sync.Core;
using FluentAssertions;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace BlueDrive.Sync.Tests;

/// <summary>The desktop app speaks English by default: every text has its English, and what it wrote on the disk in the other language is still recognised.</summary>
[Collection(LanguageCollection.Name)]
public sealed partial class DesktopTextTests : IDisposable
{
    public void Dispose() => DesktopText.Use("vi"); // the other tests read Vietnamese (TestLanguage)

    [Fact]
    public void Every_text_of_the_app_has_an_English_one()
    {
        var known = DesktopText.Catalogue;
        var (texts, loose) = Scan();
        string.Join("\n", loose).Should().BeEmpty("a Vietnamese text the user can read goes through Tr(…)");
        var missing = texts.Where(t => !known.ContainsKey(t.Key)).Select(t => $"{t.Value}: {t.Key}").ToList();
        if (Environment.GetEnvironmentVariable("DESKTOP_TEXT_DUMP") is { Length: > 0 } dump)
            File.WriteAllText(dump, System.Text.Json.JsonSerializer.Serialize(texts, Readable));
        string.Join("\n", missing).Should().BeEmpty("each text needs its English in Localization/DesktopText.en.json");
        known.Keys.Except(texts.Keys).Should().BeEmpty("no English is kept for a text that is gone");
    }

    [Fact]
    public void An_English_text_takes_the_same_values_and_has_no_Vietnamese_left()
    {
        foreach (var (vi, en) in DesktopText.Catalogue)
        {
            Holes(en).Should().Equal(Holes(vi), "\"{0}\" is filled with the values of the Vietnamese text", en);
            // "Tiếng Việt" and the like are names; nothing else may be left.
            Vietnamese().IsMatch(en).Should().BeFalse("\"{0}\" is the English of \"{1}\"", en, vi);
            (vi.StartsWith(' ') == en.StartsWith(' ') && vi.EndsWith(' ') == en.EndsWith(' ')).Should().BeTrue("\"{0}\" is put next to another text", en);
        }

        static IEnumerable<string> Holes(string text) => Hole().Matches(text.Replace("{{", "").Replace("}}", "")).Select(m => m.Groups[1].Value).Order();
    }

    [Fact]
    public void Values_go_into_the_text_of_the_language()
    {
        DesktopText.Use("en");
        var name = "{kế hoạch}.docx";
        DesktopText.Tr($"Đã lưu: {name}").Should().Be("Saved: {kế hoạch}.docx");
        DesktopText.Tr($"{new DateTime(2026, 12, 24, 14, 5, 0):dd/MM/yyyy HH:mm}").Should().Be("Dec 24, 2026 14:05");
        DesktopText.Tr($"Đang đồng bộ {1} tệp").Should().Be("Syncing 1 file");
        DesktopText.Tr($"Đang đồng bộ {12} tệp").Should().Be("Syncing 12 files");
        SyncClientPolicy.FormatSize(3 * (1L << 29)).Should().Be("1.5 GB");
        DesktopText.Use("vi");
        DesktopText.Tr($"Đã lưu: {name}").Should().Be("Đã lưu: {kế hoạch}.docx");
        DesktopText.Tr($"{new DateTime(2026, 12, 24, 14, 5, 0):dd/MM/yyyy HH:mm}").Should().Be("24/12/2026 14:05");
    }

    [Theory]
    [InlineData("vi-VN", "vi")]
    [InlineData("en-US", "en")]
    [InlineData("fr-FR", "en")]
    [InlineData("", "en")]
    public void Without_a_choice_the_language_is_the_one_of_the_computer(string system, string expected) =>
        DesktopText.FromSystem(CultureInfo.GetCultureInfo(system)).Should().Be(expected);

    [Fact]
    public void Names_written_in_one_language_are_recognised_in_the_other()
    {
        foreach (var made in new[] { "en", "vi" })
        {
            DesktopText.Use(made);
            var copy = NameMapper.ConflictName("a.docx", "Lan", "PC", new DateTime(2026, 11, 3, 14, 5, 0));
            var link = SyncClientPolicy.LinkName("a.docx");
            var aside = IgnoreRules.NotSyncedFolder;
            foreach (var read in new[] { "en", "vi" })
            {
                DesktopText.Use(read);
                NameMapper.ConflictMarkers.Should().Contain(m => copy.Contains(m, StringComparison.Ordinal));
                IgnoreRules.IsIgnored(link).Should().BeTrue();
                IgnoreRules.IsNotSyncedFolder(aside).Should().BeTrue();
            }
        }
        DesktopText.Use("en");
        NameMapper.ConflictName("a.docx", "Lan", "PC", new DateTime(2026, 11, 3, 14, 5, 0)).Should().Be("a (Conflict copy - Lan - PC - 2026-11-03 1405).docx");
        IgnoreRules.NotSyncedFolder.Should().Be("_Not synced");
    }

    [Fact]
    public void The_groups_stay_in_the_folder_they_have()
    {
        DesktopText.Use("en");
        SyncAgent.GroupsFolderOf(["My files"]).Should().Be("Groups");
        SyncAgent.GroupsFolderOf(["Tài liệu của tôi", "Nhóm/Kế toán"]).Should().Be("Nhóm");
    }

    /// <summary>Two names that are one on this disk ("a?" is written "a？") get a second one, in the language of the app: changing it must not make files up or lose them.</summary>
    [Fact]
    public async Task Changing_the_language_keeps_files_whose_names_are_one_on_this_disk()
    {
        var clock = new FakeClock(new DateTime(2026, 11, 3, 7, 0, 0, DateTimeKind.Utc));
        var remote = new FakeRemoteStore(clock);
        using var pc = new Device("PC-A", remote, clock);
        remote.WebUpload(null, "a？.txt", Content.Of("một"));
        remote.WebUpload(null, "a?.txt", Content.Of("hai"));
        (await pc.SyncAsync()).Errors.Should().BeEmpty();
        pc.Fs.Files.Should().Contain(f => f.Contains("(trùng tên chữ hoa-thường)"));

        DesktopText.Use("en");
        for (var i = 0; i < 3; i++) (await pc.SyncAsync()).Errors.Should().BeEmpty();

        remote.Tree().Keys.Should().BeEquivalentTo("a？.txt", "a?.txt");
        pc.Fs.Files.Select(f => System.Text.Encoding.UTF8.GetString(pc.Fs.Read(f))).Should().BeEquivalentTo("một", "hai");
    }

    // ------------------------------------------------------------ reading the code

    private static readonly System.Text.Json.JsonSerializerOptions Readable = new() { WriteIndented = true, Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    /// <summary>Texts handed to Tr / Both (by template) with where they are, and Vietnamese texts that are not.</summary>
    private static (SortedDictionary<string, string> Texts, List<string> Loose) Scan()
    {
        var (texts, loose) = (new SortedDictionary<string, string>(StringComparer.Ordinal), new List<string>());
        var src = Path.Combine(Root(), "desktop", "src");
        foreach (var file in Directory.EnumerateFiles(src, "*.*", SearchOption.AllDirectories))
        {
            var rel = Path.GetRelativePath(src, file).Replace('\\', '/');
            // The Explorer menu is a library of its own, with its few texts in both languages next to each other.
            if (rel.Contains("/bin/") || rel.Contains("/obj/") || rel.StartsWith("BlueDrive.Shell/")) continue;
            if (rel.EndsWith(".axaml"))
            {
                var xaml = File.ReadAllText(file);
                foreach (Match m in XamlText().Matches(xaml)) texts.TryAdd(WebUtility.HtmlDecode(m.Groups[1].Value), rel);
                foreach (Match m in XamlLoose().Matches(xaml)) loose.Add($"{rel}: {m.Value}");
            }
            else if (rel.EndsWith(".cs") && !rel.EndsWith("/DesktopText.cs"))
                foreach (var symbols in new[] { new[] { "WINDOWS" }, [] }) Read(file, rel, symbols, texts, loose);
        }
        return (texts, loose.Distinct().ToList());
    }

    private static void Read(string file, string rel, string[] symbols, SortedDictionary<string, string> texts, List<string> loose)
    {
        var root = CSharpSyntaxTree.ParseText(File.ReadAllText(file), new CSharpParseOptions(LanguageVersion.Preview, preprocessorSymbols: symbols)).GetRoot();
        foreach (var call in root.DescendantNodes().OfType<InvocationExpressionSyntax>().Where(IsText))
            texts.TryAdd(DesktopText.Key(Template(call.ArgumentList.Arguments[0].Expression)), rel);
        foreach (var n in root.DescendantNodes().Where(n => n is InterpolatedStringExpressionSyntax || n.IsKind(SyntaxKind.StringLiteralExpression)))
        {
            var own = n is InterpolatedStringExpressionSyntax i ? string.Concat(i.Contents.OfType<InterpolatedStringTextSyntax>().Select(t => t.TextToken.ValueText)) : ((LiteralExpressionSyntax)n).Token.ValueText;
            if (!Vietnamese().IsMatch(own) || own is "Tiếng Việt" or "Không đủ dung lượng") continue; // a language's own name; how a server's message starts
            var calls = n.Ancestors().OfType<InvocationExpressionSyntax>().ToList();
            // The log is for the support team and keeps one language.
            if (!calls.Any(IsText) && !calls.Any(c => LogCall().IsMatch(c.Expression.ToString()))) loose.Add($"{rel}: {own}");
        }
    }

    private static bool IsText(InvocationExpressionSyntax c) => c.Expression.ToString() is "Tr" or "DesktopText.Tr" or "DesktopText.Both" && c.ArgumentList.Arguments.Count == 1
        && c.ArgumentList.Arguments[0].Expression is LiteralExpressionSyntax or InterpolatedStringExpressionSyntax or BinaryExpressionSyntax;

    /// <summary>What <see cref="DesktopText.Template"/> builds when the program runs: "Đã dùng {0}%".</summary>
    private static string Template(ExpressionSyntax e)
    {
        var parts = new List<ExpressionSyntax>();
        void Walk(ExpressionSyntax x) { if (x is BinaryExpressionSyntax b) { Walk(b.Left); Walk(b.Right); } else parts.Add(x); }
        Walk(e);
        if (!parts.Any(p => p is InterpolatedStringExpressionSyntax)) return string.Concat(parts.Cast<LiteralExpressionSyntax>().Select(l => l.Token.ValueText));
        var (text, holes) = (new StringBuilder(), 0);
        foreach (var part in parts.Cast<InterpolatedStringExpressionSyntax>().SelectMany(p => p.Contents))
            if (part is InterpolationSyntax hole)
                text.Append('{').Append(holes++).Append(hole.AlignmentClause is { } a ? "," + a.Value : "").Append(hole.FormatClause is { } f ? ":" + f.FormatStringToken.ValueText : "").Append('}');
            // The token of a text keeps "{{" as written, which is also how a template has it; only the escapes are undone.
            else if (part is InterpolatedStringTextSyntax { TextToken: var t }) text.Append(t.ValueText.Contains("{{") || t.ValueText.Contains("}}") ? t.ValueText : t.ValueText.Replace("{", "{{").Replace("}", "}}"));
        return text.ToString();
    }

    private static string Root()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "BlueDrive.slnx"))) dir = dir.Parent;
        return dir?.FullName ?? throw new DirectoryNotFoundException("BlueDrive.slnx");
    }

    [GeneratedRegex("[À-ÃÈ-ÊÌÍÒ-ÕÙÚÝà-ãè-êìíò-õùúýĂăĐđĨĩŨũƠơƯưẠ-ỹ]")] private static partial Regex Vietnamese();
    [GeneratedRegex(@"\{(\d+)(?![\d|])")] private static partial Regex Hole();
    [GeneratedRegex(@"\{v:Tr '([^']*)'\}")] private static partial Regex XamlText();
    [GeneratedRegex("[\\w.]+=\"(?!\\{v:Tr )[^\"]*[À-ÃÈ-ÊÌÍÒ-ÕÙÚÝà-ãè-êìíò-õùúýĂăĐđĨĩŨũƠơƯưẠ-ỹ][^\"]*\"")] private static partial Regex XamlLoose();
    [GeneratedRegex(@"^(Log|_?log|_?logger)\.")] private static partial Regex LogCall();
}

/// <summary>The language belongs to the whole process: tests that change it do not run next to others.</summary>
[CollectionDefinition(Name, DisableParallelization = true)]
public sealed class LanguageCollection
{
    public const string Name = "language";
}
