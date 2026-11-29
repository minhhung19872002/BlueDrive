using System;
using System.Collections.Generic;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace BlueDrive.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class BlueSiteSearch : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // The search index of pages, news and list items (spec 6.8), written by their stores; tokens from SearchText.Tokens.
            migrationBuilder.Sql("""
                CREATE SCHEMA IF NOT EXISTS search;
                CREATE TABLE IF NOT EXISTS search.documents (
                    id uuid PRIMARY KEY,
                    kind varchar(20) NOT NULL,
                    site_id uuid NOT NULL,
                    list_id uuid NULL,
                    title text NOT NULL,
                    body text NULL,
                    url text NOT NULL,
                    author_id uuid NULL,
                    created_by uuid NULL,
                    modified_at timestamptz NOT NULL,
                    language varchar(10) NULL,
                    audiences uuid[] NOT NULL DEFAULT '{}',
                    owner_only boolean NOT NULL DEFAULT false,
                    term_ids uuid[] NOT NULL DEFAULT '{}',
                    tokens tsvector NOT NULL);
                CREATE INDEX IF NOT EXISTS ix_search_documents_tokens ON search.documents USING gin (tokens);
                CREATE INDEX IF NOT EXISTS ix_search_documents_site_kind ON search.documents (site_id, kind);
                CREATE INDEX IF NOT EXISTS ix_search_documents_terms ON search.documents USING gin (term_ids);
                CREATE INDEX IF NOT EXISTS ix_search_documents_modified ON search.documents (modified_at DESC);
                """);
            migrationBuilder.EnsureSchema(
                name: "search");

            migrationBuilder.CreateTable(
                name: "bookmarks",
                schema: "search",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    title = table.Column<string>(type: "character varying(255)", maxLength: 255, nullable: false),
                    url = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: false),
                    description = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                    keywords = table.Column<List<string>>(type: "text[]", nullable: false),
                    audiences = table.Column<List<Guid>>(type: "uuid[]", nullable: false),
                    valid_from = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    valid_to = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    created_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    created_by = table.Column<Guid>(type: "uuid", nullable: true),
                    updated_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    updated_by = table.Column<Guid>(type: "uuid", nullable: true),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    deleted_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_bookmarks", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "verticals",
                schema: "search",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    site_id = table.Column<Guid>(type: "uuid", nullable: true),
                    name = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    kinds = table.Column<List<string>>(type: "text[]", nullable: false),
                    query_template = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    sort_order = table.Column<int>(type: "integer", nullable: false),
                    created_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    created_by = table.Column<Guid>(type: "uuid", nullable: true),
                    updated_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    updated_by = table.Column<Guid>(type: "uuid", nullable: true),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    deleted_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_verticals", x => x.id);
                });

            migrationBuilder.CreateIndex(
                name: "ix_verticals_site_id",
                schema: "search",
                table: "verticals",
                column: "site_id");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("DROP TABLE IF EXISTS search.documents;");
            migrationBuilder.DropTable(
                name: "bookmarks",
                schema: "search");

            migrationBuilder.DropTable(
                name: "verticals",
                schema: "search");
        }
    }
}
