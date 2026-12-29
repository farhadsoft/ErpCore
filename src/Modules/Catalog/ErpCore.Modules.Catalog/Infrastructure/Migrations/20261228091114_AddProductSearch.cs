using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ErpCore.Modules.Catalog.Infrastructure.Migrations
{
    /// <summary>Stored folded text of a product's code and name, and the index the search box reads (ERPCO-794).</summary>
    internal partial class AddProductSearch : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // One statement, so the table is rewritten once: each stored column added on its own would rewrite it again. A generated
            // column fills itself; a backfill UPDATE would see no rows under the forced row policy.
            migrationBuilder.Sql(
                """
                ALTER TABLE catalog.products
                    ADD COLUMN search_code text GENERATED ALWAYS AS (lower(translate(normalize(code), 'ıİIƏəŞşÇçÖöÜüĞğ', 'iiieessccoouugg'))) STORED,
                    ADD COLUMN search_name text GENERATED ALWAYS AS (lower(translate(normalize(name), 'ıİIƏəŞşÇçÖöÜüĞğ', 'iiieessccoouugg'))) STORED;
                """);

            migrationBuilder.CreateIndex(
                name: "ix_products_search",
                schema: "catalog",
                table: "products",
                columns: new[] { "tenant_id", "code", "id" })
                .Annotation("Npgsql:IndexInclude", new[] { "name", "is_active", "deletion_marked", "search_code", "search_name" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "ix_products_search",
                schema: "catalog",
                table: "products");

            migrationBuilder.DropColumn(
                name: "search_code",
                schema: "catalog",
                table: "products");

            migrationBuilder.DropColumn(
                name: "search_name",
                schema: "catalog",
                table: "products");
        }
    }
}
