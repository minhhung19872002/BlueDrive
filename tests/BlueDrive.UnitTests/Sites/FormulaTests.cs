using System.Globalization;
using BlueDrive.Application.Features.Lists.Formulas;
using FluentAssertions;

namespace BlueDrive.UnitTests.Sites;

/// <summary>Formula engine of calculated columns and validations (spec 6.4.2, 9): example rows per function, blanks, division by zero, dates, fuzzing.</summary>
public class FormulaTests
{
    private static readonly DateTime Now = new(2026, 11, 29, 14, 30, 0);

    private static FormulaContext Ctx(bool volatileOk = true) => new()
    {
        Now = Now, Me = "Nguyễn An", AllowVolatile = volatileOk,
        Columns = new Dictionary<string, FormulaValue>(StringComparer.OrdinalIgnoreCase)
        {
            ["Price"] = FormulaValue.Of(12.5m), ["Qty"] = FormulaValue.Of(4m), ["Name"] = FormulaValue.Of("  Bút   bi  "), ["Empty"] = FormulaValue.Blank,
            ["Start"] = FormulaValue.Of(new DateTime(2026, 1, 31)), ["End"] = FormulaValue.Of(new DateTime(2026, 3, 15)), ["Done"] = FormulaValue.Of(true),
            ["Status"] = FormulaValue.Of("Active"),
        },
    };

    private static string Run(string formula, bool volatileOk = true) => Show(FormulaEvaluator.Evaluate(FormulaParser.Parse(formula), Ctx(volatileOk)));

    private static string Show(FormulaValue v) => v.Type switch
    {
        FormulaType.Number => v.Number.ToString("0.##########", CultureInfo.InvariantCulture),
        FormulaType.Date => v.Date.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture),
        _ => v.ToString(),
    };

    [Theory]
    // arithmetic, precedence, percent, power, concatenation
    [InlineData("=[Price]*[Qty]", "50")]
    [InlineData("1+2*3^2", "19")]
    [InlineData("-2^2", "4")]
    [InlineData("50%", "0.5")]
    [InlineData("(1+2)*3", "9")]
    [InlineData("\"a\"&\"b\"&1", "ab1")]
    [InlineData("\"say \"\"hi\"\"\"", "say \"hi\"")]
    [InlineData("[Price]/0", "#DIV/0!")]
    [InlineData("\"x\"+1", "#VALUE!")]
    [InlineData("[Empty]+1", "1")]
    [InlineData("[Empty]&\"x\"", "x")]
    // comparison
    [InlineData("[Qty]>3", "TRUE")]
    [InlineData("\"abc\"=\"ABC\"", "TRUE")]
    [InlineData("1<\"1\"", "TRUE")]
    [InlineData("[Empty]=0", "TRUE")]
    [InlineData("[Empty]=\"\"", "TRUE")]
    // logical
    [InlineData("IF([Qty]>3,\"many\",\"few\")", "many")]
    [InlineData("IF([Qty]<3,\"few\")", "FALSE")]
    [InlineData("AND([Done],[Qty]=4)", "TRUE")]
    [InlineData("OR(FALSE,[Qty]=5)", "FALSE")]
    [InlineData("NOT([Done])", "FALSE")]
    [InlineData("ISERROR(1/0)", "TRUE")]
    [InlineData("IFERROR(1/0,\"n/a\")", "n/a")]
    [InlineData("ISBLANK([Empty])", "TRUE")]
    [InlineData("ISNUMBER([Start])", "TRUE")]
    [InlineData("ISTEXT([Status])", "TRUE")]
    [InlineData("IF(\"maybe\",1,2)", "#VALUE!")]
    // numbers
    [InlineData("SUM(1,2,[Qty])", "7")]
    [InlineData("PRODUCT(2,3,4)", "24")]
    [InlineData("AVERAGE(2,4,[Empty])", "3")]
    [InlineData("MEDIAN(5,1,3,2)", "2.5")]
    [InlineData("MIN(3,-1,2)", "-1")]
    [InlineData("MAX(3,-1,2)", "3")]
    [InlineData("COUNT(1,\"a\",[Start],[Empty])", "2")]
    [InlineData("COUNTA(1,\"a\",[Empty])", "2")]
    [InlineData("ROUND(2.345,2)", "2.35")]
    [InlineData("ROUND(-2.5,0)", "-3")]
    [InlineData("ROUNDUP(2.341,2)", "2.35")]
    [InlineData("ROUNDDOWN(-2.349,2)", "-2.34")]
    [InlineData("INT(-1.5)", "-2")]
    [InlineData("ABS(-3)", "3")]
    [InlineData("MOD(-7,3)", "2")]
    [InlineData("MOD(1,0)", "#DIV/0!")]
    [InlineData("POWER(2,10)", "1024")]
    [InlineData("SQRT(-1)", "#NUM!")]
    [InlineData("VALUE(\"3.5\")", "3.5")]
    // text
    [InlineData("UPPER(\"ab\")", "AB")]
    [InlineData("LOWER(\"AB\")", "ab")]
    [InlineData("PROPER(\"nguyễn văn an\")", "Nguyễn Văn An")]
    [InlineData("TRIM([Name])", "Bút bi")]
    [InlineData("LEN(\"tiếng\")", "5")]
    [InlineData("CONCATENATE(\"a\",1,TRUE)", "a1TRUE")]
    [InlineData("EXACT(\"a\",\"A\")", "FALSE")]
    [InlineData("LEFT(\"BlueSite\",4)", "Blue")]
    [InlineData("RIGHT(\"BlueSite\",4)", "Site")]
    [InlineData("MID(\"BlueSite\",5,2)", "Si")]
    [InlineData("FIND(\"S\",\"BlueSite\")", "5")]
    [InlineData("FIND(\"s\",\"BlueSite\")", "#VALUE!")]
    [InlineData("SEARCH(\"s\",\"BlueSite\")", "5")]
    [InlineData("REPT(\"ab\",3)", "ababab")]
    [InlineData("SUBSTITUTE(\"a-b-c\",\"-\",\"/\")", "a/b/c")]
    [InlineData("REPLACE(\"abcdef\",2,3,\"X\")", "aXef")]
    // dates (the site's local time)
    [InlineData("DATE(2026,2,29)", "2026-03-01 00:00")]
    [InlineData("DATE(2026,14,1)", "2027-02-01 00:00")]
    [InlineData("[Start]+30", "2026-03-02 00:00")]
    [InlineData("[End]-[Start]", "43")]
    [InlineData("YEAR([Start])", "2026")]
    [InlineData("MONTH([End])", "3")]
    [InlineData("DAY([Start])", "31")]
    [InlineData("WEEKDAY([Start])", "7")]
    [InlineData("WEEKDAY([Start],2)", "6")]
    [InlineData("DATEDIF([Start],[End],\"M\")", "1")]
    [InlineData("DATEDIF([Start],[End],\"D\")", "43")]
    [InlineData("DATEDIF([End],[Start],\"D\")", "#NUM!")]
    [InlineData("TEXT([Start],\"dd/mm/yyyy\")", "31/01/2026")]
    [InlineData("TEXT([Start],\"mmmm yyyy\")", "January 2026")]
    [InlineData("TEXT(1234.5,\"#,##0.00\")", "1,234.50")]
    [InlineData("TEXT(0.256,\"0%\")", "26%")]
    [InlineData("YEAR([Empty])", "#VALUE!")]
    [InlineData("TODAY()", "2026-11-29 00:00")]
    [InlineData("[Today]+1", "2026-11-30 00:00")]
    [InlineData("[Me]", "Nguyễn An")]
    public void Functions_give_the_documented_results(string formula, string expected) => Run(formula).Should().Be(expected);

    [Theory]
    [InlineData("TODAY()")]
    [InlineData("[Today]")]
    [InlineData("[Me]")]
    public void Calculated_columns_refuse_volatile_values(string formula) =>
        FluentActions.Invoking(() => Run(formula, volatileOk: false)).Should().Throw<FormulaException>();

    [Theory]
    [InlineData("", "trống")]
    [InlineData("=1+", "kết thúc")]
    [InlineData("=SUM(1,2", ")")]
    [InlineData("=[Price", "]")]
    [InlineData("=\"abc", "\"")]
    [InlineData("=FOO(1)", "FOO")]
    [InlineData("=IF(1)", "IF")]
    [InlineData("=[Nope]+1", "Nope")]
    [InlineData("=1 2", "không mong đợi")]
    public void Bad_formulas_say_why(string formula, string fragment) =>
        FluentActions.Invoking(() => Run(formula)).Should().Throw<FormulaException>().Where(e => e.Message.Contains(fragment));

    [Fact]
    public void Referenced_columns_are_listed() =>
        FormulaParser.Columns(FormulaParser.Parse("=IF([Qty]>1, Price*[Qty], [Empty])")).Should().BeEquivalentTo(["Qty", "Price", "Empty"]);

    [Fact]
    public void Deep_or_huge_formulas_are_refused_without_crashing()
    {
        FluentActions.Invoking(() => FormulaParser.Parse(new string('(', 500) + "1" + new string(')', 500))).Should().Throw<FormulaException>();
        FluentActions.Invoking(() => FormulaParser.Parse("=" + new string('1', 5000))).Should().Throw<FormulaException>();
        Run("REPT(\"x\",100000)").Should().Be("#VALUE!");
        Run("POWER(10,400)").Should().Be("#NUM!");
    }

    /// <summary>Fuzz: random formulas built from the grammar's pieces never throw anything but FormulaException, and never hang.</summary>
    [Fact]
    public void Parser_and_evaluator_survive_random_input()
    {
        var pieces = new[] { "=", "(", ")", "[Price]", "[Qty]", "[Name]", "[Empty]", "[Start]", "1", "0", "-", "+", "*", "/", "^", "&", "%", "<", ">", "=", "<>", ",", ";", "\"t\"",
            "TRUE", "IF(", "SUM(", "TEXT(", "DATE(", "MID(", "ROUND(", "\"", "[", "]", " ", "1e400", ".5", "DATEDIF(", "REPT(" };
        var rnd = new Random(20261129);
        for (var i = 0; i < 20_000; i++)
        {
            var text = string.Concat(Enumerable.Range(0, rnd.Next(1, 16)).Select(_ => pieces[rnd.Next(pieces.Length)]));
            try { FormulaEvaluator.Evaluate(FormulaParser.Parse(text), Ctx()); }
            catch (FormulaException) { }
        }
    }
}
