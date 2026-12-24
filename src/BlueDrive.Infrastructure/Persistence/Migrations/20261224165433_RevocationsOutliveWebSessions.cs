using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace BlueDrive.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class RevocationsOutliveWebSessions : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateTime>(
                name: "recorded_at",
                table: "blueid_revocations",
                type: "timestamp with time zone",
                nullable: false,
                defaultValueSql: "now()");

            migrationBuilder.CreateIndex(
                name: "ix_blueid_revocations_recorded_at",
                table: "blueid_revocations",
                column: "recorded_at");

            // Revocations used to be kept 75 minutes, so those of people disabled or without a licence today are gone, while a web session
            // of theirs may live on: revoked again. A sign-in from now on is good.
            migrationBuilder.Sql("""
                INSERT INTO blueid_revocations (kind, key, reason, toe)
                SELECT 'user', id::text, CASE WHEN is_active THEN 'policy' ELSE 'user_disabled' END, now()
                FROM users WHERE from_blue_id AND (NOT is_active OR cardinality(licenses) = 0)
                ON CONFLICT (kind, key) DO NOTHING
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "ix_blueid_revocations_recorded_at",
                table: "blueid_revocations");

            migrationBuilder.DropColumn(
                name: "recorded_at",
                table: "blueid_revocations");
        }
    }
}
