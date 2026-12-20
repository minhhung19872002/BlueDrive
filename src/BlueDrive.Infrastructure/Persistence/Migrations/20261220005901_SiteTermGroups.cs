using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace BlueDrive.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class SiteTermGroups : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<Guid>(
                name: "site_id",
                schema: "taxonomy",
                table: "term_groups",
                type: "uuid",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "ix_term_groups_site_id",
                schema: "taxonomy",
                table: "term_groups",
                columns: new[] { "tenant_id", "site_id" },
                unique: true,
                filter: "site_id IS NOT NULL AND deleted_at IS NULL");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "ix_term_groups_site_id",
                schema: "taxonomy",
                table: "term_groups");

            migrationBuilder.DropColumn(
                name: "site_id",
                schema: "taxonomy",
                table: "term_groups");
        }
    }
}
