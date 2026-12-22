using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace BlueDrive.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class OcrDigits : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // Numbers read from pictures before Ocr.Words knew that a 6 comes back as "ó": "202ó" → "2026" (content_vector follows the text).
            migrationBuilder.Sql("""
                UPDATE file_texts SET text = regexp_replace(regexp_replace(regexp_replace(text,
                    '(?<=[0-9])[óÓ](?=[óÓ]*(?:[^[:alpha:]]|$))', '6', 'g'),
                    '(?<=[0-9])[óÓ](?=[óÓ]*(?:[^[:alpha:]]|$))', '6', 'g'),
                    '(?<![[:alpha:]])[óÓ](?=[0-9])', '6', 'g')
                WHERE text ~ '[0-9][óÓ]|[óÓ][0-9]';
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {

        }
    }
}
