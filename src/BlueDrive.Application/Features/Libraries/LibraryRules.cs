using System.Net;
using System.Text.Json;
using BlueDrive.Application.Abstractions;
using BlueDrive.Application.Common;
using BlueDrive.Application.Features.Access;
using BlueDrive.Application.Security;
using BlueDrive.Domain.Entities;
using BlueDrive.Domain.Enums;
using BlueDrive.Domain.Permissions;
using MediatR;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;

namespace BlueDrive.Application.Features.Libraries;

// SharePoint's library rules (SP-181, "Automate → Rules"): when a file is added, changed or deleted, or a column takes a value, notify the
// people chosen — in the app and, if asked, by email. Who manages the library's settings makes them; the Worker runs them from the audit log.

public sealed record RulePersonDto(Guid Id, string Name);

public sealed record LibraryRuleDto(Guid Id, string Name, LibraryRuleTrigger Trigger, string? ColumnKey, string? EqualsText, IReadOnlyList<RulePersonDto> People,
    bool Email, bool Enabled);

public sealed record ListLibraryRulesQuery(Guid WorkspaceId, Guid LibraryId) : IRequest<IReadOnlyList<LibraryRuleDto>>;

public sealed record SaveLibraryRuleCommand(Guid WorkspaceId, Guid LibraryId, Guid? Id, string Name, LibraryRuleTrigger Trigger, string? ColumnKey, string? EqualsText,
    IReadOnlyList<Guid> UserIds, bool Email, bool Enabled = true) : IRequest<LibraryRuleDto>;

public sealed record DeleteLibraryRuleCommand(Guid WorkspaceId, Guid LibraryId, Guid Id) : IRequest<Unit>;

public sealed class LibraryRuleHandlers(IAppDbContext db, ICurrentUser me, IItemPermissionService engine, TimeProvider clock)
    : IRequestHandler<ListLibraryRulesQuery, IReadOnlyList<LibraryRuleDto>>, IRequestHandler<SaveLibraryRuleCommand, LibraryRuleDto>,
      IRequestHandler<DeleteLibraryRuleCommand, Unit>
{
    private async Task<Guid> EnsureManagerAsync(Guid workspaceId, Guid libraryId, CancellationToken ct)
    {
        if (libraryId != PermissionProjection.LibraryOf(workspaceId)
            && !await db.Folders.AnyAsync(f => f.Id == libraryId && f.WorkspaceId == workspaceId && f.IsLibrary && !f.IsDeleted, ct))
            throw new NotFoundException("Không tìm thấy thư viện.");
        var uid = me.RequireUserId();
        var rights = await engine.DemandAsync(uid, ColumnHandlers.NodeOf(workspaceId, libraryId), AccessRight.ViewItems, ct);
        if (!rights.Has(AccessRight.ManageLibrarySettings)) throw new ForbiddenException("Bạn không có quyền thay đổi cài đặt thư viện.");
        return uid;
    }

    private async Task<List<LibraryRuleDto>> DtosAsync(IReadOnlyList<LibraryRule> rules, CancellationToken ct)
    {
        var ids = rules.SelectMany(r => r.UserIds).Distinct().ToList();
        var names = await db.Users.AsNoTracking().Where(u => ids.Contains(u.Id)).ToDictionaryAsync(u => u.Id, u => u.FullName, ct);
        return rules.Select(r => new LibraryRuleDto(r.Id, r.Name, r.Trigger, r.ColumnKey, r.EqualsText,
            r.UserIds.Where(names.ContainsKey).Select(u => new RulePersonDto(u, names[u])).ToList(), r.Email, r.Enabled)).ToList();
    }

    public async Task<IReadOnlyList<LibraryRuleDto>> Handle(ListLibraryRulesQuery q, CancellationToken ct)
    {
        await EnsureManagerAsync(q.WorkspaceId, q.LibraryId, ct);
        var rules = await db.LibraryRules.AsNoTracking().Where(r => r.LibraryId == q.LibraryId && r.WorkspaceId == q.WorkspaceId).OrderBy(r => r.CreatedAt).ToListAsync(ct);
        return await DtosAsync(rules, ct);
    }

    public async Task<LibraryRuleDto> Handle(SaveLibraryRuleCommand cmd, CancellationToken ct)
    {
        var uid = await EnsureManagerAsync(cmd.WorkspaceId, cmd.LibraryId, ct);
        var name = cmd.Name?.Trim() ?? "";
        if (name.Length is 0 or > 200) throw new AppException("Tên quy tắc phải có từ 1 đến 200 ký tự.");
        var people = cmd.UserIds?.Distinct().ToList() ?? [];
        if (people.Count is 0 or > 50) throw new AppException("Quy tắc phải báo cho từ 1 đến 50 người.");
        if (await db.Users.CountAsync(u => people.Contains(u.Id), ct) != people.Count) throw new AppException("Có người nhận không tồn tại.");
        string? column = null, equals = null;
        if (cmd.Trigger == LibraryRuleTrigger.ColumnChanged)
        {
            column = cmd.ColumnKey?.Trim();
            if (string.IsNullOrEmpty(column) || !await db.LibraryColumns.AnyAsync(c => c.LibraryId == cmd.LibraryId && c.Key == column, ct))
                throw new AppException("Hãy chọn một cột của thư viện.");
            equals = string.IsNullOrWhiteSpace(cmd.EqualsText) ? null : cmd.EqualsText.Trim();
            if (equals is { Length: > 500 }) throw new AppException("Giá trị so sánh tối đa 500 ký tự.");
        }
        var rule = cmd.Id is { } id
            ? await db.LibraryRules.FirstOrDefaultAsync(r => r.Id == id && r.LibraryId == cmd.LibraryId && r.WorkspaceId == cmd.WorkspaceId, ct)
              ?? throw new NotFoundException("Không tìm thấy quy tắc.")
            : null;
        if (rule is null)
        {
            // A new rule acts on what happens from now on.
            rule = new LibraryRule
            {
                WorkspaceId = cmd.WorkspaceId, LibraryId = cmd.LibraryId, CreatedBy = uid, CreatedAt = clock.GetUtcNow().UtcDateTime,
                LastAuditId = await db.AuditLogs.MaxAsync(a => (long?)a.Id, ct) ?? 0,
            };
            db.LibraryRules.Add(rule);
        }
        rule.Name = name;
        rule.Trigger = cmd.Trigger;
        rule.ColumnKey = column;
        rule.EqualsText = equals;
        rule.UserIds = people;
        rule.Email = cmd.Email;
        rule.Enabled = cmd.Enabled;
        await db.SaveChangesAsync(ct);
        return (await DtosAsync([rule], ct))[0];
    }

    public async Task<Unit> Handle(DeleteLibraryRuleCommand cmd, CancellationToken ct)
    {
        await EnsureManagerAsync(cmd.WorkspaceId, cmd.LibraryId, ct);
        await db.LibraryRules.Where(r => r.Id == cmd.Id && r.LibraryId == cmd.LibraryId && r.WorkspaceId == cmd.WorkspaceId).ExecuteDeleteAsync(ct);
        return Unit.Value;
    }
}

/// <summary>Run by the Worker every few minutes: each rule reads the audit log of its Space after the last entry it saw.</summary>
public sealed class LibraryRuleRunner(IAppDbContext db, Libraries libraries, IResourceAuthorizationService auth, IUserNotifier notify, IUserEmailQueue email,
    IConfiguration config)
{
    private const int Listed = 10;

    private static AuditAction[] ActionsOf(LibraryRuleTrigger t) => t switch
    {
        LibraryRuleTrigger.FileAdded => [AuditAction.Create, AuditAction.Upload],
        LibraryRuleTrigger.FileChanged => [AuditAction.Edit, AuditAction.Rename, AuditAction.VersionRestore],
        LibraryRuleTrigger.FileDeleted => [AuditAction.Delete],
        _ => [AuditAction.Edit],
    };

    public async Task<int> RunAsync(CancellationToken ct)
    {
        var rules = await db.LibraryRules.Where(r => r.Enabled).ToListAsync(ct);
        if (rules.Count == 0) return 0;
        var top = await db.AuditLogs.MaxAsync(a => (long?)a.Id, ct) ?? 0;
        var sent = 0;
        var libraryOf = new Dictionary<(Guid, Guid?), Guid>();
        foreach (var rule in rules)
        {
            var actions = ActionsOf(rule.Trigger);
            var entries = await db.AuditLogs.AsNoTracking()
                .Where(a => a.Id > rule.LastAuditId && a.Id <= top && a.WorkspaceId == rule.WorkspaceId && a.ResourceType == ResourceType.File && a.ResourceId != null
                    && actions.Contains(a.Action))
                .OrderBy(a => a.Id).Take(500)
                .Select(a => new { FileId = a.ResourceId!.Value, a.ResourceName, a.UserId, a.Detail })
                .ToListAsync(ct);
            rule.LastAuditId = top;
            if (entries.Count == 0) continue;

            if (rule.Trigger == LibraryRuleTrigger.ColumnChanged) entries = entries.Where(e => Changed(e.Detail, rule.ColumnKey!)).ToList();
            // Column edits are recorded as Edit too: "file changed" means the file itself, not its column values.
            else if (rule.Trigger == LibraryRuleTrigger.FileChanged) entries = entries.Where(e => !Changed(e.Detail, null)).ToList();
            var ids = entries.Select(e => e.FileId).Distinct().ToList();
            var files = await db.Files.AsNoTracking().Where(f => ids.Contains(f.Id)).Select(f => new { f.Id, f.Name, f.FolderId, f.WorkspaceId, f.IsDeleted }).ToDictionaryAsync(f => f.Id, ct);
            var column = rule.ColumnKey is null ? null : await db.LibraryColumns.AsNoTracking().FirstOrDefaultAsync(c => c.LibraryId == rule.LibraryId && c.Key == rule.ColumnKey, ct);
            var matched = new List<(Guid FileId, string Name, bool Gone, Guid? By)>();
            foreach (var e in entries)
            {
                if (!files.TryGetValue(e.FileId, out var f) || matched.Any(m => m.FileId == e.FileId)) continue;
                if (!libraryOf.TryGetValue((f.WorkspaceId, f.FolderId), out var lib))
                    libraryOf[(f.WorkspaceId, f.FolderId)] = lib = (await libraries.ForAsync(f.WorkspaceId, f.FolderId, ct)).Id;
                if (lib != rule.LibraryId) continue;
                if (rule.Trigger == LibraryRuleTrigger.ColumnChanged)
                {
                    if (column is null || f.IsDeleted) continue;
                    var text = await db.FileColumnValues.AsNoTracking().Where(v => v.FileId == f.Id && v.ColumnId == column.Id).Select(v => v.TextValue).FirstOrDefaultAsync(ct);
                    if (rule.EqualsText is { } want && !string.Equals(text, want, StringComparison.OrdinalIgnoreCase)) continue;
                }
                else if (rule.Trigger != LibraryRuleTrigger.FileDeleted && f.IsDeleted) continue;
                matched.Add((f.Id, e.ResourceName ?? f.Name, f.IsDeleted, e.UserId));
            }
            if (matched.Count == 0) continue;
            sent += await SendAsync(rule, column?.Name, matched, ct);
        }
        await db.SaveChangesAsync(ct);
        return sent;
    }

    /// <summary>Whether an audit entry's detail lists changed columns (and, given a key, that one among them).</summary>
    private static bool Changed(string? detail, string? key)
    {
        if (string.IsNullOrEmpty(detail)) return false;
        try
        {
            using var doc = JsonDocument.Parse(detail);
            if (!doc.RootElement.TryGetProperty("columns", out var cols) || cols.ValueKind != JsonValueKind.Array) return false;
            return key is null || cols.EnumerateArray().Any(c => c.ValueKind == JsonValueKind.String && c.GetString() == key);
        }
        catch (JsonException)
        {
            return false;
        }
    }

    private async Task<int> SendAsync(LibraryRule rule, string? columnName, List<(Guid FileId, string Name, bool Gone, Guid? By)> matched, CancellationToken ct)
    {
        var library = (await db.LibrarySettings.AsNoTracking().Where(l => l.Id == rule.LibraryId).Select(l => l.Name).FirstOrDefaultAsync(ct))
                      ?? await db.Workspaces.AsNoTracking().Where(w => w.Id == rule.WorkspaceId).Select(w => w.Name).FirstAsync(ct);
        var people = await db.Users.AsNoTracking().Where(u => rule.UserIds.Contains(u.Id) && u.IsActive).Select(u => u.Id).ToListAsync(ct);
        var (what, whatEn) = rule.Trigger switch
        {
            LibraryRuleTrigger.FileAdded => ("được thêm", "added"),
            LibraryRuleTrigger.FileChanged => ("được sửa", "changed"),
            LibraryRuleTrigger.FileDeleted => ("bị xoá", "deleted"),
            _ => ($"đổi \"{columnName}\"" + (rule.EqualsText is null ? "" : $" thành \"{rule.EqualsText}\""),
                  $"had \"{columnName}\" changed" + (rule.EqualsText is null ? "" : $" to \"{rule.EqualsText}\"")),
        };
        var baseUrl = (config["App:PublicBaseUrl"] ?? "http://localhost").TrimEnd('/');
        var count = 0;
        foreach (var person in people)
        {
            // Each person hears only of files they may see (a deleted one: when they may see the library).
            var visible = new List<(Guid FileId, string Name, bool Gone, Guid? By)>();
            foreach (var m in matched)
                if (m.Gone
                        ? await auth.CanAsync(person, ResourceType.Workspace, rule.WorkspaceId, AccessLevel.View, ct)
                        : await auth.CanAsync(person, ResourceType.File, m.FileId, AccessLevel.View, ct))
                    visible.Add(m);
            if (visible.Count == 0) continue;
            var link = visible.Count == 1 && !visible[0].Gone ? $"/files/{visible[0].FileId}" : $"/workspaces/{rule.WorkspaceId}";
            var title = visible.Count == 1
                ? $"{rule.Name}: \"{visible[0].Name}\" {what} trong \"{library}\""
                : $"{rule.Name}: {visible.Count} tệp {what} trong \"{library}\"";
            await notify.NotifyUserAsync(person, "library_rule", title, string.Join(" · ", visible.Take(Listed).Select(v => v.Name)), link, ct);
            if (rule.Email)
            {
                var rows = string.Join("", visible.Take(Listed).Select(v => $"<li>{WebUtility.HtmlEncode(v.Name)}</li>"));
                var more = visible.Count > Listed ? $"<p>…and {visible.Count - Listed} more.</p>" : "";
                var subject = visible.Count == 1 ? $"\"{visible[0].Name}\" was {whatEn} in \"{library}\"" : $"{visible.Count} files were {whatEn} in \"{library}\"";
                email.Enqueue(person, subject, $"""
                    <p>Hello,</p>
                    <p>The rule <b>{WebUtility.HtmlEncode(rule.Name)}</b> of the library <b>{WebUtility.HtmlEncode(library)}</b> on BlueDrive:
                    files {WebUtility.HtmlEncode(whatEn)}.</p>
                    <ul>{rows}</ul>
                    {more}
                    <p><a href="{baseUrl}{link}">Open</a></p>
                    <p style="color:#888;font-size:12px">You get this email because a library manager added you to this rule.</p>
                    """);
            }
            count++;
        }
        return count;
    }
}
