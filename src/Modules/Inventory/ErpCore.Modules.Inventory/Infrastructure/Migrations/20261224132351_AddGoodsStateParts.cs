using ErpCore.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ErpCore.Modules.Inventory.Infrastructure.Migrations
{
    /// <summary>
    /// Goods states in the stock core (plan 58, part A, PR S2): the parts of the balances by state (a new tenant table under row-level
    /// security, without the DELETE privilege), the state of a movement and the company switch, off. It writes no row and changes no
    /// existing one: a balance with no part is all New. The rollback refuses while any part names another state than New, because the
    /// states of that stock would be lost.
    /// </summary>
    internal partial class AddGoodsStateParts : Migration
    {
        /// <summary>New's part has the company's id as its state (<c>StockStateId.BuiltInNew</c>).</summary>
        private const string RefuseDownWithStates = """
            DO $guard$
            BEGIN
              IF EXISTS (SELECT 1 FROM inventory.stock_balance_parts WHERE state_id <> tenant_id) THEN
                RAISE EXCEPTION 'goods are kept apart by state; the states of that stock would be lost'
                  USING ERRCODE = 'restrict_violation';
              END IF;
            END;
            $guard$;
            """;

        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<Guid>(
                name: "state_id",
                schema: "inventory",
                table: "stock_movements",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "use_states",
                schema: "inventory",
                table: "settings",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.CreateTable(
                name: "stock_balance_parts",
                schema: "inventory",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    warehouse_id = table.Column<Guid>(type: "uuid", nullable: false),
                    product_id = table.Column<Guid>(type: "uuid", nullable: false),
                    state_id = table.Column<Guid>(type: "uuid", nullable: false),
                    quantity = table.Column<decimal>(type: "numeric(18,4)", precision: 18, scale: 4, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_stock_balance_parts", x => x.id);
                });

            migrationBuilder.CreateIndex(
                name: "ux_stock_balance_parts_tenant_warehouse_product_state",
                schema: "inventory",
                table: "stock_balance_parts",
                columns: new[] { "tenant_id", "warehouse_id", "product_id", "state_id" },
                unique: true);

            migrationBuilder.Sql(RlsSql.EnableFor("inventory", "stock_balance_parts"));
            migrationBuilder.Sql(RlsSql.GrantApp("inventory", "stock_balance_parts", TablePrivileges.NoDelete));
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(RefuseDownWithStates);

            migrationBuilder.DropTable(
                name: "stock_balance_parts",
                schema: "inventory");

            migrationBuilder.DropColumn(
                name: "state_id",
                schema: "inventory",
                table: "stock_movements");

            migrationBuilder.DropColumn(
                name: "use_states",
                schema: "inventory",
                table: "settings");
        }
    }
}
