using ErpCore.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ErpCore.Modules.Inventory.Infrastructure.Migrations;

/// <summary>
/// The idempotency keys of Inventory: what each <c>Idempotency-Key</c> produced, for 24 hours. Tenant-owned, so the same policy and
/// grants as every other table of the module.
/// </summary>
[DbContext(typeof(InventoryDbContext))]
[Migration("20261203100002_AddIdempotencyKeys")]
internal class AddIdempotencyKeys : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "idempotency_keys",
            schema: "inventory",
            columns: table => new
            {
                id = table.Column<Guid>(type: "uuid", nullable: false),
                tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                key = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                endpoint = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: false),
                status = table.Column<int>(type: "integer", nullable: true),
                body = table.Column<string>(type: "text", nullable: true),
                created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_idempotency_keys", x => x.id);
            });

        migrationBuilder.CreateIndex(
            name: "ux_idempotency_keys_tenant_key_endpoint",
            schema: "inventory",
            table: "idempotency_keys",
            columns: new[] { "tenant_id", "key", "endpoint" },
            unique: true);

        migrationBuilder.CreateIndex(
            name: "ix_idempotency_keys_created_at",
            schema: "inventory",
            table: "idempotency_keys",
            column: "created_at");

        // Tenant-owned like every other table of the module: the policy is the same and the runtime role gets read-write only.
        migrationBuilder.Sql(RlsSql.EnableFor("inventory", "idempotency_keys"));
        migrationBuilder.Sql(RlsSql.GrantApp("inventory", "idempotency_keys", TablePrivileges.ReadWrite));
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "idempotency_keys",
            schema: "inventory");
    }
}
