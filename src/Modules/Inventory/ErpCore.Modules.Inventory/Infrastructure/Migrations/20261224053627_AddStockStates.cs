using System;
using ErpCore.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ErpCore.Modules.Inventory.Infrastructure.Migrations
{
    /// <summary>
    /// The company's list of the states goods can be in (plan 58, part A, PR S1): one new tenant table under row-level security, without
    /// the DELETE privilege, because a state is deactivated and never deleted. It writes no row and changes no existing one.
    /// </summary>
    internal partial class AddStockStates : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "stock_states",
                schema: "inventory",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    name = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    normalized_name = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    can_be_sold = table.Column<bool>(type: "boolean", nullable: false),
                    is_active = table.Column<bool>(type: "boolean", nullable: false),
                    version = table.Column<int>(type: "integer", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_stock_states", x => x.id);
                    table.CheckConstraint("ck_stock_states_new_fixed", "id <> tenant_id OR (can_be_sold AND is_active AND normalized_name = 'NEW')");
                });

            migrationBuilder.CreateIndex(
                name: "ux_stock_states_tenant_name",
                schema: "inventory",
                table: "stock_states",
                columns: new[] { "tenant_id", "normalized_name" },
                unique: true);

            migrationBuilder.Sql(RlsSql.EnableFor("inventory", "stock_states"));
            migrationBuilder.Sql(RlsSql.GrantApp("inventory", "stock_states", TablePrivileges.NoDelete));
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "stock_states",
                schema: "inventory");
        }
    }
}
