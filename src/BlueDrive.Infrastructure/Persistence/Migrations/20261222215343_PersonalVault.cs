using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace BlueDrive.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class PersonalVault : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "vault_sessions",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    user_id = table.Column<Guid>(type: "uuid", nullable: false),
                    session_id = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    signed_in_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    expires_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_vault_sessions", x => x.id);
                    table.ForeignKey(
                        name: "fk_vault_sessions_users_user_id",
                        column: x => x.user_id,
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "ix_workspaces_owner_id",
                table: "workspaces",
                columns: new[] { "tenant_id", "owner_id" },
                unique: true,
                filter: "type = 'vault'");

            migrationBuilder.CreateIndex(
                name: "ix_vault_sessions_user_id",
                table: "vault_sessions",
                column: "user_id");

            migrationBuilder.CreateIndex(
                name: "ix_vault_sessions_user_id_session_id",
                table: "vault_sessions",
                columns: new[] { "tenant_id", "user_id", "session_id" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "vault_sessions");

            migrationBuilder.DropIndex(
                name: "ix_workspaces_owner_id",
                table: "workspaces");
        }
    }
}
