using System;
using ErpCore.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ErpCore.Modules.Catalog.Infrastructure.Migrations
{
    /// <inheritdoc />
    internal partial class AddProductCharacteristics : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<bool>(
                name: "has_characteristics",
                schema: "catalog",
                table: "products",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.CreateTable(
                name: "product_characteristics",
                schema: "catalog",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    product_id = table.Column<Guid>(type: "uuid", nullable: false),
                    value = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    normalized_value = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    is_active = table.Column<bool>(type: "boolean", nullable: false),
                    version = table.Column<int>(type: "integer", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_product_characteristics", x => x.id);
                    table.ForeignKey(
                        name: "fk_product_characteristics_products_tenant_id_product_id",
                        columns: x => new { x.tenant_id, x.product_id },
                        principalSchema: "catalog",
                        principalTable: "products",
                        principalColumns: new[] { "tenant_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "ux_product_characteristics_product_value",
                schema: "catalog",
                table: "product_characteristics",
                columns: new[] { "tenant_id", "product_id", "normalized_value" },
                unique: true);

            migrationBuilder.Sql(RlsSql.EnableFor("catalog", "product_characteristics"));
            // No DELETE: a value is deactivated, so a later line or movement keeps a valid one.
            migrationBuilder.Sql(RlsSql.GrantApp("catalog", "product_characteristics", TablePrivileges.NoDelete));
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "product_characteristics",
                schema: "catalog");

            migrationBuilder.DropColumn(
                name: "has_characteristics",
                schema: "catalog",
                table: "products");
        }
    }
}
