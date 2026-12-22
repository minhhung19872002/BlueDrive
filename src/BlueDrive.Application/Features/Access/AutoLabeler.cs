using BlueDrive.Application.Abstractions;
using BlueDrive.Domain.Entities;
using BlueDrive.Domain.Enums;
using Microsoft.EntityFrameworkCore;

namespace BlueDrive.Application.Features.Access;

/// <summary>Reads again, in the background, every document already indexed: the content rules of a label changed.</summary>
public interface IAutoLabelQueue
{
    void EnqueueRescan();
}

/// <summary>
/// OD-187: a label may say which content it is for; a file in which that content is found gets the label, and with it what the label
/// blocks (sharing outside, links, sync). It only raises: a file never gets a less restrictive label than the one it has, and the label a
/// person took off (a reason is recorded) is not put back.
/// </summary>
public sealed class AutoLabeler(IAppDbContext db, Labels labels, IAuditLogger audit)
{
    private List<SensitivityLabel>? _rules;

    public static bool HasRule(SensitivityLabel l) => l.AutoDetectors.Length > 0 || l.AutoKeywords.Length > 0;

    /// <summary>What was found, by kind; empty when the content does not call for the label. Never the values themselves.</summary>
    public static IReadOnlyDictionary<string, int> Match(SensitivityLabel label, string folded)
    {
        var min = Math.Max(1, label.AutoMinCount);
        var found = label.AutoDetectors.Select(d => (d, n: ContentDetectors.Count(d, folded, 1000))).Where(x => x.n >= min).ToDictionary(x => x.d, x => x.n);
        var words = label.AutoKeywords.Count(k => ContentDetectors.ContainsPhrase(folded, k));
        if (words > 0) found["keywords"] = words;
        return found;
    }

    public async Task<bool> ApplyAsync(Guid fileId, string text, CancellationToken ct)
    {
        if (text.Length == 0) return false;
        _rules ??= (await db.SensitivityLabels.AsNoTracking().Where(l => l.IsActive).OrderByDescending(l => l.Priority).ToListAsync(ct)).Where(HasRule).ToList();
        if (_rules.Count == 0) return false;
        var folded = ContentDetectors.Fold(text);
        foreach (var label in _rules)
        {
            var found = Match(label, folded);
            if (found.Count == 0) continue;
            var current = await labels.ForAsync(fileId, ct);
            if (current is not null && current.Label.Priority >= label.Priority) return false;
            var row = db.FileTexts.Where(t => t.FileId == fileId);
            if (await row.Select(t => t.AutoLabelId).FirstOrDefaultAsync(ct) == label.Id) return false; // put on before, taken off by a person
            var node = await db.Securables.AsNoTracking().FirstOrDefaultAsync(s => s.Id == fileId && !s.IsDeleted, ct);
            if (node is null) return false;
            await db.Files.Where(f => f.Id == fileId).ExecuteUpdateAsync(u => u.SetProperty(f => f.LabelId, label.Id).SetProperty(f => f.Revision, f => f.Revision + 1), ct);
            await row.ExecuteUpdateAsync(u => u.SetProperty(t => t.AutoLabelId, label.Id), ct);
            await db.AclScopes.Where(a => a.ScopeId == node.AclScopeId).ExecuteUpdateAsync(u => u.SetProperty(a => a.AclVersion, a => a.AclVersion + 1), ct);
            labels.Forget(fileId);
            await audit.LogAsync(new AuditEntry(AuditAction.LabelChanged, ResourceType.File, fileId, node.Name, node.SpaceId ?? node.PersonalDriveId,
                new { from = current?.Label.Name, to = label.Name, automatic = true, found }), ct);
            return true;
        }
        return false;
    }
}
