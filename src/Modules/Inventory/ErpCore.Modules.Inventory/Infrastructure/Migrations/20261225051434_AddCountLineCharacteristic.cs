using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ErpCore.Modules.Inventory.Infrastructure.Migrations
{
    /// <inheritdoc />
    internal partial class AddCountLineCharacteristic : Migration
    {
        /// <summary>Without the column a counted value would read as goods without one, and a draft would post to the wrong part.</summary>
        private const string RefuseDownWithValues = """
            DO $guard$
            BEGIN
              IF EXISTS (SELECT 1 FROM inventory.stock_count_lines WHERE characteristic_id IS NOT NULL) THEN
                RAISE EXCEPTION 'stock counts name characteristic values; which value was counted would be lost'
                  USING ERRCODE = 'restrict_violation';
              END IF;
            END;
            $guard$;
            """;

        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<Guid>(
                name: "characteristic_id",
                schema: "inventory",
                table: "stock_count_lines",
                type: "uuid",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(RefuseDownWithValues);

            migrationBuilder.DropColumn(
                name: "characteristic_id",
                schema: "inventory",
                table: "stock_count_lines");
        }
    }
}
