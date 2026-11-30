using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace BlueDrive.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// Step B8d: the audit log stays append-only, with one narrow exception — removing the rows of a tenant BlueID deleted, inside the
    /// transaction of TenantPurger, which sets <c>bluedrive.purge_tenant</c> to that tenant (SET LOCAL). Updates and truncation stay refused.
    /// </summary>
    public partial class TenantPurge : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                CREATE OR REPLACE FUNCTION audit_logs_block_modify() RETURNS trigger LANGUAGE plpgsql AS $$
                BEGIN
                  IF TG_OP = 'DELETE' AND OLD.tenant_id::text = current_setting('bluedrive.purge_tenant', true) THEN
                    RETURN OLD;
                  END IF;
                  RAISE EXCEPTION 'audit_logs là bảng chỉ ghi thêm (append-only), không được sửa/xóa';
                END $$;
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                CREATE OR REPLACE FUNCTION audit_logs_block_modify() RETURNS trigger LANGUAGE plpgsql AS $$
                BEGIN
                  RAISE EXCEPTION 'audit_logs là bảng chỉ ghi thêm (append-only), không được sửa/xóa';
                END $$;
                """);
        }
    }
}
