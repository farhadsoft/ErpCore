using System.Reflection;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace ErpCore.Modules.Identity.Infrastructure;

/// <summary>
/// The one way a migration changes what roles may do (GH #125). A migration runs on the owner connection, past the audit interceptor,
/// so the statement that grants or revokes also writes the trail: one <c>audit.entries</c> row per company and role changed, with no
/// user and the migration's id as the correlation id. Roles are matched by name in every company.
/// </summary>
internal static class PermissionMigrations
{
    /// <summary>The width of <c>audit.entries.correlation_id</c>.</summary>
    private const int CorrelationIdLength = 64;

    private const string DollarTag = "$permissions$";

    public static void GrantPermissions(
        this MigrationBuilder migrationBuilder, Migration migration, IReadOnlyList<string> roles, IReadOnlyList<string> permissions) =>
        Change(
            migrationBuilder,
            migration,
            "Created",
            $"""
            INSERT INTO identity.tenant_role_permissions (tenant_id, role_id, permission)
            SELECT r.tenant_id, r.id, p.permission
              FROM identity.tenant_roles r
             CROSS JOIN (VALUES {string.Join(", ", Literals(permissions).Select(permission => $"({permission})"))}) AS p(permission)
             WHERE r.name IN ({string.Join(", ", Literals(roles))})
            ON CONFLICT (role_id, permission) DO NOTHING
            """,
            returning: "tenant_id, role_id, permission");

    public static void RevokePermissions(
        this MigrationBuilder migrationBuilder, Migration migration, IReadOnlyList<string> roles, IReadOnlyList<string> permissions) =>
        Change(
            migrationBuilder,
            migration,
            "Deleted",
            $"""
            DELETE FROM identity.tenant_role_permissions p
             USING identity.tenant_roles r
             WHERE p.role_id = r.id
               AND r.name IN ({string.Join(", ", Literals(roles))})
               AND p.permission IN ({string.Join(", ", Literals(permissions))})
            """,
            returning: "p.tenant_id, p.role_id, p.permission");

    private static void Change(MigrationBuilder migrationBuilder, Migration migration, string action, string statement, string returning)
    {
        ArgumentNullException.ThrowIfNull(migrationBuilder);
        ArgumentNullException.ThrowIfNull(migration);

        var id = migration.GetType().GetCustomAttribute<MigrationAttribute>()?.Id;
        if (id is null || id.Length > CorrelationIdLength)
        {
            throw new InvalidOperationException(
                $"{migration.GetType().Name} needs a [Migration] id of at most {CorrelationIdLength} characters for the audit trail");
        }

        // The same shape the interceptor writes: an added row has only new values, a removed one only old values.
        string Field(string name, string value) => action == "Created"
            ? $"jsonb_build_object('field', '{name}', 'old', NULL, 'new', {value})"
            : $"jsonb_build_object('field', '{name}', 'old', {value}, 'new', NULL)";

        migrationBuilder.Sql(
            $"""
            DO {DollarTag}
            BEGIN
              -- Audit migrates last: on an empty database its table does not exist yet, and there is no company to record for.
              IF to_regclass('audit.entries') IS NULL THEN
                {statement};
              ELSE
                WITH changed AS (
                  {statement}
                  RETURNING {returning}
                )
                INSERT INTO audit.entries (id, tenant_id, entity_type, entity_id, action, changes, user_id, occurred_at, correlation_id)
                SELECT gen_random_uuid(), c.tenant_id, 'RolePermission', c.role_id::text, '{action}',
                       jsonb_build_array(
                         {Field("Role", "r.name")},
                         {Field("Permission", "string_agg(c.permission, ', ' ORDER BY c.permission)")}),
                       NULL, now(), {Literal(id)}
                  FROM changed c
                  JOIN identity.tenant_roles r ON r.id = c.role_id
                 GROUP BY c.tenant_id, c.role_id, r.name;
              END IF;
            END
            {DollarTag};
            """);
    }

    private static IEnumerable<string> Literals(IReadOnlyList<string> values)
    {
        ArgumentNullException.ThrowIfNull(values);
        ArgumentOutOfRangeException.ThrowIfZero(values.Count);
        return values.Select(Literal);
    }

    /// <summary>The values are constants of a migration, never input; a dollar sign is still refused, as it could end the block.</summary>
    private static string Literal(string value)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(value);
        return value.Contains('$', StringComparison.Ordinal)
            ? throw new ArgumentException($"A permission or role name cannot contain '$': {value}", nameof(value))
            : $"'{value.Replace("'", "''", StringComparison.Ordinal)}'";
    }
}
