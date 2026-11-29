namespace BlueDrive.Application.Abstractions;

/// <summary>
/// Filters content people write into pages (spec 0.2.4, 8): applied before saving and again before showing. Allow-lists only — anything
/// not listed (scripts, event handlers, styles other than colour and alignment, javascript: links, foreign frames) is dropped.
/// </summary>
public interface IContentSanitizer
{
    /// <summary>Rich text of the Text web part: paragraphs, headings, lists, tables, links, colour, alignment.</summary>
    string Html(string? html);

    /// <summary>Markdown rendered to HTML, then filtered like <see cref="Html"/>.</summary>
    string Markdown(string? markdown);

    /// <summary>Plain text (titles, captions): tags removed, length capped.</summary>
    string Text(string? text, int maxLength);

    /// <summary>
    /// The https address to frame for an embed: a URL, or the src of an &lt;iframe&gt; code (nothing else of the code is kept). Null when the
    /// host is not one of <paramref name="allowedHosts"/> (exact host or a sub-domain of one) or the address is not https.
    /// </summary>
    string? EmbedSource(string? urlOrCode, IReadOnlyCollection<string> allowedHosts);

    /// <summary>An http(s), mailto or site-relative link, or null.</summary>
    string? Link(string? url);
}
