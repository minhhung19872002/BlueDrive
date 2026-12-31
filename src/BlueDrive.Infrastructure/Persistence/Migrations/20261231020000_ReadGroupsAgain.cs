using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace BlueDrive.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class ReadGroupsAgain : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // Collaboration groups made before BlueDrive knew them were passed over and the delta does not repeat them; without
            // its token the next round lists every group (P-DRIVE-24).
            migrationBuilder.Sql("DELETE FROM blueid_delta_tokens WHERE kind = 'groups';");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {

        }
    }
}
