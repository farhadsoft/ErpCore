using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ErpCore.Modules.Identity.Infrastructure.Migrations
{
    /// <summary>
    /// The metadata read permission split into reading definitions and reading records: a role that could read the definitions
    /// could already see the values the generic UI showed, so it keeps both. Manage stays with the company's admins (who hold
    /// <c>*</c>) and write is granted to nobody: a company decides who may create records.
    /// </summary>
    internal partial class RenameMetadataReadPermission : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(
                """
                UPDATE identity.tenant_role_permissions
                   SET permission = 'metadata.definitions.read'
                 WHERE permission = 'metadata.entities.read';

                INSERT INTO identity.tenant_role_permissions (tenant_id, role_id, permission)
                SELECT tenant_id, role_id, 'metadata.records.read'
                  FROM identity.tenant_role_permissions
                 WHERE permission = 'metadata.definitions.read'
                ON CONFLICT (role_id, permission) DO NOTHING;
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(
                """
                DELETE FROM identity.tenant_role_permissions WHERE permission = 'metadata.records.read';

                UPDATE identity.tenant_role_permissions
                   SET permission = 'metadata.entities.read'
                 WHERE permission = 'metadata.definitions.read';
                """);
        }
    }
}
