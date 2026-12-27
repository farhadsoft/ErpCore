using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ErpCore.Modules.Parties.Infrastructure.Migrations
{
    /// <summary>
    /// The retail buyer of a shop: a nullable <c>retail_warehouse_id</c> on <c>parties.parties</c>, at most one record per company and
    /// warehouse, and only a customer may carry it. Additive: every existing party has none. The table's row-level policy covers the
    /// column. No key into the inventory schema: the warehouse is checked through its contract.
    /// </summary>
    internal partial class AddRetailBuyer : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<Guid>(
                name: "retail_warehouse_id",
                schema: "parties",
                table: "parties",
                type: "uuid",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "ux_parties_tenant_retail_warehouse",
                schema: "parties",
                table: "parties",
                columns: new[] { "tenant_id", "retail_warehouse_id" },
                unique: true,
                filter: "retail_warehouse_id IS NOT NULL");

            migrationBuilder.AddCheckConstraint(
                name: "ck_parties_retail_buyer_is_customer",
                schema: "parties",
                table: "parties",
                sql: "retail_warehouse_id IS NULL OR is_customer");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "ux_parties_tenant_retail_warehouse",
                schema: "parties",
                table: "parties");

            migrationBuilder.DropCheckConstraint(
                name: "ck_parties_retail_buyer_is_customer",
                schema: "parties",
                table: "parties");

            migrationBuilder.DropColumn(
                name: "retail_warehouse_id",
                schema: "parties",
                table: "parties");
        }
    }
}
