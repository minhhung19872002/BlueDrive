using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace BlueDrive.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class BlueSitePages : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.EnsureSchema(
                name: "pages");

            migrationBuilder.EnsureSchema(
                name: "analytics");

            migrationBuilder.AddColumn<string>(
                name: "page_approval_flow",
                schema: "site",
                table: "sites",
                type: "jsonb",
                nullable: false,
                defaultValue: "{}");

            // Partitioned by month (spec 5: analytics.page_views); a default partition takes rows of months without their own partition.
            migrationBuilder.Sql("""
                CREATE TABLE analytics.page_views (
                    id uuid NOT NULL,
                    viewed_at timestamp with time zone NOT NULL,
                    page_id uuid NOT NULL,
                    site_id uuid NOT NULL,
                    user_id uuid NULL,
                    device character varying(40) NOT NULL,
                    referrer_kind character varying(20) NULL,
                    duration_bucket integer NULL,
                    CONSTRAINT pk_page_views PRIMARY KEY (id, viewed_at)
                ) PARTITION BY RANGE (viewed_at);
                CREATE TABLE analytics.page_views_default PARTITION OF analytics.page_views DEFAULT;
                """);

            migrationBuilder.CreateTable(
                name: "pages",
                schema: "pages",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    site_id = table.Column<Guid>(type: "uuid", nullable: false),
                    library_id = table.Column<Guid>(type: "uuid", nullable: false),
                    slug = table.Column<string>(type: "character varying(255)", maxLength: 255, nullable: false),
                    title = table.Column<string>(type: "character varying(255)", maxLength: 255, nullable: false),
                    description = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: true),
                    layout = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    content = table.Column<string>(type: "jsonb", nullable: false),
                    status = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    major = table.Column<int>(type: "integer", nullable: false),
                    minor = table.Column<int>(type: "integer", nullable: false),
                    published_version_id = table.Column<Guid>(type: "uuid", nullable: true),
                    published_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    scheduled_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    is_news = table.Column<bool>(type: "boolean", nullable: false),
                    news_kind = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    news_link_url = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: true),
                    boost_order = table.Column<int>(type: "integer", nullable: true),
                    boost_until = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    is_template = table.Column<bool>(type: "boolean", nullable: false),
                    language = table.Column<string>(type: "character varying(10)", maxLength: 10, nullable: false),
                    translation_of_id = table.Column<Guid>(type: "uuid", nullable: true),
                    translation_status = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: true),
                    thumbnail_file_id = table.Column<Guid>(type: "uuid", nullable: true),
                    author_byline = table.Column<string>(type: "jsonb", nullable: false),
                    topic_header = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: true),
                    comments_enabled = table.Column<bool>(type: "boolean", nullable: false),
                    properties = table.Column<string>(type: "jsonb", nullable: false),
                    checked_out_by = table.Column<Guid>(type: "uuid", nullable: true),
                    checked_out_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    created_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    created_by = table.Column<Guid>(type: "uuid", nullable: true),
                    updated_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    updated_by = table.Column<Guid>(type: "uuid", nullable: true),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    deleted_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_pages", x => x.id);
                    table.ForeignKey(
                        name: "fk_pages_sites_site_id",
                        column: x => x.site_id,
                        principalSchema: "site",
                        principalTable: "sites",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "page_approvals",
                schema: "pages",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    page_id = table.Column<Guid>(type: "uuid", nullable: false),
                    version_id = table.Column<Guid>(type: "uuid", nullable: false),
                    requested_by = table.Column<Guid>(type: "uuid", nullable: false),
                    steps = table.Column<string>(type: "jsonb", nullable: false),
                    current_step = table.Column<int>(type: "integer", nullable: false),
                    status = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    publish_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false),
                    created_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    created_by = table.Column<Guid>(type: "uuid", nullable: true),
                    updated_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    updated_by = table.Column<Guid>(type: "uuid", nullable: true),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    deleted_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_page_approvals", x => x.id);
                    table.ForeignKey(
                        name: "fk_page_approvals_pages_page_id",
                        column: x => x.page_id,
                        principalSchema: "pages",
                        principalTable: "pages",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "page_likes",
                schema: "pages",
                columns: table => new
                {
                    page_id = table.Column<Guid>(type: "uuid", nullable: false),
                    user_id = table.Column<Guid>(type: "uuid", nullable: false),
                    created_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_page_likes", x => new { x.page_id, x.user_id });
                    table.ForeignKey(
                        name: "fk_page_likes_pages_page_id",
                        column: x => x.page_id,
                        principalSchema: "pages",
                        principalTable: "pages",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "page_versions",
                schema: "pages",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    page_id = table.Column<Guid>(type: "uuid", nullable: false),
                    major = table.Column<int>(type: "integer", nullable: false),
                    minor = table.Column<int>(type: "integer", nullable: false),
                    title = table.Column<string>(type: "character varying(255)", maxLength: 255, nullable: false),
                    description = table.Column<string>(type: "text", nullable: true),
                    content = table.Column<string>(type: "jsonb", nullable: false),
                    created_by = table.Column<Guid>(type: "uuid", nullable: true),
                    created_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    comment = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_page_versions", x => x.id);
                    table.ForeignKey(
                        name: "fk_page_versions_pages_page_id",
                        column: x => x.page_id,
                        principalSchema: "pages",
                        principalTable: "pages",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "saved_for_later",
                schema: "site",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    user_id = table.Column<Guid>(type: "uuid", nullable: false),
                    page_id = table.Column<Guid>(type: "uuid", nullable: false),
                    created_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    created_by = table.Column<Guid>(type: "uuid", nullable: true),
                    updated_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    updated_by = table.Column<Guid>(type: "uuid", nullable: true),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    deleted_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_saved_for_later", x => x.id);
                    table.ForeignKey(
                        name: "fk_saved_for_later_pages_page_id",
                        column: x => x.page_id,
                        principalSchema: "pages",
                        principalTable: "pages",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "ix_page_approvals_page_id_status",
                schema: "pages",
                table: "page_approvals",
                columns: new[] { "page_id", "status" });

            migrationBuilder.CreateIndex(
                name: "ix_page_versions_page_id_major_minor",
                schema: "pages",
                table: "page_versions",
                columns: new[] { "page_id", "major", "minor" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_page_views_page_id_viewed_at",
                schema: "analytics",
                table: "page_views",
                columns: new[] { "page_id", "viewed_at" });

            migrationBuilder.CreateIndex(
                name: "ix_page_views_site_id_viewed_at",
                schema: "analytics",
                table: "page_views",
                columns: new[] { "site_id", "viewed_at" });

            migrationBuilder.CreateIndex(
                name: "ix_pages_site_id_is_news_published_at",
                schema: "pages",
                table: "pages",
                columns: new[] { "site_id", "is_news", "published_at" });

            migrationBuilder.CreateIndex(
                name: "ix_pages_site_id_slug_language",
                schema: "pages",
                table: "pages",
                columns: new[] { "site_id", "slug", "language" },
                unique: true,
                filter: "deleted_at IS NULL");

            migrationBuilder.CreateIndex(
                name: "ix_pages_status_scheduled_at",
                schema: "pages",
                table: "pages",
                columns: new[] { "status", "scheduled_at" });

            migrationBuilder.CreateIndex(
                name: "ix_pages_translation_of_id",
                schema: "pages",
                table: "pages",
                column: "translation_of_id");

            migrationBuilder.CreateIndex(
                name: "ix_saved_for_later_page_id",
                schema: "site",
                table: "saved_for_later",
                column: "page_id");

            migrationBuilder.CreateIndex(
                name: "ix_saved_for_later_user_id_page_id",
                schema: "site",
                table: "saved_for_later",
                columns: new[] { "user_id", "page_id" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "page_approvals",
                schema: "pages");

            migrationBuilder.DropTable(
                name: "page_likes",
                schema: "pages");

            migrationBuilder.DropTable(
                name: "page_versions",
                schema: "pages");

            migrationBuilder.DropTable(
                name: "page_views",
                schema: "analytics");

            migrationBuilder.DropTable(
                name: "saved_for_later",
                schema: "site");

            migrationBuilder.DropTable(
                name: "pages",
                schema: "pages");

            migrationBuilder.DropColumn(
                name: "page_approval_flow",
                schema: "site",
                table: "sites");
        }
    }
}
