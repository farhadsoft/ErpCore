using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ErpCore.Modules.Sales.Infrastructure.Migrations
{
    /// <summary>
    /// Gives every customer order a number (GH #823). Orders that already exist are numbered here, per company and order-date year, in
    /// creation order: <c>SF/2026/0001</c>. Their version and update time stay. The counter in <c>numbering</c> is not this module's
    /// table: Sales creates it past these numbers when it numbers the first new order of a year.
    /// </summary>
    /// <remarks>
    /// The backfill sets no company: it runs as the migrations role, which <c>DatabaseMigrator</c> requires to bypass row-level security,
    /// and it counts per <c>tenant_id</c>. Under row security the UPDATE would touch no row and raise nothing, so the column is made NOT
    /// NULL after it: that check reads every row, whatever the role sees, and fails the whole migration.
    /// </remarks>
    internal partial class AddOrderNumber : Migration
    {
        // lpad cuts a longer text, so a number past 9999 is written as it is.
        private const string Backfill = """
            UPDATE sales.orders AS o
               SET number = 'SF/' || n.year || '/' || CASE WHEN n.position < 10000 THEN lpad(n.position::text, 4, '0') ELSE n.position::text END
              FROM (SELECT id,
                           lpad(EXTRACT(YEAR FROM order_date)::int::text, 4, '0') AS year,
                           row_number() OVER (PARTITION BY tenant_id, EXTRACT(YEAR FROM order_date) ORDER BY created_at, id) AS position
                      FROM sales.orders) AS n
             WHERE o.id = n.id;
            """;

        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "number",
                schema: "sales",
                table: "orders",
                type: "character varying(32)",
                maxLength: 32,
                nullable: true);

            migrationBuilder.Sql(Backfill);

            migrationBuilder.AlterColumn<string>(
                name: "number",
                schema: "sales",
                table: "orders",
                type: "character varying(32)",
                maxLength: 32,
                nullable: false,
                oldClrType: typeof(string),
                oldType: "character varying(32)",
                oldMaxLength: 32,
                oldNullable: true);

            migrationBuilder.CreateIndex(
                name: "ix_orders_tenant_id_number",
                schema: "sales",
                table: "orders",
                columns: new[] { "tenant_id", "number" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "ix_orders_tenant_id_number",
                schema: "sales",
                table: "orders");

            migrationBuilder.DropColumn(
                name: "number",
                schema: "sales",
                table: "orders");
        }
    }
}
