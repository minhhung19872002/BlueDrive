using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace BlueDrive.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class M365ConnectionCertificate : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateTime>(
                name: "certificate_expires_at",
                table: "m365_connections",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "certificate_thumbprint",
                table: "m365_connections",
                type: "text",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "protected_certificate",
                table: "m365_connections",
                type: "text",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "certificate_expires_at",
                table: "m365_connections");

            migrationBuilder.DropColumn(
                name: "certificate_thumbprint",
                table: "m365_connections");

            migrationBuilder.DropColumn(
                name: "protected_certificate",
                table: "m365_connections");
        }
    }
}
