using BlueDrive.Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace BlueDrive.Infrastructure.Persistence;

/// <summary>BlueSite lists (schema <c>lists</c>); columns and views live in library_columns / library_views (decision Z2).</summary>
public partial class AppDbContext
{
    public DbSet<SiteList> Lists => Set<SiteList>();
    public DbSet<ListItem> ListItems => Set<ListItem>();
    public DbSet<ListItemVersion> ListItemVersions => Set<ListItemVersion>();
    public DbSet<ListAttachment> ListAttachments => Set<ListAttachment>();
    public DbSet<ListRule> ListRules => Set<ListRule>();
    public DbSet<ListForm> ListForms => Set<ListForm>();
    public DbSet<ListRuleFiring> ListRuleFirings => Set<ListRuleFiring>();
    public DbSet<ListVisit> ListVisits => Set<ListVisit>();
    public DbSet<TermGroup> TermGroups => Set<TermGroup>();
    public DbSet<ContentType> ContentTypes => Set<ContentType>();
    public DbSet<SiteColumn> SiteColumns => Set<SiteColumn>();
    public DbSet<ContentTypeLink> ContentTypeLinks => Set<ContentTypeLink>();

    private void ConfigureLists(ModelBuilder b)
    {
        var npgsql = Database.IsNpgsql();
        string? Schema(string name) => npgsql ? name : null;
        string? Json() => npgsql ? "jsonb" : null;

        b.Entity<SiteList>(e =>
        {
            e.ToTable("lists", Schema("lists"));
            e.HasOne<Site>().WithMany().HasForeignKey(x => x.SiteId).OnDelete(DeleteBehavior.Cascade);
            e.HasIndex(x => x.SiteId);
            e.Property(x => x.Title).HasMaxLength(255);
            e.Property(x => x.Description).HasMaxLength(2000);
            e.Property(x => x.Settings).HasColumnType(Json());
        });
        b.Entity<ListItem>(e =>
        {
            e.ToTable("list_items", Schema("lists"));
            e.HasOne<SiteList>().WithMany().HasForeignKey(x => x.ListId).OnDelete(DeleteBehavior.Cascade);
            // Default order of a view without sort: newest last, keyset on (list_id, id). Indexed columns get partial expression indexes (Z3).
            e.HasIndex(x => new { x.ListId, x.Id });
            e.HasIndex(x => new { x.ListId, x.ApprovalStatus });
            e.HasIndex(x => new { x.ListId, x.Number }).IsUnique();
            e.Property(x => x.Values).HasColumnType(Json());
            e.Property(x => x.PublishedValues).HasColumnType(Json());
        });
        b.Entity<ListItemVersion>(e =>
        {
            e.ToTable("list_item_versions", Schema("lists"));
            e.HasOne<ListItem>().WithMany().HasForeignKey(x => x.ItemId).OnDelete(DeleteBehavior.Cascade);
            e.HasIndex(x => new { x.ItemId, x.Major, x.Minor }).IsUnique();
            e.Property(x => x.Values).HasColumnType(Json());
        });
        b.Entity<ListAttachment>(e =>
        {
            e.ToTable("attachments", Schema("lists"));
            e.HasOne<ListItem>().WithMany().HasForeignKey(x => x.ItemId).OnDelete(DeleteBehavior.Cascade);
            e.HasIndex(x => x.ItemId);
            e.Property(x => x.FileName).HasMaxLength(255);
            e.Property(x => x.ContentType).HasMaxLength(255);
            e.Property(x => x.StorageKey).HasMaxLength(500);
        });
        b.Entity<ListRule>(e =>
        {
            e.ToTable("rules", Schema("lists"));
            e.HasOne<SiteList>().WithMany().HasForeignKey(x => x.ListId).OnDelete(DeleteBehavior.Cascade);
            e.HasIndex(x => new { x.ListId, x.Trigger });
            e.Property(x => x.Name).HasMaxLength(255);
            e.Property(x => x.Condition).HasColumnType(Json());
            e.Property(x => x.Recipients).HasColumnType(Json());
        });
        b.Entity<ListForm>(e =>
        {
            e.ToTable("forms", Schema("lists"));
            e.HasOne<SiteList>().WithMany().HasForeignKey(x => x.ListId).OnDelete(DeleteBehavior.Cascade);
            e.HasIndex(x => new { x.ListId, x.ContentTypeId }).IsUnique().HasFilter(npgsql ? "deleted_at IS NULL" : "DeletedAt IS NULL");
            e.Property(x => x.Layout).HasColumnType(Json());
        });
        b.Entity<ListVisit>(e =>
        {
            e.ToTable("visits", Schema("lists"));
            e.HasKey(x => new { x.UserId, x.ListId });
            e.HasIndex(x => new { x.UserId, x.VisitedAt });
            e.HasOne<SiteList>().WithMany().HasForeignKey(x => x.ListId).OnDelete(DeleteBehavior.Cascade);
        });
        b.Entity<ListRuleFiring>(e =>
        {
            e.ToTable("rule_firings", Schema("lists"));
            e.HasKey(x => new { x.RuleId, x.ItemId, x.Day });
            e.HasOne<ListRule>().WithMany().HasForeignKey(x => x.RuleId).OnDelete(DeleteBehavior.Cascade);
        });
        // The few list items (and pages) with their own ACL, for the anti-join that trims a list view (ListQuery).
        b.Entity<Securable>().HasIndex([nameof(Securable.ParentId)], "ix_securables_unique_children").HasFilter(npgsql ? "has_unique_acl" : "HasUniqueAcl");
        // The same nodes by Space: which sites hold something shared with a user who cannot open their root (organisation search).
        b.Entity<Securable>().HasIndex([nameof(Securable.SpaceId)], "ix_securables_unique_by_space").HasFilter(npgsql ? "has_unique_acl" : "HasUniqueAcl");
        // …and by owner (the owner sees their own node even without a grant).
        b.Entity<Securable>().HasIndex([nameof(Securable.OwnerUserId)], "ix_securables_unique_by_owner").HasFilter(npgsql ? "has_unique_acl" : "HasUniqueAcl");
        b.Entity<CustomWebPart>(e =>
        {
            e.ToTable("custom_web_parts", Schema("site"));
            e.HasIndex(x => new { x.Key, x.Version }).IsUnique().HasFilter(npgsql ? "deleted_at IS NULL" : "DeletedAt IS NULL");
            e.Property(x => x.Key).HasMaxLength(200);
            e.Property(x => x.Name).HasMaxLength(100);
            e.Property(x => x.Description).HasMaxLength(500);
            e.Property(x => x.Version).HasMaxLength(20);
            e.Property(x => x.Manifest).HasColumnType("jsonb");
            e.Property(x => x.DecisionNote).HasMaxLength(500);
        });
        b.Entity<ListWebhook>(e =>
        {
            e.ToTable("webhooks", Schema("lists"));
            e.HasIndex(x => x.ListId);
            e.Property(x => x.Url).HasMaxLength(2000);
            e.Property(x => x.ClientState).HasMaxLength(255);
            e.Property(x => x.LastError).HasMaxLength(500);
        });
        b.Entity<SiteAccessReview>(e =>
        {
            e.ToTable("access_reviews", Schema("site"));
            e.HasIndex(x => new { x.SiteId, x.Status });
            e.Property(x => x.Snapshot).HasColumnType("jsonb");
            e.Property(x => x.Note).HasMaxLength(1000);
        });
        b.Entity<OrgAssetLibrary>(e =>
        {
            e.ToTable("org_asset_libraries", Schema("site"));
            e.HasIndex(x => x.LibraryId).IsUnique().HasFilter(npgsql ? "deleted_at IS NULL" : "DeletedAt IS NULL");
            e.Property(x => x.Name).HasMaxLength(255);
        });
        b.Entity<SearchBookmark>(e =>
        {
            e.ToTable("bookmarks", Schema("search"));
            e.Property(x => x.Kind).HasMaxLength(20);
            e.Property(x => x.Title).HasMaxLength(255);
            e.Property(x => x.StandsFor).HasMaxLength(255);
            e.Property(x => x.Url).HasMaxLength(2000);
            e.Property(x => x.Description).HasMaxLength(4000);
        });
        b.Entity<SearchVertical>(e =>
        {
            e.ToTable("verticals", Schema("search"));
            e.HasIndex(x => x.SiteId);
            e.Property(x => x.Name).HasMaxLength(100);
            e.Property(x => x.QueryTemplate).HasMaxLength(200);
        });
        b.Entity<TermGroup>(e =>
        {
            e.ToTable("term_groups", Schema("taxonomy"));
            e.Property(x => x.Name).HasMaxLength(255);
            e.Property(x => x.Description).HasMaxLength(2000);
            // One group of its own per site (SP-239).
            e.HasIndex(x => x.SiteId).IsUnique().HasFilter(npgsql ? "site_id IS NOT NULL AND deleted_at IS NULL" : "SiteId IS NOT NULL AND DeletedAt IS NULL");
        });
        b.Entity<Catalog>(e =>
        {
            e.Property(x => x.Labels).HasColumnType(Json());
            e.HasIndex(x => x.TermGroupId);
        });
        b.Entity<CatalogItem>(e =>
        {
            e.Property(x => x.Labels).HasColumnType(Json());
            e.HasIndex(x => x.SourceTermId);
            e.Property(x => x.NavigationUrl).HasMaxLength(2000);
        });
        b.Entity<ContentType>(e =>
        {
            e.ToTable("content_types", Schema("schema"));
            e.HasIndex(x => new { x.Scope, x.ScopeId });
            e.HasIndex(x => x.ParentId);
            e.Property(x => x.Name).HasMaxLength(255);
            e.Property(x => x.Description).HasMaxLength(2000);
            e.Property(x => x.Columns).HasColumnType(Json());
        });
        b.Entity<SiteColumn>(e =>
        {
            e.ToTable("site_columns", Schema("schema"));
            e.HasIndex(x => new { x.Scope, x.ScopeId });
            e.Property(x => x.Group).HasMaxLength(255);
            e.Property(x => x.Definition).HasColumnType(Json());
        });
        b.Entity<ContentTypeLink>(e =>
        {
            e.ToTable("content_type_links", Schema("schema"));
            e.HasKey(x => new { x.ContainerId, x.ContentTypeId });
            e.HasOne<ContentType>().WithMany().HasForeignKey(x => x.ContentTypeId).OnDelete(DeleteBehavior.Cascade);
            e.HasIndex(x => x.ContentTypeId);
        });
        b.Entity<LibraryColumn>(e =>
        {
            e.HasIndex(x => x.SiteColumnId);
            e.Property(x => x.Description).HasMaxLength(1000);
            e.Property(x => x.Format).HasColumnType(Json());
            e.Property(x => x.TitleTranslations).HasColumnType(Json());
            e.Property(x => x.LookupExtra).HasColumnType(Json());
            e.Property(x => x.Formula).HasMaxLength(4000);
            e.Property(x => x.LookupColumn).HasMaxLength(64);
            e.Property(x => x.Currency).HasMaxLength(3);
        });
        b.Entity<LibraryView>(e =>
        {
            e.Property(x => x.Card).HasColumnType(Json());
            e.Property(x => x.Totals).HasColumnType(Json());
            e.Property(x => x.Format).HasColumnType(Json());
        });
    }
}
