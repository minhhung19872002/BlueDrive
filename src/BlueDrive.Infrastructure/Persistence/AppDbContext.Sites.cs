using BlueDrive.Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace BlueDrive.Infrastructure.Persistence;

/// <summary>BlueSite tables (schema <c>site</c>; PROMPT_BlueSite_ClaudeCode.md section 5).</summary>
public partial class AppDbContext
{
    private void ConfigureSites(ModelBuilder b)
    {
        b.Entity<HubPermission>(e =>
        {
            e.ToTable("hub_permissions", Database.IsNpgsql() ? "site" : null);
            e.HasKey(x => new { x.HubSiteId, x.PrincipalId });
            e.HasOne<Site>().WithMany().HasForeignKey(x => x.HubSiteId).OnDelete(DeleteBehavior.Cascade);
        });
        b.Entity<HubVisitor>(e =>
        {
            e.ToTable("hub_visitors", Database.IsNpgsql() ? "site" : null);
            e.HasKey(x => new { x.HubSiteId, x.PrincipalId });
            e.HasOne<Site>().WithMany().HasForeignKey(x => x.HubSiteId).OnDelete(DeleteBehavior.Cascade);
        });
        // One home site per organisation (spec 6.7.2).
        b.Entity<Site>().HasIndex([nameof(Site.TenantId)], "ux_sites_home_site").IsUnique().HasFilter(Database.IsNpgsql() ? "is_home_site AND deleted_at IS NULL" : "IsHomeSite AND DeletedAt IS NULL");
        b.Entity<Site>().HasIndex(x => x.HubId);
        b.Entity<Site>().HasIndex(x => x.GroupId).IsUnique();
        var npgsql = Database.IsNpgsql();
        string? Schema(string name) => npgsql ? name : null; // SQLite (unit tests) has no schemas
        string? Json() => npgsql ? "jsonb" : null;

        b.Entity<Site>(e =>
        {
            e.ToTable("sites", Schema("site"));
            // One site per Space; the workspace is the Space's source of writes (spaces rows are projected again and again).
            e.HasIndex(x => x.SpaceId).IsUnique();
            e.HasOne<Workspace>().WithOne().HasForeignKey<Site>(x => x.SpaceId).OnDelete(DeleteBehavior.Cascade);
            // Deleted sites keep their address until purged (like SharePoint): no deleted_at filter on purpose.
            e.HasIndex(x => new { x.TenantId, x.UrlAlias }).IsUnique();
            e.HasIndex(x => x.HubId);
            // The set deleted: the site goes back to its own links.
            e.HasOne<Catalog>().WithMany().HasForeignKey(x => x.NavigationTermSetId).OnDelete(DeleteBehavior.SetNull);
            e.Property(x => x.UrlAlias).HasMaxLength(100);
            e.Property(x => x.Header).HasColumnType(Json());
            e.Property(x => x.Footer).HasColumnType(Json());
            e.Property(x => x.Fonts).HasColumnType(Json()).HasDefaultValue("{}");
            e.Property(x => x.Languages).HasColumnType(Json());
            e.Property(x => x.Regional).HasColumnType(Json());
            e.Property(x => x.PageApprovalFlow).HasColumnType(Json());
            // At most one home site and one official news site per tenant (spec 14.1: "only one" is a database rule).
            e.HasIndex(x => x.TenantId).IsUnique().HasFilter(npgsql ? "is_home_site AND deleted_at IS NULL" : "IsHomeSite = 1 AND DeletedAt IS NULL")
                .HasDatabaseName("ix_sites_one_home_site");
            e.HasIndex(x => new { x.TenantId, x.IsOrgNewsSite }).HasDatabaseName("ix_sites_news_site");
            // One site of personal lists per person (SP-231).
            e.HasIndex(x => new { x.TenantId, x.PersonalOwnerId }).IsUnique().HasFilter(npgsql ? "personal_owner_id IS NOT NULL" : "PersonalOwnerId IS NOT NULL")
                .HasDatabaseName("ix_sites_personal_owner");
        });
        b.Entity<SiteRequest>(e =>
        {
            e.ToTable("site_requests", Schema("site"));
            e.HasIndex(x => new { x.TenantId, x.Status, x.CreatedAt });
            e.HasIndex(x => x.RequesterId);
            e.Property(x => x.Title).HasMaxLength(255);
            e.Property(x => x.UrlAlias).HasMaxLength(100);
            e.Property(x => x.Reason).HasMaxLength(2000);
            e.Property(x => x.DecisionNote).HasMaxLength(2000);
        });
        b.Entity<HubJoinRequest>(e =>
        {
            e.ToTable("hub_join_requests", Schema("site"));
            e.HasIndex(x => new { x.HubSiteId, x.Status });
            e.HasIndex(x => x.SiteId);
            e.HasOne<Site>().WithMany().HasForeignKey(x => x.SiteId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne<Site>().WithMany().HasForeignKey(x => x.HubSiteId).OnDelete(DeleteBehavior.Cascade);
            e.Property(x => x.DecisionNote).HasMaxLength(2000);
        });
        b.Entity<NavigationNode>(e =>
        {
            e.ToTable("navigation_nodes", Schema("site"));
            e.HasIndex(x => new { x.TenantId, x.Area, x.SiteId, x.ParentId, x.SortOrder });
            e.Property(x => x.Title).HasMaxLength(255);
            e.Property(x => x.Url).HasMaxLength(2000);
            e.Property(x => x.TitleTranslations).HasColumnType(Json());
        });
        b.Entity<SiteTheme>(e =>
        {
            e.ToTable("themes", Schema("site"));
            e.Property(x => x.Name).HasMaxLength(100);
            e.Property(x => x.Palette).HasColumnType(Json());
            e.HasIndex(x => new { x.TenantId, x.Name }).IsUnique().HasFilter(npgsql ? "deleted_at IS NULL" : "DeletedAt IS NULL");
        });
        b.Entity<SiteTemplate>(e =>
        {
            e.ToTable("site_templates", Schema("site"));
            e.Property(x => x.Code).HasMaxLength(64);
            e.Property(x => x.Name).HasMaxLength(255);
            e.Property(x => x.Actions).HasColumnType(Json());
            e.HasIndex(x => new { x.TenantId, x.Code }).IsUnique().HasFilter(npgsql ? "deleted_at IS NULL" : "DeletedAt IS NULL");
        });
        b.Entity<SiteTemplateApplication>(e =>
        {
            e.ToTable("template_applications", Schema("site"));
            e.HasIndex(x => new { x.SiteId, x.CreatedAt });
            e.Property(x => x.Log).HasColumnType(Json());
            e.HasOne<Site>().WithMany().HasForeignKey(x => x.SiteId).OnDelete(DeleteBehavior.Cascade);
        });
        b.Entity<SiteFollow>(e =>
        {
            e.ToTable("follows", Schema("site"));
            e.HasIndex(x => new { x.UserId, x.TargetKind, x.TargetId }).IsUnique();
            e.HasIndex(x => new { x.TargetKind, x.TargetId });
        });
    }
}
