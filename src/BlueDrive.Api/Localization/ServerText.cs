using System.Reflection;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace BlueDrive.Api.Localization;

/// <summary>
/// Messages the API sends back (ProblemDetails title, detail and field errors) in the language of the request. The code writes them in
/// Vietnamese; <c>ServerText.en.json</c> maps each Vietnamese message — or message template, with <c>{0}</c>, <c>{1}</c>… where the code
/// interpolates a value — to English. English is the default: only a request whose <c>Accept-Language</c> starts with <c>vi</c> keeps the
/// Vietnamese text. A message missing from the catalogue is sent as written (the unit test <c>ServerTextCatalogueTests</c> keeps it complete).
/// </summary>
public static partial class ServerText
{
    private static readonly AsyncLocal<bool> Vietnamese = new();
    private static readonly Lazy<Catalogue> English = new(Load);

    /// <summary>Sets the language of the current request (called once, before the exception handler).</summary>
    public static void UseLanguageOf(HttpContext ctx) => Vietnamese.Value = IsVietnamese(ctx.Request.Headers.AcceptLanguage.ToString());

    public static bool IsVietnamese(string acceptLanguage)
    {
        var first = acceptLanguage.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).FirstOrDefault() ?? "";
        return first.StartsWith("vi", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>The message in the current request's language.</summary>
    public static string Localize(string message) => Vietnamese.Value || string.IsNullOrEmpty(message) ? message : ToEnglish(message);

    /// <summary>English of a Vietnamese message: an exact entry, else the first template whose fixed text matches (its values translated too).</summary>
    public static string ToEnglish(string message)
    {
        var catalogue = English.Value;
        if (catalogue.Exact.TryGetValue(message, out var en)) return en;
        foreach (var template in catalogue.Templates)
        {
            var match = template.Pattern.Match(message);
            if (!match.Success) continue;
            return Placeholder().Replace(template.English, m =>
            {
                var value = match.Groups[int.Parse(m.Groups[1].Value) + 1].Value;
                return catalogue.Exact.GetValueOrDefault(value, value);
            });
        }
        return message;
    }

    /// <summary>Every Vietnamese message the catalogue knows (for the completeness test).</summary>
    public static IReadOnlyCollection<string> Known => English.Value.Keys;

    [GeneratedRegex(@"\{(\d+)\}")]
    private static partial Regex Placeholder();

    private sealed record Template(Regex Pattern, string English, int FixedLength);

    private sealed record Catalogue(Dictionary<string, string> Exact, List<Template> Templates, IReadOnlyCollection<string> Keys);

    private static Catalogue Load()
    {
        using var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream("BlueDrive.Api.Localization.ServerText.en.json")
            ?? throw new InvalidOperationException("ServerText.en.json is not embedded.");
        var entries = JsonSerializer.Deserialize<Dictionary<string, string>>(stream) ?? [];
        var exact = new Dictionary<string, string>(StringComparer.Ordinal);
        var templates = new List<Template>();
        foreach (var (vi, en) in entries)
        {
            if (!Placeholder().IsMatch(vi))
            {
                exact[vi] = en;
                continue;
            }
            // Fixed text escaped, each {n} a lazy group numbered in the order it appears in the Vietnamese.
            var parts = Placeholder().Split(vi);
            var pattern = "";
            var fixedLength = 0;
            var order = new List<int>();
            for (var i = 0; i < parts.Length; i++)
            {
                if (i % 2 == 0)
                {
                    pattern += Regex.Escape(parts[i]);
                    fixedLength += parts[i].Length;
                }
                else
                {
                    pattern += "(.+?)";
                    order.Add(int.Parse(parts[i]));
                }
            }
            // Groups are matched left to right; rewrite the English so {n} names the n-th group of the Vietnamese order.
            var english = Placeholder().Replace(en, m => "{" + order.IndexOf(int.Parse(m.Groups[1].Value)) + "}");
            // A template that is (almost) all values ("{0}: {1}") would match any message: only its parts are translated, via the exact entries.
            if (fixedLength < 4) continue;
            templates.Add(new Template(new Regex("^" + pattern + "$", RegexOptions.Singleline | RegexOptions.CultureInvariant), english, fixedLength));
        }
        // The most specific template first ("Tệp {0} quá lớn" before "{0} quá lớn").
        templates.Sort((a, b) => b.FixedLength.CompareTo(a.FixedLength));
        return new Catalogue(exact, templates, entries.Keys);
    }
}
