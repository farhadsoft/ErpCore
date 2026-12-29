using System;
using ErpCore.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ErpCore.Modules.Catalog.Infrastructure.Migrations
{
    /// <summary>
    /// Decision 188: the article of a product as it is compared (a stored column computed by the database), the company's switch that
    /// forbids one article on two products, and the trigger that holds that rule under two savings at once. No row changes its values;
    /// the switch is off for every company.
    /// </summary>
    internal partial class AddArticleRule : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "article_key",
                schema: "catalog",
                table: "products",
                type: "text",
                nullable: true,
                computedColumnSql: "lower(translate(normalize(article), 'ıİIƏəŞşÇçÖöÜüĞğ', 'iiieessccoouugg'))",
                stored: true);

            migrationBuilder.CreateTable(
                name: "article_settings",
                schema: "catalog",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    unique_article = table.Column<bool>(type: "boolean", nullable: false),
                    updated_by = table.Column<Guid>(type: "uuid", nullable: true),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    version = table.Column<int>(type: "integer", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_article_settings", x => x.id);
                });

            migrationBuilder.CreateIndex(
                name: "ix_products_tenant_article_key",
                schema: "catalog",
                table: "products",
                columns: new[] { "tenant_id", "article_key" });

            migrationBuilder.CreateIndex(
                name: "ux_article_settings_tenant",
                schema: "catalog",
                table: "article_settings",
                column: "tenant_id",
                unique: true);

            migrationBuilder.Sql(RlsSql.EnableFor("catalog", "article_settings"));
            migrationBuilder.Sql(RlsSql.GrantApp("catalog", "article_settings", TablePrivileges.ReadWrite));

            // The rule is judged only when an article is written: a new one, or one that differs from the stored one as compared. So
            // the doubles a company had while the switch was off do not stop anything else about those products from being saved.
            //
            // Every such write holds the company's setting lock shared until it commits, and the switch takes it alone, so no article
            // slips in while the switch looks for doubles. With the switch on, writes of one article queue on that article's own lock,
            // and each statement below reads what was committed while it waited. A trigger sees no generated column of the new row, so
            // it computes the key with the column's own expression.
            migrationBuilder.Sql(
                """
                CREATE FUNCTION catalog.guard_product_article() RETURNS trigger
                    LANGUAGE plpgsql
                AS $$
                DECLARE
                    wanted text;
                BEGIN
                    IF NEW.article IS NULL THEN
                        RETURN NEW;
                    END IF;

                    wanted := lower(translate(normalize(NEW.article), 'ıİIƏəŞşÇçÖöÜüĞğ', 'iiieessccoouugg'));
                    IF TG_OP = 'UPDATE' AND wanted IS NOT DISTINCT FROM OLD.article_key THEN
                        RETURN NEW;
                    END IF;

                    PERFORM pg_advisory_xact_lock_shared(hashtextextended('catalog.article-setting:' || NEW.tenant_id::text, 0));
                    IF NOT EXISTS (SELECT 1 FROM catalog.article_settings WHERE tenant_id = NEW.tenant_id AND unique_article) THEN
                        RETURN NEW;
                    END IF;

                    PERFORM pg_advisory_xact_lock(hashtextextended('catalog.article:' || NEW.tenant_id::text || ':' || wanted, 0));
                    IF EXISTS (SELECT 1 FROM catalog.products WHERE tenant_id = NEW.tenant_id AND article_key = wanted AND id <> NEW.id) THEN
                        RAISE EXCEPTION 'catalog.article_taken' USING ERRCODE = '23505', CONSTRAINT = 'ux_products_article';
                    END IF;

                    RETURN NEW;
                END;
                $$;

                CREATE TRIGGER trg_products_article BEFORE INSERT OR UPDATE OF article ON catalog.products
                    FOR EACH ROW EXECUTE FUNCTION catalog.guard_product_article();
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(
                """
                DROP TRIGGER trg_products_article ON catalog.products;
                DROP FUNCTION catalog.guard_product_article();
                """);

            migrationBuilder.DropTable(
                name: "article_settings",
                schema: "catalog");

            migrationBuilder.DropIndex(
                name: "ix_products_tenant_article_key",
                schema: "catalog",
                table: "products");

            migrationBuilder.DropColumn(
                name: "article_key",
                schema: "catalog",
                table: "products");
        }
    }
}
