using System;
using ErpCore.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ErpCore.Modules.Identity.Infrastructure.Migrations
{
    /// <summary>
    /// A member's lowest selling price: <c>membership_selling_limits</c>, under <c>tenant_isolation</c>. Additive and empty: no member is
    /// limited by it, and nothing existing changes.
    /// </summary>
    internal partial class AddMembershipSellingLimits : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "membership_selling_limits",
                schema: "identity",
                columns: table => new
                {
                    membership_id = table.Column<Guid>(type: "uuid", nullable: false),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    price_list_id = table.Column<Guid>(type: "uuid", nullable: true),
                    max_discount_percent = table.Column<decimal>(type: "numeric(5,2)", precision: 5, scale: 2, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_membership_selling_limits", x => x.membership_id);
                    table.CheckConstraint("ck_membership_selling_limits_max_discount_percent", "max_discount_percent BETWEEN 0 AND 100");
                    table.ForeignKey(
                        name: "fk_membership_selling_limits_tenant_memberships_membership_id",
                        column: x => x.membership_id,
                        principalSchema: "identity",
                        principalTable: "tenant_memberships",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.Sql(RlsSql.EnableFor("identity", "membership_selling_limits"));
            migrationBuilder.Sql(RlsSql.GrantApp("identity", "membership_selling_limits", TablePrivileges.ReadWrite));
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "membership_selling_limits",
                schema: "identity");
        }
    }
}
