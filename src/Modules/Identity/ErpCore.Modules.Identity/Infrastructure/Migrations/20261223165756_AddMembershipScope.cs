using System;
using ErpCore.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ErpCore.Modules.Identity.Infrastructure.Migrations
{
    /// <summary>
    /// A member's limit to some warehouses (GH #620): <c>membership_scopes</c> and <c>membership_locations</c>, both under
    /// <c>tenant_isolation</c>. Additive and empty: no member is limited by it, and nothing existing changes.
    /// </summary>
    internal partial class AddMembershipScope : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "membership_scopes",
                schema: "identity",
                columns: table => new
                {
                    membership_id = table.Column<Guid>(type: "uuid", nullable: false),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    restrict_locations = table.Column<bool>(type: "boolean", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_membership_scopes", x => x.membership_id);
                    table.ForeignKey(
                        name: "fk_membership_scopes_tenant_memberships_membership_id",
                        column: x => x.membership_id,
                        principalSchema: "identity",
                        principalTable: "tenant_memberships",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "membership_locations",
                schema: "identity",
                columns: table => new
                {
                    membership_id = table.Column<Guid>(type: "uuid", nullable: false),
                    warehouse_id = table.Column<Guid>(type: "uuid", nullable: false),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_membership_locations", x => new { x.membership_id, x.warehouse_id });
                    table.ForeignKey(
                        name: "fk_membership_locations_membership_scopes_membership_id",
                        column: x => x.membership_id,
                        principalSchema: "identity",
                        principalTable: "membership_scopes",
                        principalColumn: "membership_id",
                        onDelete: ReferentialAction.Cascade);
                });

            foreach (var table in new[] { "membership_scopes", "membership_locations" })
            {
                migrationBuilder.Sql(RlsSql.EnableFor("identity", table));
                migrationBuilder.Sql(RlsSql.GrantApp("identity", table, TablePrivileges.ReadWrite));
            }
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "membership_locations",
                schema: "identity");

            migrationBuilder.DropTable(
                name: "membership_scopes",
                schema: "identity");
        }
    }
}
