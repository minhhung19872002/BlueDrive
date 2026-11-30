using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace BlueDrive.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class TenantProvisioning : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateTime>(
                name: "provisioned_at",
                table: "tenants",
                type: "timestamp with time zone",
                nullable: true);

            // Tenants met before step B8b already have their reference data (the start-up seed made it).
            migrationBuilder.Sql("UPDATE tenants SET provisioned_at = created_at;");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "provisioned_at",
                table: "tenants");
        }
    }
}
