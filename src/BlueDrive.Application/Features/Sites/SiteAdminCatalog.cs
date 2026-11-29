using System.Text.Json;
using BlueDrive.Application.Abstractions;
using BlueDrive.Application.Common;
using BlueDrive.Domain.Common;
using BlueDrive.Domain.Entities;
using BlueDrive.Domain.Enums;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace BlueDrive.Application.Features.Sites;

// S-102 themes and S-108 site templates: built-in ones and the organisation's own (site administrators).

public sealed record ListThemesQuery(bool IncludeHidden = false) : IRequest<IReadOnlyList<ThemeDto>>;

public sealed record SaveThemeCommand(Guid? Id, string Name, ThemePalette Palette, bool IsDark, bool Hidden) : IRequest<Guid>;

public sealed record DeleteThemeCommand(Guid Id) : IRequest<Unit>;

public sealed record SiteTemplateDto(Guid Id, string Code, string Name, string Description, SiteType? Type, bool IsBuiltIn, int Version, JsonElement Actions);

public sealed record ListSiteTemplatesQuery(SiteType? Type = null) : IRequest<IReadOnlyList<SiteTemplateDto>>;

public sealed record SaveSiteTemplateCommand(Guid? Id, string Code, string Name, string? Description, SiteType? Type, JsonElement Actions) : IRequest<Guid>;

public sealed record DeleteSiteTemplateCommand(Guid Id) : IRequest<Unit>;

public sealed class SiteThemeHandlers(IAppDbContext db, SiteAccess access, IAuditLogger audit, TimeProvider clock)
    : IRequestHandler<ListThemesQuery, IReadOnlyList<ThemeDto>>, IRequestHandler<SaveThemeCommand, Guid>, IRequestHandler<DeleteThemeCommand, Unit>,
      IRequestHandler<ListSiteTemplatesQuery, IReadOnlyList<SiteTemplateDto>>, IRequestHandler<SaveSiteTemplateCommand, Guid>, IRequestHandler<DeleteSiteTemplateCommand, Unit>
{
    public static ThemeDto ToDto(SiteTheme t) => new(t.Id, t.Name, JsonDocument.Parse(t.Palette).RootElement.Clone(), t.IsDark, t.Hidden, t.TenantId is null);

    public async Task<IReadOnlyList<ThemeDto>> Handle(ListThemesQuery q, CancellationToken ct)
    {
        var all = q.IncludeHidden && await access.IsSiteAdminAsync(ct);
        var rows = await db.SiteThemes.AsNoTracking().Where(t => t.DeletedAt == null && (all || !t.Hidden)).ToListAsync(ct);
        return rows.OrderBy(t => t.TenantId is not null).ThenBy(t => t.Name).Select(ToDto).ToList();
    }

    public async Task<Guid> Handle(SaveThemeCommand cmd, CancellationToken ct)
    {
        await access.DemandAdminAsync(ct);
        var name = cmd.Name.Trim();
        if (name.Length is 0 or > 100) throw new AppException("Tên chủ đề từ 1 đến 100 ký tự.");
        var row = cmd.Id is { } id ? await db.SiteThemes.FirstOrDefaultAsync(t => t.Id == id && t.DeletedAt == null, ct) ?? throw new NotFoundException("Không tìm thấy chủ đề.") : null;
        if (row is { TenantId: null })
        {
            // Built-in themes are only shown or hidden ("company-approved themes").
            if (row.Id == BuiltInThemes.Default && cmd.Hidden) throw new AppException("Không ẩn được chủ đề mặc định.");
            row.Hidden = cmd.Hidden;
            await db.SaveChangesAsync(ct);
            return row.Id;
        }
        cmd.Palette.Validate();
        if (await db.SiteThemes.AnyAsync(t => t.Id != cmd.Id && t.Name == name && t.DeletedAt == null, ct)) throw new ConflictException($"Đã có chủ đề \"{name}\".");
        if (row is null) db.SiteThemes.Add(row = new SiteTheme { TenantId = StableGuid.Tenant });
        row.Name = name;
        row.Palette = JsonSerializer.Serialize(cmd.Palette, SiteJson.Options);
        row.IsDark = cmd.IsDark;
        row.Hidden = cmd.Hidden;
        await db.SaveChangesAsync(ct);
        await audit.LogAsync(new AuditEntry(AuditAction.ConfigChange, ResourceName: "Chủ đề site: " + name, Detail: new { theme = row.Id, cmd.Palette, cmd.Hidden }), ct);
        return row.Id;
    }

    public async Task<Unit> Handle(DeleteThemeCommand cmd, CancellationToken ct)
    {
        await access.DemandAdminAsync(ct);
        var row = await db.SiteThemes.FirstOrDefaultAsync(t => t.Id == cmd.Id && t.DeletedAt == null, ct) ?? throw new NotFoundException("Không tìm thấy chủ đề.");
        if (row.TenantId is null) throw new AppException("Chủ đề có sẵn không xoá được (có thể ẩn).");
        row.DeletedAt = clock.GetUtcNow().UtcDateTime;
        // Sites using it go back to the default theme.
        await db.Sites.Where(s => s.ThemeId == row.Id).ExecuteUpdateAsync(u => u.SetProperty(s => s.ThemeId, BuiltInThemes.Default), ct);
        await db.SaveChangesAsync(ct);
        await audit.LogAsync(new AuditEntry(AuditAction.Delete, ResourceName: "Chủ đề site: " + row.Name), ct);
        return Unit.Value;
    }

    public static SiteTemplateDto ToDto(SiteTemplate t) =>
        new(t.Id, t.Code, t.Name, t.Description, t.Type, t.IsBuiltIn, t.Version, JsonDocument.Parse(t.Actions).RootElement.Clone());

    public async Task<IReadOnlyList<SiteTemplateDto>> Handle(ListSiteTemplatesQuery q, CancellationToken ct)
    {
        var rows = await db.SiteTemplates.AsNoTracking().Where(t => t.DeletedAt == null && (q.Type == null || t.Type == null || t.Type == q.Type)).ToListAsync(ct);
        return rows.OrderByDescending(t => t.IsBuiltIn).ThenBy(t => t.Code.StartsWith("blank") ? 0 : 1).ThenBy(t => t.Name).Select(ToDto).ToList();
    }

    public async Task<Guid> Handle(SaveSiteTemplateCommand cmd, CancellationToken ct)
    {
        await access.DemandAdminAsync(ct);
        var code = cmd.Code.Trim().ToLowerInvariant();
        if (!System.Text.RegularExpressions.Regex.IsMatch(code, "^[a-z0-9][a-z0-9-]{1,62}$")) throw new AppException("Mã mẫu gồm 2–63 chữ thường, chữ số, dấu gạch ngang.");
        if (cmd.Name.Trim().Length is 0 or > 255) throw new AppException("Tên mẫu từ 1 đến 255 ký tự.");
        var actions = SiteTemplateRunner.ParseActions(cmd.Actions.GetRawText());
        var row = cmd.Id is { } id ? await db.SiteTemplates.FirstOrDefaultAsync(t => t.Id == id && t.DeletedAt == null, ct) ?? throw new NotFoundException("Không tìm thấy mẫu site.") : null;
        if (row is { IsBuiltIn: true }) throw new AppException("Mẫu có sẵn không sửa được; hãy tạo mẫu mới.");
        if (await db.SiteTemplates.AnyAsync(t => t.Id != cmd.Id && t.Code == code && t.DeletedAt == null, ct)) throw new ConflictException($"Đã có mẫu mã \"{code}\".");
        if (row is null) db.SiteTemplates.Add(row = new SiteTemplate { TenantId = StableGuid.Tenant, Version = 0 });
        row.Code = code;
        row.Name = cmd.Name.Trim();
        row.Description = cmd.Description?.Trim() ?? "";
        row.Type = cmd.Type;
        row.Actions = actions.ToJsonString();
        row.Version++;
        await db.SaveChangesAsync(ct);
        await audit.LogAsync(new AuditEntry(AuditAction.ConfigChange, ResourceName: "Mẫu site: " + row.Name, Detail: new { template = code, row.Version }), ct);
        return row.Id;
    }

    public async Task<Unit> Handle(DeleteSiteTemplateCommand cmd, CancellationToken ct)
    {
        await access.DemandAdminAsync(ct);
        var row = await db.SiteTemplates.FirstOrDefaultAsync(t => t.Id == cmd.Id && t.DeletedAt == null, ct) ?? throw new NotFoundException("Không tìm thấy mẫu site.");
        if (row.IsBuiltIn) throw new AppException("Mẫu có sẵn không xoá được.");
        row.DeletedAt = clock.GetUtcNow().UtcDateTime;
        await db.SaveChangesAsync(ct);
        await audit.LogAsync(new AuditEntry(AuditAction.Delete, ResourceName: "Mẫu site: " + row.Name), ct);
        return Unit.Value;
    }
}
