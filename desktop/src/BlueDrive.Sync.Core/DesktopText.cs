using System.Globalization;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace BlueDrive.Sync.Core;

/// <summary>
/// Language of the desktop app. Texts are written in Vietnamese in the code (as on the server) and wrapped in <see cref="Tr(string)"/>; the
/// English ones are in Localization/DesktopText.en.json, by the Vietnamese text (an interpolated one by its template, "Đã dùng {0}%").
/// English unless Windows / macOS / Linux is shown in Vietnamese or the user chose a language in Settings. Test: DesktopTextTests.
/// </summary>
public static partial class DesktopText
{
    private static readonly Lazy<Dictionary<string, string>> English = new(LoadEnglish);
    private static readonly CultureInfo EnglishCulture = CultureInfo.GetCultureInfo("en-US");

    /// <summary>"vi" or "en".</summary>
    public static string Language { get; private set; } = FromSystem(CultureInfo.CurrentUICulture);

    public static bool Vietnamese => Language == "vi";

    /// <summary>Numbers and dates: the computer's own format in Vietnamese, the usual English one otherwise.</summary>
    public static CultureInfo Culture => Vietnamese ? CultureInfo.CurrentCulture : EnglishCulture;

    /// <summary>The user's choice ("vi" / "en"); null or empty follows the operating system.</summary>
    public static void Use(string? language) => Language = language is "vi" or "en" ? language : FromSystem(CultureInfo.CurrentUICulture);

    internal static string FromSystem(CultureInfo culture) => culture.TwoLetterISOLanguageName == "vi" ? "vi" : "en";

    public static string Tr(string vietnamese) =>
        Vietnamese || !English.Value.TryGetValue(Key(vietnamese), out var english) ? vietnamese : english;

    public static string Tr(Template template) => template.ToText();

    /// <summary>Every wording of a text the app writes on the disk: files made in one language are recognised in the other.</summary>
    public static IReadOnlyList<string> Both(string vietnamese) =>
        English.Value.TryGetValue(Key(vietnamese), out var english) ? [english, vietnamese] : [vietnamese];

    internal static IReadOnlyDictionary<string, string> Catalogue => English.Value;

    /// <summary>Texts over several lines have the line ends of the checkout.</summary>
    internal static string Key(string text) => text.Replace("\r\n", "\n");

    [GeneratedRegex(@"\{(\d+)\|([^|{}]*)\|([^|{}]*)\}")] private static partial Regex OneOrMany();

    private static Dictionary<string, string> LoadEnglish()
    {
        using var s = typeof(DesktopText).Assembly.GetManifestResourceStream("DesktopText.en.json")!;
        return JsonSerializer.Deserialize<Dictionary<string, string>>(s)!;
    }

    /// <summary>Keeps the text of $"…" and its values apart, so that the text can be looked up before the values go in.</summary>
    [InterpolatedStringHandler]
    public readonly struct Template(int literalLength, int formattedCount)
    {
        private readonly StringBuilder _text = new(literalLength + formattedCount * 4);
        private readonly List<object?> _values = new(formattedCount);

        public void AppendLiteral(string s) => _text.Append(s.Replace("{", "{{").Replace("}", "}}"));
        public void AppendFormatted<T>(T value) => Hole(value, null, null);
        public void AppendFormatted<T>(T value, string? format) => Hole(value, null, format);
        public void AppendFormatted<T>(T value, int alignment) => Hole(value, alignment, null);
        public void AppendFormatted<T>(T value, int alignment, string? format) => Hole(value, alignment, format);

        private void Hole(object? value, int? alignment, string? format)
        {
            _text.Append('{').Append(_values.Count);
            if (alignment is { } a) _text.Append(',').Append(a.ToString(CultureInfo.InvariantCulture));
            if (format is not null) _text.Append(':').Append(format);
            _text.Append('}');
            _values.Add(value);
        }

        internal string ToText()
        {
            var values = _values;
            // English only: "{0} {0|file|files}" is "1 file", "2 files".
            var text = OneOrMany().Replace(Tr(_text.ToString()), m => m.Groups[Convert.ToDouble(values[int.Parse(m.Groups[1].Value)]) == 1 ? 2 : 3].Value);
            return string.Format(Culture, text, values.ToArray());
        }
    }
}
