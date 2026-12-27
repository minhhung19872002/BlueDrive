using BlueDrive.Application.Localization;
using System.Reflection;
using BlueDrive.Application.Abstractions;
using BlueDrive.Infrastructure.Jobs;
using BlueDrive.Api.Storage;
using BlueDrive.Infrastructure.Persistence;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.EntityFrameworkCore;
using Microsoft.OpenApi;
using Serilog;

namespace BlueDrive.Api.Infrastructure;

public static class ApiSetup
{
    public static IServiceCollection AddApiServices(this IServiceCollection services, IConfiguration config, IWebHostEnvironment env)
    {
        // The session cookie holds the BlueID tokens and grows with a person's groups: the limit of the reverse proxy (deploy/Caddyfile), not 32 KB.
        services.Configure<Microsoft.AspNetCore.Server.Kestrel.Core.KestrelServerOptions>(o => o.Limits.MaxRequestHeadersTotalSize = 64 * 1024);
        services.AddHttpContextAccessor();
        services.AddScoped<HttpCurrentUser>();
        services.AddScoped<ICurrentUser>(sp => sp.GetRequiredService<HttpCurrentUser>());
        services.AddScoped<IActingUser>(sp => sp.GetRequiredService<HttpCurrentUser>());
        services.AddScoped<HttpTenantContext>();
        services.AddScoped<ITenantContext>(sp => sp.GetRequiredService<HttpTenantContext>());
        services.AddScoped<ITenantSwitch>(sp => sp.GetRequiredService<HttpTenantContext>());
        services.AddControllers(o => o.ModelBinderProviders.Insert(0, new SnakeCaseEnumBinderProvider()))
            .AddJsonOptions(o =>
            {
                o.JsonSerializerOptions.Converters.Add(new System.Text.Json.Serialization.JsonStringEnumConverter(System.Text.Json.JsonNamingPolicy.SnakeCaseLower));
                o.JsonSerializerOptions.TypeInfoResolver = new System.Text.Json.Serialization.Metadata.DefaultJsonTypeInfoResolver { Modifiers = { LocalizedJson.Modify } };
            })
            .ConfigureApiBehaviorOptions(o => o.InvalidModelStateResponseFactory = ctx => ProblemFactory.FromModelState(ctx));
        services.AddBlueDriveSecurity(config);
        // BlueOffice through WOPI (BlueOffice docs/wopi-bluedrive.md): off unless Wopi:DiscoveryUrl is set.
        services.AddSingleton(BlueDrive.Api.Wopi.WopiOptions.From(config));
        services.AddSingleton<BlueDrive.Api.Wopi.WopiKeys>();
        services.AddSingleton<BlueDrive.Api.Wopi.WopiTokens>();
        services.AddSingleton<BlueDrive.Api.Wopi.WopiDiscovery>();
        services.AddScoped<BlueDrive.Api.Wopi.WopiAccess>();
        services.AddHttpClient(BlueDrive.Api.Wopi.WopiDiscovery.ClientName, c => c.Timeout = TimeSpan.FromSeconds(20));
        services.AddSignalR();
        services.AddHostedService<BlueDrive.Api.Realtime.RealtimeRelay>();
        services.AddHostedService<BlueDrive.Api.Realtime.SyncChangeBroadcaster>();
        services.AddScoped<BlueDrive.Application.Features.Sync.ISyncNotifier, BlueDrive.Api.Realtime.HubSyncNotifier>();
        // BlueAdmin administration contract (/blueadmin/v1).
        services.AddScoped<BlueDrive.Api.BlueAdmin.BlueAdminLinks>();
        services.AddScoped<BlueDrive.Api.BlueAdmin.BlueAdminPeople>();
        services.AddSingleton<BlueDrive.Api.BlueAdmin.BlueAdminHealth>();
        services.AddHostedService<BlueDrive.Api.Storage.TusCleanupService>();
        // The first BlueAdmin call after a deploy must answer within its 3 s budget.
        services.AddHostedService<StartupWarmup>();
        services.AddBlueDriveHangfire(config, runServer: false);
        services.AddProblemDetails();
        services.AddExceptionHandler<GlobalExceptionHandler>();

        services.AddEndpointsApiExplorer();
        services.AddSwaggerGen(o =>
        {
            o.SwaggerDoc("v1", new OpenApiInfo
            {
                Title = "BlueDrive API",
                Version = "v1",
                Description = "Storage, sharing and sites of BlueDrive and BlueSite.",
            });
            var xml = Path.Combine(AppContext.BaseDirectory, $"{Assembly.GetExecutingAssembly().GetName().Name}.xml");
            if (File.Exists(xml)) o.IncludeXmlComments(xml);
            o.AddSecurityDefinition("Bearer", new OpenApiSecurityScheme
            {
                Description = "A JWT access token (without the 'Bearer ' prefix).",
                Name = "Authorization",
                In = ParameterLocation.Header,
                Type = SecuritySchemeType.Http,
                Scheme = "bearer",
                BearerFormat = "JWT",
            });
            o.AddSecurityRequirement(doc => new OpenApiSecurityRequirement { [new OpenApiSecuritySchemeReference("Bearer", doc)] = [] });
        });

        services.AddHealthChecks()
            .AddNpgSql(config.GetConnectionString("Default")!, name: "postgres", tags: ["ready"]);

        services.Configure<ForwardedHeadersOptions>(o => TrustedProxyNetworks.Apply(o, config["ReverseProxy:TrustedProxies"]));

        var origins = config.GetSection("Cors:Origins").Get<string[]>() ?? [];
        services.AddCors(o =>
        {
            o.AddDefaultPolicy(p =>
            {
                if (origins.Length > 0) p.WithOrigins(origins).AllowAnyHeader().AllowAnyMethod().AllowCredentials()
                    .WithExposedHeaders("Location", "Upload-Offset", "Upload-Length", "Tus-Resumable", "Content-Disposition");
            });
            // BlueSite public API: any origin (sandboxed web parts send "null"), never credentials — the token is in the Authorization header.
            o.AddPolicy(PublicApiCors.Policy, p => p.AllowAnyOrigin().WithHeaders("Authorization", "Content-Type").WithMethods("GET", "POST", "PATCH", "DELETE"));
        });
        return services;
    }

    public static async Task InitializeDatabaseAsync(this WebApplication app)
    {
        if (!app.Configuration.GetValue("Database:MigrateOnStartup", true)) return;
        using var scope = app.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                await db.Database.MigrateAsync();
                break;
            }
            catch (Exception ex) when (attempt < 10 && ex is Npgsql.NpgsqlException or System.Net.Sockets.SocketException)
            {
                Log.Warning("Chưa kết nối được CSDL (lần {Attempt}), thử lại sau 3 giây...", attempt);
                await Task.Delay(3000);
            }
        }
        foreach (var seeder in scope.ServiceProvider.GetServices<IDataSeeder>().OrderBy(s => s.Order))
            await seeder.SeedAsync();
    }

    public static WebApplication UseApiPipeline(this WebApplication app)
    {
        app.UseForwardedHeaders();
        // Messages of this request (errors included, so before the exception handler) in the language the app asked for — English by default.
        app.Use((ctx, next) =>
        {
            RequestLanguage.Vietnamese = ServerText.IsVietnamese(ctx.Request.Headers.AcceptLanguage.ToString());
            return next(ctx);
        });
        app.UseBlueDriveSecurityHeaders();
        app.UseSerilogRequestLogging(o =>
        {
            o.GetLevel = (ctx, _, ex) =>
                ex is not null || ctx.Response.StatusCode >= 500 ? Serilog.Events.LogEventLevel.Error
                : ctx.Request.Path.StartsWithSegments("/health") ? Serilog.Events.LogEventLevel.Verbose
                : Serilog.Events.LogEventLevel.Information;
            // Share-link tokens and signed download tickets travel in the path: log the route, not the secret.
            o.GetMessageTemplateProperties = (ctx, path, elapsed, status) =>
            [
                new("RequestMethod", new Serilog.Events.ScalarValue(ctx.Request.Method)),
                new("RequestPath", new Serilog.Events.ScalarValue(LogRedaction.Path(path))),
                new("StatusCode", new Serilog.Events.ScalarValue(status)),
                new("Elapsed", new Serilog.Events.ScalarValue(elapsed)),
            ];
        });
        // Inside request logging so handled exceptions (4xx ProblemDetails) are logged with their real status, not as 500.
        app.UseExceptionHandler();
        // Which address this is (BlueDrive's, BlueSite's common one, one organisation's BlueSite), before anything answers.
        app.UseSiteHosts();

        app.UseSwagger(o => o.RouteTemplate = "api/swagger/{documentName}/swagger.json");
        app.UseSwaggerUI(o =>
        {
            o.RoutePrefix = "api/swagger";
            o.SwaggerEndpoint("/api/swagger/v1/swagger.json", "BlueDrive API v1");
            o.DocumentTitle = "BlueDrive API - Reference";
        });

        // tus PATCH chunks may exceed Kestrel's default 30 MB body limit.
        app.Use((ctx, next) =>
        {
            if (ctx.Request.Path.StartsWithSegments("/tus") && ctx.Features.Get<Microsoft.AspNetCore.Http.Features.IHttpMaxRequestBodySizeFeature>() is { IsReadOnly: false } f)
                f.MaxRequestBodySize = null;
            return next(ctx);
        });
        app.UseCors();
        app.UseHubQueryToken();
        app.UseAuthentication();
        app.UseBlueIdGate();
        BlueDrive.Api.WebDav.DesktopLinkAuthentication.UseDesktopLinks(app);
        // Requests without a person run in the tenant of the object they name (step B8c-2).
        app.UseAnonymousTenantResolution();
        app.UseAuthorization();
        app.UseSiteHostTenant();
        app.UseNetworkLocation();
        app.UseUnmanagedDevices();
        app.UseRateLimiter();
        app.MapControllers();
        app.MapBlueIdBff();
        app.MapSiteDomainCheck();
        app.MapHub<BlueDrive.Api.Realtime.NotificationHub>("/hubs/notifications");
        app.MapHub<BlueDrive.Api.Realtime.SyncHub>("/hubs/sync");
        app.MapBlueDriveTus();
        app.MapBlueDriveHealthChecks();
        return app;
    }
}
