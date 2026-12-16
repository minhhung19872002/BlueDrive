using System.Diagnostics;
using System.IO.Compression;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml;

namespace BlueDrive.Infrastructure.Media;

/// <summary>
/// Plain text of a document for searching inside it. Office Open XML (docx, xlsx, pptx…) and OpenDocument (odt, ods, odp) are zip
/// packages of XML read directly; PDF goes through poppler's pdftotext (installed in the worker image with pdftoppm); text files are
/// read as UTF-8, web pages without their markup, RTF by a small reader of its own. Output is capped (<see cref="MaxChars"/>), and so is what is read from a package, so a crafted file cannot exhaust memory.
/// </summary>
public static partial class DocumentText
{
    public const int MaxChars = 200_000;
    /// <summary>Uncompressed bytes read from one package (zip bombs stop here).</summary>
    private const long MaxPackageBytes = 64L * 1024 * 1024;

    private static readonly HashSet<string> WordLike = ["docx", "docm", "dotx", "dotm"];
    private static readonly HashSet<string> SheetLike = ["xlsx", "xlsm", "xltx", "xltm"];
    private static readonly HashSet<string> SlideLike = ["pptx", "pptm", "potx", "ppsx"];
    private static readonly HashSet<string> OpenDocument = ["odt", "ods", "odp", "ott", "ots", "otp"];
    private static readonly HashSet<string> Plain = ["txt", "csv", "md", "json", "xml", "log", "tsv"];
    private static readonly HashSet<string> Html = ["html", "htm", "xhtml"];

    /// <summary>Every extension whose text is read.</summary>
    public static IEnumerable<string> Extensions => WordLike.Concat(SheetLike).Concat(SlideLike).Concat(OpenDocument).Concat(Plain).Concat(Html).Append("pdf").Append("rtf");

    public static bool Supports(string? extension) =>
        extension?.ToLowerInvariant() is { } e && (WordLike.Contains(e) || SheetLike.Contains(e) || SlideLike.Contains(e) || OpenDocument.Contains(e) || Plain.Contains(e) || Html.Contains(e) || e is "pdf" or "rtf");

    /// <summary>Text of the file at <paramref name="path"/>, or null when the format is not supported or the file cannot be read.</summary>
    public static async Task<string?> ExtractAsync(string path, string extension, CancellationToken ct)
    {
        var e = extension.ToLowerInvariant();
        string? raw;
        try
        {
            raw = e switch
            {
                _ when WordLike.Contains(e) => FromPackage(path, n => n == "word/document.xml" || n.StartsWith("word/header") || n.StartsWith("word/footer")
                                                                    || n is "word/footnotes.xml" or "word/endnotes.xml", "p", "t", "tab"),
                _ when SheetLike.Contains(e) => FromPackage(path, n => n == "xl/sharedStrings.xml" || (n.StartsWith("xl/worksheets/sheet") && n.EndsWith(".xml")), "si|row", "t", null),
                _ when SlideLike.Contains(e) => FromPackage(path, n => (n.StartsWith("ppt/slides/slide") || n.StartsWith("ppt/notesSlides/notesSlide")) && n.EndsWith(".xml"), "p", "t", null),
                _ when OpenDocument.Contains(e) => FromPackage(path, n => n == "content.xml", "p|h|table-row", "p|h|span", null),
                _ when Plain.Contains(e) => await PlainAsync(path, ct),
                _ when Html.Contains(e) => HtmlText(await PlainAsync(path, ct)),
                "rtf" => Rtf(path),
                "pdf" => await PdfAsync(path, ct),
                _ => null,
            };
        }
        catch (Exception ex) when (ex is InvalidDataException or XmlException or IOException or UnauthorizedAccessException)
        {
            return null; // damaged or not really that format: nothing to search
        }
        return raw is null ? null : Normalize(raw);
    }

    /// <summary>Collapses runs of white space, drops control characters, caps the length.</summary>
    public static string Normalize(string text)
    {
        var clean = Spaces().Replace(Controls().Replace(text, " "), " ").Trim();
        return clean.Length <= MaxChars ? clean : clean[..MaxChars];
    }

    [GeneratedRegex(@"[\u0000-\u0008\u000B\u000C\u000E-\u001F]")]
    private static partial Regex Controls();

    [GeneratedRegex(@"[ \t\r\n ]+")]
    private static partial Regex Spaces();

    /// <param name="blocks">Elements (local names, "|" separated) that end with a space: paragraphs, rows.</param>
    /// <param name="texts">Elements whose text is kept.</param>
    /// <param name="tabs">Elements written as a space (Word tabs).</param>
    private static string FromPackage(string path, Func<string, bool> parts, string blocks, string texts, string? tabs)
    {
        using var zip = ZipFile.OpenRead(path);
        var blockSet = blocks.Split('|').ToHashSet();
        var textSet = texts.Split('|').ToHashSet();
        var sb = new StringBuilder();
        long budget = MaxPackageBytes;
        foreach (var entry in zip.Entries.Where(x => parts(x.FullName)).OrderBy(x => x.FullName, NaturalOrder.Instance))
        {
            if (budget <= 0 || sb.Length >= MaxChars) break;
            using var stream = new CappedStream(entry.Open(), budget);
            using var reader = XmlReader.Create(stream, new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null, IgnoreComments = true });
            var depthInText = 0;
            while (reader.Read())
            {
                switch (reader.NodeType)
                {
                    case XmlNodeType.Element:
                        if (textSet.Contains(reader.LocalName) && !reader.IsEmptyElement) depthInText++;
                        if (tabs is not null && reader.LocalName == tabs) sb.Append(' ');
                        break;
                    case XmlNodeType.EndElement:
                        if (textSet.Contains(reader.LocalName) && depthInText > 0) depthInText--;
                        if (blockSet.Contains(reader.LocalName)) sb.Append(' ');
                        break;
                    case XmlNodeType.Text or XmlNodeType.SignificantWhitespace or XmlNodeType.CDATA when depthInText > 0:
                        sb.Append(reader.Value);
                        break;
                }
                if (sb.Length >= MaxChars) break;
            }
            budget -= stream.Consumed;
        }
        return sb.ToString();
    }

    private static async Task<string> PlainAsync(string path, CancellationToken ct)
    {
        await using var fs = File.OpenRead(path);
        using var reader = new StreamReader(fs, Encoding.UTF8, detectEncodingFromByteOrderMarks: true);
        var buffer = new char[MaxChars];
        var n = await reader.ReadBlockAsync(buffer.AsMemory(), ct);
        return new string(buffer, 0, n);
    }

    /// <summary>Visible text of a web page: no markup, scripts or styles.</summary>
    private static string HtmlText(string html)
    {
        var doc = new AngleSharp.Html.Parser.HtmlParser().ParseDocument(html);
        foreach (var hidden in doc.QuerySelectorAll("script, style, noscript, template").ToList()) hidden.Remove();
        var sb = new StringBuilder((doc.Title ?? "") + " ");
        void Walk(AngleSharp.Dom.INode node)
        {
            foreach (var child in node.ChildNodes)
            {
                if (sb.Length >= MaxChars) return;
                if (child is AngleSharp.Dom.IText t) sb.Append(t.Data);
                else if (child is AngleSharp.Dom.IElement el)
                {
                    Walk(el);
                    if (el.LocalName is "p" or "div" or "br" or "li" or "tr" or "td" or "th" or "h1" or "h2" or "h3" or "h4" or "h5" or "h6") sb.Append(' ');
                }
            }
        }
        if (doc.Body is { } body) Walk(body);
        return sb.ToString();
    }

    /// <summary>Destinations whose content is not document text (fonts, colours, styles, pictures, metadata).</summary>
    private static readonly HashSet<string> RtfSkipped =
        ["fonttbl", "colortbl", "stylesheet", "info", "pict", "object", "themedata", "colorschememapping", "latentstyles", "datastore",
         "xmlnstbl", "listtable", "listoverridetable", "rsidtbl", "generator", "filetbl", "revtbl", "fldinst", "bkmkstart", "bkmkend"];

    /// <summary>
    /// Text of a Rich Text Format document: groups and control words are dropped, <c>\uN</c> (Unicode, how Word saves Vietnamese) and
    /// <c>\'hh</c> (a byte of the document's code page) are decoded, paragraph, tab and cell marks become spaces.
    /// </summary>
    private static string Rtf(string path)
    {
        if (new FileInfo(path).Length > MaxPackageBytes) return "";
        var src = File.ReadAllText(path, Encoding.Latin1);
        if (!src.StartsWith(@"{\rtf", StringComparison.Ordinal)) throw new InvalidDataException("not an RTF document");
        var sb = new StringBuilder();
        var bytes = new List<byte>();
        Encoding codePage = Encoding.Latin1;
        var stack = new Stack<(bool Skip, int Uc)>();
        bool skip = false;
        int uc = 1, pendingSkip = 0;
        void FlushBytes()
        {
            if (bytes.Count == 0) return;
            if (!skip) sb.Append(codePage.GetString(bytes.ToArray()));
            bytes.Clear();
        }
        for (var i = 0; i < src.Length && sb.Length < MaxChars; i++)
        {
            var c = src[i];
            if (c == '{') { FlushBytes(); stack.Push((skip, uc)); continue; }
            if (c == '}') { FlushBytes(); if (stack.Count > 0) (skip, uc) = stack.Pop(); continue; }
            if (c is '\r' or '\n') continue;
            if (c != '\\' || i + 1 >= src.Length)
            {
                if (pendingSkip > 0) { pendingSkip--; continue; }
                FlushBytes();
                if (!skip) sb.Append(c);
                continue;
            }
            var n = src[i + 1];
            if (n == '\'')
            {
                var hex = i + 3 < src.Length ? src.Substring(i + 2, 2) : "";
                i += 3;
                if (pendingSkip > 0) { pendingSkip--; continue; }
                if (byte.TryParse(hex, System.Globalization.NumberStyles.HexNumber, null, out var b)) bytes.Add(b);
                continue;
            }
            FlushBytes();
            if (!char.IsAsciiLetter(n))
            {
                i++;
                if (n == '*') { skip = true; continue; }
                if (pendingSkip > 0) { pendingSkip--; continue; }
                if (!skip && n is '\\' or '{' or '}') sb.Append(n);
                else if (!skip && n == '~') sb.Append(' ');
                continue;
            }
            var j = i + 1;
            while (j < src.Length && char.IsAsciiLetter(src[j])) j++;
            var word = src[(i + 1)..j];
            var k = j;
            if (k < src.Length && src[k] == '-') k++;
            while (k < src.Length && char.IsAsciiDigit(src[k])) k++;
            int? arg = k > j && int.TryParse(src[j..k], out var a) ? a : null;
            if (k < src.Length && src[k] == ' ') k++;
            i = k - 1;
            switch (word)
            {
                case "u" when arg is { } code:
                    if (!skip) sb.Append((char)(code < 0 ? code + 65536 : code));
                    pendingSkip = uc;
                    break;
                case "uc" when arg is { } count: uc = count; break;
                case "ansicpg" when arg is { } cp:
                    codePage = CodePagesEncodingProvider.Instance.GetEncoding(cp) ?? Encoding.Latin1;
                    break;
                case "par" or "line" or "tab" or "cell" or "row" or "sect" or "page":
                    if (!skip) sb.Append(' ');
                    break;
                default:
                    if (RtfSkipped.Contains(word)) skip = true;
                    break;
            }
        }
        FlushBytes();
        return sb.ToString();
    }

    private static async Task<string?> PdfAsync(string path, CancellationToken ct)
    {
        var psi = new ProcessStartInfo("pdftotext", ["-q", "-enc", "UTF-8", path, "-"])
        {
            RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false, StandardOutputEncoding = Encoding.UTF8,
        };
        Process? p;
        try { p = Process.Start(psi); }
        catch (System.ComponentModel.Win32Exception) { return null; } // poppler not installed (development machine)
        if (p is null) return null;
        using (p)
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeout.CancelAfter(TimeSpan.FromMinutes(2));
            var buffer = new char[MaxChars];
            int n;
            try
            {
                n = await p.StandardOutput.ReadBlockAsync(buffer.AsMemory(), timeout.Token);
                if (!p.HasExited) p.Kill(entireProcessTree: true); // the rest is beyond the cap
                await p.WaitForExitAsync(timeout.Token);
            }
            catch (OperationCanceledException) when (!ct.IsCancellationRequested)
            {
                p.Kill(entireProcessTree: true);
                return null;
            }
            return n == 0 && p.ExitCode != 0 ? null : new string(buffer, 0, n);
        }
    }

    /// <summary>sheet2 before sheet10, slide2 before slide10.</summary>
    private sealed partial class NaturalOrder : IComparer<string>
    {
        public static readonly NaturalOrder Instance = new();
        [GeneratedRegex(@"\d+")]
        private static partial Regex Digits();
        public int Compare(string? x, string? y) =>
            string.CompareOrdinal(Digits().Replace(x ?? "", m => m.Value.PadLeft(8, '0')), Digits().Replace(y ?? "", m => m.Value.PadLeft(8, '0')));
    }

    /// <summary>Stops reading after <c>max</c> bytes (the XML reader then sees the end of the part).</summary>
    private sealed class CappedStream(Stream inner, long max) : Stream
    {
        public long Consumed { get; private set; }
        public override int Read(byte[] buffer, int offset, int count)
        {
            if (Consumed >= max) return 0;
            var n = inner.Read(buffer, offset, (int)Math.Min(count, max - Consumed));
            Consumed += n;
            return n;
        }
        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => Consumed; set => throw new NotSupportedException(); }
        public override void Flush() { }
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
        protected override void Dispose(bool disposing) { if (disposing) inner.Dispose(); base.Dispose(disposing); }
    }
}
