using System;
using ErpCore.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ErpCore.Modules.Sales.Infrastructure.Migrations
{
    /// <summary>
    /// The stored PDF of a posted invoice: the row is written once, on the first download, and never updated. The app role may
    /// therefore only read and insert (<see cref="TablePrivileges.AppendOnly"/>); a mismatch with the file is reported, not repaired.
    /// </summary>
    internal partial class AddInvoiceDocuments : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "invoice_documents",
                schema: "sales",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    invoice_id = table.Column<Guid>(type: "uuid", nullable: false),
                    path = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: false),
                    sha256 = table.Column<string>(type: "character(64)", nullable: false),
                    renderer_version = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_invoice_documents", x => x.id);
                });

            migrationBuilder.CreateIndex(
                name: "ix_invoice_documents_invoice_id",
                schema: "sales",
                table: "invoice_documents",
                column: "invoice_id",
                unique: true);

            // Architecture rule 9: tenant_id, policy and grant in the same migration that creates the table.
            migrationBuilder.Sql(RlsSql.EnableFor("sales", "invoice_documents"));
            migrationBuilder.Sql(RlsSql.GrantApp("sales", "invoice_documents", TablePrivileges.AppendOnly));
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "invoice_documents",
                schema: "sales");
        }
    }
}
