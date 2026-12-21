using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ErpCore.Modules.Sales.Infrastructure.Migrations
{
    /// <summary>
    /// GAP-03: a draft order or invoice can be marked for deletion ("Silinməyə işarəli") and unmarked. Additive:
    /// one boolean per table, false on every existing row, and a CHECK that a marked row is a draft, so no writer, the owner included,
    /// can post a marked invoice or invoice a marked order. Adding a column with a constant default and a CHECK fires no row trigger,
    /// so the posted-document guard is untouched; every existing row is unmarked and passes the CHECK. RLS and grants are per table and
    /// cover the new columns unchanged.
    /// </summary>
    internal partial class AddDeletionMark : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<bool>(
                name: "deletion_marked",
                schema: "sales",
                table: "orders",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<bool>(
                name: "deletion_marked",
                schema: "sales",
                table: "invoices",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddCheckConstraint(
                name: "ck_orders_marked_is_draft",
                schema: "sales",
                table: "orders",
                sql: "NOT (deletion_marked AND status <> 'draft')");

            migrationBuilder.AddCheckConstraint(
                name: "ck_invoices_marked_is_draft",
                schema: "sales",
                table: "invoices",
                sql: "NOT (deletion_marked AND status <> 'draft')");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "ck_orders_marked_is_draft",
                schema: "sales",
                table: "orders");

            migrationBuilder.DropCheckConstraint(
                name: "ck_invoices_marked_is_draft",
                schema: "sales",
                table: "invoices");

            migrationBuilder.DropColumn(
                name: "deletion_marked",
                schema: "sales",
                table: "orders");

            migrationBuilder.DropColumn(
                name: "deletion_marked",
                schema: "sales",
                table: "invoices");
        }
    }
}
