using BlueDrive.Application.Abstractions;
using BlueDrive.Application.Common;
using FluentValidation;
using MediatR;
using Microsoft.Extensions.DependencyInjection;

namespace BlueDrive.Application;

public static class DependencyInjection
{
    public static IServiceCollection AddApplication(this IServiceCollection services)
    {
        var asm = typeof(DependencyInjection).Assembly;
        services.AddMediatR(cfg =>
        {
            cfg.RegisterServicesFromAssembly(asm);
            cfg.AddOpenBehavior(typeof(ValidationBehavior<,>));
            cfg.AddOpenBehavior(typeof(AuditBehavior<,>));
            cfg.AddOpenBehavior(typeof(AccessModelBehavior<,>));
        });
        services.AddValidatorsFromAssembly(asm, includeInternalTypes: true);
        services.AddScoped<Features.Monitoring.IAlertService, Features.Monitoring.AlertService>();
        services.AddScoped<Security.LegacyResourceAuthorizationService>();
        services.AddScoped<Security.IResourceAuthorizationService, Security.ModelResourceAuthorizationService>();
        services.AddScoped<Features.Access.PermissionProjection>();
        services.AddScoped<Features.Access.ReferencePermissionEvaluator>();
        services.AddScoped<Features.Access.IItemPermissionService, Features.Access.ItemPermissionService>();
        services.AddScoped<Features.Access.AclEditor>();
        services.AddScoped<Features.Access.IVaultGate, Features.Access.VaultGate>();
        services.AddScoped<Features.Access.DevicePolicy>();
        services.AddScoped<Features.Access.AccessFilter>();
        services.AddScoped<Features.Access.LegacyAclSync>();
        services.AddScoped<Features.Sharing.LinkModel>();
        services.AddScoped<Features.Access.SharingPolicy>();
        services.AddScoped<Features.Access.ExpiryReminders>();
        services.AddScoped<Features.Access.GuestService>();
        services.AddScoped<Features.Sharing.LinkInvites>();
        services.AddScoped<Features.Access.ShareEmails>();
        services.AddScoped<Features.Storage.FolderAlertRunner>();
        services.AddScoped<Features.Storage.MassDeleteNoticeRunner>();
        services.AddScoped<Features.Storage.MassEncryptionRunner>();
        services.AddScoped<Features.Storage.SharedEditNoticeRunner>();
        services.AddScoped<Features.Settings.NotificationDigestRunner>();
        services.AddScoped<Features.Libraries.LibraryRuleRunner>();
        services.AddScoped<Features.Storage.MoveItemsHandler>();
        services.AddScoped<Features.Libraries.Libraries>();
        services.AddScoped<Features.Libraries.DocumentSets>();
        services.AddScoped<Features.Access.Labels>();
        services.AddScoped<Features.Access.AutoLabeler>();
        services.AddScoped<Abstractions.IProductEntitlements, Features.Sites.SettingsProductEntitlements>();
        services.AddScoped<Features.Users.OffboardingSteps>();
        services.AddScoped<Features.Identity.BlueIdUsers>();
        services.AddScoped<Features.Identity.BlueIdDirectory>();
        services.AddScoped<Features.Sites.GroupSiteKeeper>();
        services.AddScoped<Features.Identity.BlueIdApps>();
        services.AddScoped<Features.Sites.SiteAccess>();
        services.AddScoped<Features.Sites.SiteProvisioner>();
        services.AddScoped<Features.Sites.SiteTemplateRunner>();
        services.AddScoped<Features.Sites.HubJoinRequests>();
        services.AddScoped<Features.Pages.IPageStore, Features.Pages.PageStore>();
        services.AddScoped<Features.Pages.PageAccess>();
        services.AddScoped<Features.Pages.PageLiveSessions>();
        services.AddScoped<Features.Lists.ListAccess>();
        services.AddScoped<Features.Lists.ListSchema>();
        services.AddScoped<Features.Lists.ListItemStore>();
        services.AddScoped<Features.Lists.Keywords>();
        services.AddScoped<Features.M365.M365Lists>();
        services.AddScoped<Features.M365.M365Pages>();
        services.AddScoped<Features.M365.M365Permissions>();
        services.AddScoped<Features.Lists.ListRuleEngine>();
        services.AddScoped<Features.Lists.ContentTypeSync>();
        services.AddScoped<Abstractions.IResourceAccessChecker, Security.ResourceAccessChecker>();
        services.AddScoped<Features.Storage.QuotaService>();
        services.AddSingleton<Features.Office.OfficeEditingTracker>();
        services.AddScoped<Features.Storage.TrashPurger>();
        services.AddScoped<Features.Workspaces.SpacePurger>();
        services.AddScoped<Features.Retention.RetentionService>();
        services.AddScoped<Features.Sync.SyncPolicyService>();
        services.AddScoped<Features.Sync.SyncAccessContext>();
        services.AddScoped<Features.Storage.IContentTicketService, Features.Storage.ContentTicketService>();
        services.AddSingleton<Features.Sharing.IPublicLinkTickets, Features.Sharing.PublicLinkTickets>();
        ValidatorOptions.Global.LanguageManager.Culture = new System.Globalization.CultureInfo("vi");
        return services;
    }
}

/// <summary>Runs FluentValidation validators and turns failures into a 400 ProblemDetails.</summary>
public sealed class ValidationBehavior<TRequest, TResponse>(IEnumerable<IValidator<TRequest>> validators)
    : IPipelineBehavior<TRequest, TResponse> where TRequest : notnull
{
    public async Task<TResponse> Handle(TRequest request, RequestHandlerDelegate<TResponse> next, CancellationToken ct)
    {
        if (!validators.Any()) return await next(ct);
        var ctx = new ValidationContext<TRequest>(request);
        var results = await Task.WhenAll(validators.Select(v => v.ValidateAsync(ctx, ct)));
        var failures = results.SelectMany(r => r.Errors).Where(f => f is not null).ToList();
        if (failures.Count > 0)
            throw new RequestValidationException(failures
                .GroupBy(f => string.IsNullOrEmpty(f.PropertyName) ? "" : char.ToLowerInvariant(f.PropertyName[0]) + f.PropertyName[1..])
                .ToDictionary(g => g.Key, g => g.Select(f => f.ErrorMessage).Distinct().ToArray()));
        return await next(ct);
    }
}

/// <summary>When a request that changed storage or permissions ends, the new permission model is projected again for what it touched.</summary>
public sealed class AccessModelBehavior<TRequest, TResponse>(IEnumerable<Features.Access.IAccessModelSync> sync)
    : IPipelineBehavior<TRequest, TResponse> where TRequest : notnull
{
    public async Task<TResponse> Handle(TRequest request, RequestHandlerDelegate<TResponse> next, CancellationToken ct)
    {
        var response = await next(ct);
        foreach (var s in sync) await s.FlushTouchedAsync(ct);
        return response;
    }
}

/// <summary>Writes an audit entry after a successful IAuditableRequest so no mutation is missed.</summary>
public sealed class AuditBehavior<TRequest, TResponse>(IAuditLogger audit)
    : IPipelineBehavior<TRequest, TResponse> where TRequest : notnull
{
    public async Task<TResponse> Handle(TRequest request, RequestHandlerDelegate<TResponse> next, CancellationToken ct)
    {
        var response = await next(ct);
        if (request is IAuditableRequest auditable && auditable.ToAuditEntry(response) is { } entry)
            await audit.LogAsync(entry, ct);
        return response;
    }
}
