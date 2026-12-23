using System.Text.Json;
using System.Text.RegularExpressions;

namespace BlueDrive.Application.Localization;

/// <summary>
/// English of texts the code writes in Vietnamese. An entry is a whole text, or a template with <c>{0}</c>, <c>{1}</c>… where the code puts a
/// value in; the values of a template are looked up too (a status name, or a whole message, inside a sentence).
/// </summary>
public sealed partial class TextCatalogue
{
    private readonly Dictionary<string, string> _exact = new(StringComparer.Ordinal);
    private readonly List<Template> _templates = [];
    private readonly IReadOnlyDictionary<string, string>? _values;

    private sealed record Template(Regex Pattern, string English, int FixedLength, string Start, string End);

    /// <param name="values">What a template's values are looked up in; the catalogue's own whole texts when left out.</param>
    public TextCatalogue(IReadOnlyDictionary<string, string> entries, IReadOnlyDictionary<string, string>? values = null)
    {
        _values = values;
        Known = [.. entries.Keys];
        foreach (var (vi, en) in entries)
        {
            if (!Placeholder().IsMatch(vi))
            {
                _exact[vi] = en;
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
            _templates.Add(new Template(new Regex("^" + pattern + "$", RegexOptions.Singleline | RegexOptions.CultureInvariant), english, fixedLength, parts[0], parts[^1]));
        }
        // The most specific template first ("Tệp {0} quá lớn" before "{0} quá lớn").
        _templates.Sort((a, b) => b.FixedLength.CompareTo(a.FixedLength));
    }

    /// <summary>The Vietnamese of every entry (for the completeness tests).</summary>
    public IReadOnlyCollection<string> Known { get; }

    /// <summary>The English, or null when the catalogue does not have the text.</summary>
    public string? Find(string text)
    {
        if (_exact.TryGetValue(text, out var en)) return en;
        foreach (var template in _templates)
        {
            if (!text.StartsWith(template.Start, StringComparison.Ordinal) || !text.EndsWith(template.End, StringComparison.Ordinal)) continue;
            var match = template.Pattern.Match(text);
            if (!match.Success) continue;
            return Placeholder().Replace(template.English, m =>
            {
                var value = match.Groups[int.Parse(m.Groups[1].Value) + 1].Value;
                return (_values is null ? Find(value) : _values.GetValueOrDefault(value)) ?? value;
            });
        }
        return null;
    }

    [GeneratedRegex(@"\{(\d+)\}")]
    private static partial Regex Placeholder();
}
