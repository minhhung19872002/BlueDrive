using System.Text.Json.Nodes;
using BlueDrive.Application.Features.Pages;
using BlueDrive.Application.Features.Sites;
using BlueDrive.Infrastructure.Content;
using FluentAssertions;

namespace BlueDrive.UnitTests.Sites;

/// <summary>Built-in site templates (SP-017), checked without a database: what a page names was made before it, in both languages.</summary>
public class SiteTemplateTests
{
    private static readonly ContentSanitizer S = new();

    public static IEnumerable<object[]> Cases() => BuiltInSiteTemplates.All.SelectMany(t => new object[][] { [t.Code, "en"], [t.Code, "vi"] });

    [Theory, MemberData(nameof(Cases))]
    public void A_template_names_only_what_it_made_and_its_pages_are_valid(string code, string language)
    {
        var made = new HashSet<string> { "$library:default" };
        foreach (var a in BuiltInSiteTemplates.All.Single(t => t.Code == code).Actions.OfType<JsonObject>())
        {
            var verb = a["verb"]!.GetValue<string>();
            BuiltInSiteTemplates.Verbs.Should().Contain(verb);
            var name = ((a["titles"] ?? a["names"]) as JsonObject)?[language]?.GetValue<string>();
            if (a["sections"] is JsonArray sections)
            {
                var content = PageContent.New(null, sections.OfType<JsonObject>().Select(s => PageContent.Section(s["layout"]!.GetValue<string>(),
                    s["columns"]!.AsArray().Select(c => c!.AsArray().Select(p => PageContent.WebPart(p!["type"]!.GetValue<string>(), (JsonObject)Resolve(p["props"], language, made)!))))));
                var check = () => PageContent.Validate(content, S, new WebPartContext([]));
                check.Should().NotThrow($"{verb} {name}");
            }
            if (verb == "createLibrary") made.Add("$library:" + name).Should().BeTrue();
            if (verb == "createList") made.Add("$list:" + name).Should().BeTrue();
            if (verb == "createPage" && a["template"] is null) made.Add("$page:" + name).Should().BeTrue();
            if (verb == "addListColumn") made.Should().Contain("$list:" + a["list"]![language]);
            if (verb == "addNavigationLink" && a["library"] is JsonObject lib) made.Should().Contain("$library:" + lib[language]);
        }
    }

    private static JsonNode? Resolve(JsonNode? node, string language, HashSet<string> made)
    {
        if (node is JsonArray items) return new JsonArray([.. items.Select(i => Resolve(i, language, made))]);
        if (node is not JsonObject o) return node?.DeepClone();
        if (o.ContainsKey("en"))
        {
            o.Select(x => x.Key).Should().BeEquivalentTo(["en", "vi"]);
            return o[language]!.DeepClone();
        }
        if (o.Count != 1 || !o.First().Key.StartsWith('$')) return new JsonObject(o.Select(x => KeyValuePair.Create(x.Key, Resolve(x.Value, language, made))));
        var (key, value) = o.First();
        if (key == "$contents") return "/sites/a/contents";
        if (key == "$inDays") return "2027-01-01T00:00:00Z";
        if (key == "$owners") return new JsonArray(Guid.NewGuid().ToString());
        made.Should().Contain($"{key.Replace("Url", "")}:{(value is JsonObject t ? t[language] : value)}");
        return key is "$list" or "$library" ? Guid.NewGuid().ToString() : "/sites/a/pages/1";
    }

    /// <summary>A choice longer than its own limit can never be saved (the People web part's "descriptive" was one).</summary>
    [Fact]
    public void Every_choice_of_a_web_part_fits_its_own_limit()
    {
        var tooLong = new List<string>();
        void Walk(JsonNode? node, string path)
        {
            if (node is JsonObject o)
            {
                if (o["enum"] is JsonArray values && o["maxLength"] is JsonValue max)
                    tooLong.AddRange(values.Select(v => v!.GetValue<string>()).Where(v => v.Length > max.GetValue<int>()).Select(v => $"{path}: {v}"));
                foreach (var (k, v) in o) Walk(v, $"{path}.{k}");
            }
            else if (node is JsonArray a) foreach (var i in a) Walk(i, path);
        }
        foreach (var type in WebPartRegistry.All) Walk(type.Schema, type.Key);
        tooLong.Should().BeEmpty();
    }
}
