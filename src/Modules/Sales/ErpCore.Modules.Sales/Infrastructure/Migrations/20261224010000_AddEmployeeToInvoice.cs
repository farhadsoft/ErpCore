using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ErpCore.Modules.Sales.Infrastructure.Migrations
{
    /// <summary>
    /// An invoice or credit note gains the employee who did it and the name that employee had when it was posted (decision 47, plan
    /// employee-on-document rev 3). Both are nullable with no backfill: a document posted before this has no employee, and
    /// sales.guard_invoice already refuses any change to a posted row, so no guard changes. No new table, so row-level security is
    /// unchanged. Rolling back drops both columns and with them every stamp.
    /// </summary>
    internal partial class AddEmployeeToInvoice : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<Guid>(
                name: "employee_id",
                schema: "sales",
                table: "invoices",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "employee_name",
                schema: "sales",
                table: "invoices",
                type: "character varying(100)",
                maxLength: 100,
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "employee_id",
                schema: "sales",
                table: "invoices");

            migrationBuilder.DropColumn(
                name: "employee_name",
                schema: "sales",
                table: "invoices");
        }
    }
}
