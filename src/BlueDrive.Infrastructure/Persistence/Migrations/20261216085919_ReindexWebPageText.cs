using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace BlueDrive.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class ReindexWebPageText : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // Web pages were indexed with their markup and scripts; without their row the backfill job reads them again (SP-262).
            migrationBuilder.Sql("DELETE FROM file_texts t USING files f WHERE f.id = t.file_id AND f.extension IN ('html', 'htm', 'xhtml');");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {

        }
    }
}
