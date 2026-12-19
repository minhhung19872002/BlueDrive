using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace BlueDrive.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class SiteColumns : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<Guid>(
                name: "site_column_id",
                table: "library_columns",
                type: "uuid",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "site_columns",
                schema: "schema",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    scope = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    scope_id = table.Column<Guid>(type: "uuid", nullable: true),
                    group = table.Column<string>(type: "character varying(255)", maxLength: 255, nullable: true),
                    definition = table.Column<string>(type: "jsonb", nullable: false),
                    created_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    created_by = table.Column<Guid>(type: "uuid", nullable: true),
                    updated_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    updated_by = table.Column<Guid>(type: "uuid", nullable: true),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    deleted_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_site_columns", x => x.id);
                });

            migrationBuilder.CreateIndex(
                name: "ix_library_columns_site_column_id",
                table: "library_columns",
                column: "site_column_id");

            migrationBuilder.CreateIndex(
                name: "ix_site_columns_scope_scope_id",
                schema: "schema",
                table: "site_columns",
                columns: new[] { "scope", "scope_id" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "site_columns",
                schema: "schema");

            migrationBuilder.DropIndex(
                name: "ix_library_columns_site_column_id",
                table: "library_columns");

            migrationBuilder.DropColumn(
                name: "site_column_id",
                table: "library_columns");
        }
    }
}
