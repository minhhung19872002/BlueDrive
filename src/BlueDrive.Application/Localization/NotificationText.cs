using System.Reflection;
using System.Text.Json;

namespace BlueDrive.Application.Localization;

/// <summary>
/// English of notifications. They are written and kept in Vietnamese; <c>NotificationText.en.json</c> lists, for each kind of notification, the
/// titles ("titles") and the texts under them ("bodies") the system writes. A body that people wrote (a comment, a message) has no entry and is
/// never changed. "names" are the values that are translated inside a sentence: permission levels, severities, statuses.
/// </summary>
public static class NotificationText
{
    private sealed record Kind(Dictionary<string, string>? Titles, Dictionary<string, string>? Bodies);
    private sealed record Source(Dictionary<string, string> Names, Dictionary<string, Kind> Kinds);
    private sealed record Texts(TextCatalogue Titles, TextCatalogue Bodies);

    // Lists of short texts in one body: each part is looked up on its own.
    private static readonly string[] Separators = [" · ", "; "];

    private static readonly Lazy<Dictionary<string, Texts>> English = new(() =>
    {
        using var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream("BlueDrive.Application.Localization.NotificationText.en.json")
            ?? throw new InvalidOperationException("NotificationText.en.json is not embedded.");
        var source = JsonSerializer.Deserialize<Source>(stream, JsonSerializerOptions.Web)!;
        return source.Kinds.ToDictionary(k => k.Key, k => new Texts(new TextCatalogue(k.Value.Titles ?? [], source.Names), new TextCatalogue(k.Value.Bodies ?? [], source.Names)));
    });

    public static (string Title, string? Body) ToEnglish(string type, string title, string? body)
    {
        if (!English.Value.TryGetValue(type, out var texts)) return (title, body);
        return (texts.Titles.Find(title) ?? title, string.IsNullOrEmpty(body) ? body : Body(texts.Bodies, body));
    }

    /// <summary>In the language of the request.</summary>
    public static (string Title, string? Body) Localize(string type, string title, string? body) =>
        RequestLanguage.Vietnamese ? (title, body) : ToEnglish(type, title, body);

    private static string Body(TextCatalogue bodies, string body)
    {
        if (bodies.Known.Contains(body)) return bodies.Find(body)!;
        // A list before a sentence: the last value of a template would take in the rest of the list.
        foreach (var separator in Separators)
        {
            var parts = body.Split(separator);
            if (parts.Length > 1 && bodies.Find(parts[0]) is not null) return string.Join(separator, parts.Select(p => bodies.Find(p) ?? p));
        }
        return bodies.Find(body) ?? body;
    }

    /// <summary>For the completeness test: the Vietnamese texts known for a kind of notification.</summary>
    public static IReadOnlyCollection<string> Known(string type) =>
        English.Value.TryGetValue(type, out var t) ? [.. t.Titles.Known, .. t.Bodies.Known] : [];
}
