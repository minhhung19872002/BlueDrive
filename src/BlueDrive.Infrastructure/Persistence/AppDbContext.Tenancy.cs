using System.Linq.Expressions;
using BlueDrive.Application.Abstractions;
using BlueDrive.Domain.Entities;
using Microsoft.AspNetCore.DataProtection.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata;

namespace BlueDrive.Infrastructure.Persistence;

// Step B7b (docs/chuyen-sang-blueid.md 3.7): every business table carries tenant_id; EF reads only the current tenant's rows and writes
// stamp it. Platform tables (below) are shared by every tenant and have no tenant_id.
public partial class AppDbContext
{
    /// <summary>Name of the tenant query filter (EF Core named filters: other filters stay independent of it).</summary>
    public const string TenantFilter = Tenancy.QueryFilter;

    /// <summary>
    /// Platform tables (docs/00 section 32): the tenants themselves, what BlueID sends (revocations, events seen, delta tokens), the data
    /// protection keys, the catalogue of function codes, the release history, system logs, backups and (until step B7e splits them)
    /// settings.
    /// </summary>
    public static readonly IReadOnlySet<Type> PlatformTypes = new HashSet<Type>
    {
        typeof(Tenant), typeof(BlueIdRevocation), typeof(BlueIdSeenEvent), typeof(BlueIdSubjectSeq), typeof(BlueIdDeltaToken),
        typeof(TenantSiteName), typeof(SiteSignInCode),
        typeof(DataProtectionKey), typeof(Permission), typeof(ChangeLog), typeof(SystemLog), typeof(BackupJob), typeof(SystemSetting),
    };

    /// <summary>
    /// The only values unique across every tenant (docs/chuyen-sang-blueid.md 3.7 "ngoại lệ"): secrets handed out as links or tokens are
    /// looked up before the tenant is known, so their unique indexes do not start with tenant_id. A lookup by one of them must check the
    /// tenant of what it found.
    /// </summary>
    private static readonly HashSet<string> GlobalCodes = ["TokenHash", "CodeHash"];

    private readonly ITenantContext _tenant;

    /// <summary>Contexts made by hand (design time, unit tests) belong to the default tenant.</summary>
    public AppDbContext(DbContextOptions<AppDbContext> options) : this(options, FixedTenant.Default) { }

    /// <summary>Used by DI.</summary>
    public AppDbContext(DbContextOptions<AppDbContext> options, ITenantContext tenant) : base(options)
    {
        _tenant = tenant;
        // A row gets its tenant when it starts being tracked as new — not in SaveChanges: interceptors add rows while saving (journal,
        // access model), after an override of SaveChanges has run.
        ChangeTracker.Tracked += (_, e) => { if (!e.FromQuery && e.Entry.State == EntityState.Added) Stamp(e.Entry); };
        ChangeTracker.StateChanged += (_, e) => { if (e.NewState == EntityState.Added) Stamp(e.Entry); };
    }

    private void Stamp(Microsoft.EntityFrameworkCore.ChangeTracking.EntityEntry entry)
    {
        if (!IsTenantOwned(entry.Metadata)) return;
        var tenant = entry.Property("TenantId");
        // A built-in row (tenant null) stays shared.
        if (tenant.Metadata.ClrType == typeof(Guid?) && tenant.CurrentValue is null) return;
        tenant.CurrentValue = CurrentTenantId;
    }

    /// <summary>The tenant the tenant filter reads (throws without one: no tenant never means every tenant).</summary>
    public Guid CurrentTenantId => _tenant.TenantId;

    Guid IAppDbContext.TenantId => CurrentTenantId;

    public static bool IsTenantOwned(IReadOnlyEntityType type) =>
        type.BaseType is null && !type.IsOwned() && type.FindPrimaryKey() is not null && !PlatformTypes.Contains(type.ClrType);

    private void ConfigureTenancy(ModelBuilder b)
    {
        var self = Expression.Constant(this);
        foreach (var type in b.Model.GetEntityTypes().Where(IsTenantOwned).ToList())
        {
            var entity = b.Entity(type.ClrType);
            var tenant = type.FindProperty("TenantId") ?? entity.Property<Guid>("TenantId").Metadata;
            var shared = tenant.ClrType == typeof(Guid?); // built-in rows (tenant null) are shared: site themes and templates

            var e = Expression.Parameter(type.ClrType, "e");
            Expression column = Expression.Call(typeof(EF), nameof(EF.Property), [tenant.ClrType], e, Expression.Constant("TenantId"));
            Expression current = Expression.Property(self, nameof(CurrentTenantId));
            Expression body = shared
                ? Expression.OrElse(Expression.Equal(column, Expression.Constant(null, typeof(Guid?))), Expression.Equal(column, Expression.Convert(current, typeof(Guid?))))
                : Expression.Equal(column, current);
            entity.HasQueryFilter(TenantFilter, Expression.Lambda(body, e));

            // Unique within a tenant: tenant_id leads every unique index (a name, alias or code may repeat in another tenant).
            foreach (var index in type.GetIndexes().Where(i => i.IsUnique).ToList())
            {
                if (index.Properties.Contains(tenant) || index.Properties.Any(p => GlobalCodes.Contains(p.Name))) continue;
                // A unique foreign key (one-to-one) keeps its own index: the id it holds is unique everywhere.
                if (type.GetForeignKeys().Any(fk => fk.IsUnique && fk.Properties.SequenceEqual(index.Properties))) continue;
                var annotations = index.GetAnnotations().Select(a => (a.Name, a.Value)).ToList();
                var name = index.Name;
                type.RemoveIndex(index);
                var widened = name is null ? type.AddIndex([tenant, .. index.Properties]) : type.AddIndex([tenant, .. index.Properties], name);
                widened.IsUnique = true;
                foreach (var (key, value) in annotations) widened.SetAnnotation(key, value);
            }
        }
    }

    /// <summary>Moving a row to another tenant is refused.</summary>
    private void StampTenant()
    {
        foreach (var entry in ChangeTracker.Entries())
        {
            if (entry.State != EntityState.Modified || !IsTenantOwned(entry.Metadata)) continue;
            var tenant = entry.Property("TenantId");
            if (tenant.IsModified && !Equals(tenant.OriginalValue, tenant.CurrentValue))
                throw new InvalidOperationException($"Không được chuyển {entry.Metadata.ClrType.Name} sang tổ chức khác.");
        }
    }

    public override int SaveChanges(bool acceptAllChangesOnSuccess)
    {
        StampTenant();
        return base.SaveChanges(acceptAllChangesOnSuccess);
    }

    public override Task<int> SaveChangesAsync(bool acceptAllChangesOnSuccess, CancellationToken cancellationToken = default)
    {
        StampTenant();
        return base.SaveChangesAsync(acceptAllChangesOnSuccess, cancellationToken);
    }
}

/// <summary>A tenant context that never changes: the default tenant for contexts made by hand.</summary>
public sealed class FixedTenant(Guid id) : ITenantContext
{
    public static readonly FixedTenant Default = new(Tenancy.DefaultTenantId);

    public bool HasTenant => true;

    public Guid TenantId => id;
}
