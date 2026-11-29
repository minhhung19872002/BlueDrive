using System.Text.RegularExpressions;
using AngleSharp.Html.Parser;
using BlueDrive.Application.Abstractions;
using Ganss.Xss;
using Markdig;

namespace BlueDrive.Infrastructure.Content;

/// <summary>Allow-list filtering with HtmlSanitizer (MIT) and Markdown with Markdig (BSD-2) — docs/00-quyet-dinh-ky-thuat-bluesite.md §9.</summary>
public sealed partial class ContentSanitizer : IContentSanitizer
{
    private static readonly MarkdownPipeline Pipeline = new MarkdownPipelineBuilder().UsePipeTables().UseAutoLinks().UseEmphasisExtras().DisableHtml().Build();

    private static readonly HtmlSanitizer Rich = Create();

    private static HtmlSanitizer Create()
    {
        var s = new HtmlSanitizer();
        s.AllowedTags.Clear();
        foreach (var t in new[]
                 {
                     "p", "br", "strong", "b", "em", "i", "u", "s", "sub", "sup", "h1", "h2", "h3", "h4", "ul", "ol", "li", "blockquote", "pre", "code",
                     "a", "table", "thead", "tbody", "tfoot", "tr", "th", "td", "colgroup", "col", "caption", "span", "hr", "mark", "del", "ins",
                 })
            s.AllowedTags.Add(t);
        s.AllowedAttributes.Clear();
        foreach (var a in new[] { "href", "title", "colspan", "rowspan", "class", "style", "id", "start", "data-color" }) s.AllowedAttributes.Add(a);
        s.AllowedCssProperties.Clear();
        foreach (var p in new[] { "color", "background-color", "text-align", "width" }) s.AllowedCssProperties.Add(p);
        s.AllowedSchemes.Clear();
        foreach (var scheme in new[] { "http", "https", "mailto" }) s.AllowedSchemes.Add(scheme);
        s.AllowedAtRules.Clear();
        s.FilterUrl += (_, e) =>
        {
            if (e.OriginalUrl.StartsWith('/') && !e.OriginalUrl.StartsWith("//", StringComparison.Ordinal)) e.SanitizedUrl = e.OriginalUrl;
        };
        s.PostProcessNode += (_, e) =>
        {
            if (e.Node is AngleSharp.Dom.IElement el)
            {
                if (el.LocalName == "a")
                {
                    el.SetAttribute("rel", "noopener noreferrer");
                    if (el.GetAttribute("href") is { } href && (href.StartsWith("http", StringComparison.OrdinalIgnoreCase))) el.SetAttribute("target", "_blank");
                }
                if (el.GetAttribute("style") is { } style && UnsafeStyle().IsMatch(style)) el.RemoveAttribute("style");
                if (el.GetAttribute("id") is { } id && !SafeId().IsMatch(id)) el.RemoveAttribute("id");
                // Classes: only the site theme's own ("bs-…") and the code highlighter's ("language-…").
                if (el.GetAttribute("class") is { } cls)
                {
                    var kept = cls.Split(' ', StringSplitOptions.RemoveEmptyEntries).Where(c => c.StartsWith("bs-", StringComparison.Ordinal) || c.StartsWith("language-", StringComparison.Ordinal)).ToList();
                    if (kept.Count == 0) el.RemoveAttribute("class");
                    else el.SetAttribute("class", string.Join(' ', kept));
                }
            }
        };
        s.AllowedAttributes.Add("rel");
        s.AllowedAttributes.Add("target");
        return s;
    }

    [GeneratedRegex(@"url\s*\(|expression\s*\(|javascript:|@import|\\", RegexOptions.IgnoreCase)]
    private static partial Regex UnsafeStyle();

    [GeneratedRegex(@"^[a-zA-Z][\w-]{0,99}$")]
    private static partial Regex SafeId();

    public string Html(string? html) => string.IsNullOrWhiteSpace(html) ? "" : Rich.Sanitize(html);

    public string Markdown(string? markdown) => string.IsNullOrWhiteSpace(markdown) ? "" : Html(Markdig.Markdown.ToHtml(markdown, Pipeline));

    public string Text(string? text, int maxLength)
    {
        if (string.IsNullOrEmpty(text)) return "";
        var plain = new HtmlParser().ParseDocument("<body>" + text).Body?.TextContent ?? "";
        // Raw-text elements (style, textarea…) keep markup as text: anything still shaped like a tag goes too.
        plain = TagLike().Replace(ControlChars().Replace(plain, ""), "").Trim();
        return plain.Length > maxLength ? plain[..maxLength] : plain;
    }

    [GeneratedRegex(@"<\s*/?\s*[a-zA-Z!][^>]*>")]
    private static partial Regex TagLike();

    [GeneratedRegex(@"[\u0000-\u0008\u000B\u000C\u000E-\u001F\u007F]")]
    private static partial Regex ControlChars();

    public string? EmbedSource(string? urlOrCode, IReadOnlyCollection<string> allowedHosts)
    {
        if (string.IsNullOrWhiteSpace(urlOrCode)) return null;
        var raw = urlOrCode.Trim();
        if (raw.StartsWith('<'))
        {
            // Embed code: only an iframe is accepted (scripts are not); its src is all that is kept.
            var doc = new HtmlParser().ParseDocument(raw);
            if (doc.QuerySelector("script") is not null) return null;
            var frames = doc.QuerySelectorAll("iframe");
            if (frames.Length != 1) return null;
            raw = frames[0].GetAttribute("src") ?? "";
        }
        if (!Uri.TryCreate(raw, UriKind.Absolute, out var uri) || uri.Scheme != Uri.UriSchemeHttps) return null;
        var host = uri.IdnHost.ToLowerInvariant();
        return allowedHosts.Any(h => host == h.ToLowerInvariant() || host.EndsWith("." + h.ToLowerInvariant(), StringComparison.Ordinal)) ? uri.AbsoluteUri : null;
    }

    public string? Link(string? url)
    {
        if (string.IsNullOrWhiteSpace(url)) return null;
        url = url.Trim();
        if (url.StartsWith('/') && !url.StartsWith("//", StringComparison.Ordinal)) return url;
        if (url.StartsWith('#') && SafeId().IsMatch(url[1..])) return url;
        return Uri.TryCreate(url, UriKind.Absolute, out var u) && u.Scheme is "http" or "https" or "mailto" ? u.AbsoluteUri : null;
    }
}
