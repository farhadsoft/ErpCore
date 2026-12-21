using System;
using ErpCore.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ErpCore.Modules.Catalog.Infrastructure.Migrations
{
    /// <inheritdoc />
    internal partial class AddVatRateSettings : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "vat_rate_settings",
                schema: "catalog",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    rate_code = table.Column<string>(type: "character varying(8)", maxLength: 8, nullable: false),
                    is_enabled = table.Column<bool>(type: "boolean", nullable: false),
                    is_default = table.Column<bool>(type: "boolean", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_vat_rate_settings", x => x.id);
                    table.CheckConstraint("ck_vat_rate_settings_default_enabled", "NOT is_default OR is_enabled");
                });

            migrationBuilder.CreateIndex(
                name: "ux_vat_rate_settings_tenant_code",
                schema: "catalog",
                table: "vat_rate_settings",
                columns: new[] { "tenant_id", "rate_code" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ux_vat_rate_settings_tenant_default",
                schema: "catalog",
                table: "vat_rate_settings",
                column: "tenant_id",
                unique: true,
                filter: "is_default");

            // A company switches a rate on or off; its row is updated, never deleted (ADR-0009).
            migrationBuilder.Sql(RlsSql.EnableFor("catalog", "vat_rate_settings"));
            migrationBuilder.Sql(RlsSql.GrantApp("catalog", "vat_rate_settings", TablePrivileges.NoDelete));
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "vat_rate_settings",
                schema: "catalog");
        }
    }
}
