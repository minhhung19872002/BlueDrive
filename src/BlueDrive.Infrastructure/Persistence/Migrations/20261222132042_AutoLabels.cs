using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace BlueDrive.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AutoLabels : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string[]>(
                name: "auto_detectors",
                table: "sensitivity_labels",
                type: "text[]",
                nullable: false,
                defaultValue: new string[0]);

            migrationBuilder.AddColumn<string[]>(
                name: "auto_keywords",
                table: "sensitivity_labels",
                type: "text[]",
                nullable: false,
                defaultValue: new string[0]);

            migrationBuilder.AddColumn<int>(
                name: "auto_min_count",
                table: "sensitivity_labels",
                type: "integer",
                nullable: false,
                defaultValue: 1);

            migrationBuilder.AddColumn<Guid>(
                name: "auto_label_id",
                table: "file_texts",
                type: "uuid",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "auto_detectors",
                table: "sensitivity_labels");

            migrationBuilder.DropColumn(
                name: "auto_keywords",
                table: "sensitivity_labels");

            migrationBuilder.DropColumn(
                name: "auto_min_count",
                table: "sensitivity_labels");

            migrationBuilder.DropColumn(
                name: "auto_label_id",
                table: "file_texts");
        }
    }
}
