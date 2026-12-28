using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ErpCore.Modules.Ledger.Infrastructure.Migrations
{
    /// <summary>
    /// "Was this entry reversed?" (a receipt cancel, ERPCO-735) is answered from an index instead of reading the company's whole
    /// journal. An index only: no rule, row or grant changes. Rolling back drops it.
    /// </summary>
    internal partial class AddReversalIndex : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateIndex(
                name: "ix_journal_entries_reverses",
                schema: "ledger",
                table: "journal_entries",
                columns: new[] { "tenant_id", "reverses_entry_id" },
                filter: "reverses_entry_id IS NOT NULL");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "ix_journal_entries_reverses",
                schema: "ledger",
                table: "journal_entries");
        }
    }
}
