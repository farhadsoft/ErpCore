using System;
using ErpCore.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ErpCore.Modules.Numbering.Infrastructure.Migrations
{
    /// <inheritdoc />
    internal partial class InitialNumbering : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.EnsureSchema(
                name: "numbering");

            migrationBuilder.CreateTable(
                name: "number_series",
                schema: "numbering",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    code = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    prefix = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    year = table.Column<int>(type: "integer", nullable: false),
                    last_value = table.Column<long>(type: "bigint", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_number_series", x => x.id);
                });

            migrationBuilder.CreateIndex(
                name: "ix_number_series_tenant_id_code_year",
                schema: "numbering",
                table: "number_series",
                columns: new[] { "tenant_id", "code", "year" },
                unique: true);

            // Architecture rule 9: tenant_id + RLS policy. The runtime role erpcore_app gets table privileges here, never ownership.
            migrationBuilder.Sql(RlsSql.EnableFor("numbering", "number_series"));
            migrationBuilder.Sql(RlsSql.GrantApp("numbering", "number_series", TablePrivileges.ReadWrite));
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "number_series",
                schema: "numbering");
        }
    }
}
