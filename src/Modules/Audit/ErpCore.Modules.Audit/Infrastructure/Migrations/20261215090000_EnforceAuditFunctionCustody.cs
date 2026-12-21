using ErpCore.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ErpCore.Modules.Audit.Infrastructure.Migrations
{
    /// <summary>
    /// Puts the grants of the functions <c>erpcore_audit_maintainer</c> owns (<see cref="AddAuditMaintenance"/>,
    /// <see cref="AddAuditNetworkRetention"/>) back to their intended state on a database migrated before
    /// <see cref="FunctionCustodySql"/>: no EXECUTE for <c>PUBLIC</c> or <c>erpcore_app</c>, EXECUTE on the four entry points for the
    /// migration role. It works as the maintainer, so it needs <c>SET</c> on that role (or <c>ADMIN</c>, for the transaction), and it
    /// fails, rolling back, unless the result holds. No model change; Down changes nothing.
    /// </summary>
    internal partial class EnforceAuditFunctionCustody : Migration
    {
        private const string Role = "erpcore_audit_maintainer";

        private static readonly string[] OwnedFunctions =
        [
            "audit.uuid_v7()",
            "audit.regex_escape(text)",
            "audit.subject_patterns(text[])",
            "audit.value_matches(text, text[])",
            "audit.changes_match(jsonb, text[])",
            "audit.erase_values(jsonb, text[])",
            "audit.check_erasure(text[], text, boolean)",
            "audit.erase_subject(uuid, text[], text, boolean)",
            "audit.erase_global_subject(text[], text, boolean)",
            "audit.purge_before(timestamptz, text, text, boolean, integer, uuid, text, text)",
            "audit.network_match(jsonb)",
            "audit.erase_network_values(jsonb)",
            "audit.erase_network_before(timestamptz, text, boolean, integer, uuid, text)",
        ];

        private static readonly string[] EntryPoints =
        [
            "audit.erase_subject(uuid, text[], text, boolean)",
            "audit.erase_global_subject(text[], text, boolean)",
            "audit.purge_before(timestamptz, text, text, boolean, integer, uuid, text, text)",
            "audit.erase_network_before(timestamptz, text, boolean, integer, uuid, text)",
        ];

        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("SET LOCAL lock_timeout = '5s';");
            migrationBuilder.Sql(FunctionCustodySql.Repair(Role, OwnedFunctions, EntryPoints, []));
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
        }
    }
}
