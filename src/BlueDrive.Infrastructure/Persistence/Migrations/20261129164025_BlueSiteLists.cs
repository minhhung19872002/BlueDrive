using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace BlueDrive.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class BlueSiteLists : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.EnsureSchema(
                name: "lists");

            migrationBuilder.AddColumn<string>(
                name: "board_column",
                table: "library_views",
                type: "text",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "calendar_end",
                table: "library_views",
                type: "text",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "calendar_start",
                table: "library_views",
                type: "text",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "card",
                table: "library_views",
                type: "jsonb",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "format",
                table: "library_views",
                type: "jsonb",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "group_by2",
                table: "library_views",
                type: "text",
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "group_descending",
                table: "library_views",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<string>(
                name: "kind",
                table: "library_views",
                type: "character varying(40)",
                maxLength: 40,
                nullable: false,
                defaultValue: "list");

            migrationBuilder.AddColumn<int>(
                name: "sort_order",
                table: "library_views",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<string>(
                name: "totals",
                table: "library_views",
                type: "jsonb",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "currency",
                table: "library_columns",
                type: "character varying(3)",
                maxLength: 3,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "description",
                table: "library_columns",
                type: "character varying(1000)",
                maxLength: 1000,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "format",
                table: "library_columns",
                type: "jsonb",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "formula",
                table: "library_columns",
                type: "character varying(4000)",
                maxLength: 4000,
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "hidden",
                table: "library_columns",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<bool>(
                name: "is_indexed",
                table: "library_columns",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<string>(
                name: "lookup_column",
                table: "library_columns",
                type: "character varying(64)",
                maxLength: 64,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "lookup_delete",
                table: "library_columns",
                type: "character varying(40)",
                maxLength: 40,
                nullable: false,
                defaultValue: "restrict");

            migrationBuilder.AddColumn<string>(
                name: "lookup_extra",
                table: "library_columns",
                type: "jsonb",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "lookup_list_id",
                table: "library_columns",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "multi",
                table: "library_columns",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<string>(
                name: "owner_kind",
                table: "library_columns",
                type: "character varying(40)",
                maxLength: 40,
                nullable: false,
                defaultValue: "library");

            migrationBuilder.AddColumn<string>(
                name: "result_type",
                table: "library_columns",
                type: "character varying(40)",
                maxLength: 40,
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "term_set_id",
                table: "library_columns",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "title_translations",
                table: "library_columns",
                type: "jsonb",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "lists",
                schema: "lists",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    site_id = table.Column<Guid>(type: "uuid", nullable: false),
                    title = table.Column<string>(type: "character varying(255)", maxLength: 255, nullable: false),
                    description = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: true),
                    template = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    settings = table.Column<string>(type: "jsonb", nullable: false),
                    item_count = table.Column<int>(type: "integer", nullable: false),
                    last_item_number = table.Column<int>(type: "integer", nullable: false),
                    created_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    created_by = table.Column<Guid>(type: "uuid", nullable: true),
                    updated_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    updated_by = table.Column<Guid>(type: "uuid", nullable: true),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    deleted_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_lists", x => x.id);
                    table.ForeignKey(
                        name: "fk_lists_sites_site_id",
                        column: x => x.site_id,
                        principalSchema: "site",
                        principalTable: "sites",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "forms",
                schema: "lists",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    list_id = table.Column<Guid>(type: "uuid", nullable: false),
                    content_type_id = table.Column<Guid>(type: "uuid", nullable: true),
                    layout = table.Column<string>(type: "jsonb", nullable: false),
                    created_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    created_by = table.Column<Guid>(type: "uuid", nullable: true),
                    updated_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    updated_by = table.Column<Guid>(type: "uuid", nullable: true),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    deleted_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_forms", x => x.id);
                    table.ForeignKey(
                        name: "fk_forms_lists_list_id",
                        column: x => x.list_id,
                        principalSchema: "lists",
                        principalTable: "lists",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "list_items",
                schema: "lists",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    list_id = table.Column<Guid>(type: "uuid", nullable: false),
                    number = table.Column<int>(type: "integer", nullable: false),
                    values = table.Column<string>(type: "jsonb", nullable: false),
                    published_values = table.Column<string>(type: "jsonb", nullable: true),
                    content_type_id = table.Column<Guid>(type: "uuid", nullable: true),
                    version_major = table.Column<int>(type: "integer", nullable: false),
                    version_minor = table.Column<int>(type: "integer", nullable: false),
                    approval_status = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    created_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    created_by = table.Column<Guid>(type: "uuid", nullable: true),
                    updated_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    updated_by = table.Column<Guid>(type: "uuid", nullable: true),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    deleted_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_list_items", x => x.id);
                    table.ForeignKey(
                        name: "fk_list_items_lists_list_id",
                        column: x => x.list_id,
                        principalSchema: "lists",
                        principalTable: "lists",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "rules",
                schema: "lists",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    list_id = table.Column<Guid>(type: "uuid", nullable: false),
                    trigger = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    condition = table.Column<string>(type: "jsonb", nullable: false),
                    action = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    recipients = table.Column<string>(type: "jsonb", nullable: false),
                    enabled = table.Column<bool>(type: "boolean", nullable: false),
                    owner_user_id = table.Column<Guid>(type: "uuid", nullable: true),
                    name = table.Column<string>(type: "character varying(255)", maxLength: 255, nullable: true),
                    created_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    created_by = table.Column<Guid>(type: "uuid", nullable: true),
                    updated_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    updated_by = table.Column<Guid>(type: "uuid", nullable: true),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    deleted_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_rules", x => x.id);
                    table.ForeignKey(
                        name: "fk_rules_lists_list_id",
                        column: x => x.list_id,
                        principalSchema: "lists",
                        principalTable: "lists",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "attachments",
                schema: "lists",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    item_id = table.Column<Guid>(type: "uuid", nullable: false),
                    file_name = table.Column<string>(type: "character varying(255)", maxLength: 255, nullable: false),
                    content_type = table.Column<string>(type: "character varying(255)", maxLength: 255, nullable: false),
                    size_bytes = table.Column<long>(type: "bigint", nullable: false),
                    storage_key = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: false),
                    is_encrypted = table.Column<bool>(type: "boolean", nullable: false),
                    wrapped_key = table.Column<string>(type: "text", nullable: true),
                    created_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    created_by = table.Column<Guid>(type: "uuid", nullable: true),
                    updated_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    updated_by = table.Column<Guid>(type: "uuid", nullable: true),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    deleted_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_attachments", x => x.id);
                    table.ForeignKey(
                        name: "fk_attachments_list_items_item_id",
                        column: x => x.item_id,
                        principalSchema: "lists",
                        principalTable: "list_items",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "list_item_versions",
                schema: "lists",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    item_id = table.Column<Guid>(type: "uuid", nullable: false),
                    major = table.Column<int>(type: "integer", nullable: false),
                    minor = table.Column<int>(type: "integer", nullable: false),
                    values = table.Column<string>(type: "jsonb", nullable: false),
                    modified_by = table.Column<Guid>(type: "uuid", nullable: true),
                    modified_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_list_item_versions", x => x.id);
                    table.ForeignKey(
                        name: "fk_list_item_versions_list_items_item_id",
                        column: x => x.item_id,
                        principalSchema: "lists",
                        principalTable: "list_items",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "rule_firings",
                schema: "lists",
                columns: table => new
                {
                    rule_id = table.Column<Guid>(type: "uuid", nullable: false),
                    item_id = table.Column<Guid>(type: "uuid", nullable: false),
                    day = table.Column<DateOnly>(type: "date", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_rule_firings", x => new { x.rule_id, x.item_id, x.day });
                    table.ForeignKey(
                        name: "fk_rule_firings_rules_rule_id",
                        column: x => x.rule_id,
                        principalSchema: "lists",
                        principalTable: "rules",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "ix_attachments_item_id",
                schema: "lists",
                table: "attachments",
                column: "item_id");

            migrationBuilder.CreateIndex(
                name: "ix_forms_list_id_content_type_id",
                schema: "lists",
                table: "forms",
                columns: new[] { "list_id", "content_type_id" },
                unique: true,
                filter: "deleted_at IS NULL");

            migrationBuilder.CreateIndex(
                name: "ix_list_item_versions_item_id_major_minor",
                schema: "lists",
                table: "list_item_versions",
                columns: new[] { "item_id", "major", "minor" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_list_items_list_id_approval_status",
                schema: "lists",
                table: "list_items",
                columns: new[] { "list_id", "approval_status" });

            migrationBuilder.CreateIndex(
                name: "ix_list_items_list_id_id",
                schema: "lists",
                table: "list_items",
                columns: new[] { "list_id", "id" });

            migrationBuilder.CreateIndex(
                name: "ix_list_items_list_id_number",
                schema: "lists",
                table: "list_items",
                columns: new[] { "list_id", "number" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_lists_site_id",
                schema: "lists",
                table: "lists",
                column: "site_id");

            migrationBuilder.CreateIndex(
                name: "ix_rules_list_id_trigger",
                schema: "lists",
                table: "rules",
                columns: new[] { "list_id", "trigger" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "attachments",
                schema: "lists");

            migrationBuilder.DropTable(
                name: "forms",
                schema: "lists");

            migrationBuilder.DropTable(
                name: "list_item_versions",
                schema: "lists");

            migrationBuilder.DropTable(
                name: "rule_firings",
                schema: "lists");

            migrationBuilder.DropTable(
                name: "list_items",
                schema: "lists");

            migrationBuilder.DropTable(
                name: "rules",
                schema: "lists");

            migrationBuilder.DropTable(
                name: "lists",
                schema: "lists");

            migrationBuilder.DropColumn(
                name: "board_column",
                table: "library_views");

            migrationBuilder.DropColumn(
                name: "calendar_end",
                table: "library_views");

            migrationBuilder.DropColumn(
                name: "calendar_start",
                table: "library_views");

            migrationBuilder.DropColumn(
                name: "card",
                table: "library_views");

            migrationBuilder.DropColumn(
                name: "format",
                table: "library_views");

            migrationBuilder.DropColumn(
                name: "group_by2",
                table: "library_views");

            migrationBuilder.DropColumn(
                name: "group_descending",
                table: "library_views");

            migrationBuilder.DropColumn(
                name: "kind",
                table: "library_views");

            migrationBuilder.DropColumn(
                name: "sort_order",
                table: "library_views");

            migrationBuilder.DropColumn(
                name: "totals",
                table: "library_views");

            migrationBuilder.DropColumn(
                name: "currency",
                table: "library_columns");

            migrationBuilder.DropColumn(
                name: "description",
                table: "library_columns");

            migrationBuilder.DropColumn(
                name: "format",
                table: "library_columns");

            migrationBuilder.DropColumn(
                name: "formula",
                table: "library_columns");

            migrationBuilder.DropColumn(
                name: "hidden",
                table: "library_columns");

            migrationBuilder.DropColumn(
                name: "is_indexed",
                table: "library_columns");

            migrationBuilder.DropColumn(
                name: "lookup_column",
                table: "library_columns");

            migrationBuilder.DropColumn(
                name: "lookup_delete",
                table: "library_columns");

            migrationBuilder.DropColumn(
                name: "lookup_extra",
                table: "library_columns");

            migrationBuilder.DropColumn(
                name: "lookup_list_id",
                table: "library_columns");

            migrationBuilder.DropColumn(
                name: "multi",
                table: "library_columns");

            migrationBuilder.DropColumn(
                name: "owner_kind",
                table: "library_columns");

            migrationBuilder.DropColumn(
                name: "result_type",
                table: "library_columns");

            migrationBuilder.DropColumn(
                name: "term_set_id",
                table: "library_columns");

            migrationBuilder.DropColumn(
                name: "title_translations",
                table: "library_columns");
        }
    }
}
