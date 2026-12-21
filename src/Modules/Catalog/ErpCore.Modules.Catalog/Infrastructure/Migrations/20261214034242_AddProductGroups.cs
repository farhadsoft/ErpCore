using System;
using ErpCore.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ErpCore.Modules.Catalog.Infrastructure.Migrations
{
    /// <summary>
    /// The product tree and the article. A new tenant table <c>catalog.product_groups</c> (parent, name) with row-level
    /// security and the app grant, and two nullable columns on <c>catalog.products</c>: <c>group_id</c> and <c>article</c>. Additive:
    /// every existing product has no group and no article, so it sits at the top, under "All". Both tree keys are composite over
    /// (tenant_id, id), because a foreign key check ignores row-level security: a parent and a product's group are always of the row's
    /// own company. A group row is deleted only when empty, and the restricting keys refuse a delete that would orphan a subgroup or a
    /// product.
    /// </summary>
    internal partial class AddProductGroups : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "article",
                schema: "catalog",
                table: "products",
                type: "character varying(64)",
                maxLength: 64,
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "group_id",
                schema: "catalog",
                table: "products",
                type: "uuid",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "product_groups",
                schema: "catalog",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    parent_id = table.Column<Guid>(type: "uuid", nullable: true),
                    name = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    version = table.Column<int>(type: "integer", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    created_by = table.Column<Guid>(type: "uuid", nullable: true),
                    updated_by = table.Column<Guid>(type: "uuid", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_product_groups", x => x.id);
                    table.UniqueConstraint("ak_product_groups_tenant_id_id", x => new { x.tenant_id, x.id });
                    table.CheckConstraint("ck_product_groups_not_own_parent", "parent_id IS NULL OR parent_id <> id");
                    table.ForeignKey(
                        name: "fk_product_groups_product_groups_tenant_id_parent_id",
                        columns: x => new { x.tenant_id, x.parent_id },
                        principalSchema: "catalog",
                        principalTable: "product_groups",
                        principalColumns: new[] { "tenant_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "ix_products_tenant_id_group_id",
                schema: "catalog",
                table: "products",
                columns: new[] { "tenant_id", "group_id" });

            migrationBuilder.CreateIndex(
                name: "ix_product_groups_tenant_id_parent_id",
                schema: "catalog",
                table: "product_groups",
                columns: new[] { "tenant_id", "parent_id" });

            migrationBuilder.AddForeignKey(
                name: "fk_products_product_groups_tenant_id_group_id",
                schema: "catalog",
                table: "products",
                columns: new[] { "tenant_id", "group_id" },
                principalSchema: "catalog",
                principalTable: "product_groups",
                principalColumns: new[] { "tenant_id", "id" },
                onDelete: ReferentialAction.Restrict);

            // A group is removed when empty (DELETE), so the table gets the ordinary read-write grant.
            migrationBuilder.Sql(RlsSql.EnableFor("catalog", "product_groups"));
            migrationBuilder.Sql(RlsSql.GrantApp("catalog", "product_groups", TablePrivileges.ReadWrite));
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "fk_products_product_groups_tenant_id_group_id",
                schema: "catalog",
                table: "products");

            migrationBuilder.DropTable(
                name: "product_groups",
                schema: "catalog");

            migrationBuilder.DropIndex(
                name: "ix_products_tenant_id_group_id",
                schema: "catalog",
                table: "products");

            migrationBuilder.DropColumn(
                name: "article",
                schema: "catalog",
                table: "products");

            migrationBuilder.DropColumn(
                name: "group_id",
                schema: "catalog",
                table: "products");
        }
    }
}
