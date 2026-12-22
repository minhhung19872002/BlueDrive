using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace BlueDrive.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class PersonalLists : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<Guid>(
                name: "personal_owner_id",
                schema: "site",
                table: "sites",
                type: "uuid",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "ix_sites_personal_owner",
                schema: "site",
                table: "sites",
                columns: new[] { "tenant_id", "personal_owner_id" },
                unique: true,
                filter: "personal_owner_id IS NOT NULL");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "ix_sites_personal_owner",
                schema: "site",
                table: "sites");

            migrationBuilder.DropColumn(
                name: "personal_owner_id",
                schema: "site",
                table: "sites");
        }
    }
}
