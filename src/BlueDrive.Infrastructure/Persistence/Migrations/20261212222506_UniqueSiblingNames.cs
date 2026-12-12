using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace BlueDrive.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// Review C1: two siblings that are not in the trash never share a name (case-insensitive) — two people uploading "Báo cáo.docx"
    /// into one folder at once, or creating "Tài liệu" twice, no longer both succeed. Names that already collide are first made
    /// distinct by suffixing all but the oldest with the start of their id. Expression indexes: not in the EF model.
    /// </summary>
    public partial class UniqueSiblingNames : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                WITH d AS (
                    SELECT id, row_number() OVER (PARTITION BY workspace_id, folder_id, lower(name) ORDER BY created_at, id) AS rn
                    FROM files WHERE NOT is_deleted)
                UPDATE files f
                SET name = regexp_replace(f.name, '(\.[^./]*)?$', '') || ' (' || left(f.id::text, 8) || ')' || coalesce(substring(f.name from '(\.[^./]*)$'), '')
                FROM d WHERE d.id = f.id AND d.rn > 1;

                WITH d AS (
                    SELECT id, row_number() OVER (PARTITION BY workspace_id, parent_id, lower(name) ORDER BY created_at, id) AS rn
                    FROM folders WHERE NOT is_deleted)
                UPDATE folders f
                SET name = f.name || ' (' || left(f.id::text, 8) || ')'
                FROM d WHERE d.id = f.id AND d.rn > 1;

                CREATE UNIQUE INDEX ux_files_sibling_name ON files (workspace_id, folder_id, lower(name)) NULLS NOT DISTINCT WHERE NOT is_deleted;
                CREATE UNIQUE INDEX ux_folders_sibling_name ON folders (workspace_id, parent_id, lower(name)) NULLS NOT DISTINCT WHERE NOT is_deleted;
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                DROP INDEX IF EXISTS ux_files_sibling_name;
                DROP INDEX IF EXISTS ux_folders_sibling_name;
                """);
        }
    }
}
