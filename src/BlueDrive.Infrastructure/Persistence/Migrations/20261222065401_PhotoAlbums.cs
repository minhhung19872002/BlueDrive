using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace BlueDrive.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class PhotoAlbums : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "photo_albums",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    owner_id = table.Column<Guid>(type: "uuid", nullable: false),
                    name = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    cover_file_id = table.Column<Guid>(type: "uuid", nullable: true),
                    deleted_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    created_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    created_by = table.Column<Guid>(type: "uuid", nullable: true),
                    updated_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    updated_by = table.Column<Guid>(type: "uuid", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_photo_albums", x => x.id);
                    table.ForeignKey(
                        name: "fk_photo_albums_users_owner_id",
                        column: x => x.owner_id,
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "photo_album_grants",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    album_id = table.Column<Guid>(type: "uuid", nullable: false),
                    file_id = table.Column<Guid>(type: "uuid", nullable: false),
                    user_id = table.Column<Guid>(type: "uuid", nullable: false),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_photo_album_grants", x => x.id);
                    table.ForeignKey(
                        name: "fk_photo_album_grants_files_file_id",
                        column: x => x.file_id,
                        principalTable: "files",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "fk_photo_album_grants_photo_albums_album_id",
                        column: x => x.album_id,
                        principalTable: "photo_albums",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "fk_photo_album_grants_users_user_id",
                        column: x => x.user_id,
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "photo_album_items",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    album_id = table.Column<Guid>(type: "uuid", nullable: false),
                    file_id = table.Column<Guid>(type: "uuid", nullable: false),
                    added_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_photo_album_items", x => x.id);
                    table.ForeignKey(
                        name: "fk_photo_album_items_files_file_id",
                        column: x => x.file_id,
                        principalTable: "files",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "fk_photo_album_items_photo_albums_album_id",
                        column: x => x.album_id,
                        principalTable: "photo_albums",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "photo_album_members",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    album_id = table.Column<Guid>(type: "uuid", nullable: false),
                    user_id = table.Column<Guid>(type: "uuid", nullable: false),
                    added_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_photo_album_members", x => x.id);
                    table.ForeignKey(
                        name: "fk_photo_album_members_photo_albums_album_id",
                        column: x => x.album_id,
                        principalTable: "photo_albums",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "fk_photo_album_members_users_user_id",
                        column: x => x.user_id,
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "ix_photo_album_grants_album_id",
                table: "photo_album_grants",
                column: "album_id");

            migrationBuilder.CreateIndex(
                name: "ix_photo_album_grants_album_id_file_id_user_id",
                table: "photo_album_grants",
                columns: new[] { "tenant_id", "album_id", "file_id", "user_id" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_photo_album_grants_file_id",
                table: "photo_album_grants",
                column: "file_id");

            migrationBuilder.CreateIndex(
                name: "ix_photo_album_grants_user_id",
                table: "photo_album_grants",
                column: "user_id");

            migrationBuilder.CreateIndex(
                name: "ix_photo_album_items_album_id",
                table: "photo_album_items",
                column: "album_id");

            migrationBuilder.CreateIndex(
                name: "ix_photo_album_items_album_id_file_id",
                table: "photo_album_items",
                columns: new[] { "tenant_id", "album_id", "file_id" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_photo_album_items_file_id",
                table: "photo_album_items",
                column: "file_id");

            migrationBuilder.CreateIndex(
                name: "ix_photo_album_members_album_id",
                table: "photo_album_members",
                column: "album_id");

            migrationBuilder.CreateIndex(
                name: "ix_photo_album_members_album_id_user_id",
                table: "photo_album_members",
                columns: new[] { "tenant_id", "album_id", "user_id" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_photo_album_members_user_id",
                table: "photo_album_members",
                column: "user_id");

            migrationBuilder.CreateIndex(
                name: "ix_photo_albums_owner_id",
                table: "photo_albums",
                column: "owner_id");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "photo_album_grants");

            migrationBuilder.DropTable(
                name: "photo_album_items");

            migrationBuilder.DropTable(
                name: "photo_album_members");

            migrationBuilder.DropTable(
                name: "photo_albums");
        }
    }
}
