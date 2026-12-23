using System.Reflection;
using System.Text.Json;

namespace BlueDrive.Application.Localization;

/// <summary>
/// Labels the server sends for the page to show as they are — permission levels and where a right comes from, names of functions and roles, notes
/// of versions and reports, headings of exports — in the language of the request. They are written in Vietnamese; <c>LabelText.en.json</c> has
/// their English: "names" (also translated where they stand inside another text) and "texts". A text that is not there is looked up among the
/// messages (<see cref="ServerText"/>), and otherwise stays as it is: labels stand next to names people gave, which are never changed.
/// </summary>
public static class LabelText
{
    private sealed record Source(Dictionary<string, string> Names, Dictionary<string, string> Texts);

    private static readonly Lazy<(TextCatalogue Names, TextCatalogue Texts)> English = new(() =>
    {
        using var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream("BlueDrive.Application.Localization.LabelText.en.json")
            ?? throw new InvalidOperationException("LabelText.en.json is not embedded.");
        var source = JsonSerializer.Deserialize<Source>(stream, JsonSerializerOptions.Web)!;
        return (new TextCatalogue(source.Names), new TextCatalogue(source.Texts, source.Names));
    });

    /// <summary>In the language of the request.</summary>
    public static string Localize(string text) => RequestLanguage.Vietnamese || string.IsNullOrEmpty(text) ? text : ToEnglish(text);

    public static string ToEnglish(string text)
    {
        if (Knows(text)) return Find(text)!;
        // Several notes in one text ("Cập nhật mô tả; Mức độ: Cao"): one by one, or the last value of a template would take in the rest.
        var parts = text.Split("; ");
        if (parts.Length > 1 && Find(parts[0]) is not null) return string.Join("; ", parts.Select(p => Find(p) ?? p));
        return Find(text) ?? text;
    }

    /// <summary>For the completeness test.</summary>
    public static bool Knows(string text) => English.Value.Names.Known.Contains(text) || English.Value.Texts.Known.Contains(text);

    private static string? Find(string text) => English.Value.Names.Find(text) ?? English.Value.Texts.Find(text) ?? (ServerText.ToEnglish(text) is var e && e != text ? e : null);
}

/// <summary>
/// The property holds a label of the server (<see cref="LabelText"/>), or several: the API writes it in the language of the request. Never on
/// what people named or wrote themselves.
/// </summary>
[AttributeUsage(AttributeTargets.Property)]
public sealed class LocalizedAttribute : Attribute;
