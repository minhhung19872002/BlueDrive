using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace BlueDrive.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class ManagedNavigation : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<Guid>(
                name: "navigation_term_set_id",
                schema: "site",
                table: "sites",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "navigation_url",
                table: "catalog_items",
                type: "character varying(2000)",
                maxLength: 2000,
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "ix_sites_navigation_term_set_id",
                schema: "site",
                table: "sites",
                column: "navigation_term_set_id");

            migrationBuilder.AddForeignKey(
                name: "fk_sites_catalogs_navigation_term_set_id",
                schema: "site",
                table: "sites",
                column: "navigation_term_set_id",
                principalTable: "catalogs",
                principalColumn: "id",
                onDelete: ReferentialAction.SetNull);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "fk_sites_catalogs_navigation_term_set_id",
                schema: "site",
                table: "sites");

            migrationBuilder.DropIndex(
                name: "ix_sites_navigation_term_set_id",
                schema: "site",
                table: "sites");

            migrationBuilder.DropColumn(
                name: "navigation_term_set_id",
                schema: "site",
                table: "sites");

            migrationBuilder.DropColumn(
                name: "navigation_url",
                table: "catalog_items");
        }
    }
}
