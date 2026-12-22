using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace BlueDrive.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class SearchAnswers : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AlterColumn<string>(
                name: "description",
                schema: "search",
                table: "bookmarks",
                type: "character varying(4000)",
                maxLength: 4000,
                nullable: true,
                oldClrType: typeof(string),
                oldType: "character varying(1000)",
                oldMaxLength: 1000,
                oldNullable: true);

            migrationBuilder.AddColumn<string>(
                name: "kind",
                schema: "search",
                table: "bookmarks",
                type: "character varying(20)",
                maxLength: 20,
                nullable: false,
                defaultValue: "bookmark");

            migrationBuilder.AddColumn<string>(
                name: "stands_for",
                schema: "search",
                table: "bookmarks",
                type: "character varying(255)",
                maxLength: 255,
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "kind",
                schema: "search",
                table: "bookmarks");

            migrationBuilder.DropColumn(
                name: "stands_for",
                schema: "search",
                table: "bookmarks");

            migrationBuilder.AlterColumn<string>(
                name: "description",
                schema: "search",
                table: "bookmarks",
                type: "character varying(1000)",
                maxLength: 1000,
                nullable: true,
                oldClrType: typeof(string),
                oldType: "character varying(4000)",
                oldMaxLength: 4000,
                oldNullable: true);
        }
    }
}
