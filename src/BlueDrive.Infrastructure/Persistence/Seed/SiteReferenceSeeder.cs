using System.Text.Json;
using BlueDrive.Application.Features.Sites;
using BlueDrive.Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace BlueDrive.Infrastructure.Persistence.Seed;

/// <summary>BlueSite's built-in themes and site templates (idempotent: kept as the code has them; an administrator only hides themes).</summary>
public sealed class SiteReferenceSeeder(AppDbContext db) : IDataSeeder
{
    public int Order => 5;

    public async Task SeedAsync(CancellationToken ct = default)
    {
        var themes = await db.SiteThemes.Where(t => t.TenantId == null).ToDictionaryAsync(t => t.Id, ct);
        foreach (var t in BuiltInThemes.All)
        {
            if (!themes.TryGetValue(t.Id, out var row)) db.SiteThemes.Add(row = new SiteTheme { Id = t.Id });
            row.Name = t.Name;
            row.IsDark = t.IsDark;
            row.Palette = JsonSerializer.Serialize(t.Palette, SiteJson.Options);
            row.DeletedAt = null;
        }
        var templates = await db.SiteTemplates.Where(t => t.IsBuiltIn).ToDictionaryAsync(t => t.Code, ct);
        foreach (var d in BuiltInSiteTemplates.All)
        {
            if (!templates.TryGetValue(d.Code, out var row)) db.SiteTemplates.Add(row = new SiteTemplate { Id = BuiltInSiteTemplates.IdOf(d.Code), Code = d.Code, IsBuiltIn = true, Version = 0 });
            var actions = d.Actions.ToJsonString();
            if (row.Actions != actions || row.Version == 0) row.Version++;
            row.Name = d.Name;
            row.Description = d.Description;
            row.Type = d.Type;
            row.Actions = actions;
        }
        await db.SaveChangesAsync(ct);
    }
}
