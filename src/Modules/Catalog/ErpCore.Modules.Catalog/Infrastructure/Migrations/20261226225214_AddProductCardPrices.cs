using System;
using ErpCore.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ErpCore.Modules.Catalog.Infrastructure.Migrations
{
    /// <summary>
    /// The history of the prices set on the product card (decision 172): a new tenant table under row-level security that only grows.
    /// It copies the card prices there are, without a time and a person, because nobody wrote those down; it changes no existing row.
    /// </summary>
    internal partial class AddProductCardPrices : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "product_card_prices",
                schema: "catalog",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    price_list_id = table.Column<Guid>(type: "uuid", nullable: false),
                    product_id = table.Column<Guid>(type: "uuid", nullable: false),
                    valid_from = table.Column<DateOnly>(type: "date", nullable: false),
                    unit_price = table.Column<decimal>(type: "numeric(18,4)", precision: 18, scale: 4, nullable: false),
                    set_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    set_by = table.Column<Guid>(type: "uuid", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_product_card_prices", x => x.id);
                    table.CheckConstraint("ck_product_card_prices_price", "unit_price >= 0");
                    table.ForeignKey(
                        name: "fk_product_card_prices_price_lists_tenant_id_price_list_id",
                        columns: x => new { x.tenant_id, x.price_list_id },
                        principalSchema: "catalog",
                        principalTable: "price_lists",
                        principalColumns: new[] { "tenant_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_product_card_prices_products_tenant_id_product_id",
                        columns: x => new { x.tenant_id, x.product_id },
                        principalSchema: "catalog",
                        principalTable: "products",
                        principalColumns: new[] { "tenant_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "ix_product_card_prices_tenant_id_price_list_id",
                schema: "catalog",
                table: "product_card_prices",
                columns: new[] { "tenant_id", "price_list_id" });

            migrationBuilder.CreateIndex(
                name: "ix_product_card_prices_tenant_id_product_id",
                schema: "catalog",
                table: "product_card_prices",
                columns: new[] { "tenant_id", "product_id" });

            // Before the guard and the grants: the prices the card set, and the ones a posted document now stands on. An unpost puts
            // the latter back, and they must then be in the history too.
            migrationBuilder.Sql(
                """
                INSERT INTO catalog.product_card_prices (id, tenant_id, price_list_id, product_id, valid_from, unit_price)
                SELECT gen_random_uuid(), tenant_id, price_list_id, product_id, valid_from, unit_price
                FROM catalog.price_list_items
                WHERE source_document_id IS NULL
                UNION ALL
                SELECT gen_random_uuid(), cell.tenant_id, cell.price_list_id, line.product_id, document.document_date, cell.previous_unit_price
                FROM catalog.price_setting_cells cell
                JOIN catalog.price_setting_lines line ON line.tenant_id = cell.tenant_id AND line.id = cell.line_id
                JOIN catalog.price_setting_documents document ON document.tenant_id = line.tenant_id AND document.id = line.document_id
                WHERE document.status = 'posted'
                  AND cell.had_previous_row
                  AND cell.previous_unit_price IS NOT NULL
                  AND cell.previous_source_document_id IS NULL;
                """);

            migrationBuilder.Sql(RlsSql.EnableFor("catalog", "product_card_prices"));
            migrationBuilder.Sql(RlsSql.GrantApp("catalog", "product_card_prices", TablePrivileges.AppendOnly));
            migrationBuilder.Sql(RlsSql.PreventMutation("catalog", "product_card_prices"));
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // The copied rows can be copied again; who set a price and when cannot, so a rollback is refused once there is such a row.
            migrationBuilder.Sql(
                """
                DO $$
                BEGIN
                    IF EXISTS (SELECT 1 FROM catalog.product_card_prices WHERE set_at IS NOT NULL) THEN
                        RAISE EXCEPTION 'catalog.product_card_prices_rollback_refused'
                            USING DETAIL = 'Prices were set on product cards since; rolling back would erase who set them and when.';
                    END IF;
                END
                $$;
                """);

            migrationBuilder.DropTable(
                name: "product_card_prices",
                schema: "catalog");
        }
    }
}
