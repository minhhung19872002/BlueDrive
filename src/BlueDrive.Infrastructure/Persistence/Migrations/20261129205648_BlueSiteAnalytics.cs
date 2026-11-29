using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace BlueDrive.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class BlueSiteAnalytics : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // Partitioned by month like page_views; daily rows are rebuilt from the raw views by the nightly job (spec 6.9).
            migrationBuilder.Sql("""
                CREATE TABLE analytics.file_views (
                    id uuid NOT NULL,
                    viewed_at timestamp with time zone NOT NULL,
                    file_id uuid NOT NULL,
                    site_id uuid NOT NULL,
                    user_id uuid NULL,
                    CONSTRAINT pk_file_views PRIMARY KEY (id, viewed_at)
                ) PARTITION BY RANGE (viewed_at);
                CREATE TABLE analytics.file_views_default PARTITION OF analytics.file_views DEFAULT;
                CREATE TABLE analytics.daily_site_stats (
                    site_id uuid NOT NULL, day date NOT NULL, views bigint NOT NULL, viewers bigint NOT NULL, mobile_views bigint NOT NULL,
                    read_sum bigint NOT NULL, read_count bigint NOT NULL, PRIMARY KEY (site_id, day));
                CREATE TABLE analytics.daily_site_hours (
                    site_id uuid NOT NULL, day date NOT NULL, hour int NOT NULL, views bigint NOT NULL, PRIMARY KEY (site_id, day, hour));
                CREATE TABLE analytics.daily_page_stats (
                    page_id uuid NOT NULL, day date NOT NULL, site_id uuid NOT NULL, views bigint NOT NULL, viewers bigint NOT NULL, mobile_views bigint NOT NULL,
                    read_sum bigint NOT NULL, read_count bigint NOT NULL, PRIMARY KEY (page_id, day));
                CREATE INDEX ix_daily_page_stats_site_day ON analytics.daily_page_stats (site_id, day);
                CREATE TABLE analytics.daily_file_stats (
                    file_id uuid NOT NULL, day date NOT NULL, site_id uuid NOT NULL, views bigint NOT NULL, viewers bigint NOT NULL, PRIMARY KEY (file_id, day));
                CREATE INDEX ix_daily_file_stats_site_day ON analytics.daily_file_stats (site_id, day);
                """);

            migrationBuilder.CreateIndex(
                name: "ix_file_views_file_id_viewed_at",
                schema: "analytics",
                table: "file_views",
                columns: new[] { "file_id", "viewed_at" });

            migrationBuilder.CreateIndex(
                name: "ix_file_views_site_id_viewed_at",
                schema: "analytics",
                table: "file_views",
                columns: new[] { "site_id", "viewed_at" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("DROP TABLE IF EXISTS analytics.daily_site_stats, analytics.daily_site_hours, analytics.daily_page_stats, analytics.daily_file_stats;");
            migrationBuilder.DropTable(
                name: "file_views",
                schema: "analytics");
        }
    }
}
