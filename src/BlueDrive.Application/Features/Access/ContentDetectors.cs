using System.Text.RegularExpressions;
using BlueDrive.Application.Common;

namespace BlueDrive.Application.Features.Access;

/// <summary>
/// The kinds of sensitive information a label can look for (OD-187, "sensitive information types" in Microsoft Purview). A number counts only
/// when it could really be one (check digits, known prefixes) and, where the digits alone say little, when a word about it stands nearby.
/// Works on text without accents in lower case (<see cref="Fold"/>), so a scan with a misread accent is found as well.
/// </summary>
public static partial class ContentDetectors
{
    /// <summary>Characters before and after a number in which its word is looked for.</summary>
    private const int Near = 80;

    private sealed record Detector(Regex Pattern, Func<string, bool>? Valid = null, Regex? Context = null);

    private static readonly Dictionary<string, Detector> All = new()
    {
        ["credit_card"] = new(CardPattern(), IsCard),
        ["iban"] = new(IbanPattern(), IsIban),
        ["vn_citizen_id"] = new(CitizenPattern(), IsCitizenId, CitizenWords()),
        ["vn_tax_code"] = new(TaxPattern(), IsTaxCode, TaxWords()),
        ["vn_social_insurance"] = new(TenDigits(), null, InsuranceWords()),
        ["passport"] = new(PassportPattern(), null, PassportWords()),
        ["us_ssn"] = new(SsnPattern()),
        ["email"] = new(EmailPattern()),
        ["phone"] = new(PhonePattern()),
    };

    public static IReadOnlyCollection<string> Names => All.Keys;

    public static string Fold(string text) => TextUtil.Unaccent(text).ToLowerInvariant();

    /// <summary>How many different values of a kind the folded text holds, counted up to <paramref name="enough"/>.</summary>
    public static int Count(string name, string folded, int enough)
    {
        if (!All.TryGetValue(name, out var d)) return 0;
        var seen = new HashSet<string>();
        foreach (Match m in d.Pattern.Matches(folded))
        {
            var value = Separators().Replace(m.Value, "");
            if (seen.Contains(value) || d.Valid?.Invoke(value) == false) continue;
            if (d.Context is { } words)
            {
                var from = Math.Max(0, m.Index - Near);
                if (!words.IsMatch(folded[from..Math.Min(folded.Length, m.Index + m.Length + Near)])) continue;
            }
            if (seen.Add(value) && seen.Count >= enough) break;
        }
        return seen.Count;
    }

    /// <summary>Whole words only: "bat luong" is not in "chat luong".</summary>
    public static bool ContainsPhrase(string folded, string phrase)
    {
        var p = Fold(phrase).Trim();
        if (p.Length == 0) return false;
        for (var i = folded.IndexOf(p, StringComparison.Ordinal); i >= 0; i = folded.IndexOf(p, i + 1, StringComparison.Ordinal))
            if ((i == 0 || !char.IsLetterOrDigit(folded[i - 1])) && (i + p.Length == folded.Length || !char.IsLetterOrDigit(folded[i + p.Length])))
                return true;
        return false;
    }

    /// <summary>A 16-digit card may be followed by its three-digit security code.</summary>
    private static bool IsCard(string s) => IsCardNumber(s) || (s.Length == 19 && IsCardNumber(s[..16]));

    private static bool IsCardNumber(string s)
    {
        // Visa, Mastercard, American Express, Discover, JCB, Napas.
        if (!CardPrefix().IsMatch(s)) return false;
        var sum = 0;
        for (var i = 0; i < s.Length; i++)
        {
            var d = s[s.Length - 1 - i] - '0';
            if (i % 2 == 1 && (d *= 2) > 9) d -= 9;
            sum += d;
        }
        return sum % 10 == 0;
    }

    private static bool IsIban(string s)
    {
        var rest = 0;
        foreach (var c in s[4..] + s[..4])
            rest = char.IsAsciiDigit(c) ? (rest * 10 + (c - '0')) % 97 : (rest * 100 + (c - 'a' + 10)) % 97;
        return rest == 1;
    }

    /// <summary>Province 001–096, then the digit of gender and century.</summary>
    private static bool IsCitizenId(string s) => int.Parse(s[..3]) is >= 1 and <= 96;

    private static bool IsTaxCode(string s)
    {
        ReadOnlySpan<int> weights = [31, 29, 23, 19, 17, 13, 7, 5, 3];
        var sum = 0;
        for (var i = 0; i < 9; i++) sum += (s[i] - '0') * weights[i];
        return 10 - sum % 11 == s[9] - '0';
    }

    [GeneratedRegex(@"[\s.\-]")] private static partial Regex Separators();
    [GeneratedRegex(@"(?<![\d.,])(?:\d{13,19}|\d{4}([ \-])\d{4}\1\d{4}\1\d{4}(?:[ \-]\d{3})?|\d{4}([ \-])\d{6}\2\d{5})(?!\d)")] private static partial Regex CardPattern();
    [GeneratedRegex(@"^(?:4\d{12}(?:\d{3})?(?:\d{3})?|5[1-5]\d{14}|2(?:22[1-9]|2[3-9]\d|[3-6]\d\d|7[01]\d|720)\d{12}|3[47]\d{13}|6(?:011|5\d\d)\d{12}|35\d{14}|9704\d{12}(?:\d{3})?)$")] private static partial Regex CardPrefix();
    [GeneratedRegex(@"\b[a-z]{2}\d{2}(?: ?[a-z0-9]{4}){2,7}(?: ?[a-z0-9]{1,3})?\b")] private static partial Regex IbanPattern();
    [GeneratedRegex(@"(?<!\d)0\d{2}[ .]?\d{3}[ .]?\d{3}[ .]?\d{3}(?!\d)")] private static partial Regex CitizenPattern();
    [GeneratedRegex(@"\b(?:cccd|cmnd|cmtnd|can cuoc|chung minh|citizen id|identity card|id card|so dinh danh)\b")] private static partial Regex CitizenWords();
    [GeneratedRegex(@"(?<!\d)\d{10}(?:-\d{3})?(?!\d)")] private static partial Regex TaxPattern();
    [GeneratedRegex(@"\b(?:mst|ma so thue|tax code|tax id)\b")] private static partial Regex TaxWords();
    [GeneratedRegex(@"(?<!\d)\d{10}(?!\d)")] private static partial Regex TenDigits();
    [GeneratedRegex(@"\b(?:bhxh|bao hiem xa hoi|so so bh|social insurance)\b")] private static partial Regex InsuranceWords();
    [GeneratedRegex(@"\b[a-z]\d{7,8}\b")] private static partial Regex PassportPattern();
    [GeneratedRegex(@"\b(?:ho chieu|passport)\b")] private static partial Regex PassportWords();
    [GeneratedRegex(@"(?<![\d\-])(?!000|666|9)\d{3}-(?!00)\d{2}-(?!0000)\d{4}(?![\d\-])")] private static partial Regex SsnPattern();
    [GeneratedRegex(@"\b[a-z0-9][a-z0-9._%+\-]{0,63}@[a-z0-9\-]+(?:\.[a-z0-9\-]+)*\.[a-z]{2,}\b")] private static partial Regex EmailPattern();
    [GeneratedRegex(@"(?<![\d+])(?:\+84|0)[ .]?(?:[35789]\d)(?:[ .\-]?\d){7}(?!\d)")] private static partial Regex PhonePattern();
}
