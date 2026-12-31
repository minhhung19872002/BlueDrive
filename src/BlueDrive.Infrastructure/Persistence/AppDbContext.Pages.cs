using BlueDrive.Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace BlueDrive.Infrastructure.Persistence;

/// <summary>BlueSite pages (schema <c>pages</c>) and page views (schema <c>analytics</c>, partitioned by month in PostgreSQL).</summary>
public partial class AppDbContext
{
    public DbSet<Page> Pages => Set<Page>();
    public DbSet<PageVersion> PageVersions => Set<PageVersion>();
    public DbSet<PageLiveUpdate> PageLiveUpdates => Set<PageLiveUpdate>();
    public DbSet<PageLike> PageLikes => Set<PageLike>();
    public DbSet<SavedForLater> SavedForLater => Set<SavedForLater>();
    public DbSet<PageApproval> PageApprovals => Set<PageApproval>();
    public DbSet<PageView> PageViews => Set<PageView>();
    public DbSet<ProductFeedback> ProductFeedback => Set<ProductFeedback>();
    public DbSet<NpsAnswer> NpsAnswers => Set<NpsAnswer>();
    public DbSet<NpsPerson> NpsPeople => Set<NpsPerson>();
    public DbSet<FileView> FileViews => Set<FileView>();
    public DbSet<NewsDigest> NewsDigests => Set<NewsDigest>();
    public DbSet<NewsDigestSchedule> NewsDigestSchedules => Set<NewsDigestSchedule>();
    public DbSet<EventRegistration> EventRegistrations => Set<EventRegistration>();

    private void ConfigurePages(ModelBuilder b)
    {
        var npgsql = Database.IsNpgsql();
        string? Schema(string name) => npgsql ? name : null;
        string? Json() => npgsql ? "jsonb" : null;
        string Live() => npgsql ? "deleted_at IS NULL" : "DeletedAt IS NULL";

        b.Entity<Page>(e =>
        {
            e.ToTable("pages", Schema("pages"));
            e.HasOne<Site>().WithMany().HasForeignKey(x => x.SiteId).OnDelete(DeleteBehavior.Cascade);
            // One address per site and language (spec 5): two people saving the same slug at once → one wins.
            e.HasIndex(x => new { x.SiteId, x.Slug, x.Language }).IsUnique().HasFilter(Live());
            e.HasIndex(x => new { x.SiteId, x.IsNews, x.PublishedAt });
            e.HasIndex(x => new { x.Status, x.ScheduledAt });
            e.HasIndex(x => x.TranslationOfId);
            e.Property(x => x.Slug).HasMaxLength(255);
            e.Property(x => x.Title).HasMaxLength(255);
            e.Property(x => x.Description).HasMaxLength(2000);
            e.Property(x => x.Language).HasMaxLength(10);
            e.Property(x => x.NewsLinkUrl).HasMaxLength(2000);
            e.Property(x => x.TopicHeader).HasMaxLength(40);
            e.Property(x => x.Content).HasColumnType(Json());
            e.Property(x => x.AuthorByline).HasColumnType(Json());
            e.Property(x => x.Properties).HasColumnType(Json());
        });
        b.Entity<PageVersion>(e =>
        {
            e.ToTable("page_versions", Schema("pages"));
            e.HasIndex(x => new { x.PageId, x.Major, x.Minor }).IsUnique();
            e.HasOne<Page>().WithMany().HasForeignKey(x => x.PageId).OnDelete(DeleteBehavior.Cascade);
            e.Property(x => x.Content).HasColumnType(Json());
            e.Property(x => x.Title).HasMaxLength(255);
            e.Property(x => x.Comment).HasMaxLength(1000);
        });
        b.Entity<PageLiveUpdate>(e =>
        {
            e.ToTable("page_live_updates", Schema("pages"));
            e.HasKey(x => new { x.PageId, x.Epoch, x.Seq });
            e.HasOne<Page>().WithMany().HasForeignKey(x => x.PageId).OnDelete(DeleteBehavior.Cascade);
        });
        b.Entity<PageLike>(e =>
        {
            e.ToTable("page_likes", Schema("pages"));
            e.HasKey(x => new { x.PageId, x.UserId });
            e.HasOne<Page>().WithMany().HasForeignKey(x => x.PageId).OnDelete(DeleteBehavior.Cascade);
        });
        b.Entity<SavedForLater>(e =>
        {
            e.ToTable("saved_for_later", Schema("site"));
            e.HasIndex(x => new { x.UserId, x.PageId }).IsUnique();
            e.HasOne<Page>().WithMany().HasForeignKey(x => x.PageId).OnDelete(DeleteBehavior.Cascade);
        });
        b.Entity<PageApproval>(e =>
        {
            e.ToTable("page_approvals", Schema("pages"));
            e.HasIndex(x => new { x.PageId, x.Status });
            e.Property(x => x.Steps).HasColumnType(Json());
            if (npgsql) e.Property(x => x.RowVersion).IsRowVersion();
            else e.Ignore(x => x.RowVersion);
            e.HasOne<Page>().WithMany().HasForeignKey(x => x.PageId).OnDelete(DeleteBehavior.Cascade);
        });
        b.Entity<NewsDigestSchedule>(e =>
        {
            e.ToTable("news_digest_schedules", Schema("pages"));
            e.HasOne<Site>().WithMany().HasForeignKey(x => x.SiteId).OnDelete(DeleteBehavior.Cascade);
            e.HasIndex(x => x.SiteId).IsUnique();
            e.HasIndex(x => x.NextRunAt);
            e.Property(x => x.Frequency).HasMaxLength(16);
            e.Property(x => x.Subject).HasMaxLength(255);
            e.Property(x => x.Intro).HasMaxLength(4000);
            e.Property(x => x.Recipients).HasColumnType(Json());
        });
        b.Entity<NewsDigest>(e =>
        {
            e.ToTable("news_digests", Schema("pages"));
            e.HasOne<Site>().WithMany().HasForeignKey(x => x.SiteId).OnDelete(DeleteBehavior.Cascade);
            e.HasIndex(x => x.SiteId);
            e.Property(x => x.Subject).HasMaxLength(255);
            e.Property(x => x.Intro).HasMaxLength(4000);
            e.Property(x => x.PageIds).HasColumnType(Json());
            e.Property(x => x.Recipients).HasColumnType(Json());
        });
        b.Entity<EventRegistration>(e =>
        {
            e.ToTable("event_registrations", Schema("lists"));
            e.HasKey(x => new { x.ItemId, x.UserId });
            e.HasOne<ListItem>().WithMany().HasForeignKey(x => x.ItemId).OnDelete(DeleteBehavior.Cascade);
            e.HasIndex(x => x.UserId);
        });
        // Boosted news first (spec 6.5.2), then the newest.
        b.Entity<Page>().HasIndex(x => new { x.IsNews, x.BoostUntil, x.BoostOrder });
        b.Entity<User>().HasIndex(x => x.ManagerId);
        b.Entity<PageView>(e =>
        {
            e.ToTable("page_views", Schema("analytics"));
            // Partitioned by month: the partition key is part of the primary key.
            e.HasKey(x => new { x.Id, x.ViewedAt });
            e.HasIndex(x => new { x.PageId, x.ViewedAt });
            e.HasIndex(x => new { x.SiteId, x.ViewedAt });
            e.Property(x => x.ReferrerKind).HasMaxLength(20);
        });
        // Product feedback (BlueAdmin contract 11.1): read newest first by date range.
        b.Entity<ProductFeedback>(e =>
        {
            e.ToTable("product_feedback", Schema("analytics"));
            e.HasIndex(x => new { x.SubmittedAt, x.Id });
            e.Property(x => x.Kind).HasMaxLength(12);
            e.Property(x => x.Text).HasMaxLength(Domain.Entities.ProductFeedbackAreas.MaxText);
            e.Property(x => x.Area).HasMaxLength(20);
            e.Property(x => x.Platform).HasMaxLength(10);
            e.Property(x => x.AppVersion).HasMaxLength(40);
        });
        // The recommendation survey (BlueAdmin contract 10.5): answers without a person, and apart from them who was asked when.
        b.Entity<NpsAnswer>(e =>
        {
            e.ToTable("nps_answers", Schema("analytics"));
            e.HasIndex(x => x.AnsweredOn);
            e.Property(x => x.Area).HasMaxLength(20);
        });
        b.Entity<NpsPerson>(e =>
        {
            e.ToTable("nps_people", Schema("analytics"));
            e.HasKey(x => x.UserId);
            e.HasOne<User>().WithMany().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Cascade);
        });
        b.Entity<FileView>(e =>
        {
            e.ToTable("file_views", Schema("analytics"));
            e.HasKey(x => new { x.Id, x.ViewedAt });
            e.HasIndex(x => new { x.FileId, x.ViewedAt });
            e.HasIndex(x => new { x.SiteId, x.ViewedAt });
        });
    }
}
