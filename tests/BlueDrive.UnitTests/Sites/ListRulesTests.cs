using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using BlueDrive.Application.Common;
using BlueDrive.Application.Features.Lists;
using BlueDrive.Domain.Entities;
using BlueDrive.Domain.Enums;
using FluentAssertions;

namespace BlueDrive.UnitTests.Sites;

/// <summary>Lists (spec 6.4): calculated columns, SQL of views, CSV, type guessing, declarative formatting.</summary>
public class ListRulesTests
{
    private static readonly ListValues.Clock Clock = new(new DateTime(2026, 11, 29, 3, 0, 0, DateTimeKind.Utc), ListValues.Clock.ZoneOf("Asia/Ho_Chi_Minh"));

    private static LibraryColumn Col(string key, ColumnType type, string? formula = null, ColumnType? result = null) =>
        new() { Key = key, Name = key, Type = type, Formula = formula, ResultType = result, OwnerKind = ColumnOwnerKind.List };

    private static readonly SiteList List = new() { Id = Guid.Parse("0193f000-0000-7000-8000-0000000000aa") };

    [Fact]
    public void Calculated_columns_run_after_the_columns_they_use_and_cycles_are_refused()
    {
        var columns = new[]
        {
            Col("total", ColumnType.Calculated, "=[net]*1.1", ColumnType.Number),
            Col("net", ColumnType.Calculated, "=[qty]*[price]", ColumnType.Number),
            Col("qty", ColumnType.Number), Col("price", ColumnType.Number),
        };
        ListValues.CalculationOrder(columns).Select(x => x.Column.Key).Should().Equal("net", "total");
        var values = new JsonObject { ["qty"] = 3, ["price"] = 10 };
        ListValues.Calculate(columns, values, new ListValues.ItemFields(1, Clock.UtcNow, Clock.UtcNow, null, null), Clock);
        values["total"]!.GetValue<decimal>().Should().Be(33);

        var cycle = new[] { Col("a", ColumnType.Calculated, "=[b]+1", ColumnType.Number), Col("b", ColumnType.Calculated, "=[a]+1", ColumnType.Number) };
        FluentActions.Invoking(() => ListValues.CalculationOrder(cycle)).Should().Throw<AppException>();
    }

    [Fact]
    public void Dates_in_formulas_are_the_sites_local_days_and_errors_are_stored_as_their_code()
    {
        var columns = new[]
        {
            Col("due", ColumnType.DateTime), Col("next", ColumnType.Calculated, "=[due]+1", ColumnType.DateTime),
            Col("day", ColumnType.Calculated, "=DAY([due])", ColumnType.Number), Col("ratio", ColumnType.Calculated, "=1/0", ColumnType.Number),
        };
        // 2026-11-30 17:30 UTC is 1 December 00:30 in Hà Nội.
        var values = new JsonObject { ["due"] = "2026-11-30T17:30:00.0000000Z" };
        ListValues.Calculate(columns, values, new ListValues.ItemFields(1, Clock.UtcNow, Clock.UtcNow, null, null), Clock);
        values["day"]!.GetValue<decimal>().Should().Be(1);
        values["next"]!.GetValue<string>().Should().StartWith("2026-12-01T17:30");
        values["ratio"]!.GetValue<string>().Should().Be("#DIV/0!");
    }

    [Theory]
    [InlineData("title; DROP TABLE x")]
    [InlineData("a'b")]
    [InlineData("Title")]
    public void Column_keys_never_reach_the_SQL_unchecked(string key)
    {
        var q = new ListQuery(List, [Col("title", ColumnType.Text)], new ListQuery.Reader(Guid.NewGuid(), [], false, false, true), Clock);
        FluentActions.Invoking(() => q.Filter(new ListFilter(key, "eq", JsonSerializer.SerializeToElement("x")))).Should().Throw<AppException>();
    }

    [Fact]
    public void Filter_values_are_parameters_and_trimming_is_in_the_same_statement()
    {
        var reader = new ListQuery.Reader(Guid.NewGuid(), [Guid.NewGuid()], TrimItems: true, OwnOnly: true, SeesDrafts: false);
        var q = new ListQuery(List, [Col("title", ColumnType.Text), Col("n", ColumnType.Number)], reader, Clock);
        q.Filter(new ListFilter("title", "contains", JsonSerializer.SerializeToElement("'; DELETE FROM users; --")));
        q.Filter(new ListFilter("n", "ge", JsonSerializer.SerializeToElement(5)));
        var sql = q.PageSql(q.SortOrder("n", true), null, 0, 101)[0];
        sql.Should().NotContain("DELETE").And.Contain("scope_grants").And.Contain("i.created_by = {").And.Contain("approval_status = 'approved'");
        q.Parameters.Should().Contain("'; DELETE FROM users; --").And.Contain(5m);
        // Who sees drafts reads the stored values: the expression is the indexed one, so the planner uses the index.
        var editor = new ListQuery(List, [Col("n", ColumnType.Number)], new ListQuery.Reader(Guid.NewGuid(), [], false, false, true), Clock);
        editor.PageSql(editor.SortOrder("n", true), null, 0, 101)[0].Should().Contain("ORDER BY ((i.values->>'n')::numeric) DESC NULLS LAST, i.id DESC");
    }

    [Fact]
    public void A_cursor_page_is_row_comparisons_without_OR_and_the_blank_segment_last_descending()
    {
        var q = new ListQuery(List, [Col("due", ColumnType.DateTime)], new ListQuery.Reader(Guid.NewGuid(), [], false, false, true), Clock);
        var desc = q.PageSql(q.SortOrder("due", true), new ListQuery.Cursor("2026-11-29T00:00:00.0000000Z", Guid.NewGuid()), 0, 101);
        desc.Should().HaveCount(2);
        desc[0].Should().Contain("IS NOT NULL AND ((i.values->>'due'), i.id) < (").And.NotContain(" OR ");
        desc[1].Should().Contain("(i.values->>'due') IS NULL");
        var asc = q.PageSql(q.SortOrder("due", false), new ListQuery.Cursor(null, Guid.NewGuid()), 0, 101);
        asc.Should().HaveCount(2, "ascending, blanks come first: then every filled value");
        var trimmed = new ListQuery(List, [Col("due", ColumnType.DateTime)], new ListQuery.Reader(Guid.NewGuid(), [Guid.NewGuid()], true, false, true, InheritedVisible: true), Clock);
        trimmed.Where.Should().Contain("has_unique_acl").And.Contain("IS NOT TRUE");
    }

    [Fact]
    public void A_cursor_round_trips_and_a_forged_one_is_refused()
    {
        var c = new ListQuery.Cursor("2026-11-29T00:00:00.0000000Z", Guid.NewGuid());
        ListQuery.Cursor.Decode(c.Encode()).Should().Be(c);
        FluentActions.Invoking(() => ListQuery.Cursor.Decode("not*base64")).Should().Throw<AppException>();
    }

    [Fact]
    public void An_indexed_column_gets_a_partial_expression_index_of_its_type()
    {
        var number = Col("points", ColumnType.Number);
        number.Id = Guid.NewGuid();
        ListQuery.IndexSql(List, number, out var name).Should().Contain("((values->>'points')::numeric) NULLS FIRST, id").And.Contain($"WHERE list_id = '{List.Id}'");
        name.Length.Should().BeLessThanOrEqualTo(63, "PostgreSQL identifiers");
        var multi = Col("people", ColumnType.Person);
        multi.Multi = true;
        ListQuery.IndexSql(List, multi, out _).Should().Contain("USING gin");
    }

    [Fact]
    public void Csv_reads_quotes_and_delimiters_and_writes_without_formula_injection()
    {
        var t = Csv.Read("﻿Name;Note\n\"A; B\";\"line1\nline2\"\n\"say \"\"hi\"\"\";x");
        t.Headers.Should().Equal("Name", "Note");
        t.Rows[0]["Name"].Should().Be("A; B");
        t.Rows[0]["Note"].Should().Be("line1\nline2");
        t.Rows[1]["Name"].Should().Be("say \"hi\"");
        var bytes = Csv.Write(["A"], [["=HYPERLINK(\"http://x\")"], ["-5"]], null);
        var text = Encoding.UTF8.GetString(bytes);
        text.Should().Contain("'=HYPERLINK").And.Contain("\n-5");
    }

    [Theory]
    [InlineData(new[] { "1", "2.5", "1,000" }, ColumnType.Number)]
    [InlineData(new[] { "có", "không", "Có" }, ColumnType.Boolean)]
    [InlineData(new[] { "01/11/2026", "2026-11-02" }, ColumnType.DateTime)]
    [InlineData(new[] { "https://a.vn", "http://b.vn/x" }, ColumnType.Link)]
    [InlineData(new[] { "An", "Bình" }, ColumnType.Text)]
    public void Import_guesses_column_types(string[] values, ColumnType expected) =>
        ListImportExportHandlers.Guess("H", values).Type.Should().Be(expected);

    [Fact]
    public void Repeated_values_are_guessed_as_a_choice()
    {
        var values = Enumerable.Range(0, 30).Select(i => i % 3 == 0 ? "Cao" : i % 3 == 1 ? "Vừa" : "Thấp").ToList();
        var g = ListImportExportHandlers.Guess("Mức", values);
        g.Type.Should().Be(ColumnType.Choice);
        g.Choices.Should().BeEquivalentTo(["Cao", "Vừa", "Thấp"]);
    }

    [Fact]
    public void Formatting_accepts_only_named_colours_and_icons()
    {
        ListFormat.CheckColumn(JsonSerializer.SerializeToElement(new { choiceColors = new { Done = "green" }, dataBar = new { max = 10, color = "blue" } }))
            .Should().Contain("green");
        FluentActions.Invoking(() => ListFormat.CheckColumn(JsonSerializer.SerializeToElement(new { choiceColors = new { Done = "url(javascript:alert(1))" } })))
            .Should().Throw<AppException>();
        FluentActions.Invoking(() => ListFormat.CheckColumn(JsonSerializer.SerializeToElement(new { choiceIcons = new { Done = "<svg>" } }))).Should().Throw<AppException>();
        FluentActions.Invoking(() => ListFormat.CheckView(JsonSerializer.SerializeToElement(new { rows = new[] { new { column = "x", op = "eq", value = 1, color = "red" } } }), _ => false))
            .Should().Throw<AppException>();
    }

    [Fact]
    public void A_required_column_cannot_be_hidden_by_a_form_condition()
    {
        var columns = new[] { new LibraryColumn { Key = "title", Name = "Title", Type = ColumnType.Text, Required = true }, Col("kind", ColumnType.Text) };
        var form = JsonSerializer.SerializeToElement(new { sections = new[] { new { title = "A", columns = new[] { "title", "kind", "kind", "nope" } } }, conditions = new { title = "=[kind]=\"x\"" } });
        FluentActions.Invoking(() => ListFormat.CheckForm(form, columns)).Should().Throw<AppException>();
        var ok = JsonSerializer.SerializeToElement(new { sections = new[] { new { title = "A", columns = new[] { "title", "kind", "kind", "nope" } } }, conditions = new { kind = "=[title]<>\"\"" } });
        JsonNode.Parse(ListFormat.CheckForm(ok, columns))!["sections"]![0]!["columns"]!.AsArray().Select(x => x!.GetValue<string>()).Should().Equal("title", "kind");
    }
}
