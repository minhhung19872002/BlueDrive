using System;
using System.Collections.Generic;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace BlueDrive.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class BlueSiteSites : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.EnsureSchema(
                name: "site");

            migrationBuilder.CreateTable(
                name: "follows",
                schema: "site",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    user_id = table.Column<Guid>(type: "uuid", nullable: false),
                    target_kind = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    target_id = table.Column<Guid>(type: "uuid", nullable: false),
                    created_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    created_by = table.Column<Guid>(type: "uuid", nullable: true),
                    updated_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    updated_by = table.Column<Guid>(type: "uuid", nullable: true),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    deleted_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_follows", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "navigation_nodes",
                schema: "site",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    area = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    site_id = table.Column<Guid>(type: "uuid", nullable: true),
                    parent_id = table.Column<Guid>(type: "uuid", nullable: true),
                    title = table.Column<string>(type: "character varying(255)", maxLength: 255, nullable: false),
                    title_translations = table.Column<string>(type: "jsonb", nullable: false),
                    url = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: true),
                    target_kind = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    target_id = table.Column<Guid>(type: "uuid", nullable: true),
                    open_in_new_tab = table.Column<bool>(type: "boolean", nullable: false),
                    audiences = table.Column<List<Guid>>(type: "uuid[]", nullable: false),
                    sort_order = table.Column<int>(type: "integer", nullable: false),
                    created_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    created_by = table.Column<Guid>(type: "uuid", nullable: true),
                    updated_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    updated_by = table.Column<Guid>(type: "uuid", nullable: true),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    deleted_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_navigation_nodes", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "site_requests",
                schema: "site",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    requester_id = table.Column<Guid>(type: "uuid", nullable: false),
                    type = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    title = table.Column<string>(type: "character varying(255)", maxLength: 255, nullable: false),
                    url_alias = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    description = table.Column<string>(type: "text", nullable: true),
                    reason = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: true),
                    privacy = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    template_code = table.Column<string>(type: "text", nullable: true),
                    language = table.Column<string>(type: "text", nullable: false),
                    time_zone = table.Column<string>(type: "text", nullable: false),
                    classification_label_id = table.Column<Guid>(type: "uuid", nullable: true),
                    owner_ids = table.Column<List<Guid>>(type: "uuid[]", nullable: false),
                    status = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    decided_by = table.Column<Guid>(type: "uuid", nullable: true),
                    decided_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    decision_note = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: true),
                    site_id = table.Column<Guid>(type: "uuid", nullable: true),
                    created_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    created_by = table.Column<Guid>(type: "uuid", nullable: true),
                    updated_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    updated_by = table.Column<Guid>(type: "uuid", nullable: true),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    deleted_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_site_requests", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "site_templates",
                schema: "site",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: true),
                    code = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    name = table.Column<string>(type: "character varying(255)", maxLength: 255, nullable: false),
                    description = table.Column<string>(type: "text", nullable: false),
                    type = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: true),
                    thumbnail_file_id = table.Column<Guid>(type: "uuid", nullable: true),
                    actions = table.Column<string>(type: "jsonb", nullable: false),
                    version = table.Column<int>(type: "integer", nullable: false),
                    is_built_in = table.Column<bool>(type: "boolean", nullable: false),
                    deleted_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    created_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    created_by = table.Column<Guid>(type: "uuid", nullable: true),
                    updated_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    updated_by = table.Column<Guid>(type: "uuid", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_site_templates", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "sites",
                schema: "site",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    space_id = table.Column<Guid>(type: "uuid", nullable: false),
                    type = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    url_alias = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    previous_aliases = table.Column<List<string>>(type: "text[]", nullable: false),
                    privacy = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    hub_id = table.Column<Guid>(type: "uuid", nullable: true),
                    is_hub = table.Column<bool>(type: "boolean", nullable: false),
                    is_home_site = table.Column<bool>(type: "boolean", nullable: false),
                    is_org_news_site = table.Column<bool>(type: "boolean", nullable: false),
                    home_page_id = table.Column<Guid>(type: "uuid", nullable: true),
                    theme_id = table.Column<Guid>(type: "uuid", nullable: true),
                    logo_file_id = table.Column<Guid>(type: "uuid", nullable: true),
                    header = table.Column<string>(type: "jsonb", nullable: false),
                    footer = table.Column<string>(type: "jsonb", nullable: false),
                    languages = table.Column<string>(type: "jsonb", nullable: false),
                    regional = table.Column<string>(type: "jsonb", nullable: false),
                    template_id = table.Column<Guid>(type: "uuid", nullable: true),
                    lock_state = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    classification_label_id = table.Column<Guid>(type: "uuid", nullable: true),
                    created_from_request_id = table.Column<Guid>(type: "uuid", nullable: true),
                    pages_library_id = table.Column<Guid>(type: "uuid", nullable: false),
                    assets_library_id = table.Column<Guid>(type: "uuid", nullable: true),
                    created_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    created_by = table.Column<Guid>(type: "uuid", nullable: true),
                    updated_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    updated_by = table.Column<Guid>(type: "uuid", nullable: true),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    deleted_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_sites", x => x.id);
                    table.ForeignKey(
                        name: "fk_sites_workspaces_space_id",
                        column: x => x.space_id,
                        principalTable: "workspaces",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "themes",
                schema: "site",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: true),
                    name = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    palette = table.Column<string>(type: "jsonb", nullable: false),
                    is_dark = table.Column<bool>(type: "boolean", nullable: false),
                    hidden = table.Column<bool>(type: "boolean", nullable: false),
                    deleted_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    created_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    created_by = table.Column<Guid>(type: "uuid", nullable: true),
                    updated_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    updated_by = table.Column<Guid>(type: "uuid", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_themes", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "template_applications",
                schema: "site",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    site_id = table.Column<Guid>(type: "uuid", nullable: false),
                    template_id = table.Column<Guid>(type: "uuid", nullable: false),
                    version = table.Column<int>(type: "integer", nullable: false),
                    status = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    log = table.Column<string>(type: "jsonb", nullable: false),
                    created_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    created_by = table.Column<Guid>(type: "uuid", nullable: true),
                    updated_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    updated_by = table.Column<Guid>(type: "uuid", nullable: true),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    deleted_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_template_applications", x => x.id);
                    table.ForeignKey(
                        name: "fk_template_applications_sites_site_id",
                        column: x => x.site_id,
                        principalSchema: "site",
                        principalTable: "sites",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "ix_follows_target_kind_target_id",
                schema: "site",
                table: "follows",
                columns: new[] { "target_kind", "target_id" });

            migrationBuilder.CreateIndex(
                name: "ix_follows_user_id_target_kind_target_id",
                schema: "site",
                table: "follows",
                columns: new[] { "user_id", "target_kind", "target_id" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_navigation_nodes_tenant_id_area_site_id_parent_id_sort_order",
                schema: "site",
                table: "navigation_nodes",
                columns: new[] { "tenant_id", "area", "site_id", "parent_id", "sort_order" });

            migrationBuilder.CreateIndex(
                name: "ix_site_requests_requester_id",
                schema: "site",
                table: "site_requests",
                column: "requester_id");

            migrationBuilder.CreateIndex(
                name: "ix_site_requests_tenant_id_status_created_at",
                schema: "site",
                table: "site_requests",
                columns: new[] { "tenant_id", "status", "created_at" });

            migrationBuilder.CreateIndex(
                name: "ix_site_templates_tenant_id_code",
                schema: "site",
                table: "site_templates",
                columns: new[] { "tenant_id", "code" },
                unique: true,
                filter: "deleted_at IS NULL");

            migrationBuilder.CreateIndex(
                name: "ix_sites_hub_id",
                schema: "site",
                table: "sites",
                column: "hub_id");

            migrationBuilder.CreateIndex(
                name: "ix_sites_news_site",
                schema: "site",
                table: "sites",
                columns: new[] { "tenant_id", "is_org_news_site" });

            migrationBuilder.CreateIndex(
                name: "ix_sites_one_home_site",
                schema: "site",
                table: "sites",
                column: "tenant_id",
                unique: true,
                filter: "is_home_site AND deleted_at IS NULL");

            migrationBuilder.CreateIndex(
                name: "ix_sites_space_id",
                schema: "site",
                table: "sites",
                column: "space_id",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_sites_tenant_id_url_alias",
                schema: "site",
                table: "sites",
                columns: new[] { "tenant_id", "url_alias" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_template_applications_site_id_created_at",
                schema: "site",
                table: "template_applications",
                columns: new[] { "site_id", "created_at" });

            migrationBuilder.CreateIndex(
                name: "ix_themes_tenant_id_name",
                schema: "site",
                table: "themes",
                columns: new[] { "tenant_id", "name" },
                unique: true,
                filter: "deleted_at IS NULL");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "follows",
                schema: "site");

            migrationBuilder.DropTable(
                name: "navigation_nodes",
                schema: "site");

            migrationBuilder.DropTable(
                name: "site_requests",
                schema: "site");

            migrationBuilder.DropTable(
                name: "site_templates",
                schema: "site");

            migrationBuilder.DropTable(
                name: "template_applications",
                schema: "site");

            migrationBuilder.DropTable(
                name: "themes",
                schema: "site");

            migrationBuilder.DropTable(
                name: "sites",
                schema: "site");
        }
    }
}
