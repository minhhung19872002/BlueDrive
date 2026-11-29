using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace BlueDrive.Application.Features.Lists.Formulas;

/// <summary>
/// Functions of the formula engine (documented in docs/bluesite-ham-cong-thuc.md; each has example rows in FormulaTests). Arguments are
/// evaluated lazily so IF / AND / OR / IFERROR / ISERROR can stop on errors like Excel.
/// </summary>
public static partial class FormulaFunctions
{
    private delegate FormulaValue Fn(IReadOnlyList<FormulaNode> args, FormulaContext ctx);

    private static readonly Dictionary<string, (int Min, int Max, Fn Body)> All = new()
    {
        // Logical
        ["IF"] = (2, 3, If),
        ["AND"] = (1, 30, (a, c) => Logical(a, c, all: true)),
        ["OR"] = (1, 30, (a, c) => Logical(a, c, all: false)),
        ["NOT"] = (1, 1, (a, c) => Bool1(a, c, b => !b)),
        ["ISERROR"] = (1, 1, (a, c) => FormulaValue.Of(E(a[0], c).IsError)),
        ["IFERROR"] = (2, 2, (a, c) => E(a[0], c) is { IsError: true } ? E(a[1], c) : E(a[0], c)),
        ["ISBLANK"] = (1, 1, (a, c) => E(a[0], c) is var v && !v.IsError ? FormulaValue.Of(v.Type == FormulaType.Blank || (v.Type == FormulaType.Text && v.Text == "")) : FormulaValue.Of(false)),
        ["ISNUMBER"] = (1, 1, (a, c) => FormulaValue.Of(E(a[0], c).Type is FormulaType.Number or FormulaType.Date)),
        ["ISTEXT"] = (1, 1, (a, c) => FormulaValue.Of(E(a[0], c).Type == FormulaType.Text)),
        // Dates and times
        ["TODAY"] = (0, 0, (_, c) => c.AllowVolatile ? FormulaValue.Of(c.Now.Date) : throw new FormulaException("TODAY() không dùng được trong cột tính toán.")),
        ["NOW"] = (0, 0, (_, c) => c.AllowVolatile ? FormulaValue.Of(c.Now) : throw new FormulaException("NOW() không dùng được trong cột tính toán.")),
        ["DATE"] = (3, 3, Date),
        ["YEAR"] = (1, 1, (a, c) => DatePart(a, c, d => d.Year)),
        ["MONTH"] = (1, 1, (a, c) => DatePart(a, c, d => d.Month)),
        ["DAY"] = (1, 1, (a, c) => DatePart(a, c, d => d.Day)),
        ["HOUR"] = (1, 1, (a, c) => DatePart(a, c, d => d.Hour)),
        ["MINUTE"] = (1, 1, (a, c) => DatePart(a, c, d => d.Minute)),
        ["WEEKDAY"] = (1, 2, Weekday),
        ["DATEDIF"] = (3, 3, DateDif),
        ["TEXT"] = (2, 2, Text),
        // Numbers
        ["SUM"] = (1, 30, (a, c) => Numbers(a, c, xs => xs.Sum())),
        ["PRODUCT"] = (1, 30, (a, c) => Numbers(a, c, xs => xs.Aggregate(1m, (p, x) => p * x))),
        ["AVERAGE"] = (1, 30, (a, c) => Numbers(a, c, xs => xs.Count == 0 ? null : xs.Sum() / xs.Count)),
        ["MEDIAN"] = (1, 30, (a, c) => Numbers(a, c, Median)),
        ["MIN"] = (1, 30, (a, c) => Numbers(a, c, xs => xs.Count == 0 ? 0 : xs.Min())),
        ["MAX"] = (1, 30, (a, c) => Numbers(a, c, xs => xs.Count == 0 ? 0 : xs.Max())),
        ["COUNT"] = (1, 30, (a, c) => FormulaValue.Of(a.Count(x => E(x, c).Type is FormulaType.Number or FormulaType.Date))),
        ["COUNTA"] = (1, 30, (a, c) => FormulaValue.Of(a.Count(x => E(x, c) is { Type: not FormulaType.Blank } v && !(v.Type == FormulaType.Text && v.Text == "")))),
        ["ROUND"] = (1, 2, (a, c) => Round(a, c, MidpointRounding.AwayFromZero)),
        ["ROUNDUP"] = (1, 2, (a, c) => Round(a, c, MidpointRounding.AwayFromZero, up: true)),
        ["ROUNDDOWN"] = (1, 2, (a, c) => Round(a, c, MidpointRounding.ToZero, down: true)),
        ["INT"] = (1, 1, (a, c) => Num1(a, c, Math.Floor)),
        ["ABS"] = (1, 1, (a, c) => Num1(a, c, Math.Abs)),
        ["MOD"] = (2, 2, Mod),
        ["POWER"] = (2, 2, (a, c) => Num2(a, c, FormulaEvaluator.Pow)),
        ["SQRT"] = (1, 1, (a, c) => Num(E(a[0], c), x => x < 0 ? FormulaValue.Error("#NUM!") : FormulaValue.Of((decimal)Math.Sqrt((double)x)))),
        ["VALUE"] = (1, 1, (a, c) => E(a[0], c) is var v && FormulaEvaluator.TryNumber(v, out var n) ? FormulaValue.Of(n) : FormulaValue.Error("#VALUE!")),
        // Text
        ["UPPER"] = (1, 1, (a, c) => Str1(a, c, s => s.ToUpperInvariant())),
        ["LOWER"] = (1, 1, (a, c) => Str1(a, c, s => s.ToLowerInvariant())),
        ["PROPER"] = (1, 1, (a, c) => Str1(a, c, s => CultureInfo.InvariantCulture.TextInfo.ToTitleCase(s.ToLowerInvariant()))),
        ["TRIM"] = (1, 1, (a, c) => Str1(a, c, s => Spaces().Replace(s.Trim(), " "))),
        ["LEN"] = (1, 1, (a, c) => E(a[0], c) is var v && v.IsError ? v : FormulaValue.Of(FormulaEvaluator.AsText(v).Length)),
        ["CONCATENATE"] = (1, 30, Concatenate),
        ["EXACT"] = (2, 2, (a, c) => FormulaValue.Of(string.Equals(T(a[0], c), T(a[1], c), StringComparison.Ordinal))),
        ["LEFT"] = (1, 2, (a, c) => Slice(a, c, (s, n) => s[..Math.Min(n, s.Length)])),
        ["RIGHT"] = (1, 2, (a, c) => Slice(a, c, (s, n) => s[^Math.Min(n, s.Length)..])),
        ["MID"] = (3, 3, Mid),
        ["FIND"] = (2, 3, (a, c) => Find(a, c, StringComparison.Ordinal)),
        ["SEARCH"] = (2, 3, (a, c) => Find(a, c, StringComparison.OrdinalIgnoreCase)),
        ["REPT"] = (2, 2, Rept),
        ["SUBSTITUTE"] = (3, 3, (a, c) => Str3(a, c, (s, x, y) => x.Length == 0 ? s : s.Replace(x, y, StringComparison.Ordinal))),
        ["REPLACE"] = (4, 4, Replace),
    };

    public static bool Known(string name) => All.ContainsKey(name);

    public static IReadOnlyCollection<string> Names => All.Keys;

    public static FormulaValue Call(string name, IReadOnlyList<FormulaNode> args, FormulaContext ctx)
    {
        if (!All.TryGetValue(name, out var f)) return FormulaValue.Error("#NAME?");
        if (args.Count < f.Min || args.Count > f.Max) throw new FormulaException($"Hàm {name} cần {f.Min}{(f.Max != f.Min ? $"–{f.Max}" : "")} tham số.");
        return f.Body(args, ctx);
    }

    // ------------------------------------------------------------------ helpers

    private static FormulaValue E(FormulaNode n, FormulaContext c) => FormulaEvaluator.Eval(n, c);

    private static string T(FormulaNode n, FormulaContext c) => FormulaEvaluator.AsText(E(n, c));

    private static FormulaValue Num(FormulaValue v, Func<decimal, FormulaValue> f)
    {
        if (v.IsError) return v;
        return FormulaEvaluator.TryNumber(v, out var n) ? f(n) : FormulaValue.Error("#VALUE!");
    }

    private static FormulaValue Num1(IReadOnlyList<FormulaNode> a, FormulaContext c, Func<decimal, decimal> f) => Num(E(a[0], c), x => FormulaValue.Of(f(x)));

    private static FormulaValue Num2(IReadOnlyList<FormulaNode> a, FormulaContext c, Func<decimal, decimal, FormulaValue> f) =>
        Num(E(a[0], c), x => Num(E(a[1], c), y => f(x, y)));

    private static FormulaValue Str1(IReadOnlyList<FormulaNode> a, FormulaContext c, Func<string, string> f) =>
        E(a[0], c) is var v && v.IsError ? v : FormulaValue.Of(f(FormulaEvaluator.AsText(v)));

    private static FormulaValue Str3(IReadOnlyList<FormulaNode> a, FormulaContext c, Func<string, string, string, string> f)
    {
        var vs = a.Select(x => E(x, c)).ToList();
        if (vs.FirstOrDefault(v => v.IsError) is { IsError: true } err) return err;
        var sb = new StringBuilder(f(FormulaEvaluator.AsText(vs[0]), FormulaEvaluator.AsText(vs[1]), FormulaEvaluator.AsText(vs[2])));
        return FormulaEvaluator.Capped(sb);
    }

    private static FormulaValue Bool1(IReadOnlyList<FormulaNode> a, FormulaContext c, Func<bool, bool> f)
    {
        var b = FormulaEvaluator.Truthy(E(a[0], c), out var err);
        return err.IsError ? err : FormulaValue.Of(f(b));
    }

    private static FormulaValue If(IReadOnlyList<FormulaNode> a, FormulaContext c)
    {
        var cond = E(a[0], c);
        var t = FormulaEvaluator.Truthy(cond, out var err);
        if (err.IsError) return err;
        return t ? E(a[1], c) : a.Count > 2 ? E(a[2], c) : FormulaValue.Of(false);
    }

    private static FormulaValue Logical(IReadOnlyList<FormulaNode> a, FormulaContext c, bool all)
    {
        foreach (var n in a)
        {
            var b = FormulaEvaluator.Truthy(E(n, c), out var err);
            if (err.IsError) return err;
            if (all && !b) return FormulaValue.Of(false);
            if (!all && b) return FormulaValue.Of(true);
        }
        return FormulaValue.Of(all);
    }

    private static FormulaValue Numbers(IReadOnlyList<FormulaNode> a, FormulaContext c, Func<List<decimal>, decimal?> f)
    {
        var xs = new List<decimal>();
        foreach (var n in a)
        {
            var v = E(n, c);
            if (v.IsError) return v;
            if (v.Type == FormulaType.Blank) continue;
            if (!FormulaEvaluator.TryNumber(v, out var x)) return FormulaValue.Error("#VALUE!");
            xs.Add(x);
        }
        return f(xs) is { } r ? FormulaValue.Of(r) : FormulaValue.Error("#DIV/0!");
    }

    private static decimal? Median(List<decimal> xs)
    {
        if (xs.Count == 0) return null;
        xs.Sort();
        return xs.Count % 2 == 1 ? xs[xs.Count / 2] : (xs[xs.Count / 2 - 1] + xs[xs.Count / 2]) / 2;
    }

    private static FormulaValue Round(IReadOnlyList<FormulaNode> a, FormulaContext c, MidpointRounding mode, bool up = false, bool down = false)
    {
        var digits = 0m;
        if (a.Count > 1 && Num(E(a[1], c), d => FormulaValue.Of(d)) is var dv)
        {
            if (dv.IsError) return dv;
            digits = Math.Truncate(dv.Number);
        }
        return Num(E(a[0], c), x =>
        {
            var factor = (decimal)Math.Pow(10, (double)digits);
            var scaled = x * factor;
            var r = up ? (scaled < 0 ? Math.Floor(scaled) : Math.Ceiling(scaled)) : down ? Math.Truncate(scaled) : Math.Round(scaled, 0, mode);
            return FormulaValue.Of(r / factor);
        });
    }

    private static FormulaValue Mod(IReadOnlyList<FormulaNode> a, FormulaContext c) => Num2(a, c, (x, y) =>
        y == 0 ? FormulaValue.Error("#DIV/0!") : FormulaValue.Of(x - y * Math.Floor(x / y)));

    private static FormulaValue AsDate(FormulaValue v, out DateTime d)
    {
        d = default;
        if (v.IsError) return v;
        switch (v.Type)
        {
            case FormulaType.Date: d = v.Date; return default;
            case FormulaType.Text when DateTime.TryParse(v.Text, CultureInfo.InvariantCulture, DateTimeStyles.None, out var p): d = p; return default;
            default:
                if (FormulaEvaluator.TryNumber(v, out var n) && n >= 0) { d = FormulaEvaluator.FromSerial(n); return default; }
                return FormulaValue.Error("#VALUE!");
        }
    }

    private static FormulaValue DatePart(IReadOnlyList<FormulaNode> a, FormulaContext c, Func<DateTime, int> f)
    {
        var v = E(a[0], c);
        if (v.Type == FormulaType.Blank) return FormulaValue.Error("#VALUE!");
        var err = AsDate(v, out var d);
        return err.IsError ? err : FormulaValue.Of(f(d));
    }

    private static FormulaValue Date(IReadOnlyList<FormulaNode> a, FormulaContext c)
    {
        var parts = new decimal[3];
        for (var i = 0; i < 3; i++)
        {
            var v = E(a[i], c);
            if (v.IsError) return v;
            if (!FormulaEvaluator.TryNumber(v, out parts[i])) return FormulaValue.Error("#VALUE!");
        }
        var year = (int)Math.Truncate(parts[0]);
        if (year is < 0 or > 9999) return FormulaValue.Error("#NUM!");
        if (year < 1900) year += 1900;
        // Excel rolls months and days over (DATE(2026, 14, 1) = 2027-02-01; DATE(2026, 3, 0) = 2026-02-28).
        var d = new DateTime(year, 1, 1).AddMonths((int)Math.Truncate(parts[1]) - 1).AddDays((double)Math.Truncate(parts[2]) - 1);
        return FormulaValue.Of(d);
    }

    private static FormulaValue Weekday(IReadOnlyList<FormulaNode> a, FormulaContext c)
    {
        var err = AsDate(E(a[0], c), out var d);
        if (err.IsError) return err;
        var type = 1m;
        if (a.Count > 1 && !FormulaEvaluator.TryNumber(E(a[1], c), out type)) return FormulaValue.Error("#VALUE!");
        var dow = (int)d.DayOfWeek; // Sunday = 0
        return type switch
        {
            1 => FormulaValue.Of(dow + 1),
            2 => FormulaValue.Of(dow == 0 ? 7 : dow),
            3 => FormulaValue.Of(dow == 0 ? 6 : dow - 1),
            _ => FormulaValue.Error("#NUM!"),
        };
    }

    private static FormulaValue DateDif(IReadOnlyList<FormulaNode> a, FormulaContext c)
    {
        var e1 = AsDate(E(a[0], c), out var start);
        if (e1.IsError) return e1;
        var e2 = AsDate(E(a[1], c), out var end);
        if (e2.IsError) return e2;
        if (end < start) return FormulaValue.Error("#NUM!");
        var unit = T(a[2], c).ToUpperInvariant();
        int Months() => (end.Year - start.Year) * 12 + end.Month - start.Month - (end.Day < start.Day ? 1 : 0);
        return unit switch
        {
            "D" => FormulaValue.Of((decimal)(end.Date - start.Date).TotalDays),
            "M" => FormulaValue.Of(Months()),
            "Y" => FormulaValue.Of(Months() / 12),
            "YM" => FormulaValue.Of(Months() % 12),
            "MD" => FormulaValue.Of((decimal)(end.Date - start.AddMonths(Months()).Date).TotalDays),
            "YD" => FormulaValue.Of((decimal)(end.Date - start.AddYears(Months() / 12).Date).TotalDays),
            _ => FormulaValue.Error("#NUM!"),
        };
    }

    /// <summary>TEXT(value, format) with Excel's common codes: dates (d dd ddd dddd m mm mmm mmmm yy yyyy h hh mm ss AM/PM) and numbers (0 0.00 #,##0 0%).</summary>
    private static FormulaValue Text(IReadOnlyList<FormulaNode> a, FormulaContext c)
    {
        var v = E(a[0], c);
        if (v.IsError) return v;
        var format = T(a[1], c);
        if (format.Length > 100) return FormulaValue.Error("#VALUE!");
        if (v.Type == FormulaType.Date || DateCodes().IsMatch(format) && v.Type != FormulaType.Number)
        {
            var err = AsDate(v, out var d);
            return err.IsError ? err : FormulaValue.Of(d.ToString(ToNetDate(format), CultureInfo.InvariantCulture));
        }
        if (!FormulaEvaluator.TryNumber(v, out var n)) return FormulaValue.Of(FormulaEvaluator.AsText(v));
        if (DateCodes().IsMatch(format)) return FormulaValue.Of(FormulaEvaluator.FromSerial(n).ToString(ToNetDate(format), CultureInfo.InvariantCulture));
        try { return FormulaValue.Of(n.ToString(format, CultureInfo.InvariantCulture)); }
        catch (FormatException) { return FormulaValue.Error("#VALUE!"); }
    }

    [GeneratedRegex("(?i)[dy]|h|s|am/pm")]
    private static partial Regex DateCodes();

    /// <summary>Excel date codes to .NET: "m" after h (or before s) is minutes, otherwise months.</summary>
    private static string ToNetDate(string format)
    {
        var sb = new StringBuilder();
        var i = 0;
        var afterHour = false;
        while (i < format.Length)
        {
            var ch = char.ToLowerInvariant(format[i]);
            var run = 1;
            while (i + run < format.Length && char.ToLowerInvariant(format[i + run]) == ch) run++;
            var token = new string(ch, run);
            if (format.Length - i >= 5 && format.Substring(i, 5).Equals("AM/PM", StringComparison.OrdinalIgnoreCase)) { sb.Append("tt"); i += 5; continue; }
            switch (ch)
            {
                case 'y': sb.Append(run <= 2 ? "yy" : "yyyy"); break;
                case 'd': sb.Append(run switch { 1 => "%d", 2 => "dd", 3 => "ddd", _ => "dddd" }); afterHour = false; break;
                case 'h': sb.Append(format.Contains("AM/PM", StringComparison.OrdinalIgnoreCase) ? (run == 1 ? "%h" : "hh") : (run == 1 ? "%H" : "HH")); afterHour = true; break;
                case 's': sb.Append(run == 1 ? "%s" : "ss"); break;
                case 'm':
                    var minutes = afterHour || format[(i + run)..].TrimStart(':').StartsWith('s');
                    sb.Append(minutes ? (run == 1 ? "%m" : "mm") : run switch { 1 => "%M", 2 => "MM", 3 => "MMM", _ => "MMMM" });
                    afterHour = false;
                    break;
                default: sb.Append(char.IsLetter(format[i]) ? $"\\{format[i]}" : token); break;
            }
            i += run;
        }
        var result = sb.ToString();
        return result.StartsWith('%') && result.Length == 2 ? result : result.Replace("%", "");
    }

    private static FormulaValue Concatenate(IReadOnlyList<FormulaNode> a, FormulaContext c)
    {
        var sb = new StringBuilder();
        foreach (var n in a)
        {
            var v = E(n, c);
            if (v.IsError) return v;
            sb.Append(FormulaEvaluator.AsText(v));
            if (sb.Length > 10_000) return FormulaValue.Error("#VALUE!");
        }
        return FormulaValue.Of(sb.ToString());
    }

    private static FormulaValue Slice(IReadOnlyList<FormulaNode> a, FormulaContext c, Func<string, int, string> f)
    {
        var s = E(a[0], c);
        if (s.IsError) return s;
        var n = 1m;
        if (a.Count > 1 && !FormulaEvaluator.TryNumber(E(a[1], c), out n)) return FormulaValue.Error("#VALUE!");
        if (n < 0) return FormulaValue.Error("#VALUE!");
        return FormulaValue.Of(f(FormulaEvaluator.AsText(s), (int)Math.Min(n, int.MaxValue)));
    }

    private static FormulaValue Mid(IReadOnlyList<FormulaNode> a, FormulaContext c)
    {
        var s = FormulaEvaluator.AsText(E(a[0], c));
        if (!FormulaEvaluator.TryNumber(E(a[1], c), out var start) || !FormulaEvaluator.TryNumber(E(a[2], c), out var len) || start < 1 || len < 0)
            return FormulaValue.Error("#VALUE!");
        var from = (int)Math.Min(start - 1, s.Length);
        return FormulaValue.Of(s.Substring(from, (int)Math.Min(len, s.Length - from)));
    }

    private static FormulaValue Find(IReadOnlyList<FormulaNode> a, FormulaContext c, StringComparison cmp)
    {
        var what = T(a[0], c);
        var within = T(a[1], c);
        var start = 1m;
        if (a.Count > 2 && !FormulaEvaluator.TryNumber(E(a[2], c), out start)) return FormulaValue.Error("#VALUE!");
        if (start < 1 || start > within.Length + 1) return FormulaValue.Error("#VALUE!");
        var i = within.IndexOf(what, (int)start - 1, cmp);
        return i < 0 ? FormulaValue.Error("#VALUE!") : FormulaValue.Of(i + 1);
    }

    private static FormulaValue Rept(IReadOnlyList<FormulaNode> a, FormulaContext c)
    {
        var s = T(a[0], c);
        if (!FormulaEvaluator.TryNumber(E(a[1], c), out var n) || n < 0) return FormulaValue.Error("#VALUE!");
        if (s.Length * n > 10_000) return FormulaValue.Error("#VALUE!");
        return FormulaValue.Of(string.Concat(Enumerable.Repeat(s, (int)n)));
    }

    private static FormulaValue Replace(IReadOnlyList<FormulaNode> a, FormulaContext c)
    {
        var s = T(a[0], c);
        if (!FormulaEvaluator.TryNumber(E(a[1], c), out var start) || !FormulaEvaluator.TryNumber(E(a[2], c), out var len) || start < 1 || len < 0)
            return FormulaValue.Error("#VALUE!");
        var from = (int)Math.Min(start - 1, s.Length);
        var count = (int)Math.Min(len, s.Length - from);
        return FormulaEvaluator.Capped(new StringBuilder(s.Remove(from, count).Insert(from, T(a[3], c))));
    }

    [GeneratedRegex(@"\s+")]
    private static partial Regex Spaces();
}
