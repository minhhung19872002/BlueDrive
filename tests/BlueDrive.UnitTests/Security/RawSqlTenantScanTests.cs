using System.Text.RegularExpressions;
using BlueDrive.Infrastructure.Persistence;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;

namespace BlueDrive.UnitTests.Security;

/// <summary>
/// Step B7c (docs/chuyen-sang-blueid.md 3.7): EF filters every query by tenant, hand-written SQL does not. Every C# statement of the
/// products' code whose SQL reads or writes a business table (FROM / JOIN / UPDATE / INTO) names <c>tenant_id</c>, goes through
/// <c>FromSql</c> (EF adds the tenant filter around it) or is listed below with the reason it is safe. A new query that forgets the tenant
/// makes this test red.
/// </summary>
public class RawSqlTenantScanTests
{
    /// <summary>Statements allowed without tenant_id: (file, text of the statement, why).</summary>
    private static readonly (string File, string Snippet, string Reason)[] Allowed =
    [
        ("Features/Lists/ListQuery.cs", "FROM lists.list_items i WHERE {where}", "WHERE comes from ListQuery.Where, which starts with i.tenant_id"),
        ("Features/Lists/ListQuery.cs", "FROM lists.list_items i WHERE {Where}", "WHERE comes from ListQuery.Where, which starts with i.tenant_id"),
        ("Features/Pages/SiteContentFeatures.cs", "FROM lists.list_items i WHERE {query.Where}", "WHERE comes from ListQuery.Where, which starts with i.tenant_id"),
        ("Infrastructure/BlueIdStores.cs", "FROM push_devices WHERE user_id = @person", "revocations of BlueID name the person; ids are unique across tenants"),
        ("Infrastructure/BlueIdStores.cs", "FROM push_devices WHERE session_id = @key", "revocations of BlueID name the session; ids are unique across tenants"),
    ];

    /// <summary>Tables written only by hand-written SQL (not EF entities), with tenant_id since migration TenantRawTables.</summary>
    private static readonly string[] RawTables =
    [
        "search.documents", "analytics.daily_site_stats", "analytics.daily_site_hours", "analytics.daily_page_stats", "analytics.daily_file_stats",
    ];

    private static IReadOnlyList<string> BusinessTables()
    {
        // The model only: building it needs no database.
        var options = new DbContextOptionsBuilder<AppDbContext>().UseNpgsql("Host=model-only").UseSnakeCaseNamingConvention().Options;
        using var db = new AppDbContext(options);
        return db.Model.GetEntityTypes().Where(AppDbContext.IsTenantOwned)
            .Select(t => (t.GetSchema() is { } schema ? schema + "." : "") + t.GetTableName())
            .Concat(RawTables).Distinct().ToList();
    }

    private static string SourceRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "BlueDrive.slnx"))) dir = dir.Parent;
        return Path.Combine(dir?.FullName ?? throw new DirectoryNotFoundException("BlueDrive.slnx"), "src");
    }

    [Fact]
    public void Hand_written_SQL_on_business_tables_names_the_tenant()
    {
        var tables = BusinessTables();
        tables.Should().Contain(["users", "securables", "lists.list_items", "search.documents"]);
        var names = string.Join('|', tables.OrderByDescending(t => t.Length).Select(Regex.Escape));
        var sql = new Regex($@"\b(?:FROM|JOIN|UPDATE|INTO)\s+(?:ONLY\s+)?(?:public\.)?({names})\b", RegexOptions.IgnoreCase);
        var root = SourceRoot();
        var missing = new List<string>();
        var used = new HashSet<int>();
        foreach (var path in Directory.EnumerateFiles(root, "*.cs", SearchOption.AllDirectories))
        {
            var rel = Path.GetRelativePath(root, path).Replace('\\', '/');
            if (rel.Contains("/Migrations/") || rel.Contains("/obj/") || rel.Contains("/bin/")) continue;
            // Whole-line comments are not SQL ("… from users who …" in a summary).
            var text = Regex.Replace(File.ReadAllText(path), @"(?m)^\s*//.*$", "");
            var seen = new HashSet<int>();
            foreach (Match m in sql.Matches(text))
            {
                var start = text.LastIndexOf(';', m.Index) + 1;
                if (!seen.Add(start)) continue;
                var end = text.IndexOf(';', m.Index);
                var statement = text[start..(end < 0 ? text.Length : end)];
                if (statement.Contains("tenant_id", StringComparison.Ordinal) || statement.Contains(".FromSql", StringComparison.Ordinal)) continue;
                var allowed = Array.FindIndex(Allowed, a => rel.EndsWith(a.File, StringComparison.Ordinal) && statement.Contains(a.Snippet, StringComparison.Ordinal));
                if (allowed >= 0) { used.Add(allowed); continue; }
                missing.Add($"{rel}:{text[..m.Index].Count(c => c == '\n') + 1} ({m.Groups[1].Value})");
            }
        }
        missing.Should().BeEmpty("hand-written SQL must filter tenant_id (or be listed in Allowed with its reason)");
        Enumerable.Range(0, Allowed.Length).Except(used).Select(i => Allowed[i].File + ": " + Allowed[i].Snippet)
            .Should().BeEmpty("an exception that no longer matches anything is removed");
    }
}
