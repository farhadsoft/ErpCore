using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ErpCore.Modules.Sales.Infrastructure.Migrations
{
    /// <summary>
    /// Temporary tables are searched first unless the search path names them, so the definer function that counts the instance's
    /// sends names <c>pg_temp</c> last, as every other one does (ERPCO-915).
    /// </summary>
    internal partial class PinInstanceSendsSearchPath : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder) =>
            migrationBuilder.Sql("ALTER FUNCTION sales.instance_sends_since(timestamptz) SET search_path = pg_catalog, sales, pg_temp");

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder) =>
            migrationBuilder.Sql("ALTER FUNCTION sales.instance_sends_since(timestamptz) SET search_path = pg_catalog, sales");
    }
}
