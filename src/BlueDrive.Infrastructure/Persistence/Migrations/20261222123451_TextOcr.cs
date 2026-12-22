using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace BlueDrive.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class TextOcr : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<bool>(
                name: "needs_ocr",
                table: "file_texts",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.CreateIndex(
                name: "ix_file_texts_extracted_at",
                table: "file_texts",
                column: "extracted_at",
                filter: "needs_ocr");

            // Files stored before text in pictures was read: every picture, and the PDFs in which no text was found (scans).
            migrationBuilder.Sql("""
                UPDATE file_texts t SET needs_ocr = true FROM files f
                WHERE f.id = t.file_id AND (f.extension IN ('png', 'jpg', 'jpeg', 'webp', 'bmp', 'gif', 'tif', 'tiff', 'heic', 'heif')
                                            OR (f.extension = 'pdf' AND length(t.text) < 30));
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "ix_file_texts_extracted_at",
                table: "file_texts");

            migrationBuilder.DropColumn(
                name: "needs_ocr",
                table: "file_texts");
        }
    }
}
