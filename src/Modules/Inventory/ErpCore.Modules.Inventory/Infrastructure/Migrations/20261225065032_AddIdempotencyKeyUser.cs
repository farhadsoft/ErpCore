using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ErpCore.Modules.Inventory.Infrastructure.Migrations
{
    /// <summary>
    /// A remembered key names its user (ERPCO-595): only that user gets the answer replayed. Rows written before stay null and replay as
    /// before until they expire, within 24 hours.
    /// </summary>
    internal partial class AddIdempotencyKeyUser : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<Guid>(
                name: "user_id",
                schema: "inventory",
                table: "idempotency_keys",
                type: "uuid",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "user_id",
                schema: "inventory",
                table: "idempotency_keys");
        }
    }
}
