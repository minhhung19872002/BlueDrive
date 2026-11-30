using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace BlueDrive.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// Step B7c: the tables written only by hand-written SQL (search documents, daily analytics rows) get tenant_id like every business table:
    /// existing rows belong to the default tenant (StableGuid.Tenant), then the column keeps no default.
    /// </summary>
    public partial class TenantRawTables : Migration
    {
        private static readonly string[] Tables =
        [
            "search.documents",
            "analytics.daily_site_stats",
            "analytics.daily_site_hours",
            "analytics.daily_page_stats",
            "analytics.daily_file_stats",
        ];

        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            foreach (var table in Tables)
            {
                migrationBuilder.Sql($"ALTER TABLE {table} ADD COLUMN tenant_id uuid NOT NULL DEFAULT '0193f000-0000-7000-8000-0000000000a1';");
                migrationBuilder.Sql($"ALTER TABLE {table} ALTER COLUMN tenant_id DROP DEFAULT;");
            }
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            foreach (var table in Tables)
                migrationBuilder.Sql($"ALTER TABLE {table} DROP COLUMN tenant_id;");
        }
    }
}
