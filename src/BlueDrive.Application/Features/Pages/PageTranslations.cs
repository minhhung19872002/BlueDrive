using System.Text.Json.Nodes;
using BlueDrive.Application.Abstractions;
using BlueDrive.Application.Common;
using BlueDrive.Application.Features.Access;
using BlueDrive.Application.Features.Sites;
using BlueDrive.Domain.Entities;
using BlueDrive.Domain.Enums;
using BlueDrive.Domain.Permissions;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace BlueDrive.Application.Features.Pages;

// Spec 6.2 step 8 (multilingual pages) and step 9 (audiences of a page).

public sealed record CreateTranslationCommand(Guid PageId, string Language, Guid? TranslatorId) : IRequest<Guid>;

public sealed record UpdateTranslationCommand(Guid PageId, TranslationStatus Status, Guid? TranslatorId) : IRequest<Unit>;

public sealed record SetPageAudiencesCommand(Guid PageId, IReadOnlyList<Guid> Audiences) : IRequest<Unit>;

public static class PageTranslations
{
    /// <summary>The source page and its translations the viewer can open (published ones, or drafts for who sees drafts).</summary>
    public static async Task<IReadOnlyList<PageTranslationDto>> VisibleAsync(IAppDbContext db, IItemPermissionService engine, Guid userId, Page page, CancellationToken ct)
    {
        var sourceId = page.TranslationOfId ?? page.Id;
        var family = await db.Pages.AsNoTracking().Where(p => (p.Id == sourceId || p.TranslationOfId == sourceId) && p.Id != page.Id && p.DeletedAt == null)
            .Select(p => new { p.Id, p.Language, p.TranslationStatus, Published = p.PublishedVersionId != null, p.TranslatorId }).ToListAsync(ct);
        var translators = family.Where(f => f.TranslatorId.HasValue).Select(f => f.TranslatorId!.Value).Distinct().ToList();
        var names = await db.Users.AsNoTracking().Where(u => translators.Contains(u.Id)).ToDictionaryAsync(u => u.Id, u => u.FullName, ct);
        var result = new List<PageTranslationDto>();
        foreach (var f in family)
            if (await engine.HasAsync(userId, f.Id, AccessRight.ViewItems, ct))
                result.Add(new PageTranslationDto(f.Id, f.Language, f.TranslationStatus, f.Published, f.TranslatorId, f.TranslatorId is { } t ? names.GetValueOrDefault(t) : null));
        return result.OrderBy(r => r.Language).ToList();
    }

    /// <summary>The source page was published again: finished translations need an update, and their translators are told.</summary>
    public static async Task SourceChangedAsync(IAppDbContext db, IUserNotifier notifier, Page source, CancellationToken ct)
    {
        var translations = await db.Pages.Where(p => p.TranslationOfId == source.Id && p.DeletedAt == null).ToListAsync(ct);
        if (translations.Count == 0) return;
        var alias = await db.Sites.AsNoTracking().Where(s => s.Id == source.SiteId).Select(s => s.UrlAlias).FirstAsync(ct);
        foreach (var t in translations)
        {
            if (t.TranslationStatus == TranslationStatus.Done) t.TranslationStatus = TranslationStatus.NeedsUpdate;
            if (t.TranslatorId is { } who)
                await notifier.NotifyUserAsync(who, "page_translation", $"Trang gốc \"{source.Title}\" vừa được cập nhật", $"Bản dịch {t.Language} cần xem lại.",
                    $"/sites/{alias}/pages/{t.Id}", ct);
        }
        await db.SaveChangesAsync(ct);
    }
}

public sealed class PageTranslationHandlers(IAppDbContext db, PageAccess access, IPageStore store, IItemPermissionService engine, IUserNotifier notifier, IAuditLogger audit)
    : IRequestHandler<CreateTranslationCommand, Guid>, IRequestHandler<UpdateTranslationCommand, Unit>, IRequestHandler<SetPageAudiencesCommand, Unit>
{
    private async Task CheckTranslatorAsync(Guid? translator, Page page, CancellationToken ct)
    {
        if (translator is not { } t) return;
        // A translator must be able to edit the translation (the page inherits the site's permissions).
        if (!await engine.HasAsync(t, page.TranslationOfId ?? page.Id, AccessRight.AddAndCustomizePages, ct))
            throw new AppException("Người dịch phải có quyền sửa trang trên site.");
    }

    public async Task<Guid> Handle(CreateTranslationCommand cmd, CancellationToken ct)
    {
        var (source, site) = await access.LoadAsync(cmd.PageId, ct);
        await access.DemandEditAsync(source, ct);
        if (source.TranslationOfId is not null) throw new AppException("Hãy tạo bản dịch từ trang gốc.");
        var languages = SiteJson.Read<SiteLanguages>(site.Languages);
        var language = cmd.Language?.Trim().ToLowerInvariant() ?? "";
        if (!languages.Translations.Contains(language)) throw new AppException("Ngôn ngữ này chưa được bật cho site (cài đặt vùng và ngôn ngữ).");
        if (language == source.Language) throw new AppException("Bản dịch phải khác ngôn ngữ trang gốc.");
        if (await db.Pages.AnyAsync(p => p.TranslationOfId == source.Id && p.Language == language && p.DeletedAt == null, ct))
            throw new ConflictException("Trang đã có bản dịch ngôn ngữ này.");
        await CheckTranslatorAsync(cmd.TranslatorId, source, ct);
        // The translation starts as a copy of the source (a draft, same address in the other language).
        var content = PageContent.Parse(source.Content);
        var page = await store.CreateAsync(site, source.Title, source.Layout, (JsonObject)content.DeepClone(), language, source.IsNews, ct, translationOf: source.Id);
        page.TranslationStatus = TranslationStatus.NotStarted;
        page.TranslatorId = cmd.TranslatorId;
        page.Slug = source.Slug;
        page.Audiences = [.. source.Audiences];
        await db.SaveChangesAsync(ct);
        if (cmd.TranslatorId is { } t && t != access.UserId)
            await notifier.NotifyUserAsync(t, "page_translation", $"Bạn được giao dịch trang \"{source.Title}\" ({language})", null, $"/sites/{site.UrlAlias}/pages/{page.Id}?edit=1", ct);
        await audit.LogAsync(new AuditEntry(AuditAction.Create, ResourceType.Page, page.Id, page.Title, site.SpaceId, new { translationOf = source.Id, language }), ct);
        return page.Id;
    }

    public async Task<Unit> Handle(UpdateTranslationCommand cmd, CancellationToken ct)
    {
        var (page, site) = await access.LoadAsync(cmd.PageId, ct);
        await access.DemandEditAsync(page, ct);
        if (page.TranslationOfId is null) throw new AppException("Trang này không phải bản dịch.");
        await CheckTranslatorAsync(cmd.TranslatorId, page, ct);
        var assigned = cmd.TranslatorId is { } t && t != page.TranslatorId;
        page.TranslationStatus = cmd.Status;
        // No translator in the request keeps the current one.
        page.TranslatorId = cmd.TranslatorId ?? page.TranslatorId;
        await db.SaveChangesAsync(ct);
        if (assigned && cmd.TranslatorId != access.UserId)
            await notifier.NotifyUserAsync(cmd.TranslatorId!.Value, "page_translation", $"Bạn được giao dịch trang \"{page.Title}\" ({page.Language})", null,
                $"/sites/{site.UrlAlias}/pages/{page.Id}?edit=1", ct);
        return Unit.Value;
    }

    public async Task<Unit> Handle(SetPageAudiencesCommand cmd, CancellationToken ct)
    {
        var (page, site) = await access.LoadAsync(cmd.PageId, ct);
        await access.DemandEditAsync(page, ct);
        var ids = cmd.Audiences.Distinct().Take(50).ToList();
        if (await db.Principals.CountAsync(p => ids.Contains(p.Id), ct) != ids.Count) throw new AppException("Có đối tượng mục tiêu không tồn tại.");
        page.Audiences = ids;
        await db.SaveChangesAsync(ct);
        await audit.LogAsync(new AuditEntry(AuditAction.ConfigChange, ResourceType.Page, page.Id, page.Title, site.SpaceId, new { audiences = ids.Count }), ct);
        return Unit.Value;
    }
}
