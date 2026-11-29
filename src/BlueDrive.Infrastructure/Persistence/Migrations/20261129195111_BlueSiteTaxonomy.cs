using System;
using System.Collections.Generic;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace BlueDrive.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class BlueSiteTaxonomy : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.EnsureSchema(
                name: "schema");

            migrationBuilder.EnsureSchema(
                name: "taxonomy");

            migrationBuilder.AddColumn<List<Guid>>(
                name: "audiences",
                schema: "pages",
                table: "pages",
                type: "uuid[]",
                nullable: false,
                defaultValueSql: "\'{}\'");

            migrationBuilder.AddColumn<Guid>(
                name: "translator_id",
                schema: "pages",
                table: "pages",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "custom_sort",
                table: "catalogs",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<string>(
                name: "labels",
                table: "catalogs",
                type: "jsonb",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "term_group_id",
                table: "catalogs",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "is_deprecated",
                table: "catalog_items",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<string>(
                name: "labels",
                table: "catalog_items",
                type: "jsonb",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "source_term_id",
                table: "catalog_items",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<List<string>>(
                name: "synonyms",
                table: "catalog_items",
                type: "text[]",
                nullable: false,
                defaultValueSql: "\'{}\'");

            migrationBuilder.CreateTable(
                name: "content_types",
                schema: "schema",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    scope = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    scope_id = table.Column<Guid>(type: "uuid", nullable: true),
                    parent_id = table.Column<Guid>(type: "uuid", nullable: true),
                    name = table.Column<string>(type: "character varying(255)", maxLength: 255, nullable: false),
                    description = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: true),
                    columns = table.Column<string>(type: "jsonb", nullable: false),
                    document_template_file_id = table.Column<Guid>(type: "uuid", nullable: true),
                    version = table.Column<int>(type: "integer", nullable: false),
                    published_version = table.Column<int>(type: "integer", nullable: false),
                    created_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    created_by = table.Column<Guid>(type: "uuid", nullable: true),
                    updated_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    updated_by = table.Column<Guid>(type: "uuid", nullable: true),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    deleted_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_content_types", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "term_groups",
                schema: "taxonomy",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    name = table.Column<string>(type: "character varying(255)", maxLength: 255, nullable: false),
                    description = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: true),
                    manager_ids = table.Column<List<Guid>>(type: "uuid[]", nullable: false,
                defaultValueSql: "\'{}\'"),
                    created_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    created_by = table.Column<Guid>(type: "uuid", nullable: true),
                    updated_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    updated_by = table.Column<Guid>(type: "uuid", nullable: true),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    deleted_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_term_groups", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "content_type_links",
                schema: "schema",
                columns: table => new
                {
                    container_id = table.Column<Guid>(type: "uuid", nullable: false),
                    content_type_id = table.Column<Guid>(type: "uuid", nullable: false),
                    container_kind = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    workspace_id = table.Column<Guid>(type: "uuid", nullable: false),
                    synced_version = table.Column<int>(type: "integer", nullable: false),
                    is_default = table.Column<bool>(type: "boolean", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_content_type_links", x => new { x.container_id, x.content_type_id });
                    table.ForeignKey(
                        name: "fk_content_type_links_content_types_content_type_id",
                        column: x => x.content_type_id,
                        principalSchema: "schema",
                        principalTable: "content_types",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "ix_catalogs_term_group_id",
                table: "catalogs",
                column: "term_group_id");

            migrationBuilder.CreateIndex(
                name: "ix_catalog_items_source_term_id",
                table: "catalog_items",
                column: "source_term_id");

            migrationBuilder.CreateIndex(
                name: "ix_content_type_links_content_type_id",
                schema: "schema",
                table: "content_type_links",
                column: "content_type_id");

            migrationBuilder.CreateIndex(
                name: "ix_content_types_parent_id",
                schema: "schema",
                table: "content_types",
                column: "parent_id");

            migrationBuilder.CreateIndex(
                name: "ix_content_types_scope_scope_id",
                schema: "schema",
                table: "content_types",
                columns: new[] { "scope", "scope_id" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "content_type_links",
                schema: "schema");

            migrationBuilder.DropTable(
                name: "term_groups",
                schema: "taxonomy");

            migrationBuilder.DropTable(
                name: "content_types",
                schema: "schema");

            migrationBuilder.DropIndex(
                name: "ix_catalogs_term_group_id",
                table: "catalogs");

            migrationBuilder.DropIndex(
                name: "ix_catalog_items_source_term_id",
                table: "catalog_items");

            migrationBuilder.DropColumn(
                name: "audiences",
                schema: "pages",
                table: "pages");

            migrationBuilder.DropColumn(
                name: "translator_id",
                schema: "pages",
                table: "pages");

            migrationBuilder.DropColumn(
                name: "custom_sort",
                table: "catalogs");

            migrationBuilder.DropColumn(
                name: "labels",
                table: "catalogs");

            migrationBuilder.DropColumn(
                name: "term_group_id",
                table: "catalogs");

            migrationBuilder.DropColumn(
                name: "is_deprecated",
                table: "catalog_items");

            migrationBuilder.DropColumn(
                name: "labels",
                table: "catalog_items");

            migrationBuilder.DropColumn(
                name: "source_term_id",
                table: "catalog_items");

            migrationBuilder.DropColumn(
                name: "synonyms",
                table: "catalog_items");
        }
    }
}
