using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace BlueDrive.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class PhotoTimelineIndex : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // OD-009: the photo timeline of a drive reads the newest photos first without sorting them all.
            migrationBuilder.Sql("""
                CREATE INDEX IF NOT EXISTS ix_files_photo_timeline ON files (workspace_id, (COALESCE(taken_at, created_at)) DESC, id DESC)
                WHERE NOT is_deleted AND media_type IN ('image', 'video');
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("DROP INDEX IF EXISTS ix_files_photo_timeline;");
        }
    }
}
