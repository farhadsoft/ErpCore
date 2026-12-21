using System;
using ErpCore.Modules.Sales.Infrastructure;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ErpCore.Modules.Sales.Infrastructure.Migrations
{
    /// <summary>
    /// The invoice's payment term: the date the receivables report ages against, and the index the sales report reads a period by.
    /// The column stays nullable and existing rows are not backfilled: a posted invoice is immutable and its stored PDF carries no due
    /// date, so writing one now would record a term the document never printed. New drafts always get one, and a report ages a document
    /// with no recorded term from its issue date.
    /// </summary>
    [DbContext(typeof(SalesDbContext))]
    [Migration("20261129180000_AddInvoiceDueDate")]
    internal partial class AddInvoiceDueDate : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateOnly>(
                name: "due_date",
                schema: "sales",
                table: "invoices",
                type: "date",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "ix_invoices_tenant_issue_date",
                schema: "sales",
                table: "invoices",
                columns: new[] { "tenant_id", "issue_date" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "ix_invoices_tenant_issue_date",
                schema: "sales",
                table: "invoices");

            migrationBuilder.DropColumn(
                name: "due_date",
                schema: "sales",
                table: "invoices");
        }
    }
}
