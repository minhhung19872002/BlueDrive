using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace BlueDrive.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class JournalPreviousState : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "previous_name",
                table: "change_journal",
                type: "character varying(255)",
                maxLength: 255,
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "previous_parent_id",
                table: "change_journal",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "previous_version_id",
                table: "change_journal",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "previous_workspace_id",
                table: "change_journal",
                type: "uuid",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "previous_name",
                table: "change_journal");

            migrationBuilder.DropColumn(
                name: "previous_parent_id",
                table: "change_journal");

            migrationBuilder.DropColumn(
                name: "previous_version_id",
                table: "change_journal");

            migrationBuilder.DropColumn(
                name: "previous_workspace_id",
                table: "change_journal");
        }
    }
}
