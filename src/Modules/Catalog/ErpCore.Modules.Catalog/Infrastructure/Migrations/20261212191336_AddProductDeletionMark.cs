using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ErpCore.Modules.Catalog.Infrastructure.Migrations
{
    /// <summary>
    /// A product can be marked for deletion ("Silinməyə işarəli"), a state of its own beside <c>is_active</c>. Additive: one
    /// boolean, false on every existing row. RLS and grants are per table and cover the new column unchanged.
    /// </summary>
    internal partial class AddProductDeletionMark : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<bool>(
                name: "deletion_marked",
                schema: "catalog",
                table: "products",
                type: "boolean",
                nullable: false,
                defaultValue: false);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "deletion_marked",
                schema: "catalog",
                table: "products");
        }
    }
}
