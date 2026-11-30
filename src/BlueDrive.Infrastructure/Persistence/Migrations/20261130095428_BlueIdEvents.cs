using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace BlueDrive.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class BlueIdEvents : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateTime>(
                name: "blue_id_changed_at",
                table: "users",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "blue_id_deleted_at",
                table: "users",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "blueid_revocations",
                columns: table => new
                {
                    kind = table.Column<string>(type: "text", nullable: false),
                    key = table.Column<string>(type: "text", nullable: false),
                    reason = table.Column<string>(type: "text", nullable: false),
                    toe = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_blueid_revocations", x => new { x.kind, x.key });
                });

            migrationBuilder.CreateTable(
                name: "blueid_seen_events",
                columns: table => new
                {
                    jti = table.Column<string>(type: "text", nullable: false),
                    received_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_blueid_seen_events", x => x.jti);
                });

            migrationBuilder.CreateTable(
                name: "blueid_subject_seqs",
                columns: table => new
                {
                    subject_type = table.Column<string>(type: "text", nullable: false),
                    subject_id = table.Column<string>(type: "text", nullable: false),
                    seq = table.Column<long>(type: "bigint", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_blueid_subject_seqs", x => new { x.subject_type, x.subject_id });
                });

            migrationBuilder.CreateIndex(
                name: "ix_blueid_revocations_toe",
                table: "blueid_revocations",
                column: "toe");

            migrationBuilder.CreateIndex(
                name: "ix_blueid_seen_events_received_at",
                table: "blueid_seen_events",
                column: "received_at");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "blueid_revocations");

            migrationBuilder.DropTable(
                name: "blueid_seen_events");

            migrationBuilder.DropTable(
                name: "blueid_subject_seqs");

            migrationBuilder.DropColumn(
                name: "blue_id_changed_at",
                table: "users");

            migrationBuilder.DropColumn(
                name: "blue_id_deleted_at",
                table: "users");
        }
    }
}
