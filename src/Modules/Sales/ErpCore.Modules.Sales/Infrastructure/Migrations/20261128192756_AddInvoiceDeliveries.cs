using System;
using ErpCore.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ErpCore.Modules.Sales.Infrastructure.Migrations
{
    /// <summary>
    /// What a sent document leaves behind: the buyer's email copied onto the invoice (the only recipient a send may use) and one row
    /// per attempt the transport accepted. The rows are never deleted, so the caps can count them. The instance-wide daily cap is a
    /// <c>SECURITY DEFINER</c> function (Q25-A): it reads every company's rows, which the app role's policy would otherwise hide, and
    /// it is granted to that role explicitly. It needs a provider that lets the migration role own a definer function; that
    /// requirement is in docs/self-hosting.md.
    /// </summary>
    internal partial class AddInvoiceDeliveries : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "buyer_email",
                schema: "sales",
                table: "invoices",
                type: "character varying(254)",
                maxLength: 254,
                nullable: true);

            migrationBuilder.CreateTable(
                name: "invoice_deliveries",
                schema: "sales",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    invoice_id = table.Column<Guid>(type: "uuid", nullable: false),
                    recipient = table.Column<string>(type: "character varying(254)", maxLength: 254, nullable: false),
                    sent_by = table.Column<Guid>(type: "uuid", nullable: true),
                    sent_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    status = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    provider_message_id = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_invoice_deliveries", x => x.id);
                });

            migrationBuilder.CreateIndex(
                name: "ix_invoice_deliveries_tenant_id_sent_at",
                schema: "sales",
                table: "invoice_deliveries",
                columns: new[] { "tenant_id", "sent_at" });

            // Architecture rule 9: tenant_id, policy and grant in the same migration that creates the table. A delivery is evidence
            // of what left the company, so the app role may read and insert it and never delete it.
            migrationBuilder.Sql(RlsSql.EnableFor("sales", "invoice_deliveries"));
            migrationBuilder.Sql(RlsSql.GrantApp("sales", "invoice_deliveries", TablePrivileges.NoDelete));

            migrationBuilder.Sql(
                """
                CREATE FUNCTION sales.instance_sends_since(since timestamptz) RETURNS bigint
                    LANGUAGE sql
                    STABLE
                    SECURITY DEFINER
                    SET search_path = pg_catalog, sales
                AS 'SELECT count(*) FROM sales.invoice_deliveries WHERE sent_at >= since';

                -- PostgreSQL grants EXECUTE to PUBLIC by default; this function reads every company's rows, so only the app role may call it.
                REVOKE ALL ON FUNCTION sales.instance_sends_since(timestamptz) FROM PUBLIC;
                GRANT EXECUTE ON FUNCTION sales.instance_sends_since(timestamptz) TO erpcore_app;
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("DROP FUNCTION IF EXISTS sales.instance_sends_since(timestamptz)");

            migrationBuilder.DropTable(
                name: "invoice_deliveries",
                schema: "sales");

            migrationBuilder.DropColumn(
                name: "buyer_email",
                schema: "sales",
                table: "invoices");
        }
    }
}
