using ErpCore.Infrastructure.Idempotency;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ErpCore.Modules.Inventory.Infrastructure.Migrations;

/// <summary>
/// The expired-key sweep of Inventory as a <c>SECURITY DEFINER</c> function the runtime role executes (<see cref="IdempotencySql"/>), so
/// the running host needs no owner connection. Additive: no table or data changes.
/// </summary>
[DbContext(typeof(InventoryDbContext))]
[Migration("20261215000002_AddIdempotencySweepFunction")]
internal class AddIdempotencySweepFunction : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder) => migrationBuilder.Sql(IdempotencySql.CreateSweep("inventory"));

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder) => migrationBuilder.Sql(IdempotencySql.DropSweep("inventory"));
}
