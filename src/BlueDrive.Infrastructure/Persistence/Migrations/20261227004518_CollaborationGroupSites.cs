using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace BlueDrive.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class CollaborationGroupSites : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<bool>(
                name: "allow_guests",
                table: "user_groups",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<bool>(
                name: "collaboration",
                table: "user_groups",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<bool>(
                name: "open_to_organization",
                table: "user_groups",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<DateTime>(
                name: "owners_read_at",
                table: "user_groups",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "removed_at",
                table: "user_groups",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "group_id",
                schema: "site",
                table: "sites",
                type: "uuid",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "ix_sites_group_id",
                schema: "site",
                table: "sites",
                columns: new[] { "tenant_id", "group_id" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "ix_sites_group_id",
                schema: "site",
                table: "sites");

            migrationBuilder.DropColumn(
                name: "allow_guests",
                table: "user_groups");

            migrationBuilder.DropColumn(
                name: "collaboration",
                table: "user_groups");

            migrationBuilder.DropColumn(
                name: "open_to_organization",
                table: "user_groups");

            migrationBuilder.DropColumn(
                name: "owners_read_at",
                table: "user_groups");

            migrationBuilder.DropColumn(
                name: "removed_at",
                table: "user_groups");

            migrationBuilder.DropColumn(
                name: "group_id",
                schema: "site",
                table: "sites");
        }
    }
}
