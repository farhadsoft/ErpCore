using System;
using ErpCore.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ErpCore.Modules.Metadata.Infrastructure.Migrations
{
    /// <inheritdoc />
    internal partial class AddImportChoices : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "import_choices",
                schema: "metadata",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    kind = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    field = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    text = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    value = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_import_choices", x => x.id);
                });

            migrationBuilder.CreateIndex(
                name: "ix_import_choices_tenant_id_kind_field_text",
                schema: "metadata",
                table: "import_choices",
                columns: new[] { "tenant_id", "kind", "field", "text" },
                unique: true);

            // A later choice replaces an earlier one, so the runtime role may read, insert and update, nothing else.
            migrationBuilder.Sql(RlsSql.EnableFor("metadata", "import_choices"));
            migrationBuilder.Sql(RlsSql.GrantApp("metadata", "import_choices", TablePrivileges.NoDelete));
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "import_choices",
                schema: "metadata");
        }
    }
}
