using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace BlueDrive.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class BlueSiteHubs : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "hub_permissions",
                schema: "site",
                columns: table => new
                {
                    hub_site_id = table.Column<Guid>(type: "uuid", nullable: false),
                    principal_id = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_hub_permissions", x => new { x.hub_site_id, x.principal_id });
                    table.ForeignKey(
                        name: "fk_hub_permissions_sites_hub_site_id",
                        column: x => x.hub_site_id,
                        principalSchema: "site",
                        principalTable: "sites",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "ix_sites_tenant_id",
                schema: "site",
                table: "sites",
                column: "tenant_id",
                unique: true,
                filter: "is_home_site AND deleted_at IS NULL");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "hub_permissions",
                schema: "site");

            migrationBuilder.DropIndex(
                name: "ix_sites_tenant_id",
                schema: "site",
                table: "sites");
        }
    }
}
