using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace BlueDrive.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class HubVisitors : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<bool>(
                name: "accepts_hub_visitors",
                schema: "site",
                table: "sites",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<bool>(
                name: "syncs_hub_visitors",
                schema: "site",
                table: "sites",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.CreateTable(
                name: "hub_visitors",
                schema: "site",
                columns: table => new
                {
                    hub_site_id = table.Column<Guid>(type: "uuid", nullable: false),
                    principal_id = table.Column<Guid>(type: "uuid", nullable: false),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_hub_visitors", x => new { x.hub_site_id, x.principal_id });
                    table.ForeignKey(
                        name: "fk_hub_visitors_sites_hub_site_id",
                        column: x => x.hub_site_id,
                        principalSchema: "site",
                        principalTable: "sites",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "hub_visitors",
                schema: "site");

            migrationBuilder.DropColumn(
                name: "accepts_hub_visitors",
                schema: "site",
                table: "sites");

            migrationBuilder.DropColumn(
                name: "syncs_hub_visitors",
                schema: "site",
                table: "sites");
        }
    }
}
