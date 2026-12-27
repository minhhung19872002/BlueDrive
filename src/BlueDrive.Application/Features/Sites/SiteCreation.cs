using BlueDrive.Application.Abstractions;
using BlueDrive.Application.Common;
using BlueDrive.Application.Features.Access;
using BlueDrive.Application.Features.Workspaces;
using BlueDrive.Application.Security;
using BlueDrive.Application.Settings;
using BlueDrive.Domain.Common;
using BlueDrive.Domain.Entities;
using BlueDrive.Domain.Enums;
using BlueDrive.Domain.Permissions;
using FluentValidation;
using MediatR;
using Microsoft.EntityFrameworkCore;
using LibraryService = BlueDrive.Application.Features.Libraries.Libraries;

namespace BlueDrive.Application.Features.Sites;

// S-101, S-106, S-107: creating sites (self-service by policy, or a request approved by an administrator).

public sealed record CreateSiteCommand(SiteType Type, string Title, string Alias, string? Description, SitePrivacy Privacy, string? TemplateCode,
    string Language = "en", string? TimeZone = null, Guid? ClassificationLabelId = null, IReadOnlyList<Guid>? OwnerIds = null, IReadOnlyList<Guid>? MemberIds = null,
    string? Reason = null) : IRequest<CreateSiteResult>;

/// <summary>Either the site (created) or the request waiting for an administrator.</summary>
public sealed record CreateSiteResult(Guid? SiteId, string? Alias, Guid? RequestId);

public sealed class CreateSiteValidator : AbstractValidator<CreateSiteCommand>
{
    public CreateSiteValidator()
    {
        RuleFor(x => x.Title).NotEmpty().WithMessage("Vui lòng nhập tên site.").MaximumLength(255);
        RuleFor(x => x.Alias).NotEmpty().WithMessage("Vui lòng nhập địa chỉ site.");
        RuleFor(x => x.Description).MaximumLength(2000);
        RuleFor(x => x.Reason).MaximumLength(2000);
        RuleFor(x => x.Language).Must(l => SiteLanguages.Supported.Contains(l)).WithMessage("Ngôn ngữ chưa được hỗ trợ.");
        RuleFor(x => x.OwnerIds).Must(o => o is null || o.Count <= 50).WithMessage("Tối đa 50 chủ sở hữu khi tạo site.");
    }
}

public sealed record CheckSiteAliasQuery(string Alias) : IRequest<SiteAliasCheck>;

public sealed record SiteAliasCheck(string Alias, bool Available, string? Problem);

/// <param name="SitesUrl">The organisation's own BlueSite address; null when sites are part of BlueDrive's.</param>
public sealed record SiteEntitlementsDto(bool Sites, string SiteCreation, bool CanCreateSites, bool CanAdministerSites, string? SitesUrl = null);

public sealed record GetMyEntitlementsQuery : IRequest<SiteEntitlementsDto>;

public sealed record SiteRequestDto(Guid Id, Guid RequesterId, string RequesterName, SiteType Type, string Title, string Alias, string? Description, string? Reason,
    SitePrivacy Privacy, string? TemplateCode, string Language, string TimeZone, SiteRequestStatus Status, DateTime CreatedAt, Guid? DecidedBy, DateTime? DecidedAt,
    string? DecisionNote, Guid? SiteId);

/// <param name="Pending">true: requests waiting for a decision (site administrators); false: the caller's own requests.</param>
public sealed record ListSiteRequestsQuery(bool Pending) : IRequest<IReadOnlyList<SiteRequestDto>>;

public sealed record DecideSiteRequestCommand(Guid Id, bool Approve, string? Note) : IRequest<CreateSiteResult>;

public sealed record CancelSiteRequestCommand(Guid Id) : IRequest<Unit>;

/// <summary>Makes the Space (through the workspace it is projected from), the site row, its libraries and its first template run.</summary>
public sealed class SiteProvisioner(IAppDbContext db, ISettingsService settings, AclEditor acl, SiteTemplateRunner runner, Pages.IPageStore pages, TimeProvider clock)
{
    public sealed record Input(SiteType Type, string Title, string Alias, string? Description, SitePrivacy Privacy, string? TemplateCode, string Language,
        string TimeZone, Guid? ClassificationLabelId, Guid OwnerId, IReadOnlyList<Guid> OwnerIds, IReadOnlyList<Guid> MemberIds, Guid? RequestId,
        bool Personal = false);

    public static Guid PagesLibraryOf(Guid spaceId) => StableGuid.From(spaceId, "site-pages");

    /// <summary>The alias, normalized; throws when it is not acceptable or already taken (current, earlier aliases, deleted sites).</summary>
    public async Task<string> CheckAliasAsync(string alias, Guid? exceptSite, CancellationToken ct)
    {
        alias = SiteAliases.Normalize(alias);
        if (SiteAliases.Problem(alias) is { } problem) throw new AppException(problem);
        if (await TakenAsync(alias, exceptSite, ct)) throw new ConflictException($"Địa chỉ \"{alias}\" đã được dùng.");
        return alias;
    }

    public async Task<bool> TakenAsync(string alias, Guid? exceptSite, CancellationToken ct) =>
        await db.Sites.AnyAsync(s => s.Id != exceptSite && (s.UrlAlias == alias || s.PreviousAliases.Contains(alias)), ct);

    /// <summary>A free, acceptable alias made from <paramref name="suggested"/>: itself, or with a number after it.</summary>
    public async Task<string> FreeAliasAsync(string suggested, CancellationToken ct)
    {
        var start = SiteAliases.Problem(suggested) is null ? suggested : "site";
        var alias = start;
        for (var i = 2; await TakenAsync(alias, null, ct); i++) alias = $"{start}-{i}";
        return alias;
    }

    public async Task<Site> CreateAsync(Input input, CancellationToken ct)
    {
        var alias = await CheckAliasAsync(input.Alias, null, ct);
        var regional = new SiteRegional { TimeZone = input.TimeZone, Locale = input.Language == "vi" ? "vi-VN" : "en-US" };
        regional.Validate();
        var languages = new SiteLanguages { Default = input.Language };
        languages.Validate();
        SiteTemplate? template = null;
        if (input.TemplateCode is { } code)
        {
            template = await db.SiteTemplates.AsNoTracking().FirstOrDefaultAsync(t => t.Code == code && t.DeletedAt == null, ct)
                       ?? throw new AppException($"Không tìm thấy mẫu site \"{code}\".");
            if (template.Type is { } type && type != input.Type) throw new AppException("Mẫu site không dùng được cho loại site này.");
        }
        if (input.ClassificationLabelId is { } label && !await db.SensitivityLabels.AnyAsync(l => l.Id == label, ct)) throw new AppException("Nhãn phân loại không tồn tại.");

        var now = clock.GetUtcNow().UtcDateTime;
        var quotaGb = await settings.GetAsync(SettingKeys.SitesDefaultQuotaGb, 50.0, ct);
        var own = db.Database.CurrentTransaction is null ? await db.Database.BeginTransactionAsync(ct) : null;
        try
        {
            var ws = new Workspace
            {
                OwnerId = input.OwnerId, Type = WorkspaceType.Group, Name = input.Title.Trim(), Description = input.Description?.Trim(),
                QuotaBytes = (long)(quotaGb * WorkspaceProvisioning.Gb), DefaultLabelId = input.ClassificationLabelId,
            };
            ws.Members.Add(new WorkspaceMember { WorkspaceId = ws.Id, UserId = input.OwnerId, MemberRole = WorkspaceMemberRole.Owner, AddedAt = now });
            var people = await db.Users.Where(u => (input.OwnerIds.Contains(u.Id) || input.MemberIds.Contains(u.Id)) && u.IsActive && u.Id != input.OwnerId)
                .Select(u => u.Id).ToListAsync(ct);
            foreach (var id in people)
                ws.Members.Add(new WorkspaceMember
                {
                    WorkspaceId = ws.Id, UserId = id, AddedAt = now,
                    MemberRole = input.OwnerIds.Contains(id) ? WorkspaceMemberRole.Manager : WorkspaceMemberRole.Editor,
                });
            var site = new Site
            {
                SpaceId = ws.Id, Type = input.Type, UrlAlias = alias, Privacy = input.Privacy, ThemeId = BuiltInThemes.Default,
                Header = SiteJson.Write(new SiteHeader { Layout = input.Type == SiteType.Communication ? "standard" : "compact" }),
                Footer = SiteJson.Write(new SiteFooter { Enabled = input.Type == SiteType.Communication }),
                Languages = SiteJson.Write(languages), Regional = SiteJson.Write(regional), ClassificationLabelId = input.ClassificationLabelId,
                CreatedFromRequestId = input.RequestId, PagesLibraryId = PagesLibraryOf(ws.Id), CreatedBy = input.OwnerId,
                PersonalOwnerId = input.Personal ? input.OwnerId : null,
            };
            db.Workspaces.Add(ws);
            db.Sites.Add(site);
            try { await db.SaveChangesAsync(ct); }
            catch (DbUpdateException ex) when (ex.InnerException?.Message.Contains("ix_sites_tenant_id_url_alias", StringComparison.OrdinalIgnoreCase) == true
                                               || ex.InnerException?.Message.Contains("UNIQUE", StringComparison.Ordinal) == true)
            {
                // Two people asked for the same address at the same time: one wins (spec 9: concurrent alias).
                throw new ConflictException($"Địa chỉ \"{alias}\" đã được dùng.");
            }

            // "Trang của site": a library node of the tree (pages inherit from it) with its own versioning / approval settings.
            var pagesName = input.Language == "vi" ? "Trang của site" : "Site Pages";
            await acl.AddNodeAsync(ws.Id, site.PagesLibraryId, SecurableKind.Library, pagesName, ct);
            db.LibrarySettings.Add(new LibrarySettings
            {
                Id = site.PagesLibraryId, WorkspaceId = ws.Id, Name = pagesName, Versioning = VersioningMode.MajorMinor, MajorLimit = 500, MinorLimit = 511, CreatedAt = now,
            });
            // "Tài sản site": a document library of the Space for the pages' images and videos.
            var assets = await LibraryService.CreateFolderLibraryAsync(db, ws.Id, input.Language == "vi" ? "Tài sản site" : "Site Assets", clock, ct);
            site.AssetsLibraryId = assets.Id;
            await db.SaveChangesAsync(ct);
            if (input.Privacy == SitePrivacy.Public) await SitePrivacyRules.ApplyAsync(db, acl, site, input.OwnerId, ct);
            if (!input.Personal)
            {
                // The home page (layout Home), published at once and set as the site's home.
                var home = await pages.CreateAsync(site, input.Language == "vi" ? "Trang chủ" : "Home", PageLayout.Home,
                    SiteHomeContent.For(site, input.Title, input.Description, input.Language), input.Language, false, ct);
                home.CreatedBy = input.OwnerId;
                await pages.PublishNowAsync(home, input.OwnerId, null, ct);
                site.HomePageId = home.Id;
                await db.SaveChangesAsync(ct);
            }
            if (template is not null) await runner.ApplyAsync(site, template, ct, fresh: true);
            if (own is not null) await own.CommitAsync(ct);
            return site;
        }
        finally
        {
            if (own is not null) await own.DisposeAsync();
        }
    }
}

/// <summary>The first home page of a new site: a welcome, then documents (team sites) or a banner and recent documents (communication sites).</summary>
public static class SiteHomeContent
{
    public static System.Text.Json.Nodes.JsonObject For(Site site, string title, string? description, string language)
    {
        var vi = language == "vi";
        var welcome = System.Net.WebUtility.HtmlEncode(description ?? (vi ? $"Chào mừng bạn đến với {title}." : $"Welcome to {title}."));
        var text = Pages.PageContent.WebPart("text", new System.Text.Json.Nodes.JsonObject { ["html"] = $"<p>{welcome}</p>" });
        var docs = Pages.PageContent.WebPart("documentLibrary", new System.Text.Json.Nodes.JsonObject
        {
            ["libraryId"] = Access.PermissionProjection.LibraryOf(site.SpaceId).ToString(), ["title"] = vi ? "Tài liệu" : "Documents", ["itemCount"] = 10,
        });
        var recent = Pages.PageContent.WebPart("recentDocuments", new System.Text.Json.Nodes.JsonObject { ["count"] = 6, ["title"] = vi ? "Tài liệu gần đây" : "Recent documents" });
        if (site.Type == SiteType.Communication)
        {
            var banner = Pages.PageContent.WebPart("banner", new System.Text.Json.Nodes.JsonObject { ["title"] = title, ["background"] = "strong", ["alignment"] = "left" });
            return Pages.PageContent.New(null, [Pages.PageContent.Section("fullWidth", [[banner]]), Pages.PageContent.Section("oneThirdRight", [[text], [recent]])]);
        }
        return Pages.PageContent.New(null, [Pages.PageContent.Section("one", [[text]]), Pages.PageContent.Section("oneThirdRight", [[docs], [recent]])]);
    }
}

/// <summary>
/// Public site (S-101): everyone in the organisation (not guests) reads it — a "Chỉ xem" grant to "Mọi người trong đơn vị" on the Space root,
/// given or taken away when the privacy changes.
/// </summary>
public static class SitePrivacyRules
{
    public static async Task ApplyAsync(IAppDbContext db, AclEditor acl, Site site, Guid? by, CancellationToken ct)
    {
        var entries = await db.AclEntries.Where(e => e.ScopeId == site.SpaceId && e.PrincipalId == StableGuid.Everyone && e.Source == AclSource.Direct).ToListAsync(ct);
        if (site.Privacy == SitePrivacy.Public && entries.Count == 0)
            await acl.GrantAsync(site.SpaceId, PrincipalKind.Everyone, StableGuid.Everyone, SystemLevels.Viewer, null, by, ct);
        else if (site.Privacy == SitePrivacy.Private)
            foreach (var e in entries) await acl.RevokeAsync(e.Id, ct);
    }
}

public sealed class SiteCreationHandlers(IAppDbContext db, ICurrentUser me, IPermissionService rbac, IProductEntitlements entitlements, ISettingsService settings,
    SiteProvisioner provisioner, IAuditLogger audit, IUserNotifier notifier, TimeProvider clock, ISiteAddresses addresses)
    : IRequestHandler<CreateSiteCommand, CreateSiteResult>, IRequestHandler<CheckSiteAliasQuery, SiteAliasCheck>, IRequestHandler<GetMyEntitlementsQuery, SiteEntitlementsDto>,
      IRequestHandler<ListSiteRequestsQuery, IReadOnlyList<SiteRequestDto>>, IRequestHandler<DecideSiteRequestCommand, CreateSiteResult>,
      IRequestHandler<CancelSiteRequestCommand, Unit>
{
    private async Task<string> PolicyAsync(CancellationToken ct) => await settings.GetAsync(SettingKeys.SitesCreation, "everyone", ct);

    public async Task<SiteEntitlementsDto> Handle(GetMyEntitlementsQuery q, CancellationToken ct)
    {
        var uid = me.RequireUserId();
        var sites = await entitlements.HasAsync(Products.Sites, uid, ct);
        var policy = await PolicyAsync(ct);
        var admin = sites && await rbac.HasAsync(uid, Perm.SiteAdmin, ct);
        var create = sites && (admin || (policy != "admins" && await rbac.HasAsync(uid, Perm.SiteCreate, ct)));
        return new SiteEntitlementsDto(sites, policy, create, admin, sites ? await addresses.UrlAsync(db.TenantId, ct) : null);
    }

    public async Task<SiteAliasCheck> Handle(CheckSiteAliasQuery q, CancellationToken ct)
    {
        var alias = SiteAliases.Normalize(q.Alias);
        if (SiteAliases.Problem(alias) is { } problem) return new SiteAliasCheck(alias, false, problem);
        return await provisioner.TakenAsync(alias, null, ct) ? new SiteAliasCheck(alias, false, "Địa chỉ này đã được dùng.") : new SiteAliasCheck(alias, true, null);
    }

    public async Task<CreateSiteResult> Handle(CreateSiteCommand cmd, CancellationToken ct)
    {
        var uid = me.RequireUserId();
        var policy = await PolicyAsync(ct);
        var admin = await rbac.HasAsync(uid, Perm.SiteAdmin, ct);
        if (!admin && (policy == "admins" || !await rbac.HasAsync(uid, Perm.SiteCreate, ct))) throw new ForbiddenException("Bạn không có quyền tạo site.");
        var timeZone = cmd.TimeZone ?? await settings.GetAsync(SettingKeys.SitesDefaultTimeZone, "UTC", ct);
        if (policy == "approval" && !admin)
        {
            var alias = await provisioner.CheckAliasAsync(cmd.Alias, null, ct);
            if (await db.SiteRequests.AnyAsync(r => r.UrlAlias == alias && r.Status == SiteRequestStatus.Pending, ct))
                throw new ConflictException($"Địa chỉ \"{alias}\" đang có một yêu cầu chờ duyệt.");
            if (!TimeZoneInfo.TryFindSystemTimeZoneById(timeZone, out _)) throw new AppException("Múi giờ không hợp lệ.");
            var request = new SiteRequest
            {
                RequesterId = uid, Type = cmd.Type, Title = cmd.Title.Trim(), UrlAlias = alias, Description = cmd.Description?.Trim(), Reason = cmd.Reason?.Trim(),
                Privacy = cmd.Privacy, TemplateCode = cmd.TemplateCode, Language = cmd.Language, TimeZone = timeZone, ClassificationLabelId = cmd.ClassificationLabelId,
                OwnerIds = (cmd.OwnerIds ?? []).Distinct().ToList(), Status = SiteRequestStatus.Pending,
            };
            db.SiteRequests.Add(request);
            await db.SaveChangesAsync(ct);
            await audit.LogAsync(new AuditEntry(AuditAction.Create, ResourceType.Site, request.Id, request.Title, null, new { request = true, alias }), ct);
            await notifier.NotifyPermissionAsync(Perm.SiteAdmin, "site_request", $"Yêu cầu tạo site: {request.Title}", request.Reason, "/sites/admin/requests", ct);
            return new CreateSiteResult(null, null, request.Id);
        }
        var site = await provisioner.CreateAsync(new SiteProvisioner.Input(cmd.Type, cmd.Title, cmd.Alias, cmd.Description, cmd.Privacy, cmd.TemplateCode, cmd.Language,
            timeZone, cmd.ClassificationLabelId, uid, cmd.OwnerIds ?? [], cmd.MemberIds ?? [], null), ct);
        await audit.LogAsync(new AuditEntry(AuditAction.Create, ResourceType.Site, site.Id, cmd.Title, site.SpaceId, new { site.Type, site.UrlAlias, cmd.TemplateCode }), ct);
        return new CreateSiteResult(site.Id, site.UrlAlias, null);
    }

    public async Task<IReadOnlyList<SiteRequestDto>> Handle(ListSiteRequestsQuery q, CancellationToken ct)
    {
        var uid = me.RequireUserId();
        var rows = db.SiteRequests.AsNoTracking();
        if (q.Pending)
        {
            if (!await rbac.HasAsync(uid, Perm.SiteAdmin, ct)) throw new ForbiddenException("Chỉ quản trị viên site duyệt yêu cầu.");
            rows = rows.Where(r => r.Status == SiteRequestStatus.Pending);
        }
        else rows = rows.Where(r => r.RequesterId == uid);
        return await rows.OrderByDescending(r => r.CreatedAt).Take(500)
            .Join(db.Users, r => r.RequesterId, u => u.Id, (r, u) => new SiteRequestDto(r.Id, r.RequesterId, u.FullName, r.Type, r.Title, r.UrlAlias, r.Description, r.Reason,
                r.Privacy, r.TemplateCode, r.Language, r.TimeZone, r.Status, r.CreatedAt, r.DecidedBy, r.DecidedAt, r.DecisionNote, r.SiteId)).ToListAsync(ct);
    }

    public async Task<CreateSiteResult> Handle(DecideSiteRequestCommand cmd, CancellationToken ct)
    {
        var uid = me.RequireUserId();
        if (!await rbac.HasAsync(uid, Perm.SiteAdmin, ct)) throw new ForbiddenException("Chỉ quản trị viên site duyệt yêu cầu.");
        // One decision per request, even when two administrators click at the same time (conditional update).
        var now = clock.GetUtcNow().UtcDateTime;
        var status = cmd.Approve ? SiteRequestStatus.Approved : SiteRequestStatus.Rejected;
        var taken = await db.SiteRequests.Where(r => r.Id == cmd.Id && r.Status == SiteRequestStatus.Pending)
            .ExecuteUpdateAsync(u => u.SetProperty(r => r.Status, status).SetProperty(r => r.DecidedBy, uid).SetProperty(r => r.DecidedAt, now)
                .SetProperty(r => r.DecisionNote, cmd.Note), ct);
        if (taken == 0) throw new ConflictException("Yêu cầu không còn chờ duyệt.");
        var request = await db.SiteRequests.FirstAsync(r => r.Id == cmd.Id, ct);
        if (!cmd.Approve)
        {
            await audit.LogAsync(new AuditEntry(AuditAction.Reject, ResourceType.Site, request.Id, request.Title, null, new { cmd.Note }), ct);
            await notifier.NotifyUserAsync(request.RequesterId, "site_request", $"Yêu cầu tạo site \"{request.Title}\" bị từ chối", cmd.Note, "/sites/requests", ct);
            return new CreateSiteResult(null, null, request.Id);
        }
        Site site;
        try
        {
            site = await provisioner.CreateAsync(new SiteProvisioner.Input(request.Type, request.Title, request.UrlAlias, request.Description, request.Privacy,
                request.TemplateCode, request.Language, request.TimeZone, request.ClassificationLabelId, request.RequesterId, request.OwnerIds, [], request.Id), ct);
        }
        catch (AppException)
        {
            // The address was taken meanwhile (or the template removed): the request waits again.
            await db.SiteRequests.Where(r => r.Id == cmd.Id).ExecuteUpdateAsync(u => u.SetProperty(r => r.Status, SiteRequestStatus.Pending)
                .SetProperty(r => r.DecidedBy, (Guid?)null).SetProperty(r => r.DecidedAt, (DateTime?)null), ct);
            throw;
        }
        await db.SiteRequests.Where(r => r.Id == cmd.Id).ExecuteUpdateAsync(u => u.SetProperty(r => r.SiteId, site.Id), ct);
        await audit.LogAsync(new AuditEntry(AuditAction.Approve, ResourceType.Site, site.Id, request.Title, site.SpaceId, new { requestId = request.Id, site.UrlAlias }), ct);
        await notifier.NotifyUserAsync(request.RequesterId, "site_request", $"Site \"{request.Title}\" đã được tạo", cmd.Note, $"/sites/{site.UrlAlias}", ct);
        return new CreateSiteResult(site.Id, site.UrlAlias, request.Id);
    }

    public async Task<Unit> Handle(CancelSiteRequestCommand cmd, CancellationToken ct)
    {
        var uid = me.RequireUserId();
        var n = await db.SiteRequests.Where(r => r.Id == cmd.Id && r.RequesterId == uid && r.Status == SiteRequestStatus.Pending)
            .ExecuteUpdateAsync(u => u.SetProperty(r => r.Status, SiteRequestStatus.Cancelled), ct);
        if (n == 0) throw new NotFoundException("Không tìm thấy yêu cầu đang chờ.");
        return Unit.Value;
    }
}
