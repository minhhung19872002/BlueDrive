using System.Text;
using System.Text.RegularExpressions;

namespace BlueDrive.IntegrationTests.Infrastructure;

/// <summary>
/// The texts of a C# file as they come out when it runs: a message written over several lines with <c>+</c> is one text, holes are numbered as
/// the catalogues number them, and texts inside a hole are texts of their own. For the tests that every text has its English.
/// </summary>
public static partial class CSharpTexts
{
    /// <param name="Call">What it is an argument of ("throw" for any part of a throw statement), "" when nothing.</param>
    public sealed record Text(int Line, string Value, string Call);

    private sealed record Piece(int Start, int End, string Value, bool Nested);

    public static IEnumerable<Text> Read(string code)
    {
        var pieces = new List<Piece>();
        for (var i = 0; i < code.Length;) i = Next(code, i, pieces, false);
        Piece? open = null;
        foreach (var p in pieces.OrderBy(p => p.Start))
        {
            if (p.Nested) { yield return At(p); continue; }
            if (open is not null && Plus().IsMatch(code[open.End..p.Start]))
            {
                var holes = Hole().Count(open.Value);
                open = open with { End = p.End, Value = open.Value + Hole().Replace(p.Value, m => $"{{{int.Parse(m.Groups[1].Value) + holes}}}") };
                continue;
            }
            if (open is not null) yield return At(open);
            open = p;
        }
        if (open is not null) yield return At(open);

        Text At(Piece p) => new(code.AsSpan(0, p.Start).Count('\n') + 1, p.Value, CallOf(code, p.Start));
    }

    /// <summary>Steps over one token from <paramref name="i"/>; a string is added to <paramref name="found"/>.</summary>
    private static int Next(string code, int i, List<Piece> found, bool nested)
    {
        var rest = code.AsSpan(i);
        if (rest.StartsWith("//")) return code.IndexOf('\n', i) is var e and >= 0 ? e : code.Length;
        if (rest.StartsWith("/*")) return code.IndexOf("*/", i, StringComparison.Ordinal) + 2;
        if (code[i] == '\'') return Char().Match(code, i) is { Success: true } c ? i + c.Length : i + 1;
        if (code[i] is not ('"' or '$' or '@')) return i + 1;
        // SQL and the like; no messages are written this way.
        if (Raw().Match(code, i) is { Success: true } raw) return code.IndexOf(raw.Groups[1].Value, i + raw.Length, StringComparison.Ordinal) + raw.Groups[1].Length;
        var quote = Quote().Match(code, i);
        if (!quote.Success) return i + 1;
        bool interpolated = quote.Value.Contains('$'), verbatim = quote.Value.Contains('@');
        var text = new StringBuilder();
        var hole = 0;
        var k = i + quote.Length;
        while (code[k] != '"' || (verbatim && code[k + 1] == '"'))
        {
            if (code[k] == '"') { text.Append('"'); k += 2; }
            else if (code[k] == '\\' && !verbatim) { text.Append(code[k + 1] switch { 'n' => '\n', 't' => '\t', var c => c }); k += 2; }
            else if (interpolated && code[k] is '{' or '}' && code[k + 1] == code[k]) { text.Append(code[k]); k += 2; }
            else if (interpolated && code[k] == '{')
            {
                k++;
                for (var depth = 1; depth > 0;)
                {
                    depth += code[k] == '{' ? 1 : code[k] == '}' ? -1 : 0;
                    k = Next(code, k, found, true);
                }
                text.Append($"{{{hole++}}}");
            }
            else text.Append(code[k++]);
        }
        found.Add(new Piece(i, k + 1, text.ToString(), nested));
        return k + 1;
    }

    private static string CallOf(string code, int at)
    {
        var statement = code.LastIndexOf(';', at - 1) + 1;
        if (Throw().IsMatch(code[statement..at])) return "throw";
        for (int i = at - 1, depth = 0; i >= statement; i--)
        {
            if (code[i] is ')' or ']' or '}') depth++;
            else if (code[i] is '(' or '[' or '{' && depth-- == 0)
                return code[i] == '(' && Name().Match(code[Math.Max(0, i - 80)..i]) is { Success: true } m ? m.Groups[1].Value : "";
        }
        return "";
    }

    [GeneratedRegex(@"^\s*\+\s*$")] private static partial Regex Plus();
    [GeneratedRegex(@"\{(\d+)\}")] private static partial Regex Hole();
    [GeneratedRegex(@"\G'(\\[^']+|[^\\]|\\')'")] private static partial Regex Char();
    [GeneratedRegex("\\G\\$*(\"\"\"+)")] private static partial Regex Raw();
    [GeneratedRegex("\\G(\\$@|@\\$|\\$|@)?\"")] private static partial Regex Quote();
    [GeneratedRegex(@"\bthrow\b[^{}]*$")] private static partial Regex Throw();
    [GeneratedRegex(@"(\w+)(<[^<>]*>)?\s*$")] private static partial Regex Name();
}
