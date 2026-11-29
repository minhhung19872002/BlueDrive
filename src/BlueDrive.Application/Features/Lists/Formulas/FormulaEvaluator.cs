using System.Globalization;
using System.Text;

namespace BlueDrive.Application.Features.Lists.Formulas;

public enum FormulaType { Blank, Number, Text, Boolean, Date, Error }

/// <summary>A value during evaluation. Dates are local to the site's time zone (no offset); errors use Excel's codes (#VALUE!, #DIV/0!…).</summary>
public readonly record struct FormulaValue(FormulaType Type, decimal Number = 0, string? Text = null, bool Bool = false, DateTime Date = default)
{
    public static readonly FormulaValue Blank = new(FormulaType.Blank);
    public static FormulaValue Of(decimal n) => new(FormulaType.Number, n);
    public static FormulaValue Of(string s) => new(FormulaType.Text, Text: s);
    public static FormulaValue Of(bool b) => new(FormulaType.Boolean, Bool: b);
    public static FormulaValue Of(DateTime d) => new(FormulaType.Date, Date: DateTime.SpecifyKind(d, DateTimeKind.Unspecified));
    public static FormulaValue Error(string code) => new(FormulaType.Error, Text: code);

    public bool IsError => Type == FormulaType.Error;

    public override string ToString() => Type switch
    {
        FormulaType.Number => Number.ToString(CultureInfo.InvariantCulture),
        FormulaType.Text or FormulaType.Error => Text ?? "",
        FormulaType.Boolean => Bool ? "TRUE" : "FALSE",
        FormulaType.Date => Date.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture),
        _ => "",
    };
}

/// <summary>What a formula sees: the item's values by column name, today and now in the site's time zone, the current user's name.</summary>
public sealed class FormulaContext
{
    public required IReadOnlyDictionary<string, FormulaValue> Columns { get; init; }
    public DateTime Now { get; init; }
    public string? Me { get; init; }
    /// <summary>[Today] and [Me] are allowed (defaults, validation) or not (calculated columns, like SharePoint).</summary>
    public bool AllowVolatile { get; init; } = true;
}

/// <summary>Evaluates a parsed formula with Excel's coercion rules (blank = 0 or "", dates are day serials, errors propagate).</summary>
public static class FormulaEvaluator
{
    /// <summary>Excel's day 0 (serial 1 = 1900-01-01 with the 1900 leap-year bug; dates after March 1900 match Excel).</summary>
    public static readonly DateTime Epoch = new(1899, 12, 30);

    public static FormulaValue Evaluate(FormulaNode node, FormulaContext ctx)
    {
        try { return Eval(node, ctx); }
        catch (OverflowException) { return FormulaValue.Error("#NUM!"); }
        catch (ArgumentOutOfRangeException) { return FormulaValue.Error("#NUM!"); }
    }

    internal static FormulaValue Eval(FormulaNode node, FormulaContext ctx) => node switch
    {
        NumberNode n => FormulaValue.Of(n.Value),
        TextNode t => FormulaValue.Of(t.Value),
        BoolNode b => FormulaValue.Of(b.Value),
        ColumnNode c => Column(c.Name, ctx),
        UnaryNode u => Unary(u, ctx),
        BinaryNode b => Binary(b, ctx),
        CallNode call => FormulaFunctions.Call(call.Function, call.Args, ctx),
        _ => FormulaValue.Error("#VALUE!"),
    };

    private static FormulaValue Column(string name, FormulaContext ctx)
    {
        if (name.Equals("Today", StringComparison.OrdinalIgnoreCase) && !ctx.Columns.ContainsKey(name))
            return ctx.AllowVolatile ? FormulaValue.Of(ctx.Now.Date) : throw new FormulaException("[Today] không dùng được trong cột tính toán.");
        if (name.Equals("Me", StringComparison.OrdinalIgnoreCase) && !ctx.Columns.ContainsKey(name))
            return ctx.AllowVolatile ? FormulaValue.Of(ctx.Me ?? "") : throw new FormulaException("[Me] không dùng được trong cột tính toán.");
        return ctx.Columns.TryGetValue(name, out var v) ? v : throw new FormulaException($"Không có cột \"{name}\".");
    }

    private static FormulaValue Unary(UnaryNode u, FormulaContext ctx)
    {
        var v = Eval(u.Operand, ctx);
        if (v.IsError) return v;
        if (!TryNumber(v, out var n)) return FormulaValue.Error("#VALUE!");
        return u.Op == '%' ? FormulaValue.Of(n / 100) : FormulaValue.Of(-n);
    }

    private static FormulaValue Binary(BinaryNode b, FormulaContext ctx)
    {
        var l = Eval(b.Left, ctx);
        if (l.IsError) return l;
        var r = Eval(b.Right, ctx);
        if (r.IsError) return r;
        switch (b.Op)
        {
            case "&":
                return FormulaValue.Of(AsText(l) + AsText(r));
            case "=" or "<>" or "<" or "<=" or ">" or ">=":
            {
                var c = Compare(l, r);
                return FormulaValue.Of(b.Op switch { "=" => c == 0, "<>" => c != 0, "<" => c < 0, "<=" => c <= 0, ">" => c > 0, _ => c >= 0 });
            }
        }
        // Date arithmetic: date ± days → date; date − date → days.
        if (b.Op is "+" or "-" && l.Type == FormulaType.Date && r.Type != FormulaType.Date && TryNumber(r, out var days))
            return FormulaValue.Of(l.Date.AddDays((double)(b.Op == "+" ? days : -days)));
        if (b.Op == "+" && r.Type == FormulaType.Date && TryNumber(l, out var days2)) return FormulaValue.Of(r.Date.AddDays((double)days2));
        if (!TryNumber(l, out var x) || !TryNumber(r, out var y)) return FormulaValue.Error("#VALUE!");
        return b.Op switch
        {
            "+" => FormulaValue.Of(x + y),
            "-" => FormulaValue.Of(x - y),
            "*" => FormulaValue.Of(x * y),
            "/" => y == 0 ? FormulaValue.Error("#DIV/0!") : FormulaValue.Of(x / y),
            "^" => Pow(x, y),
            _ => FormulaValue.Error("#VALUE!"),
        };
    }

    internal static FormulaValue Pow(decimal x, decimal y)
    {
        if (x == 0 && y < 0) return FormulaValue.Error("#DIV/0!");
        var d = Math.Pow((double)x, (double)y);
        if (double.IsNaN(d) || double.IsInfinity(d) || Math.Abs(d) > (double)decimal.MaxValue) return FormulaValue.Error("#NUM!");
        return FormulaValue.Of((decimal)d);
    }

    /// <summary>Number of a value: blank 0, TRUE 1, a date its serial, a text if it reads as a number.</summary>
    public static bool TryNumber(FormulaValue v, out decimal n)
    {
        switch (v.Type)
        {
            case FormulaType.Number: n = v.Number; return true;
            case FormulaType.Blank: n = 0; return true;
            case FormulaType.Boolean: n = v.Bool ? 1 : 0; return true;
            case FormulaType.Date: n = Serial(v.Date); return true;
            case FormulaType.Text: return decimal.TryParse(v.Text, NumberStyles.Number, CultureInfo.InvariantCulture, out n);
            default: n = 0; return false;
        }
    }

    public static decimal Serial(DateTime d) => (decimal)(d - Epoch).TotalDays;

    public static DateTime FromSerial(decimal serial) => Epoch.AddDays((double)serial);

    public static string AsText(FormulaValue v) => v.Type switch
    {
        FormulaType.Number => v.Number.ToString("0.############################", CultureInfo.InvariantCulture),
        FormulaType.Text => v.Text ?? "",
        FormulaType.Boolean => v.Bool ? "TRUE" : "FALSE",
        FormulaType.Date => Serial(v.Date).ToString("0.##########", CultureInfo.InvariantCulture),
        _ => "",
    };

    /// <summary>Excel ordering: numbers (and dates) &lt; text &lt; booleans; text without case; blank as 0 or "".</summary>
    public static int Compare(FormulaValue a, FormulaValue b)
    {
        static int Rank(FormulaValue v) => v.Type switch { FormulaType.Text => 1, FormulaType.Boolean => 2, _ => 0 };
        if (a.Type == FormulaType.Blank) a = b.Type == FormulaType.Text ? FormulaValue.Of("") : b.Type == FormulaType.Boolean ? FormulaValue.Of(false) : FormulaValue.Of(0m);
        if (b.Type == FormulaType.Blank) b = a.Type == FormulaType.Text ? FormulaValue.Of("") : a.Type == FormulaType.Boolean ? FormulaValue.Of(false) : FormulaValue.Of(0m);
        var (ra, rb) = (Rank(a), Rank(b));
        if (ra != rb) return ra.CompareTo(rb);
        return ra switch
        {
            1 => string.Compare(a.Text, b.Text, StringComparison.OrdinalIgnoreCase),
            2 => a.Bool.CompareTo(b.Bool),
            _ => (TryNumber(a, out var x) ? x : 0).CompareTo(TryNumber(b, out var y) ? y : 0),
        };
    }

    public static bool Truthy(FormulaValue v, out FormulaValue error)
    {
        error = default;
        switch (v.Type)
        {
            case FormulaType.Boolean: return v.Bool;
            case FormulaType.Number: return v.Number != 0;
            case FormulaType.Blank: return false;
            case FormulaType.Date: return true;
            case FormulaType.Text:
                if (v.Text!.Equals("TRUE", StringComparison.OrdinalIgnoreCase)) return true;
                if (v.Text.Equals("FALSE", StringComparison.OrdinalIgnoreCase)) return false;
                error = FormulaValue.Error("#VALUE!");
                return false;
            default:
                error = v;
                return false;
        }
    }

    /// <summary>Builds a string with a hard cap (REPT, CONCATENATE): a formula never makes huge texts.</summary>
    internal static FormulaValue Capped(StringBuilder sb) => sb.Length > 10_000 ? FormulaValue.Error("#VALUE!") : FormulaValue.Of(sb.ToString());
}
