using System.Security.Cryptography;
using System.Text;
using BlueDrive.Application.Abstractions;
using BlueDrive.Application.Common;
using BlueDrive.Domain.Common;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace BlueDrive.Application.Features.Lists;

/// <summary>
/// SharePoint's enterprise keywords (SP-242): every word typed into a "tags" column — of a list or a library — is kept once for the
/// organisation, as a term of the "Keywords" set in the term store, and offered to everyone who types a tag after that. The same word in
/// another case is written the way it was first (or as the term store's managers renamed it).
/// </summary>
public sealed class Keywords(IAppDbContext db, TimeProvider clock)
{
    public const string SetCode = "enterprise_keywords";
    /// <summary>The set stops growing here; values are still saved, just not offered.</summary>
    public const int Max = 30_000;

    /// <summary>Words already looked up in this request or job (an import writes the same few words into thousands of rows).</summary>
    private readonly Dictionary<string, string> _known = [];

    /// <summary>One code per word whatever its case, so two people adding it at once make one term.</summary>
    private static string CodeOf(string word) =>
        "k-" + Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(word.Normalize(NormalizationForm.FormC).ToLowerInvariant())))[..24];

    /// <summary>The words as the organisation writes them; new ones join the set.</summary>
    public async Task<IReadOnlyList<string>> UseAsync(IReadOnlyList<string> words, CancellationToken ct)
    {
        var unknown = words.Where(w => w.Length <= 255).Select(w => (Code: CodeOf(w), Word: w)).Where(w => !_known.ContainsKey(w.Code)).DistinctBy(w => w.Code).ToList();
        if (unknown.Count > 0)
        {
            var codes = unknown.Select(w => w.Code).ToList();
            var names = unknown.Select(w => w.Word.ToLowerInvariant()).ToList();
            // By code: the word as it was first typed, even after a manager renamed the term. By name: the name it was given then.
            foreach (var t in await db.CatalogItems.AsNoTracking().Where(i => i.Catalog!.Code == SetCode && (codes.Contains(i.Code) || names.Contains(i.Name.ToLower())))
                         .OrderBy(i => i.CreatedAt).Select(i => new { i.Code, i.Name }).ToListAsync(ct))
            {
                _known.TryAdd(t.Code, t.Name);
                _known.TryAdd(CodeOf(t.Name), t.Name);
            }
            // In one order, so two saves adding the same words do not wait for each other. Not remembered: the save may still be rolled back.
            var added = unknown.Where(w => !_known.ContainsKey(w.Code)).OrderBy(w => w.Code, StringComparer.Ordinal).ToList();
            if (added.Count > 0) await AddAsync(added, ct);
        }
        var spelling = unknown.ToDictionary(w => w.Code, w => w.Word);
        return words.Select(w => w.Length > 255 ? w : _known.TryGetValue(CodeOf(w), out var name) ? name : spelling[CodeOf(w)]).Distinct().ToList();
    }

    private async Task AddAsync(IReadOnlyList<(string Code, string Word)> words, CancellationToken ct)
    {
        var now = clock.GetUtcNow().UtcDateTime;
        var setId = await db.Catalogs.Where(c => c.Code == SetCode).Select(c => (Guid?)c.Id).FirstOrDefaultAsync(ct) ?? await CreateSetAsync(now, ct);
        if (await db.CatalogItems.CountAsync(i => i.CatalogId == setId, ct) + words.Count > Max) return;
        foreach (var (code, word) in words)
            await db.Database.ExecuteSqlInterpolatedAsync($"""
                INSERT INTO catalog_items (id, tenant_id, catalog_id, code, name, sort_order, is_active, synonyms, is_deprecated, created_at)
                VALUES ({Guid.NewGuid()}, {db.TenantId}, {setId}, {code}, {word}, 0, TRUE, ARRAY[]::text[], FALSE, {now})
                ON CONFLICT DO NOTHING
                """, ct);
    }

    /// <summary>Fixed ids per organisation: two first keywords at once make one group and one set.</summary>
    private async Task<Guid> CreateSetAsync(DateTime now, CancellationToken ct)
    {
        var groupId = StableGuid.From(db.TenantId, "keyword-group");
        var setId = StableGuid.From(db.TenantId, "keyword-set");
        await db.Database.ExecuteSqlInterpolatedAsync($$"""
            INSERT INTO taxonomy.term_groups (id, tenant_id, name, manager_ids, contributor_ids, created_at)
            VALUES ({{groupId}}, {{db.TenantId}}, 'System', ARRAY[]::uuid[], ARRAY[]::uuid[], {{now}})
            ON CONFLICT DO NOTHING
            """, ct);
        await db.Database.ExecuteSqlInterpolatedAsync($$"""
            INSERT INTO catalogs (id, tenant_id, code, name, labels, is_system, sort_order, term_group_id, custom_sort, created_at)
            VALUES ({{setId}}, {{db.TenantId}}, {{SetCode}}, 'Keywords', '{"vi":"Từ khoá"}'::jsonb, TRUE, 0, {{groupId}}, FALSE, {{now}})
            ON CONFLICT DO NOTHING
            """, ct);
        return setId;
    }
}

/// <summary>Keywords to offer while a tag is typed: those starting with it first. Guests are offered none — the words tell what an organisation works on.</summary>
public sealed record SuggestKeywordsQuery(string? Query, int Take = 20) : IRequest<IReadOnlyList<string>>;

public sealed class SuggestKeywordsHandler(IAppDbContext db, ICurrentUser me) : IRequestHandler<SuggestKeywordsQuery, IReadOnlyList<string>>
{
    public async Task<IReadOnlyList<string>> Handle(SuggestKeywordsQuery q, CancellationToken ct)
    {
        var uid = me.RequireUserId();
        if (await db.Users.AnyAsync(u => u.Id == uid && u.IsGuest, ct)) return [];
        var words = db.CatalogItems.AsNoTracking().Where(i => i.Catalog!.Code == Keywords.SetCode && i.IsActive && !i.IsDeprecated);
        var term = TextUtil.Unaccent(q.Query?.Trim() ?? "");
        if (term.Length > 0) words = words.Where(i => DbFn.Unaccent(i.Name).Contains(term)).OrderByDescending(i => DbFn.Unaccent(i.Name).StartsWith(term)).ThenBy(i => i.Name);
        else words = words.OrderByDescending(i => i.CreatedAt);
        return await words.Select(i => i.Name).Take(Math.Clamp(q.Take, 1, 50)).ToListAsync(ct);
    }
}
