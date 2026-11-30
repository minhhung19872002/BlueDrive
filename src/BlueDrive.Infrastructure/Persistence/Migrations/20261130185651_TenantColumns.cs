using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace BlueDrive.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class TenantColumns : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "ix_users_username",
                table: "users");

            migrationBuilder.DropIndex(
                name: "ix_user_groups_name",
                table: "user_groups");

            migrationBuilder.DropIndex(
                name: "ix_user_favorites_user_id_item_type_item_id",
                table: "user_favorites");

            migrationBuilder.DropIndex(
                name: "ix_support_tickets_code",
                table: "support_tickets");

            migrationBuilder.DropIndex(
                name: "ix_sensitivity_labels_name",
                table: "sensitivity_labels");

            migrationBuilder.DropIndex(
                name: "ix_security_incidents_code",
                table: "security_incidents");

            migrationBuilder.DropIndex(
                name: "ix_saved_for_later_user_id_page_id",
                schema: "site",
                table: "saved_for_later");

            migrationBuilder.DropIndex(
                name: "ix_roles_code",
                table: "roles");

            migrationBuilder.DropIndex(
                name: "ix_recent_items_user_id_item_id",
                table: "recent_items");

            migrationBuilder.DropIndex(
                name: "ix_personal_drives_user_id",
                table: "personal_drives");

            migrationBuilder.DropIndex(
                name: "ix_permission_levels_code",
                table: "permission_levels");

            migrationBuilder.DropIndex(
                name: "ix_pages_site_id_slug_language",
                schema: "pages",
                table: "pages");

            migrationBuilder.DropIndex(
                name: "ix_page_versions_page_id_major_minor",
                schema: "pages",
                table: "page_versions");

            migrationBuilder.DropIndex(
                name: "ix_organizations_code",
                table: "organizations");

            migrationBuilder.DropIndex(
                name: "ix_org_asset_libraries_library_id",
                schema: "site",
                table: "org_asset_libraries");

            migrationBuilder.DropIndex(
                name: "ix_list_items_list_id_number",
                schema: "lists",
                table: "list_items");

            migrationBuilder.DropIndex(
                name: "ix_list_item_versions_item_id_major_minor",
                schema: "lists",
                table: "list_item_versions");

            migrationBuilder.DropIndex(
                name: "ix_library_columns_library_id_key",
                table: "library_columns");

            migrationBuilder.DropIndex(
                name: "ix_forms_list_id_content_type_id",
                schema: "lists",
                table: "forms");

            migrationBuilder.DropIndex(
                name: "ix_follows_user_id_target_kind_target_id",
                schema: "site",
                table: "follows");

            migrationBuilder.DropIndex(
                name: "ix_file_versions_file_id_version_no",
                table: "file_versions");

            migrationBuilder.DropIndex(
                name: "ix_custom_web_parts_key_version",
                schema: "site",
                table: "custom_web_parts");

            migrationBuilder.DropIndex(
                name: "ix_catalogs_code",
                table: "catalogs");

            migrationBuilder.DropIndex(
                name: "ix_catalog_items_catalog_id_code",
                table: "catalog_items");

            migrationBuilder.AddColumn<Guid>(
                name: "tenant_id",
                table: "workspaces",
                type: "uuid",
                nullable: false,
                defaultValue: new Guid("0193f000-0000-7000-8000-0000000000a1"));

            migrationBuilder.AddColumn<Guid>(
                name: "tenant_id",
                table: "workspace_members",
                type: "uuid",
                nullable: false,
                defaultValue: new Guid("0193f000-0000-7000-8000-0000000000a1"));

            migrationBuilder.AddColumn<Guid>(
                name: "tenant_id",
                table: "workspace_group_members",
                type: "uuid",
                nullable: false,
                defaultValue: new Guid("0193f000-0000-7000-8000-0000000000a1"));

            migrationBuilder.AddColumn<Guid>(
                name: "tenant_id",
                table: "users",
                type: "uuid",
                nullable: false,
                defaultValue: new Guid("0193f000-0000-7000-8000-0000000000a1"));

            migrationBuilder.AddColumn<Guid>(
                name: "tenant_id",
                table: "user_sessions",
                type: "uuid",
                nullable: false,
                defaultValue: new Guid("0193f000-0000-7000-8000-0000000000a1"));

            migrationBuilder.AddColumn<Guid>(
                name: "tenant_id",
                table: "user_roles",
                type: "uuid",
                nullable: false,
                defaultValue: new Guid("0193f000-0000-7000-8000-0000000000a1"));

            migrationBuilder.AddColumn<Guid>(
                name: "tenant_id",
                table: "user_groups",
                type: "uuid",
                nullable: false,
                defaultValue: new Guid("0193f000-0000-7000-8000-0000000000a1"));

            migrationBuilder.AddColumn<Guid>(
                name: "tenant_id",
                table: "user_group_members",
                type: "uuid",
                nullable: false,
                defaultValue: new Guid("0193f000-0000-7000-8000-0000000000a1"));

            migrationBuilder.AddColumn<Guid>(
                name: "tenant_id",
                table: "user_favorites",
                type: "uuid",
                nullable: false,
                defaultValue: new Guid("0193f000-0000-7000-8000-0000000000a1"));

            migrationBuilder.AddColumn<Guid>(
                name: "tenant_id",
                table: "ticket_events",
                type: "uuid",
                nullable: false,
                defaultValue: new Guid("0193f000-0000-7000-8000-0000000000a1"));

            migrationBuilder.AddColumn<Guid>(
                name: "tenant_id",
                table: "system_announcements",
                type: "uuid",
                nullable: false,
                defaultValue: new Guid("0193f000-0000-7000-8000-0000000000a1"));

            migrationBuilder.AddColumn<Guid>(
                name: "tenant_id",
                table: "support_tickets",
                type: "uuid",
                nullable: false,
                defaultValue: new Guid("0193f000-0000-7000-8000-0000000000a1"));

            migrationBuilder.AddColumn<Guid>(
                name: "tenant_id",
                table: "space_groups",
                type: "uuid",
                nullable: false,
                defaultValue: new Guid("0193f000-0000-7000-8000-0000000000a1"));

            migrationBuilder.AddColumn<Guid>(
                name: "tenant_id",
                table: "space_group_members",
                type: "uuid",
                nullable: false,
                defaultValue: new Guid("0193f000-0000-7000-8000-0000000000a1"));

            migrationBuilder.AddColumn<Guid>(
                name: "tenant_id",
                table: "shortcuts",
                type: "uuid",
                nullable: false,
                defaultValue: new Guid("0193f000-0000-7000-8000-0000000000a1"));

            migrationBuilder.AddColumn<Guid>(
                name: "tenant_id",
                table: "shares",
                type: "uuid",
                nullable: false,
                defaultValue: new Guid("0193f000-0000-7000-8000-0000000000a1"));

            migrationBuilder.AddColumn<Guid>(
                name: "tenant_id",
                table: "share_links",
                type: "uuid",
                nullable: false,
                defaultValue: new Guid("0193f000-0000-7000-8000-0000000000a1"));

            migrationBuilder.AddColumn<Guid>(
                name: "tenant_id",
                table: "share_link_members",
                type: "uuid",
                nullable: false,
                defaultValue: new Guid("0193f000-0000-7000-8000-0000000000a1"));

            migrationBuilder.AddColumn<Guid>(
                name: "tenant_id",
                table: "sensitivity_labels",
                type: "uuid",
                nullable: false,
                defaultValue: new Guid("0193f000-0000-7000-8000-0000000000a1"));

            migrationBuilder.AddColumn<Guid>(
                name: "tenant_id",
                table: "security_incidents",
                type: "uuid",
                nullable: false,
                defaultValue: new Guid("0193f000-0000-7000-8000-0000000000a1"));

            migrationBuilder.AddColumn<Guid>(
                name: "tenant_id",
                table: "securables",
                type: "uuid",
                nullable: false,
                defaultValue: new Guid("0193f000-0000-7000-8000-0000000000a1"));

            migrationBuilder.AddColumn<Guid>(
                name: "tenant_id",
                table: "scope_grants",
                type: "uuid",
                nullable: false,
                defaultValue: new Guid("0193f000-0000-7000-8000-0000000000a1"));

            migrationBuilder.AddColumn<Guid>(
                name: "tenant_id",
                table: "saved_searches",
                type: "uuid",
                nullable: false,
                defaultValue: new Guid("0193f000-0000-7000-8000-0000000000a1"));

            migrationBuilder.AddColumn<Guid>(
                name: "tenant_id",
                schema: "lists",
                table: "rule_firings",
                type: "uuid",
                nullable: false,
                defaultValue: new Guid("0193f000-0000-7000-8000-0000000000a1"));

            migrationBuilder.AddColumn<Guid>(
                name: "tenant_id",
                table: "roles",
                type: "uuid",
                nullable: false,
                defaultValue: new Guid("0193f000-0000-7000-8000-0000000000a1"));

            migrationBuilder.AddColumn<Guid>(
                name: "tenant_id",
                table: "role_permissions",
                type: "uuid",
                nullable: false,
                defaultValue: new Guid("0193f000-0000-7000-8000-0000000000a1"));

            migrationBuilder.AddColumn<Guid>(
                name: "tenant_id",
                table: "retention_policies",
                type: "uuid",
                nullable: false,
                defaultValue: new Guid("0193f000-0000-7000-8000-0000000000a1"));

            migrationBuilder.AddColumn<Guid>(
                name: "tenant_id",
                table: "resource_permissions",
                type: "uuid",
                nullable: false,
                defaultValue: new Guid("0193f000-0000-7000-8000-0000000000a1"));

            migrationBuilder.AddColumn<Guid>(
                name: "tenant_id",
                table: "report_jobs",
                type: "uuid",
                nullable: false,
                defaultValue: new Guid("0193f000-0000-7000-8000-0000000000a1"));

            migrationBuilder.AddColumn<Guid>(
                name: "tenant_id",
                table: "refresh_tokens",
                type: "uuid",
                nullable: false,
                defaultValue: new Guid("0193f000-0000-7000-8000-0000000000a1"));

            migrationBuilder.AddColumn<Guid>(
                name: "tenant_id",
                table: "recent_items",
                type: "uuid",
                nullable: false,
                defaultValue: new Guid("0193f000-0000-7000-8000-0000000000a1"));

            migrationBuilder.AddColumn<Guid>(
                name: "tenant_id",
                table: "principals",
                type: "uuid",
                nullable: false,
                defaultValue: new Guid("0193f000-0000-7000-8000-0000000000a1"));

            migrationBuilder.AddColumn<Guid>(
                name: "tenant_id",
                table: "principal_memberships",
                type: "uuid",
                nullable: false,
                defaultValue: new Guid("0193f000-0000-7000-8000-0000000000a1"));

            migrationBuilder.AddColumn<Guid>(
                name: "tenant_id",
                table: "personal_drives",
                type: "uuid",
                nullable: false,
                defaultValue: new Guid("0193f000-0000-7000-8000-0000000000a1"));

            migrationBuilder.AddColumn<Guid>(
                name: "tenant_id",
                table: "permission_levels",
                type: "uuid",
                nullable: false,
                defaultValue: new Guid("0193f000-0000-7000-8000-0000000000a1"));

            migrationBuilder.AddColumn<Guid>(
                name: "tenant_id",
                table: "password_reset_tokens",
                type: "uuid",
                nullable: false,
                defaultValue: new Guid("0193f000-0000-7000-8000-0000000000a1"));

            migrationBuilder.AddColumn<Guid>(
                name: "tenant_id",
                table: "password_histories",
                type: "uuid",
                nullable: false,
                defaultValue: new Guid("0193f000-0000-7000-8000-0000000000a1"));

            migrationBuilder.AddColumn<Guid>(
                name: "tenant_id",
                schema: "analytics",
                table: "page_views",
                type: "uuid",
                nullable: false,
                defaultValue: new Guid("0193f000-0000-7000-8000-0000000000a1"));

            migrationBuilder.AddColumn<Guid>(
                name: "tenant_id",
                schema: "pages",
                table: "page_versions",
                type: "uuid",
                nullable: false,
                defaultValue: new Guid("0193f000-0000-7000-8000-0000000000a1"));

            migrationBuilder.AddColumn<Guid>(
                name: "tenant_id",
                schema: "pages",
                table: "page_likes",
                type: "uuid",
                nullable: false,
                defaultValue: new Guid("0193f000-0000-7000-8000-0000000000a1"));

            migrationBuilder.AddColumn<Guid>(
                name: "tenant_id",
                table: "ownership_transfers",
                type: "uuid",
                nullable: false,
                defaultValue: new Guid("0193f000-0000-7000-8000-0000000000a1"));

            migrationBuilder.AddColumn<Guid>(
                name: "tenant_id",
                table: "organizations",
                type: "uuid",
                nullable: false,
                defaultValue: new Guid("0193f000-0000-7000-8000-0000000000a1"));

            migrationBuilder.AddColumn<Guid>(
                name: "tenant_id",
                table: "offboarding_records",
                type: "uuid",
                nullable: false,
                defaultValue: new Guid("0193f000-0000-7000-8000-0000000000a1"));

            migrationBuilder.AddColumn<Guid>(
                name: "tenant_id",
                table: "oauth_authorization_codes",
                type: "uuid",
                nullable: false,
                defaultValue: new Guid("0193f000-0000-7000-8000-0000000000a1"));

            migrationBuilder.AddColumn<Guid>(
                name: "tenant_id",
                table: "notifications",
                type: "uuid",
                nullable: false,
                defaultValue: new Guid("0193f000-0000-7000-8000-0000000000a1"));

            migrationBuilder.AddColumn<Guid>(
                name: "tenant_id",
                table: "membership_versions",
                type: "uuid",
                nullable: false,
                defaultValue: new Guid("0193f000-0000-7000-8000-0000000000a1"));

            migrationBuilder.AddColumn<Guid>(
                name: "tenant_id",
                schema: "lists",
                table: "list_item_versions",
                type: "uuid",
                nullable: false,
                defaultValue: new Guid("0193f000-0000-7000-8000-0000000000a1"));

            migrationBuilder.AddColumn<Guid>(
                name: "tenant_id",
                table: "library_views",
                type: "uuid",
                nullable: false,
                defaultValue: new Guid("0193f000-0000-7000-8000-0000000000a1"));

            migrationBuilder.AddColumn<Guid>(
                name: "tenant_id",
                table: "library_templates",
                type: "uuid",
                nullable: false,
                defaultValue: new Guid("0193f000-0000-7000-8000-0000000000a1"));

            migrationBuilder.AddColumn<Guid>(
                name: "tenant_id",
                table: "library_settings",
                type: "uuid",
                nullable: false,
                defaultValue: new Guid("0193f000-0000-7000-8000-0000000000a1"));

            migrationBuilder.AddColumn<Guid>(
                name: "tenant_id",
                table: "library_columns",
                type: "uuid",
                nullable: false,
                defaultValue: new Guid("0193f000-0000-7000-8000-0000000000a1"));

            migrationBuilder.AddColumn<Guid>(
                name: "tenant_id",
                table: "libraries",
                type: "uuid",
                nullable: false,
                defaultValue: new Guid("0193f000-0000-7000-8000-0000000000a1"));

            migrationBuilder.AddColumn<Guid>(
                name: "tenant_id",
                table: "legal_holds",
                type: "uuid",
                nullable: false,
                defaultValue: new Guid("0193f000-0000-7000-8000-0000000000a1"));

            migrationBuilder.AddColumn<Guid>(
                name: "tenant_id",
                table: "incident_events",
                type: "uuid",
                nullable: false,
                defaultValue: new Guid("0193f000-0000-7000-8000-0000000000a1"));

            migrationBuilder.AddColumn<Guid>(
                name: "tenant_id",
                schema: "site",
                table: "hub_permissions",
                type: "uuid",
                nullable: false,
                defaultValue: new Guid("0193f000-0000-7000-8000-0000000000a1"));

            migrationBuilder.AddColumn<Guid>(
                name: "tenant_id",
                table: "guests",
                type: "uuid",
                nullable: false,
                defaultValue: new Guid("0193f000-0000-7000-8000-0000000000a1"));

            migrationBuilder.AddColumn<Guid>(
                name: "tenant_id",
                table: "guest_otps",
                type: "uuid",
                nullable: false,
                defaultValue: new Guid("0193f000-0000-7000-8000-0000000000a1"));

            migrationBuilder.AddColumn<Guid>(
                name: "tenant_id",
                table: "group_roles",
                type: "uuid",
                nullable: false,
                defaultValue: new Guid("0193f000-0000-7000-8000-0000000000a1"));

            migrationBuilder.AddColumn<Guid>(
                name: "tenant_id",
                table: "group_nestings",
                type: "uuid",
                nullable: false,
                defaultValue: new Guid("0193f000-0000-7000-8000-0000000000a1"));

            migrationBuilder.AddColumn<Guid>(
                name: "tenant_id",
                table: "folders",
                type: "uuid",
                nullable: false,
                defaultValue: new Guid("0193f000-0000-7000-8000-0000000000a1"));

            migrationBuilder.AddColumn<Guid>(
                name: "tenant_id",
                table: "folder_column_defaults",
                type: "uuid",
                nullable: false,
                defaultValue: new Guid("0193f000-0000-7000-8000-0000000000a1"));

            migrationBuilder.AddColumn<Guid>(
                name: "tenant_id",
                table: "files",
                type: "uuid",
                nullable: false,
                defaultValue: new Guid("0193f000-0000-7000-8000-0000000000a1"));

            migrationBuilder.AddColumn<Guid>(
                name: "tenant_id",
                schema: "analytics",
                table: "file_views",
                type: "uuid",
                nullable: false,
                defaultValue: new Guid("0193f000-0000-7000-8000-0000000000a1"));

            migrationBuilder.AddColumn<Guid>(
                name: "tenant_id",
                table: "file_versions",
                type: "uuid",
                nullable: false,
                defaultValue: new Guid("0193f000-0000-7000-8000-0000000000a1"));

            migrationBuilder.AddColumn<Guid>(
                name: "tenant_id",
                table: "file_texts",
                type: "uuid",
                nullable: false,
                defaultValue: new Guid("0193f000-0000-7000-8000-0000000000a1"));

            migrationBuilder.AddColumn<Guid>(
                name: "tenant_id",
                table: "file_column_values",
                type: "uuid",
                nullable: false,
                defaultValue: new Guid("0193f000-0000-7000-8000-0000000000a1"));

            migrationBuilder.AddColumn<Guid>(
                name: "tenant_id",
                table: "file_catalog_items",
                type: "uuid",
                nullable: false,
                defaultValue: new Guid("0193f000-0000-7000-8000-0000000000a1"));

            migrationBuilder.AddColumn<Guid>(
                name: "tenant_id",
                schema: "lists",
                table: "event_registrations",
                type: "uuid",
                nullable: false,
                defaultValue: new Guid("0193f000-0000-7000-8000-0000000000a1"));

            migrationBuilder.AddColumn<Guid>(
                name: "tenant_id",
                table: "emergency_accesses",
                type: "uuid",
                nullable: false,
                defaultValue: new Guid("0193f000-0000-7000-8000-0000000000a1"));

            migrationBuilder.AddColumn<Guid>(
                name: "tenant_id",
                table: "devices",
                type: "uuid",
                nullable: false,
                defaultValue: new Guid("0193f000-0000-7000-8000-0000000000a1"));

            migrationBuilder.AddColumn<Guid>(
                name: "tenant_id",
                schema: "schema",
                table: "content_type_links",
                type: "uuid",
                nullable: false,
                defaultValue: new Guid("0193f000-0000-7000-8000-0000000000a1"));

            migrationBuilder.AddColumn<Guid>(
                name: "tenant_id",
                table: "comments",
                type: "uuid",
                nullable: false,
                defaultValue: new Guid("0193f000-0000-7000-8000-0000000000a1"));

            migrationBuilder.AddColumn<Guid>(
                name: "tenant_id",
                table: "change_journal",
                type: "uuid",
                nullable: false,
                defaultValue: new Guid("0193f000-0000-7000-8000-0000000000a1"));

            migrationBuilder.AddColumn<Guid>(
                name: "tenant_id",
                table: "catalogs",
                type: "uuid",
                nullable: false,
                defaultValue: new Guid("0193f000-0000-7000-8000-0000000000a1"));

            migrationBuilder.AddColumn<Guid>(
                name: "tenant_id",
                table: "catalog_items",
                type: "uuid",
                nullable: false,
                defaultValue: new Guid("0193f000-0000-7000-8000-0000000000a1"));

            migrationBuilder.AddColumn<Guid>(
                name: "tenant_id",
                table: "audit_logs",
                type: "uuid",
                nullable: false,
                defaultValue: new Guid("0193f000-0000-7000-8000-0000000000a1"));

            migrationBuilder.AddColumn<Guid>(
                name: "tenant_id",
                table: "alerts",
                type: "uuid",
                nullable: false,
                defaultValue: new Guid("0193f000-0000-7000-8000-0000000000a1"));

            migrationBuilder.AddColumn<Guid>(
                name: "tenant_id",
                table: "acl_scopes",
                type: "uuid",
                nullable: false,
                defaultValue: new Guid("0193f000-0000-7000-8000-0000000000a1"));

            migrationBuilder.AddColumn<Guid>(
                name: "tenant_id",
                table: "acl_entries",
                type: "uuid",
                nullable: false,
                defaultValue: new Guid("0193f000-0000-7000-8000-0000000000a1"));

            migrationBuilder.AddColumn<Guid>(
                name: "tenant_id",
                table: "access_requests",
                type: "uuid",
                nullable: false,
                defaultValue: new Guid("0193f000-0000-7000-8000-0000000000a1"));

            migrationBuilder.CreateIndex(
                name: "ix_users_username",
                table: "users",
                columns: new[] { "tenant_id", "username" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_user_groups_name",
                table: "user_groups",
                columns: new[] { "tenant_id", "name" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_user_favorites_user_id_item_type_item_id",
                table: "user_favorites",
                columns: new[] { "tenant_id", "user_id", "item_type", "item_id" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_support_tickets_code",
                table: "support_tickets",
                columns: new[] { "tenant_id", "code" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_sensitivity_labels_name",
                table: "sensitivity_labels",
                columns: new[] { "tenant_id", "name" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_security_incidents_code",
                table: "security_incidents",
                columns: new[] { "tenant_id", "code" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_saved_for_later_user_id_page_id",
                schema: "site",
                table: "saved_for_later",
                columns: new[] { "tenant_id", "user_id", "page_id" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_roles_code",
                table: "roles",
                columns: new[] { "tenant_id", "code" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_recent_items_user_id_item_id",
                table: "recent_items",
                columns: new[] { "tenant_id", "user_id", "item_id" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_personal_drives_user_id",
                table: "personal_drives",
                columns: new[] { "tenant_id", "user_id" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_permission_levels_code",
                table: "permission_levels",
                columns: new[] { "tenant_id", "code" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_pages_site_id_slug_language",
                schema: "pages",
                table: "pages",
                columns: new[] { "tenant_id", "site_id", "slug", "language" },
                unique: true,
                filter: "deleted_at IS NULL");

            migrationBuilder.CreateIndex(
                name: "ix_page_versions_page_id",
                schema: "pages",
                table: "page_versions",
                column: "page_id");

            migrationBuilder.CreateIndex(
                name: "ix_page_versions_page_id_major_minor",
                schema: "pages",
                table: "page_versions",
                columns: new[] { "tenant_id", "page_id", "major", "minor" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_organizations_code",
                table: "organizations",
                columns: new[] { "tenant_id", "code" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_org_asset_libraries_library_id",
                schema: "site",
                table: "org_asset_libraries",
                columns: new[] { "tenant_id", "library_id" },
                unique: true,
                filter: "deleted_at IS NULL");

            migrationBuilder.CreateIndex(
                name: "ix_list_items_list_id_number",
                schema: "lists",
                table: "list_items",
                columns: new[] { "tenant_id", "list_id", "number" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_list_item_versions_item_id",
                schema: "lists",
                table: "list_item_versions",
                column: "item_id");

            migrationBuilder.CreateIndex(
                name: "ix_list_item_versions_item_id_major_minor",
                schema: "lists",
                table: "list_item_versions",
                columns: new[] { "tenant_id", "item_id", "major", "minor" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_library_columns_library_id_key",
                table: "library_columns",
                columns: new[] { "tenant_id", "library_id", "key" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_forms_list_id",
                schema: "lists",
                table: "forms",
                column: "list_id");

            migrationBuilder.CreateIndex(
                name: "ix_forms_list_id_content_type_id",
                schema: "lists",
                table: "forms",
                columns: new[] { "tenant_id", "list_id", "content_type_id" },
                unique: true,
                filter: "deleted_at IS NULL");

            migrationBuilder.CreateIndex(
                name: "ix_follows_user_id_target_kind_target_id",
                schema: "site",
                table: "follows",
                columns: new[] { "tenant_id", "user_id", "target_kind", "target_id" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_file_versions_file_id",
                table: "file_versions",
                column: "file_id");

            migrationBuilder.CreateIndex(
                name: "ix_file_versions_file_id_version_no",
                table: "file_versions",
                columns: new[] { "tenant_id", "file_id", "version_no" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_custom_web_parts_key_version",
                schema: "site",
                table: "custom_web_parts",
                columns: new[] { "tenant_id", "key", "version" },
                unique: true,
                filter: "deleted_at IS NULL");

            migrationBuilder.CreateIndex(
                name: "ix_catalogs_code",
                table: "catalogs",
                columns: new[] { "tenant_id", "code" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_catalog_items_catalog_id",
                table: "catalog_items",
                column: "catalog_id");

            migrationBuilder.CreateIndex(
                name: "ix_catalog_items_catalog_id_code",
                table: "catalog_items",
                columns: new[] { "tenant_id", "catalog_id", "code" },
                unique: true);

            // Rows stored before tenants belong to the default tenant (StableGuid.Tenant, set above); new rows always name their tenant,
            // so the columns keep no default: a hand-written INSERT that forgets tenant_id fails instead of landing in the default tenant.
            foreach (var table in new[]
            {
                "workspaces",
                "workspace_members",
                "workspace_group_members",
                "users",
                "user_sessions",
                "user_roles",
                "user_groups",
                "user_group_members",
                "user_favorites",
                "ticket_events",
                "system_announcements",
                "support_tickets",
                "space_groups",
                "space_group_members",
                "shortcuts",
                "shares",
                "share_links",
                "share_link_members",
                "sensitivity_labels",
                "security_incidents",
                "securables",
                "scope_grants",
                "saved_searches",
                "lists.rule_firings",
                "roles",
                "role_permissions",
                "retention_policies",
                "resource_permissions",
                "report_jobs",
                "refresh_tokens",
                "recent_items",
                "principals",
                "principal_memberships",
                "personal_drives",
                "permission_levels",
                "password_reset_tokens",
                "password_histories",
                "analytics.page_views",
                "pages.page_versions",
                "pages.page_likes",
                "ownership_transfers",
                "organizations",
                "offboarding_records",
                "oauth_authorization_codes",
                "notifications",
                "membership_versions",
                "lists.list_item_versions",
                "library_views",
                "library_templates",
                "library_settings",
                "library_columns",
                "libraries",
                "legal_holds",
                "incident_events",
                "site.hub_permissions",
                "guests",
                "guest_otps",
                "group_roles",
                "group_nestings",
                "folders",
                "folder_column_defaults",
                "files",
                "analytics.file_views",
                "file_versions",
                "file_texts",
                "file_column_values",
                "file_catalog_items",
                "lists.event_registrations",
                "emergency_accesses",
                "devices",
                "schema.content_type_links",
                "comments",
                "change_journal",
                "catalogs",
                "catalog_items",
                "audit_logs",
                "alerts",
                "acl_scopes",
                "acl_entries",
                "access_requests",
            })
                migrationBuilder.Sql($"ALTER TABLE {table} ALTER COLUMN tenant_id DROP DEFAULT;");

            // Step B7a seeded the default tenant under another id; the permission model's id (StableGuid.Tenant) is the one kept.
            migrationBuilder.Sql("DELETE FROM tenants WHERE id = '00000000-0000-7000-8000-0000000000d1';");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "ix_users_username",
                table: "users");

            migrationBuilder.DropIndex(
                name: "ix_user_groups_name",
                table: "user_groups");

            migrationBuilder.DropIndex(
                name: "ix_user_favorites_user_id_item_type_item_id",
                table: "user_favorites");

            migrationBuilder.DropIndex(
                name: "ix_support_tickets_code",
                table: "support_tickets");

            migrationBuilder.DropIndex(
                name: "ix_sensitivity_labels_name",
                table: "sensitivity_labels");

            migrationBuilder.DropIndex(
                name: "ix_security_incidents_code",
                table: "security_incidents");

            migrationBuilder.DropIndex(
                name: "ix_saved_for_later_user_id_page_id",
                schema: "site",
                table: "saved_for_later");

            migrationBuilder.DropIndex(
                name: "ix_roles_code",
                table: "roles");

            migrationBuilder.DropIndex(
                name: "ix_recent_items_user_id_item_id",
                table: "recent_items");

            migrationBuilder.DropIndex(
                name: "ix_personal_drives_user_id",
                table: "personal_drives");

            migrationBuilder.DropIndex(
                name: "ix_permission_levels_code",
                table: "permission_levels");

            migrationBuilder.DropIndex(
                name: "ix_pages_site_id_slug_language",
                schema: "pages",
                table: "pages");

            migrationBuilder.DropIndex(
                name: "ix_page_versions_page_id",
                schema: "pages",
                table: "page_versions");

            migrationBuilder.DropIndex(
                name: "ix_page_versions_page_id_major_minor",
                schema: "pages",
                table: "page_versions");

            migrationBuilder.DropIndex(
                name: "ix_organizations_code",
                table: "organizations");

            migrationBuilder.DropIndex(
                name: "ix_org_asset_libraries_library_id",
                schema: "site",
                table: "org_asset_libraries");

            migrationBuilder.DropIndex(
                name: "ix_list_items_list_id_number",
                schema: "lists",
                table: "list_items");

            migrationBuilder.DropIndex(
                name: "ix_list_item_versions_item_id",
                schema: "lists",
                table: "list_item_versions");

            migrationBuilder.DropIndex(
                name: "ix_list_item_versions_item_id_major_minor",
                schema: "lists",
                table: "list_item_versions");

            migrationBuilder.DropIndex(
                name: "ix_library_columns_library_id_key",
                table: "library_columns");

            migrationBuilder.DropIndex(
                name: "ix_forms_list_id",
                schema: "lists",
                table: "forms");

            migrationBuilder.DropIndex(
                name: "ix_forms_list_id_content_type_id",
                schema: "lists",
                table: "forms");

            migrationBuilder.DropIndex(
                name: "ix_follows_user_id_target_kind_target_id",
                schema: "site",
                table: "follows");

            migrationBuilder.DropIndex(
                name: "ix_file_versions_file_id",
                table: "file_versions");

            migrationBuilder.DropIndex(
                name: "ix_file_versions_file_id_version_no",
                table: "file_versions");

            migrationBuilder.DropIndex(
                name: "ix_custom_web_parts_key_version",
                schema: "site",
                table: "custom_web_parts");

            migrationBuilder.DropIndex(
                name: "ix_catalogs_code",
                table: "catalogs");

            migrationBuilder.DropIndex(
                name: "ix_catalog_items_catalog_id",
                table: "catalog_items");

            migrationBuilder.DropIndex(
                name: "ix_catalog_items_catalog_id_code",
                table: "catalog_items");

            migrationBuilder.DropColumn(
                name: "tenant_id",
                table: "workspaces");

            migrationBuilder.DropColumn(
                name: "tenant_id",
                table: "workspace_members");

            migrationBuilder.DropColumn(
                name: "tenant_id",
                table: "workspace_group_members");

            migrationBuilder.DropColumn(
                name: "tenant_id",
                table: "users");

            migrationBuilder.DropColumn(
                name: "tenant_id",
                table: "user_sessions");

            migrationBuilder.DropColumn(
                name: "tenant_id",
                table: "user_roles");

            migrationBuilder.DropColumn(
                name: "tenant_id",
                table: "user_groups");

            migrationBuilder.DropColumn(
                name: "tenant_id",
                table: "user_group_members");

            migrationBuilder.DropColumn(
                name: "tenant_id",
                table: "user_favorites");

            migrationBuilder.DropColumn(
                name: "tenant_id",
                table: "ticket_events");

            migrationBuilder.DropColumn(
                name: "tenant_id",
                table: "system_announcements");

            migrationBuilder.DropColumn(
                name: "tenant_id",
                table: "support_tickets");

            migrationBuilder.DropColumn(
                name: "tenant_id",
                table: "space_groups");

            migrationBuilder.DropColumn(
                name: "tenant_id",
                table: "space_group_members");

            migrationBuilder.DropColumn(
                name: "tenant_id",
                table: "shortcuts");

            migrationBuilder.DropColumn(
                name: "tenant_id",
                table: "shares");

            migrationBuilder.DropColumn(
                name: "tenant_id",
                table: "share_links");

            migrationBuilder.DropColumn(
                name: "tenant_id",
                table: "share_link_members");

            migrationBuilder.DropColumn(
                name: "tenant_id",
                table: "sensitivity_labels");

            migrationBuilder.DropColumn(
                name: "tenant_id",
                table: "security_incidents");

            migrationBuilder.DropColumn(
                name: "tenant_id",
                table: "securables");

            migrationBuilder.DropColumn(
                name: "tenant_id",
                table: "scope_grants");

            migrationBuilder.DropColumn(
                name: "tenant_id",
                table: "saved_searches");

            migrationBuilder.DropColumn(
                name: "tenant_id",
                schema: "lists",
                table: "rule_firings");

            migrationBuilder.DropColumn(
                name: "tenant_id",
                table: "roles");

            migrationBuilder.DropColumn(
                name: "tenant_id",
                table: "role_permissions");

            migrationBuilder.DropColumn(
                name: "tenant_id",
                table: "retention_policies");

            migrationBuilder.DropColumn(
                name: "tenant_id",
                table: "resource_permissions");

            migrationBuilder.DropColumn(
                name: "tenant_id",
                table: "report_jobs");

            migrationBuilder.DropColumn(
                name: "tenant_id",
                table: "refresh_tokens");

            migrationBuilder.DropColumn(
                name: "tenant_id",
                table: "recent_items");

            migrationBuilder.DropColumn(
                name: "tenant_id",
                table: "principals");

            migrationBuilder.DropColumn(
                name: "tenant_id",
                table: "principal_memberships");

            migrationBuilder.DropColumn(
                name: "tenant_id",
                table: "personal_drives");

            migrationBuilder.DropColumn(
                name: "tenant_id",
                table: "permission_levels");

            migrationBuilder.DropColumn(
                name: "tenant_id",
                table: "password_reset_tokens");

            migrationBuilder.DropColumn(
                name: "tenant_id",
                table: "password_histories");

            migrationBuilder.DropColumn(
                name: "tenant_id",
                schema: "analytics",
                table: "page_views");

            migrationBuilder.DropColumn(
                name: "tenant_id",
                schema: "pages",
                table: "page_versions");

            migrationBuilder.DropColumn(
                name: "tenant_id",
                schema: "pages",
                table: "page_likes");

            migrationBuilder.DropColumn(
                name: "tenant_id",
                table: "ownership_transfers");

            migrationBuilder.DropColumn(
                name: "tenant_id",
                table: "organizations");

            migrationBuilder.DropColumn(
                name: "tenant_id",
                table: "offboarding_records");

            migrationBuilder.DropColumn(
                name: "tenant_id",
                table: "oauth_authorization_codes");

            migrationBuilder.DropColumn(
                name: "tenant_id",
                table: "notifications");

            migrationBuilder.DropColumn(
                name: "tenant_id",
                table: "membership_versions");

            migrationBuilder.DropColumn(
                name: "tenant_id",
                schema: "lists",
                table: "list_item_versions");

            migrationBuilder.DropColumn(
                name: "tenant_id",
                table: "library_views");

            migrationBuilder.DropColumn(
                name: "tenant_id",
                table: "library_templates");

            migrationBuilder.DropColumn(
                name: "tenant_id",
                table: "library_settings");

            migrationBuilder.DropColumn(
                name: "tenant_id",
                table: "library_columns");

            migrationBuilder.DropColumn(
                name: "tenant_id",
                table: "libraries");

            migrationBuilder.DropColumn(
                name: "tenant_id",
                table: "legal_holds");

            migrationBuilder.DropColumn(
                name: "tenant_id",
                table: "incident_events");

            migrationBuilder.DropColumn(
                name: "tenant_id",
                schema: "site",
                table: "hub_permissions");

            migrationBuilder.DropColumn(
                name: "tenant_id",
                table: "guests");

            migrationBuilder.DropColumn(
                name: "tenant_id",
                table: "guest_otps");

            migrationBuilder.DropColumn(
                name: "tenant_id",
                table: "group_roles");

            migrationBuilder.DropColumn(
                name: "tenant_id",
                table: "group_nestings");

            migrationBuilder.DropColumn(
                name: "tenant_id",
                table: "folders");

            migrationBuilder.DropColumn(
                name: "tenant_id",
                table: "folder_column_defaults");

            migrationBuilder.DropColumn(
                name: "tenant_id",
                table: "files");

            migrationBuilder.DropColumn(
                name: "tenant_id",
                schema: "analytics",
                table: "file_views");

            migrationBuilder.DropColumn(
                name: "tenant_id",
                table: "file_versions");

            migrationBuilder.DropColumn(
                name: "tenant_id",
                table: "file_texts");

            migrationBuilder.DropColumn(
                name: "tenant_id",
                table: "file_column_values");

            migrationBuilder.DropColumn(
                name: "tenant_id",
                table: "file_catalog_items");

            migrationBuilder.DropColumn(
                name: "tenant_id",
                schema: "lists",
                table: "event_registrations");

            migrationBuilder.DropColumn(
                name: "tenant_id",
                table: "emergency_accesses");

            migrationBuilder.DropColumn(
                name: "tenant_id",
                table: "devices");

            migrationBuilder.DropColumn(
                name: "tenant_id",
                schema: "schema",
                table: "content_type_links");

            migrationBuilder.DropColumn(
                name: "tenant_id",
                table: "comments");

            migrationBuilder.DropColumn(
                name: "tenant_id",
                table: "change_journal");

            migrationBuilder.DropColumn(
                name: "tenant_id",
                table: "catalogs");

            migrationBuilder.DropColumn(
                name: "tenant_id",
                table: "catalog_items");

            migrationBuilder.DropColumn(
                name: "tenant_id",
                table: "audit_logs");

            migrationBuilder.DropColumn(
                name: "tenant_id",
                table: "alerts");

            migrationBuilder.DropColumn(
                name: "tenant_id",
                table: "acl_scopes");

            migrationBuilder.DropColumn(
                name: "tenant_id",
                table: "acl_entries");

            migrationBuilder.DropColumn(
                name: "tenant_id",
                table: "access_requests");

            migrationBuilder.CreateIndex(
                name: "ix_users_username",
                table: "users",
                column: "username",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_user_groups_name",
                table: "user_groups",
                column: "name",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_user_favorites_user_id_item_type_item_id",
                table: "user_favorites",
                columns: new[] { "user_id", "item_type", "item_id" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_support_tickets_code",
                table: "support_tickets",
                column: "code",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_sensitivity_labels_name",
                table: "sensitivity_labels",
                column: "name",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_security_incidents_code",
                table: "security_incidents",
                column: "code",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_saved_for_later_user_id_page_id",
                schema: "site",
                table: "saved_for_later",
                columns: new[] { "user_id", "page_id" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_roles_code",
                table: "roles",
                column: "code",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_recent_items_user_id_item_id",
                table: "recent_items",
                columns: new[] { "user_id", "item_id" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_personal_drives_user_id",
                table: "personal_drives",
                column: "user_id",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_permission_levels_code",
                table: "permission_levels",
                column: "code",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_pages_site_id_slug_language",
                schema: "pages",
                table: "pages",
                columns: new[] { "site_id", "slug", "language" },
                unique: true,
                filter: "deleted_at IS NULL");

            migrationBuilder.CreateIndex(
                name: "ix_page_versions_page_id_major_minor",
                schema: "pages",
                table: "page_versions",
                columns: new[] { "page_id", "major", "minor" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_organizations_code",
                table: "organizations",
                column: "code",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_org_asset_libraries_library_id",
                schema: "site",
                table: "org_asset_libraries",
                column: "library_id",
                unique: true,
                filter: "deleted_at IS NULL");

            migrationBuilder.CreateIndex(
                name: "ix_list_items_list_id_number",
                schema: "lists",
                table: "list_items",
                columns: new[] { "list_id", "number" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_list_item_versions_item_id_major_minor",
                schema: "lists",
                table: "list_item_versions",
                columns: new[] { "item_id", "major", "minor" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_library_columns_library_id_key",
                table: "library_columns",
                columns: new[] { "library_id", "key" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_forms_list_id_content_type_id",
                schema: "lists",
                table: "forms",
                columns: new[] { "list_id", "content_type_id" },
                unique: true,
                filter: "deleted_at IS NULL");

            migrationBuilder.CreateIndex(
                name: "ix_follows_user_id_target_kind_target_id",
                schema: "site",
                table: "follows",
                columns: new[] { "user_id", "target_kind", "target_id" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_file_versions_file_id_version_no",
                table: "file_versions",
                columns: new[] { "file_id", "version_no" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_custom_web_parts_key_version",
                schema: "site",
                table: "custom_web_parts",
                columns: new[] { "key", "version" },
                unique: true,
                filter: "deleted_at IS NULL");

            migrationBuilder.CreateIndex(
                name: "ix_catalogs_code",
                table: "catalogs",
                column: "code",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_catalog_items_catalog_id_code",
                table: "catalog_items",
                columns: new[] { "catalog_id", "code" },
                unique: true);
        }
    }
}
