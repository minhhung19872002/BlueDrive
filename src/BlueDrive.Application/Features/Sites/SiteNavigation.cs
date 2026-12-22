using System.Text.Json;
using BlueDrive.Application.Abstractions;
using BlueDrive.Application.Common;
using BlueDrive.Domain.Entities;
using BlueDrive.Domain.Enums;
using Microsoft.EntityFrameworkCore;

namespace BlueDrive.Application.Features.Sites;

/// <summary>One link as the editor sends it (the whole tree of an area is saved at once).</summary>
public sealed record NavigationNodeInput(string Title, Dictionary<string, string>? TitleTranslations, string? Url, NavigationTargetKind TargetKind, Guid? TargetId,
    bool OpenInNewTab, IReadOnlyList<Guid>? Audiences, IReadOnlyList<NavigationNodeInput>? Children);

/// <summary>
/// Navigation trees (S-704; SharePoint limits [L]: 500 links per level, hub/site navigation 3 levels). Audiences are applied here, on the
/// server: a link for an audience the viewer is not in is not sent (spec 6.2.9, lesson 14.2).
/// </summary>
public static class SiteNavigation
{
    public const int MaxLevels = 3, MaxPerLevel = 500;

    /// <summary>http(s) links or paths inside BlueDrive; never "javascript:", "data:"…</summary>
    public static string CheckUrl(string url)
    {
        url = url.Trim();
        if (url.Length > 2000) throw new AppException("Địa chỉ liên kết tối đa 2000 ký tự.");
        if (url.StartsWith('/') && !url.StartsWith("//", StringComparison.Ordinal)) return url;
        if (Uri.TryCreate(url, UriKind.Absolute, out var u) && u.Scheme is "http" or "https" or "mailto") return u.ToString();
        throw new AppException($"Liên kết \"{url}\" không hợp lệ: dùng địa chỉ http(s), mailto hoặc đường dẫn bắt đầu bằng /.");
    }

    public static async Task<IReadOnlyList<NavigationNodeDto>> ReadAsync(IAppDbContext db, Guid siteId, NavigationArea area, IReadOnlyCollection<Guid>? viewerPrincipals,
        CancellationToken ct)
    {
        var rows = await db.NavigationNodes.AsNoTracking().Where(n => n.SiteId == siteId && n.Area == area && n.DeletedAt == null)
            .OrderBy(n => n.SortOrder).ThenBy(n => n.CreatedAt).ToListAsync(ct);
        return Build(rows, viewerPrincipals);
    }

    /// <summary>
    /// The site's links from its term set (SP-284, SharePoint's managed navigation): the terms in the set's order, up to three levels; a
    /// term's address is its link, without one it is a heading. Deprecated terms and what is below them are left out.
    /// </summary>
    public static async Task<IReadOnlyList<NavigationNodeDto>> FromTermsAsync(IAppDbContext db, Guid termSetId, CancellationToken ct)
    {
        var customSort = await db.Catalogs.Where(c => c.Id == termSetId).Select(c => c.CustomSort).FirstOrDefaultAsync(ct);
        var terms = await db.CatalogItems.AsNoTracking().Where(i => i.CatalogId == termSetId && i.IsActive && !i.IsDeprecated)
            .Select(i => new { i.Id, i.ParentId, i.Name, i.Labels, i.NavigationUrl, i.SortOrder }).ToListAsync(ct);
        var byParent = terms.ToLookup(t => t.ParentId);
        List<NavigationNodeDto> Level(Guid? parent, int depth) => depth > MaxLevels ? [] : byParent[parent]
            .OrderBy(t => customSort ? t.SortOrder : 0).ThenBy(t => t.Name, StringComparer.CurrentCultureIgnoreCase).Take(MaxPerLevel)
            .Select(t => new NavigationNodeDto(t.Id, t.Name, Parse(t.Labels ?? "{}"), t.NavigationUrl,
                t.NavigationUrl is null ? NavigationTargetKind.Label : NavigationTargetKind.Url, null, false, [], Level(t.Id, depth + 1)))
            .ToList();
        return Level(null, 1);
    }

    /// <summary>The tree, without links (and their sub-links) whose audiences the viewer is not in; null principals = editor view (everything).</summary>
    public static IReadOnlyList<NavigationNodeDto> Build(IReadOnlyList<NavigationNode> rows, IReadOnlyCollection<Guid>? viewerPrincipals)
    {
        var byParent = rows.ToLookup(r => r.ParentId);
        List<NavigationNodeDto> Level(Guid? parent) => byParent[parent]
            .Where(n => viewerPrincipals is null || n.Audiences.Count == 0 || n.Audiences.Any(viewerPrincipals.Contains))
            .Select(n => new NavigationNodeDto(n.Id, n.Title, Parse(n.TitleTranslations), n.Url, n.TargetKind, n.TargetId, n.OpenInNewTab, n.Audiences, Level(n.Id)))
            .ToList();
        return Level(null);
    }

    private static JsonElement Parse(string json)
    {
        using var doc = JsonDocument.Parse(string.IsNullOrWhiteSpace(json) ? "{}" : json);
        return doc.RootElement.Clone();
    }

    /// <summary>Replaces the whole tree of an area (validated first: levels, counts, titles, links, audiences that exist).</summary>
    public static async Task<int> SaveAsync(IAppDbContext db, Site site, NavigationArea area, IReadOnlyList<NavigationNodeInput> nodes, CancellationToken ct)
    {
        var maxLevels = area == NavigationArea.Footer ? (SiteJson.Read<SiteFooter>(site.Footer).Layout == "extended" ? 2 : 1) : MaxLevels;
        var audiences = new HashSet<Guid>();
        var count = 0;
        void Check(IReadOnlyList<NavigationNodeInput> level, int depth)
        {
            if (level.Count == 0) return;
            if (depth > maxLevels) throw new AppException($"Điều hướng này có tối đa {maxLevels} cấp.");
            if (level.Count > MaxPerLevel) throw new AppException($"Mỗi cấp điều hướng có tối đa {MaxPerLevel} liên kết.");
            if (area == NavigationArea.Footer && depth == 1 && level.Count > 8) throw new AppException("Chân trang có tối đa 8 cột.");
            foreach (var n in level)
            {
                if (string.IsNullOrWhiteSpace(n.Title) || n.Title.Trim().Length > 255) throw new AppException("Tên liên kết từ 1 đến 255 ký tự.");
                if (n.TitleTranslations is { } tr && tr.Any(kv => !SiteLanguages.Supported.Contains(kv.Key) || kv.Value.Length > 255))
                    throw new AppException("Bản dịch tên liên kết không hợp lệ.");
                if (n.TargetKind == NavigationTargetKind.Url) _ = CheckUrl(n.Url ?? throw new AppException($"Liên kết \"{n.Title}\" chưa có địa chỉ."));
                else if (n.TargetKind != NavigationTargetKind.Label && n.TargetId is null) throw new AppException($"Liên kết \"{n.Title}\" chưa chọn đích.");
                foreach (var p in n.Audiences ?? []) audiences.Add(p);
                count++;
                Check(n.Children ?? [], depth + 1);
            }
        }
        Check(nodes, 1);
        if (audiences.Count > 0)
        {
            var known = await db.Principals.Where(p => audiences.Contains(p.Id)).CountAsync(ct);
            if (known != audiences.Count) throw new AppException("Có đối tượng mục tiêu không tồn tại.");
        }

        await db.NavigationNodes.Where(n => n.SiteId == site.Id && n.Area == area).ExecuteDeleteAsync(ct);
        void Add(IReadOnlyList<NavigationNodeInput> level, Guid? parent)
        {
            var order = 0;
            foreach (var n in level)
            {
                var row = new NavigationNode
                {
                    TenantId = site.TenantId, Area = area, SiteId = site.Id, ParentId = parent, Title = n.Title.Trim(),
                    TitleTranslations = JsonSerializer.Serialize(n.TitleTranslations ?? new Dictionary<string, string>()),
                    Url = n.TargetKind == NavigationTargetKind.Url ? CheckUrl(n.Url!) : null, TargetKind = n.TargetKind,
                    TargetId = n.TargetKind is NavigationTargetKind.Url or NavigationTargetKind.Label ? null : n.TargetId,
                    OpenInNewTab = n.OpenInNewTab, Audiences = (n.Audiences ?? []).Distinct().ToList(), SortOrder = ++order,
                };
                db.NavigationNodes.Add(row);
                Add(n.Children ?? [], row.Id);
            }
        }
        Add(nodes, null);
        await db.SaveChangesAsync(ct);
        return count;
    }
}
