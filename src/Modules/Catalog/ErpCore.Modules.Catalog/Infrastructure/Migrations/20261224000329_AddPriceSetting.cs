using System;
using ErpCore.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ErpCore.Modules.Catalog.Infrastructure.Migrations
{
    /// <inheritdoc />
    internal partial class AddPriceSetting : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<Guid>(
                name: "source_document_id",
                schema: "catalog",
                table: "price_list_items",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddUniqueConstraint(
                name: "ak_products_tenant_id_id",
                schema: "catalog",
                table: "products",
                columns: new[] { "tenant_id", "id" });

            migrationBuilder.AddUniqueConstraint(
                name: "ak_price_lists_tenant_id_id",
                schema: "catalog",
                table: "price_lists",
                columns: new[] { "tenant_id", "id" });

            migrationBuilder.CreateTable(
                name: "price_setting_documents",
                schema: "catalog",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    status = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    number = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: true),
                    document_date = table.Column<DateOnly>(type: "date", nullable: false),
                    comment = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: false),
                    zero_prices_off = table.Column<bool>(type: "boolean", nullable: false),
                    created_by = table.Column<Guid>(type: "uuid", nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    posted_by = table.Column<Guid>(type: "uuid", nullable: true),
                    posted_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    unposted_by = table.Column<Guid>(type: "uuid", nullable: true),
                    unposted_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    version = table.Column<int>(type: "integer", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_price_setting_documents", x => x.id);
                    table.UniqueConstraint("ak_price_setting_documents_tenant_id_id", x => new { x.tenant_id, x.id });
                    table.CheckConstraint("ck_price_setting_documents_number", "(status = 'draft') = (number IS NULL)");
                    table.CheckConstraint("ck_price_setting_documents_status", "status IN ('draft', 'posted', 'unposted')");
                });

            migrationBuilder.CreateTable(
                name: "price_settings",
                schema: "catalog",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    allow_past_dates = table.Column<bool>(type: "boolean", nullable: false),
                    updated_by = table.Column<Guid>(type: "uuid", nullable: true),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    version = table.Column<int>(type: "integer", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_price_settings", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "price_setting_lines",
                schema: "catalog",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    document_id = table.Column<Guid>(type: "uuid", nullable: false),
                    product_id = table.Column<Guid>(type: "uuid", nullable: false),
                    row_no = table.Column<int>(type: "integer", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_price_setting_lines", x => x.id);
                    table.UniqueConstraint("ak_price_setting_lines_tenant_id_id", x => new { x.tenant_id, x.id });
                    table.ForeignKey(
                        name: "fk_price_setting_lines_price_setting_documents_tenant_id_docum",
                        columns: x => new { x.tenant_id, x.document_id },
                        principalSchema: "catalog",
                        principalTable: "price_setting_documents",
                        principalColumns: new[] { "tenant_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_price_setting_lines_products_tenant_id_product_id",
                        columns: x => new { x.tenant_id, x.product_id },
                        principalSchema: "catalog",
                        principalTable: "products",
                        principalColumns: new[] { "tenant_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "price_setting_lists",
                schema: "catalog",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    document_id = table.Column<Guid>(type: "uuid", nullable: false),
                    price_list_id = table.Column<Guid>(type: "uuid", nullable: false),
                    position = table.Column<int>(type: "integer", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_price_setting_lists", x => x.id);
                    table.CheckConstraint("ck_price_setting_lists_position", "position BETWEEN 1 AND 20");
                    table.ForeignKey(
                        name: "fk_price_setting_lists_price_lists_tenant_id_price_list_id",
                        columns: x => new { x.tenant_id, x.price_list_id },
                        principalSchema: "catalog",
                        principalTable: "price_lists",
                        principalColumns: new[] { "tenant_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_price_setting_lists_price_setting_documents_tenant_id_docum",
                        columns: x => new { x.tenant_id, x.document_id },
                        principalSchema: "catalog",
                        principalTable: "price_setting_documents",
                        principalColumns: new[] { "tenant_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "price_setting_cells",
                schema: "catalog",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    line_id = table.Column<Guid>(type: "uuid", nullable: false),
                    price_list_id = table.Column<Guid>(type: "uuid", nullable: false),
                    new_unit_price = table.Column<decimal>(type: "numeric(18,4)", precision: 18, scale: 4, nullable: true),
                    previous_unit_price = table.Column<decimal>(type: "numeric(18,4)", precision: 18, scale: 4, nullable: true),
                    previous_source_document_id = table.Column<Guid>(type: "uuid", nullable: true),
                    had_previous_row = table.Column<bool>(type: "boolean", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_price_setting_cells", x => x.id);
                    table.CheckConstraint("ck_price_setting_cells_new_price", "new_unit_price IS NULL OR new_unit_price >= 0");
                    table.CheckConstraint("ck_price_setting_cells_previous_price", "previous_unit_price IS NULL OR previous_unit_price >= 0");
                    table.ForeignKey(
                        name: "fk_price_setting_cells_price_lists_tenant_id_price_list_id",
                        columns: x => new { x.tenant_id, x.price_list_id },
                        principalSchema: "catalog",
                        principalTable: "price_lists",
                        principalColumns: new[] { "tenant_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_price_setting_cells_price_setting_lines_tenant_id_line_id",
                        columns: x => new { x.tenant_id, x.line_id },
                        principalSchema: "catalog",
                        principalTable: "price_setting_lines",
                        principalColumns: new[] { "tenant_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "ix_price_list_items_tenant_id_source_document_id",
                schema: "catalog",
                table: "price_list_items",
                columns: new[] { "tenant_id", "source_document_id" });

            migrationBuilder.CreateIndex(
                name: "ix_price_setting_cells_tenant_id_line_id",
                schema: "catalog",
                table: "price_setting_cells",
                columns: new[] { "tenant_id", "line_id" });

            migrationBuilder.CreateIndex(
                name: "ix_price_setting_cells_tenant_id_price_list_id",
                schema: "catalog",
                table: "price_setting_cells",
                columns: new[] { "tenant_id", "price_list_id" });

            migrationBuilder.CreateIndex(
                name: "ux_price_setting_cells_line_list",
                schema: "catalog",
                table: "price_setting_cells",
                columns: new[] { "line_id", "price_list_id" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_price_setting_documents_tenant_date",
                schema: "catalog",
                table: "price_setting_documents",
                columns: new[] { "tenant_id", "document_date" });

            migrationBuilder.CreateIndex(
                name: "ux_price_setting_documents_tenant_number",
                schema: "catalog",
                table: "price_setting_documents",
                columns: new[] { "tenant_id", "number" },
                unique: true,
                filter: "number IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "ix_price_setting_lines_tenant_id_document_id",
                schema: "catalog",
                table: "price_setting_lines",
                columns: new[] { "tenant_id", "document_id" });

            migrationBuilder.CreateIndex(
                name: "ix_price_setting_lines_tenant_id_product_id",
                schema: "catalog",
                table: "price_setting_lines",
                columns: new[] { "tenant_id", "product_id" });

            migrationBuilder.CreateIndex(
                name: "ux_price_setting_lines_document_product",
                schema: "catalog",
                table: "price_setting_lines",
                columns: new[] { "document_id", "product_id" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_price_setting_lists_tenant_id_document_id",
                schema: "catalog",
                table: "price_setting_lists",
                columns: new[] { "tenant_id", "document_id" });

            migrationBuilder.CreateIndex(
                name: "ix_price_setting_lists_tenant_id_price_list_id",
                schema: "catalog",
                table: "price_setting_lists",
                columns: new[] { "tenant_id", "price_list_id" });

            migrationBuilder.CreateIndex(
                name: "ux_price_setting_lists_document_list",
                schema: "catalog",
                table: "price_setting_lists",
                columns: new[] { "document_id", "price_list_id" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ux_price_settings_tenant",
                schema: "catalog",
                table: "price_settings",
                column: "tenant_id",
                unique: true);

            migrationBuilder.AddForeignKey(
                name: "fk_price_list_items_price_setting_documents_source",
                schema: "catalog",
                table: "price_list_items",
                columns: new[] { "tenant_id", "source_document_id" },
                principalSchema: "catalog",
                principalTable: "price_setting_documents",
                principalColumns: new[] { "tenant_id", "id" },
                onDelete: ReferentialAction.Restrict);

            // Row-level security and grants. A draft is deleted (cells, lines, lists, then the header), so these tables get the ordinary
            // read-write grant; the triggers below refuse every change to a document that is no longer a draft.
            foreach (var table in new[] { "price_setting_documents", "price_setting_lists", "price_setting_lines", "price_setting_cells", "price_settings" })
            {
                migrationBuilder.Sql(RlsSql.EnableFor("catalog", table));
                migrationBuilder.Sql(RlsSql.GrantApp("catalog", table, TablePrivileges.ReadWrite));
            }

            // A posted price document is history (GH #775): it never changes, except that a post can be undone once (posted -> unposted), and
            // then it never changes again. The guards fail closed: a parent that the role cannot see (row-level security) counts as not a draft.
            migrationBuilder.Sql(
                """
                CREATE FUNCTION catalog.guard_price_setting() RETURNS trigger
                    LANGUAGE plpgsql
                AS $$
                BEGIN
                    IF TG_OP = 'INSERT' THEN
                        IF NEW.status <> 'draft' THEN
                            RAISE EXCEPTION 'catalog.price_setting_immutable' USING ERRCODE = '23001',
                                DETAIL = 'A price document is inserted as a draft.';
                        END IF;
                        RETURN NEW;
                    END IF;

                    IF TG_OP = 'DELETE' THEN
                        IF OLD.status <> 'draft' THEN
                            RAISE EXCEPTION 'catalog.price_setting_immutable' USING ERRCODE = '23001',
                                DETAIL = 'A posted or unposted price document is never deleted.';
                        END IF;
                        RETURN OLD;
                    END IF;

                    IF OLD.status = 'draft' THEN
                        IF NEW.status NOT IN ('draft', 'posted') THEN
                            RAISE EXCEPTION 'catalog.price_setting_immutable' USING ERRCODE = '23001',
                                DETAIL = 'A draft only moves to posted.';
                        END IF;
                        IF NEW.status = 'posted' AND (NEW.number IS NULL OR NEW.posted_at IS NULL) THEN
                            RAISE EXCEPTION 'catalog.price_setting_immutable' USING ERRCODE = '23001',
                                DETAIL = 'Posting fills the number and the posting time.';
                        END IF;
                        RETURN NEW;
                    END IF;

                    IF OLD.status = 'posted' AND NEW.status = 'unposted' THEN
                        IF NEW.unposted_at IS NULL OR NEW.unposted_by IS NULL THEN
                            RAISE EXCEPTION 'catalog.price_setting_immutable' USING ERRCODE = '23001',
                                DETAIL = 'Unposting fills who and when.';
                        END IF;
                        IF (to_jsonb(NEW) - ARRAY['status', 'unposted_at', 'unposted_by', 'version'])
                            IS DISTINCT FROM (to_jsonb(OLD) - ARRAY['status', 'unposted_at', 'unposted_by', 'version']) THEN
                            RAISE EXCEPTION 'catalog.price_setting_immutable' USING ERRCODE = '23001',
                                DETAIL = 'Unposting changes only the status, who and when.';
                        END IF;
                        RETURN NEW;
                    END IF;

                    RAISE EXCEPTION 'catalog.price_setting_immutable' USING ERRCODE = '23001',
                        DETAIL = 'A posted or unposted price document never changes.';
                END;
                $$;

                CREATE FUNCTION catalog.guard_price_setting_child() RETURNS trigger
                    LANGUAGE plpgsql
                AS $$
                DECLARE
                    old_document uuid;
                    new_document uuid;
                BEGIN
                    IF TG_TABLE_NAME = 'price_setting_cells' THEN
                        IF TG_OP <> 'INSERT' THEN
                            SELECT document_id INTO old_document FROM catalog.price_setting_lines WHERE id = OLD.line_id;
                        END IF;
                        IF TG_OP <> 'DELETE' THEN
                            SELECT document_id INTO new_document FROM catalog.price_setting_lines WHERE id = NEW.line_id;
                        END IF;
                    ELSE
                        IF TG_OP <> 'INSERT' THEN
                            old_document := OLD.document_id;
                        END IF;
                        IF TG_OP <> 'DELETE' THEN
                            new_document := NEW.document_id;
                        END IF;
                    END IF;

                    IF TG_OP <> 'INSERT' AND NOT EXISTS (
                        SELECT 1 FROM catalog.price_setting_documents WHERE id = old_document AND status = 'draft' FOR SHARE
                    ) THEN
                        RAISE EXCEPTION 'catalog.price_setting_immutable' USING ERRCODE = '23001',
                            DETAIL = 'A posted price document keeps its lists, products and prices.';
                    END IF;

                    IF TG_OP <> 'DELETE' AND NOT EXISTS (
                        SELECT 1 FROM catalog.price_setting_documents WHERE id = new_document AND status = 'draft' FOR SHARE
                    ) THEN
                        RAISE EXCEPTION 'catalog.price_setting_immutable' USING ERRCODE = '23001',
                            DETAIL = 'A posted price document keeps its lists, products and prices.';
                    END IF;

                    IF TG_OP = 'UPDATE' AND new_document <> old_document THEN
                        RAISE EXCEPTION 'catalog.price_setting_immutable' USING ERRCODE = '23001',
                            DETAIL = 'A row never moves to another document.';
                    END IF;

                    IF TG_OP = 'DELETE' THEN
                        RETURN OLD;
                    END IF;
                    RETURN NEW;
                END;
                $$;

                CREATE TRIGGER guard_price_setting BEFORE INSERT OR UPDATE OR DELETE ON catalog.price_setting_documents
                    FOR EACH ROW EXECUTE FUNCTION catalog.guard_price_setting();
                CREATE TRIGGER guard_price_setting_list BEFORE INSERT OR UPDATE OR DELETE ON catalog.price_setting_lists
                    FOR EACH ROW EXECUTE FUNCTION catalog.guard_price_setting_child();
                CREATE TRIGGER guard_price_setting_line BEFORE INSERT OR UPDATE OR DELETE ON catalog.price_setting_lines
                    FOR EACH ROW EXECUTE FUNCTION catalog.guard_price_setting_child();
                CREATE TRIGGER guard_price_setting_cell BEFORE INSERT OR UPDATE OR DELETE ON catalog.price_setting_cells
                    FOR EACH ROW EXECUTE FUNCTION catalog.guard_price_setting_child();
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // Rolling back would erase numbered history and the source of every price a document set: refuse once a document was posted.
            migrationBuilder.Sql(
                """
                DO $$
                BEGIN
                    IF EXISTS (SELECT 1 FROM catalog.price_setting_documents WHERE number IS NOT NULL) THEN
                        RAISE EXCEPTION 'catalog.price_setting_rollback_refused'
                            USING DETAIL = 'Numbered price documents exist; rolling back would erase them.';
                    END IF;
                END
                $$;
                """);

            migrationBuilder.DropForeignKey(
                name: "fk_price_list_items_price_setting_documents_source",
                schema: "catalog",
                table: "price_list_items");

            migrationBuilder.DropTable(
                name: "price_setting_cells",
                schema: "catalog");

            migrationBuilder.DropTable(
                name: "price_setting_lists",
                schema: "catalog");

            migrationBuilder.DropTable(
                name: "price_settings",
                schema: "catalog");

            migrationBuilder.DropTable(
                name: "price_setting_lines",
                schema: "catalog");

            migrationBuilder.DropTable(
                name: "price_setting_documents",
                schema: "catalog");

            migrationBuilder.Sql("DROP FUNCTION catalog.guard_price_setting_child(); DROP FUNCTION catalog.guard_price_setting();");

            migrationBuilder.DropUniqueConstraint(
                name: "ak_products_tenant_id_id",
                schema: "catalog",
                table: "products");

            migrationBuilder.DropUniqueConstraint(
                name: "ak_price_lists_tenant_id_id",
                schema: "catalog",
                table: "price_lists");

            migrationBuilder.DropIndex(
                name: "ix_price_list_items_tenant_id_source_document_id",
                schema: "catalog",
                table: "price_list_items");

            migrationBuilder.DropColumn(
                name: "source_document_id",
                schema: "catalog",
                table: "price_list_items");
        }
    }
}
