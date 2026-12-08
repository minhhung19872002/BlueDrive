using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace BlueDrive.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class ListViewSecondSort : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "sort_by2",
                table: "library_views",
                type: "text",
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "sort_descending2",
                table: "library_views",
                type: "boolean",
                nullable: false,
                defaultValue: false);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "sort_by2",
                table: "library_views");

            migrationBuilder.DropColumn(
                name: "sort_descending2",
                table: "library_views");
        }
    }
}
