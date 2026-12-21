using System;
using ErpCore.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ErpCore.Modules.Sales.Infrastructure.Migrations
{
    /// <summary>
    /// The company's VAT-status history. One row per recorded change; no backfill, because a company with no row is a VAT
    /// payer, which is what every company is treated as today. Rolling back drops the table; nothing references it.
    /// </summary>
    internal partial class AddVatStatuses : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "vat_statuses",
                schema: "sales",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    effective_from = table.Column<DateOnly>(type: "date", nullable: false),
                    is_vat_payer = table.Column<bool>(type: "boolean", nullable: false),
                    recorded_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    recorded_by = table.Column<Guid>(type: "uuid", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_vat_statuses", x => x.id);
                });

            migrationBuilder.CreateIndex(
                name: "ix_vat_statuses_tenant_id_effective_from",
                schema: "sales",
                table: "vat_statuses",
                columns: new[] { "tenant_id", "effective_from" });

            // Architecture rule 9: tenant_id, policy and grant in the same migration that creates the table. The history is
            // append-only: the app role may read and insert, and the trigger refuses UPDATE, DELETE and TRUNCATE for every role.
            migrationBuilder.Sql(RlsSql.EnableFor("sales", "vat_statuses"));
            migrationBuilder.Sql(RlsSql.GrantApp("sales", "vat_statuses", TablePrivileges.AppendOnly));
            migrationBuilder.Sql(RlsSql.PreventMutation("sales", "vat_statuses"));
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "vat_statuses",
                schema: "sales");
        }
    }
}
