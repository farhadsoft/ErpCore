using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ErpCore.Modules.Identity.Infrastructure.Migrations
{
    /// <summary>
    /// The company's closed period (GH #786): a nullable <c>closed_until</c>, null meaning nothing is closed. Additive: every existing
    /// company keeps null. No grant changes: <c>tenants</c> keeps the runtime role's privileges.
    /// </summary>
    internal partial class AddTenantClosedUntil : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateOnly>(
                name: "closed_until",
                schema: "identity",
                table: "tenants",
                type: "date",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "closed_until",
                schema: "identity",
                table: "tenants");
        }
    }
}
