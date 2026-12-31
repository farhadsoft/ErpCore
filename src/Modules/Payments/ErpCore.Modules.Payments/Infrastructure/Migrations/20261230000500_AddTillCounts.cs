using ErpCore.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ErpCore.Modules.Payments.Infrastructure.Migrations;

/// <summary>
/// What people counted in the tills, and why it differed (decision 208). Two tables, because the reason comes after the count and a count
/// never changes: both only ever get new rows.
/// </summary>
internal partial class AddTillCounts : Migration
{
    // Every reason has its count, so the counts alone say whether anything is recorded.
    private const string RefuseDownWithRows = """
        DO $guard$
        BEGIN
          IF EXISTS (SELECT 1 FROM payments.till_counts) THEN
            RAISE EXCEPTION 'AddTillCounts cannot be reverted: counts of tills are recorded'
              USING ERRCODE = 'restrict_violation';
          END IF;
        END;
        $guard$;
        """;

    // The company is part of the link: a reason belongs to a count of its own company.
    private const string AddLink = """
        ALTER TABLE payments.till_count_reasons ADD CONSTRAINT fk_till_count_reasons_count
          FOREIGN KEY (tenant_id, count_id)
          REFERENCES payments.till_counts (tenant_id, id)
          ON DELETE NO ACTION ON UPDATE NO ACTION;
        """;

    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "till_count_reasons",
            schema: "payments",
            columns: table => new
            {
                id = table.Column<Guid>(type: "uuid", nullable: false),
                tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                count_id = table.Column<Guid>(type: "uuid", nullable: false),
                reason = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: false),
                created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                created_by = table.Column<Guid>(type: "uuid", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_till_count_reasons", x => x.id);
                table.CheckConstraint("ck_till_count_reasons_reason", "reason IS NOT NULL AND char_length(btrim(reason)) BETWEEN 1 AND 500 AND reason !~ '[\\x01-\\x1f\\x7f-\\x9f]'");
            });

        migrationBuilder.CreateTable(
            name: "till_counts",
            schema: "payments",
            columns: table => new
            {
                id = table.Column<Guid>(type: "uuid", nullable: false),
                tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                warehouse_id = table.Column<Guid>(type: "uuid", nullable: true),
                warehouse_name = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                date = table.Column<DateOnly>(type: "date", nullable: false),
                counted = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                expected = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                currency = table.Column<string>(type: "character(3)", nullable: false),
                created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                created_by = table.Column<Guid>(type: "uuid", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_till_counts", x => x.id);
                table.CheckConstraint("ck_till_counts_counted", "counted >= 0");
                table.CheckConstraint("ck_till_counts_shop", "(warehouse_id IS NULL) = (warehouse_name IS NULL)");
            });

        migrationBuilder.CreateIndex(
            name: "ux_till_count_reasons_one_per_count",
            schema: "payments",
            table: "till_count_reasons",
            columns: new[] { "tenant_id", "count_id" },
            unique: true);

        migrationBuilder.CreateIndex(
            name: "ix_till_counts_tenant_till_date",
            schema: "payments",
            table: "till_counts",
            columns: new[] { "tenant_id", "warehouse_id", "date", "created_at" });

        migrationBuilder.CreateIndex(
            name: "ux_till_counts_tenant_id",
            schema: "payments",
            table: "till_counts",
            columns: new[] { "tenant_id", "id" },
            unique: true);

        migrationBuilder.Sql(AddLink);
        foreach (var table in new[] { "till_counts", "till_count_reasons" })
        {
            migrationBuilder.Sql(RlsSql.EnableFor("payments", table));
            migrationBuilder.Sql(RlsSql.GrantApp("payments", table, TablePrivileges.AppendOnly));
            migrationBuilder.Sql(RlsSql.PreventMutation("payments", table));
        }
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql(RefuseDownWithRows);

        migrationBuilder.DropTable(
            name: "till_count_reasons",
            schema: "payments");

        migrationBuilder.DropTable(
            name: "till_counts",
            schema: "payments");
    }
}
