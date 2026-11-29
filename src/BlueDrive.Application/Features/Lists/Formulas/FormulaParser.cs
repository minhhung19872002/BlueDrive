using System.Globalization;
using System.Text;

namespace BlueDrive.Application.Features.Lists.Formulas;

/// <summary>A formula that could not be read or computed (message in Vietnamese, position in the text when known).</summary>
public sealed class FormulaException(string message, int position = -1) : Exception(message)
{
    public int Position { get; } = position;
}

public abstract record FormulaNode;
public sealed record NumberNode(decimal Value) : FormulaNode;
public sealed record TextNode(string Value) : FormulaNode;
public sealed record BoolNode(bool Value) : FormulaNode;
/// <summary>[Column name] — or [Today] / [Me] where allowed.</summary>
public sealed record ColumnNode(string Name) : FormulaNode;
public sealed record UnaryNode(char Op, FormulaNode Operand) : FormulaNode;
public sealed record BinaryNode(string Op, FormulaNode Left, FormulaNode Right) : FormulaNode;
public sealed record CallNode(string Function, IReadOnlyList<FormulaNode> Args) : FormulaNode;

/// <summary>
/// Parses the formula syntax of calculated columns and validations (the common subset of SharePoint list formulas): optional leading "=",
/// numbers, "text" (quotes doubled to escape), TRUE / FALSE, [Column] references, + - * / ^ &amp;, = &lt;&gt; &lt; &lt;= &gt; &gt;=, %, parentheses and
/// FUNCTION(a, b) calls (comma or semicolon). Precedence like Excel: comparison &lt; &amp; &lt; + - &lt; * / &lt; ^ &lt; unary - &lt; %.
/// </summary>
public sealed class FormulaParser
{
    public const int MaxLength = 4000, MaxDepth = 64;

    private readonly string _s;
    private int _i;
    private int _depth;

    private FormulaParser(string s) => _s = s;

    public static FormulaNode Parse(string? formula)
    {
        if (string.IsNullOrWhiteSpace(formula)) throw new FormulaException("Công thức trống.");
        if (formula.Length > MaxLength) throw new FormulaException($"Công thức dài tối đa {MaxLength} ký tự.");
        var p = new FormulaParser(formula.Trim());
        if (p.Peek() == '=') p._i++;
        var node = p.Comparison();
        p.SkipSpaces();
        if (p._i < p._s.Length) throw new FormulaException($"Ký tự không mong đợi \"{p._s[p._i]}\".", p._i);
        return node;
    }

    private char Peek() => _i < _s.Length ? _s[_i] : '\0';

    private void SkipSpaces()
    {
        while (_i < _s.Length && char.IsWhiteSpace(_s[_i])) _i++;
    }

    private bool Accept(string token)
    {
        SkipSpaces();
        if (string.CompareOrdinal(_s, _i, token, 0, token.Length) != 0) return false;
        _i += token.Length;
        return true;
    }

    private FormulaNode Enter(Func<FormulaNode> f)
    {
        if (++_depth > MaxDepth) throw new FormulaException("Công thức lồng quá sâu.", _i);
        try { return f(); }
        finally { _depth--; }
    }

    private FormulaNode Comparison() => Enter(() =>
    {
        var left = Concat();
        while (true)
        {
            string? op = Accept("<=") ? "<=" : Accept(">=") ? ">=" : Accept("<>") ? "<>" : Accept("=") ? "=" : Accept("<") ? "<" : Accept(">") ? ">" : null;
            if (op is null) return left;
            left = new BinaryNode(op, left, Concat());
        }
    });

    private FormulaNode Concat()
    {
        var left = Additive();
        while (Accept("&")) left = new BinaryNode("&", left, Additive());
        return left;
    }

    private FormulaNode Additive()
    {
        var left = Multiplicative();
        while (true)
        {
            if (Accept("+")) left = new BinaryNode("+", left, Multiplicative());
            else if (Accept("-")) left = new BinaryNode("-", left, Multiplicative());
            else return left;
        }
    }

    private FormulaNode Multiplicative()
    {
        var left = Power();
        while (true)
        {
            if (Accept("*")) left = new BinaryNode("*", left, Power());
            else if (Accept("/")) left = new BinaryNode("/", left, Power());
            else return left;
        }
    }

    private FormulaNode Power()
    {
        var left = Unary();
        while (Accept("^")) left = new BinaryNode("^", left, Unary());
        return left;
    }

    private FormulaNode Unary() => Enter(() =>
    {
        if (Accept("-")) return new UnaryNode('-', Unary());
        if (Accept("+")) return Unary();
        var node = Primary();
        while (Accept("%")) node = new UnaryNode('%', node);
        return node;
    });

    private FormulaNode Primary()
    {
        SkipSpaces();
        var c = Peek();
        if (c == '\0') throw new FormulaException("Công thức kết thúc đột ngột.", _i);
        if (c == '(')
        {
            _i++;
            var inner = Comparison();
            if (!Accept(")")) throw new FormulaException("Thiếu dấu \")\".", _i);
            return inner;
        }
        if (c == '"') return new TextNode(ReadText());
        if (c == '[') return new ColumnNode(ReadColumn());
        if (char.IsDigit(c) || c == '.') return new NumberNode(ReadNumber());
        if (char.IsLetter(c) || c == '_')
        {
            var start = _i;
            while (_i < _s.Length && (char.IsLetterOrDigit(_s[_i]) || _s[_i] is '_' or '.')) _i++;
            var name = _s[start.._i].ToUpperInvariant();
            if (Accept("("))
            {
                var args = new List<FormulaNode>();
                SkipSpaces();
                if (!Accept(")"))
                {
                    do args.Add(Comparison());
                    while (Accept(",") || Accept(";"));
                    if (!Accept(")")) throw new FormulaException($"Thiếu dấu \")\" sau tham số của {name}.", _i);
                }
                if (!FormulaFunctions.Known(name)) throw new FormulaException($"Hàm \"{name}\" không được hỗ trợ.", start);
                return new CallNode(name, args);
            }
            return name switch
            {
                "TRUE" => new BoolNode(true),
                "FALSE" => new BoolNode(false),
                // A bare word (no brackets) that is not a function: SharePoint accepts column names without spaces.
                _ => new ColumnNode(_s[start.._i]),
            };
        }
        throw new FormulaException($"Ký tự không mong đợi \"{c}\".", _i);
    }

    private string ReadText()
    {
        _i++; // opening quote
        var sb = new StringBuilder();
        while (true)
        {
            if (_i >= _s.Length) throw new FormulaException("Thiếu dấu \" đóng chuỗi.", _i);
            var ch = _s[_i++];
            if (ch == '"')
            {
                if (Peek() == '"') { sb.Append('"'); _i++; continue; }
                return sb.ToString();
            }
            sb.Append(ch);
        }
    }

    private string ReadColumn()
    {
        _i++;
        var end = _s.IndexOf(']', _i);
        if (end < 0) throw new FormulaException("Thiếu dấu \"]\" sau tên cột.", _i);
        var name = _s[_i..end].Trim();
        _i = end + 1;
        if (name.Length == 0) throw new FormulaException("Tên cột trống.", _i);
        return name;
    }

    private decimal ReadNumber()
    {
        var start = _i;
        while (_i < _s.Length && (char.IsDigit(_s[_i]) || _s[_i] == '.')) _i++;
        if (_i < _s.Length && _s[_i] is 'e' or 'E')
        {
            _i++;
            if (_i < _s.Length && _s[_i] is '+' or '-') _i++;
            while (_i < _s.Length && char.IsDigit(_s[_i])) _i++;
        }
        var text = _s[start.._i];
        if (!double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var d) || double.IsInfinity(d))
            throw new FormulaException($"Số \"{text}\" không hợp lệ.", start);
        try { return (decimal)d; }
        catch (OverflowException) { throw new FormulaException($"Số \"{text}\" quá lớn.", start); }
    }

    /// <summary>Column names a formula refers to (for checking they exist, and for ordering calculated columns).</summary>
    public static IReadOnlySet<string> Columns(FormulaNode node)
    {
        var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        void Walk(FormulaNode n)
        {
            switch (n)
            {
                case ColumnNode c: set.Add(c.Name); break;
                case UnaryNode u: Walk(u.Operand); break;
                case BinaryNode b: Walk(b.Left); Walk(b.Right); break;
                case CallNode call: foreach (var a in call.Args) Walk(a); break;
            }
        }
        Walk(node);
        return set;
    }
}
