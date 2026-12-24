using ErpCore.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ErpCore.Modules.Payments.Infrastructure.Migrations;

/// <summary>
/// Money given back to a buyer (GH #95), and the till on both kinds of money record. A payment recorded before this keeps a null till:
/// nobody knows which one it went into, so nothing is filled in afterwards.
/// </summary>
[DbContext(typeof(PaymentsDbContext))]
[Migration("20261223013000_AddRefunds")]
internal class AddRefunds : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<Guid>(
            name: "warehouse_id",
            schema: "payments",
            table: "payments",
            type: "uuid",
            nullable: true);

        migrationBuilder.CreateTable(
            name: "refunds",
            schema: "payments",
            columns: table => new
            {
                id = table.Column<Guid>(type: "uuid", nullable: false),
                tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                invoice_id = table.Column<Guid>(type: "uuid", nullable: false),
                refund_date = table.Column<DateOnly>(type: "date", nullable: false),
                method = table.Column<string>(type: "character varying(8)", maxLength: 8, nullable: false),
                amount = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                currency = table.Column<string>(type: "character(3)", nullable: false),
                warehouse_id = table.Column<Guid>(type: "uuid", nullable: true),
                created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                created_by = table.Column<Guid>(type: "uuid", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_refunds", x => x.id);
                table.CheckConstraint("ck_refunds_amount", "amount > 0");
                table.CheckConstraint("ck_refunds_method", "method IN ('cash', 'card', 'bank')");
            });

        migrationBuilder.CreateIndex(
            name: "ix_refunds_tenant_invoice",
            schema: "payments",
            table: "refunds",
            columns: new[] { "tenant_id", "invoice_id" });

        migrationBuilder.CreateIndex(
            name: "ix_refunds_tenant_date",
            schema: "payments",
            table: "refunds",
            columns: new[] { "tenant_id", "refund_date" });

        migrationBuilder.CreateIndex(
            name: "ux_refunds_tenant_id",
            schema: "payments",
            table: "refunds",
            columns: new[] { "tenant_id", "id" },
            unique: true);

        // A refund is a financial record like a payment: the runtime role may read and append only, and a trigger refuses every
        // mutation for every role, the owner included.
        migrationBuilder.Sql(RlsSql.EnableFor("payments", "refunds"));
        migrationBuilder.Sql(RlsSql.GrantApp("payments", "refunds", TablePrivileges.AppendOnly));
        migrationBuilder.Sql(RlsSql.PreventMutation("payments", "refunds"));
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "refunds",
            schema: "payments");

        migrationBuilder.DropColumn(
            name: "warehouse_id",
            schema: "payments",
            table: "payments");
    }
}
