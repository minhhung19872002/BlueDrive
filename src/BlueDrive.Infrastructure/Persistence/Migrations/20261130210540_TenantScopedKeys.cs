using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace BlueDrive.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class TenantScopedKeys : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropPrimaryKey(
                name: "pk_principals",
                table: "principals");

            migrationBuilder.DropPrimaryKey(
                name: "pk_permission_levels",
                table: "permission_levels");

            migrationBuilder.AddPrimaryKey(
                name: "pk_principals",
                table: "principals",
                columns: new[] { "tenant_id", "id" });

            migrationBuilder.AddPrimaryKey(
                name: "pk_permission_levels",
                table: "permission_levels",
                columns: new[] { "tenant_id", "id" });

            migrationBuilder.CreateIndex(
                name: "ix_principals_id",
                table: "principals",
                column: "id");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropPrimaryKey(
                name: "pk_principals",
                table: "principals");

            migrationBuilder.DropIndex(
                name: "ix_principals_id",
                table: "principals");

            migrationBuilder.DropPrimaryKey(
                name: "pk_permission_levels",
                table: "permission_levels");

            migrationBuilder.AddPrimaryKey(
                name: "pk_principals",
                table: "principals",
                column: "id");

            migrationBuilder.AddPrimaryKey(
                name: "pk_permission_levels",
                table: "permission_levels",
                column: "id");
        }
    }
}
