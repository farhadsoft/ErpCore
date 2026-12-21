using ErpCore.Modules.Sales.Infrastructure;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ErpCore.Modules.Sales.Infrastructure.Migrations
{
    /// <summary>
    /// The VAT category of an invoice line: taxable, exempt or not subject. Exempt and not subject are two zero-percent
    /// categories the AZ form prints in different columns, so one flag cannot carry both. The column is additive and every existing
    /// row is backfilled: the exempt rows from their stored rate code (<c>zw</c> is the only exempt code any country seeds), every
    /// other row taxable, which is exactly what those lines meant under the old flag.
    /// </summary>
    [DbContext(typeof(SalesDbContext))]
    [Migration("20261201100000_AddInvoiceLineVatCategory")]
    internal partial class AddInvoiceLineVatCategory : Migration
    {
        /// <summary>
        /// The backfill. <c>guard_invoice_line</c> refuses any UPDATE of a posted document's line (SQLSTATE 23001), so the trigger is
        /// disabled for exactly this statement and re-enabled before the transaction ends — otherwise the migration aborts on the
        /// first database that already holds a posted exempt invoice. Row-level security is not a second trap here: migrations run
        /// over the role <c>DatabaseMigrator</c> has already proved to be superuser or <c>BYPASSRLS</c>.
        /// </summary>
        internal const string BackfillSql =
            """
            ALTER TABLE sales.invoice_lines DISABLE TRIGGER guard_invoice_line;
            UPDATE sales.invoice_lines SET vat_category = 'Exempt' WHERE vat_rate_code = 'zw';
            ALTER TABLE sales.invoice_lines ENABLE TRIGGER guard_invoice_line;
            """;

        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "vat_category",
                schema: "sales",
                table: "invoice_lines",
                type: "character varying(16)",
                maxLength: 16,
                nullable: false,
                defaultValue: "Taxable");

            migrationBuilder.Sql(BackfillSql);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder) =>
            migrationBuilder.DropColumn(
                name: "vat_category",
                schema: "sales",
                table: "invoice_lines");
    }
}
