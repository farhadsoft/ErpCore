using System;
using ErpCore.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ErpCore.Modules.Ledger.Infrastructure.Migrations
{
    /// <summary>
    /// The day totals of the journal, filled from the rows that are there. Posting waits while they are filled and reading goes on. The
    /// SQL is a copy of <c>JournalTotalsSql.Fill</c> as it was written with these tables, because a migration never changes. Rolling
    /// back drops both tables and loses nothing: they are sums of the journal, and applying it again makes them again.
    /// </summary>
    internal partial class AddJournalTotals : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "account_days",
                schema: "ledger",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false, defaultValueSql: "gen_random_uuid()"),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    date = table.Column<DateOnly>(type: "date", nullable: false),
                    account_code = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    debit = table.Column<decimal>(type: "numeric(20,2)", precision: 20, scale: 2, nullable: false),
                    credit = table.Column<decimal>(type: "numeric(20,2)", precision: 20, scale: 2, nullable: false),
                    lines = table.Column<long>(type: "bigint", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_account_days", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "source_days",
                schema: "ledger",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false, defaultValueSql: "gen_random_uuid()"),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    date = table.Column<DateOnly>(type: "date", nullable: false),
                    source_type = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    has_stock_line = table.Column<bool>(type: "boolean", nullable: false),
                    entries = table.Column<long>(type: "bigint", nullable: false),
                    fingerprint = table.Column<decimal>(type: "numeric(28,0)", precision: 28, scale: 0, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_source_days", x => x.id);
                });

            migrationBuilder.CreateIndex(
                name: "ux_account_days_day",
                schema: "ledger",
                table: "account_days",
                columns: new[] { "tenant_id", "date", "account_code" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ux_source_days_day",
                schema: "ledger",
                table: "source_days",
                columns: new[] { "tenant_id", "date", "source_type", "has_stock_line" },
                unique: true);

            foreach (var table in new[] { "account_days", "source_days" })
            {
                migrationBuilder.Sql(RlsSql.EnableFor("ledger", table));
                migrationBuilder.Sql(RlsSql.GrantApp("ledger", table, TablePrivileges.NoDelete));
            }

            migrationBuilder.Sql(
                """
                LOCK TABLE ledger.journal_entries, ledger.journal_lines IN SHARE MODE;

                INSERT INTO ledger.account_days (tenant_id, date, account_code, debit, credit, lines)
                SELECT entry.tenant_id, entry.date, line.account_code, sum(line.debit), sum(line.credit), count(*)
                FROM ledger.journal_lines line
                JOIN ledger.journal_entries entry ON entry.id = line.entry_id
                GROUP BY 1, 2, 3;

                INSERT INTO ledger.source_days (tenant_id, date, source_type, has_stock_line, entries, fingerprint)
                SELECT entry.tenant_id, entry.date, entry.source_type, EXISTS (
                  SELECT 1 FROM ledger.journal_lines line
                  JOIN ledger.account_roles stock ON stock.tenant_id = line.tenant_id AND stock.account_code = line.account_code
                  WHERE line.entry_id = entry.id
                    AND (stock.role = 'inventory' OR starts_with(stock.role, 'inventory_') OR starts_with(stock.role, 'inventory.'))),
                  count(*), sum(('x' || right(replace(entry.source_event_id::text, '-', ''), 16))::bit(64)::bigint)
                FROM ledger.journal_entries entry
                GROUP BY 1, 2, 3, 4;
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "account_days",
                schema: "ledger");

            migrationBuilder.DropTable(
                name: "source_days",
                schema: "ledger");
        }
    }
}
