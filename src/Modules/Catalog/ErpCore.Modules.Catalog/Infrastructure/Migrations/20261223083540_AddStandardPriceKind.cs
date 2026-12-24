using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ErpCore.Modules.Catalog.Infrastructure.Migrations
{
    /// <summary>
    /// The standard price types (GH #775): one nullable column on <c>catalog.price_lists</c>, checked to be cost, sale or wholesale, unique
    /// per company, and never cost and default at once. Additive: every existing list keeps null here, and the start-up step of the catalog
    /// gives each company its three types. The table keeps its row-level policy and grants.
    /// </summary>
    internal partial class AddStandardPriceKind : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "standard_kind",
                schema: "catalog",
                table: "price_lists",
                type: "character varying(16)",
                maxLength: 16,
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "ux_price_lists_tenant_standard_kind",
                schema: "catalog",
                table: "price_lists",
                columns: new[] { "tenant_id", "standard_kind" },
                unique: true,
                filter: "standard_kind IS NOT NULL");

            migrationBuilder.AddCheckConstraint(
                name: "ck_price_lists_cost_not_default",
                schema: "catalog",
                table: "price_lists",
                sql: "NOT (is_default AND standard_kind IS NOT DISTINCT FROM 'cost')");

            migrationBuilder.AddCheckConstraint(
                name: "ck_price_lists_standard_kind",
                schema: "catalog",
                table: "price_lists",
                sql: "standard_kind IN ('cost', 'sale', 'wholesale')");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "ux_price_lists_tenant_standard_kind",
                schema: "catalog",
                table: "price_lists");

            migrationBuilder.DropCheckConstraint(
                name: "ck_price_lists_cost_not_default",
                schema: "catalog",
                table: "price_lists");

            migrationBuilder.DropCheckConstraint(
                name: "ck_price_lists_standard_kind",
                schema: "catalog",
                table: "price_lists");

            migrationBuilder.DropColumn(
                name: "standard_kind",
                schema: "catalog",
                table: "price_lists");
        }
    }
}
