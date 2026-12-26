using BlueDrive.Application.Abstractions;
using BlueDrive.Application.Reporting;
using BlueDrive.Application.Security;
using BlueDrive.Infrastructure.Auditing;
using BlueDrive.Infrastructure.Email;
using BlueDrive.Infrastructure.Persistence;
using BlueDrive.Infrastructure.Persistence.Seed;
using BlueDrive.Infrastructure.Reporting;
using BlueDrive.Infrastructure.Security;
using BlueDrive.Infrastructure.Settings;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Npgsql;

namespace BlueDrive.Infrastructure;

public static class DependencyInjection
{
    public static IServiceCollection AddInfrastructure(this IServiceCollection services, IConfiguration config)
    {
        var cs = config.GetConnectionString("Default")
                 ?? throw new InvalidOperationException("Thiếu cấu hình ConnectionStrings:Default.");

        services.AddSingleton(TimeProvider.System);
        services.AddSingleton(_ => new NpgsqlDataSourceBuilder(cs).Build());
        services.AddSingleton(_ => new EfDataSource(new NpgsqlDataSourceBuilder(EfDataSource.Tune(cs)).Build()));
        // The one place that knows where a tenant is kept (docs/chuyen-sang-blueid.md 3.8).
        services.AddSingleton<ITenantStore, MultiTenancy.TenantStore>();
        services.AddSingleton<ISiteAddresses, MultiTenancy.SiteAddresses>();
        // The platform's operators are the administrators of the configured BlueID tenant (step B8e).
        services.AddSingleton(new PlatformTenant(Tenancy.FromBlueId(config["BlueId:TenantId"]) ?? Tenancy.DefaultTenantId));
        services.AddScoped<MultiTenancy.TenantProvisioner>();
        services.AddScoped<MultiTenancy.TenantPurger>();
        services.AddScoped<AuditableInterceptor>();
        services.AddScoped<ChangeJournalInterceptor>();
        services.AddScoped<AccessModelInterceptor>();
        services.AddScoped<Application.Features.Access.IAccessModelSync>(sp => sp.GetRequiredService<AccessModelInterceptor>());
        services.AddDbContext<AppDbContext>((sp, o) => o
            .UseNpgsql(sp.GetRequiredService<EfDataSource>().Value, npg => npg.MigrationsHistoryTable("__ef_migrations_history"))
            .UseSnakeCaseNamingConvention()
            .AddInterceptors(sp.GetRequiredService<AuditableInterceptor>(), sp.GetRequiredService<ChangeJournalInterceptor>(), sp.GetRequiredService<AccessModelInterceptor>()));
        services.AddScoped<IAppDbContext>(sp => sp.GetRequiredService<AppDbContext>());
        services.AddMemoryCache();

        services.Configure<JwtOptions>(config.GetSection("Jwt"));
        services.Configure<SmtpOptions>(config.GetSection("Smtp"));
        services.AddDataProtection().SetApplicationName("BlueDrive").PersistKeysToDbContext<AppDbContext>();
        // Key XML is encrypted with the storage master key when one is configured.
        if (Storage.FileContentService.LoadMasterKey(config.GetSection("Storage").Get<Storage.StorageOptions>() ?? new()) is { } masterKey)
            services.Configure<Microsoft.AspNetCore.DataProtection.KeyManagement.KeyManagementOptions>(o => o.XmlEncryptor = new Operations.MasterKeyXmlEncryptor(masterKey));

        services.AddScoped<IAuditLogger, AuditLogger>();
        services.AddScoped<ISettingsService, SettingsService>();
        services.AddScoped<ITokenService, TokenService>();
        services.AddScoped<IPermissionService, PermissionService>();
        services.AddSingleton<ISensitiveDataProtector, SensitiveDataProtector>();
        services.AddScoped<IEmailSender, SmtpEmailSender>();
        services.AddScoped<ITableExporter, TableExporter>();
        services.AddSingleton<IExcelReader, ExcelReader>();
        services.AddSingleton<IContentSanitizer, Content.ContentSanitizer>();
        services.AddSingleton<Application.Features.Pages.ILinkPreviewService, Content.LinkPreviewService>();
        services.AddScoped<Application.Features.Pages.IWebImageSource, Content.WikimediaImages>();
        services.AddHttpClient(Content.WikimediaImages.ClientName, c =>
        {
            c.Timeout = TimeSpan.FromSeconds(20);
            c.DefaultRequestHeaders.UserAgent.ParseAdd("BlueSite-ImageSearch/1.0");
        }).ConfigurePrimaryHttpMessageHandler(Content.WebhookTransport.GuardedHandler);
        services.AddScoped<Search.DocumentSearchIndex>();
        services.AddScoped<Application.Features.Analytics.ISiteAnalyticsStore, Analytics.SiteAnalyticsStore>();
        services.AddScoped<Application.Features.Analytics.AnalyticsRecompute>();
        services.AddScoped<Application.Features.Sites.SiteLifecycle>();
        services.AddScoped<Application.Features.Extensibility.WebPartTokens>();
        services.AddScoped<Application.Features.Extensibility.IAppTokenValidator, Application.Features.Extensibility.AppTokenValidator>();
        services.AddScoped<Application.Features.Extensibility.ListWebhookDispatcher>();
        services.AddScoped<Application.Features.Extensibility.ListWebhookDelivery>();
        services.AddScoped<Application.Features.Extensibility.IWebhookQueue, Jobs.HangfireWebhookQueue>();
        services.AddScoped<Application.Features.Extensibility.IWebhookTransport, Content.WebhookTransport>();
        // Webhook receivers are outside: internal addresses are refused at connect time (DNS checked then), no redirects.
        services.AddHttpClient(Content.WebhookTransport.ClientName).ConfigurePrimaryHttpMessageHandler(Content.WebhookTransport.GuardedHandler);
        services.AddScoped<Application.Features.Search.ISearchIndexer>(sp => sp.GetRequiredService<Search.DocumentSearchIndex>());
        services.AddScoped<Application.Features.Search.IDocumentSearch>(sp => sp.GetRequiredService<Search.DocumentSearchIndex>());
        services.AddScoped<IUserNotifier, Realtime.DbNotificationPublisher>();
        services.Configure<Storage.StorageOptions>(config.GetSection("Storage"));
        if (string.Equals(config["Storage:Provider"], "s3", StringComparison.OrdinalIgnoreCase))
            services.AddSingleton<IFileStorage, Storage.S3FileStorage>();
        else
            services.AddSingleton<IFileStorage, Storage.LocalFileStorage>();
        // Scoped (step B7d): a blob is stored under the prefix and with the key of the request's tenant.
        services.AddSingleton<Storage.TenantKeyring>();
        services.AddSingleton<Storage.DedupStore>();
        services.AddScoped<IFileContentService, Storage.FileContentService>();
        services.AddSingleton<IFileTypeInspector, Storage.FileTypeInspector>();
        services.AddScoped<IBackgroundJobs, Jobs.HangfireBackgroundJobs>();
        services.AddScoped<IUserEmailQueue, Jobs.HangfireUserEmailQueue>();
        services.AddScoped<Jobs.UserEmailJob>();
        services.Configure<Push.PushOptions>(config.GetSection(Push.PushOptions.Section));
        services.AddHttpClient(Push.PushSender.ClientName, c => c.Timeout = TimeSpan.FromSeconds(30));
        services.AddSingleton<Application.Features.Settings.IPushAvailability, Push.PushAvailability>();
        services.AddSingleton<Push.PushSender>();
        services.AddScoped<Application.Features.Settings.IPushQueue, Jobs.HangfirePushQueue>();
        services.AddScoped<Jobs.PushJob>();
        services.AddScoped<Jobs.OutsideEmailJob>();
        services.AddScoped<Media.IFileProcessor, Media.FileProcessor>();
        services.AddScoped<Jobs.FileProcessingJob>();
        services.AddScoped<Jobs.FileDerivativesJob>();
        services.AddScoped<Jobs.TrashRetentionJob>();
        services.AddScoped<Jobs.ChunkCollectJob>();
        services.AddScoped<Jobs.DedupConvertJob>();
        services.AddScoped<Jobs.IRecurringJobRegistration, Jobs.StorageRecurringJobs>();
        services.Configure<Office.OnlyOfficeOptions>(config.GetSection("OnlyOffice"));
        services.Configure<Media.ClamAvOptions>(config.GetSection("ClamAv"));
        services.AddHttpClient("onlyoffice", c => c.Timeout = TimeSpan.FromMinutes(5));
        // Microsoft 365 migration: Graph without automatic redirects (the download URL is read from the 302, then fetched without the token).
        services.Configure<M365.M365Options>(config.GetSection(M365.M365Options.Section));
        services.AddHttpClient(M365.GraphClient.ClientName, c => c.Timeout = TimeSpan.FromMinutes(10))
            .ConfigurePrimaryHttpMessageHandler(() => new HttpClientHandler { AllowAutoRedirect = false });
        services.AddSingleton<Application.Features.M365.IM365Graph, M365.GraphClient>();
        services.Configure<CloudImport.CloudMigrationOptions>(config.GetSection(CloudImport.CloudMigrationOptions.Section));
        services.AddHttpClient(CloudImport.CloudStorage.ClientName, c => c.Timeout = TimeSpan.FromMinutes(10));
        services.AddSingleton<Application.Features.CloudImport.ICloudStorage, CloudImport.CloudStorage>();
        services.AddSingleton<IOfficeEditorProvider, Office.OnlyOfficeProvider>();
        services.AddSingleton<Application.Features.Office.IFileStorageTemp, Storage.FileStorageTemp>();
        services.AddScoped<Media.PlainCopy>();
        services.AddSingleton<IMalwareScanPolicy, Media.ClamAvScanPolicy>();
        services.AddScoped<Media.IFileProcessingStep, Media.MalwareScanStep>();
        services.AddScoped<Media.IFileProcessingStep, Media.ThumbnailStep>();
        services.AddScoped<Media.TextIndexStep>();
        services.AddScoped<Media.IFileProcessingStep>(sp => sp.GetRequiredService<Media.TextIndexStep>());
        services.AddScoped<Jobs.TextIndexBackfillJob>();
        services.Configure<Media.OcrOptions>(config.GetSection(Media.OcrOptions.Section));
        services.AddSingleton<Media.Ocr>();
        services.AddScoped<Jobs.OcrJob>();
        services.AddScoped<Jobs.PictureLabelJob>();
        services.AddSingleton<Media.PictureLabels>();
        services.AddSingleton<Application.Features.Storage.IPictureLabelNames>(sp => sp.GetRequiredService<Media.PictureLabels>());
        services.TryAddSingleton<Media.IPictureVectors, Media.NoPictureVectors>();
        services.AddScoped<Application.Features.Access.IAutoLabelQueue, Jobs.HangfireAutoLabelQueue>();
        services.AddScoped<Jobs.AutoLabelRescanJob>();
        services.AddScoped<Jobs.PermissionProjectionJob>();
        services.AddScoped<Jobs.AclExpiryJob>();

        services.AddScoped<Application.Features.Search.IFileSearchService, Search.FileSearchService>();
        services.AddSingleton<IAuditObserver, UnusualDownloadObserver>();
        services.AddScoped<Application.Features.Monitoring.IAuditChainVerifier, AuditChainVerifier>();
        services.AddSingleton<Application.Features.Monitoring.IDiskInfo, DiskInfo>();
        services.AddScoped<Application.Features.Monitoring.IReportQueue, Jobs.HangfireReportQueue>();
        services.AddScoped<Application.Features.Users.IAdminOperationQueue, Jobs.HangfireAdminOperationQueue>();
        services.AddScoped<Application.Features.M365.IM365Queue, Jobs.HangfireM365Queue>();
        services.AddScoped<Application.Features.CloudImport.ICloudMigrationQueue, Jobs.HangfireCloudMigrationQueue>();
        services.AddScoped<Jobs.ReportJobRunner>();
        services.Configure<Operations.BackupOptions>(config.GetSection("Backup"));
        services.AddScoped<Application.Features.Operations.IBackupRunner, Operations.BackupRunner>();
        services.AddScoped<Application.Features.Operations.IBackupScheduler, Operations.HangfireBackupScheduler>();
        services.AddScoped<Operations.BackupJobRunner>();
        services.AddScoped<Operations.RestoreRunner>();
        services.AddSingleton<Operations.IPgTools, Operations.ProcessPgTools>();
        services.AddScoped<Operations.S3Wiper>();
        services.AddScoped<Operations.MasterKeyRotation>();
        services.AddScoped<Operations.StoredFileCheck>();
        services.AddScoped<Jobs.IRecurringJobRegistration, Operations.BackupRecurringRegistration>();
        services.AddScoped<Application.Features.Operations.IDataExporter, Operations.DataExporter>();
        services.AddScoped<Application.Features.Retention.ICaseSearch, Operations.CaseSearch>();
        services.AddScoped<Application.Features.Retention.ICaseExporter, Operations.CaseExporter>();
        services.AddScoped<Application.Features.Operations.ISystemStatusService, Operations.SystemStatusService>();

        services.AddScoped<IDataSeeder, ReferenceDataSeeder>();
        services.AddScoped<Persistence.Seed.DemoData>();
        services.AddScoped<IDataSeeder, SiteReferenceSeeder>();
        return services;
    }
}
