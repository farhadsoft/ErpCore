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

    /// <summary>
    /// Adds a role to every company that has none of this name, with these permissions and no member. A company's own role of the same
    /// name stays as it is.
    /// </summary>
    public static void AddRole(
        this MigrationBuilder migrationBuilder, Migration migration, string role, IReadOnlyList<string> permissions) =>
        Change(
            migrationBuilder,
            migration,
            "Created",
            $"""
            INSERT INTO identity.tenant_role_permissions (tenant_id, role_id, permission)
            SELECT a.tenant_id, a.id, p.permission
              FROM added a
             CROSS JOIN (VALUES {string.Join(", ", Literals(permissions).Select(permission => $"({permission})"))}) AS p(permission)
            """,
            returning: "tenant_id, role_id, permission",
            first: $"""
            added AS (
              INSERT INTO identity.tenant_roles (id, tenant_id, name)
              SELECT gen_random_uuid(), t.id, {Literal(role)} FROM identity.tenants t
              ON CONFLICT (tenant_id, name) DO NOTHING
              RETURNING id, tenant_id
            )
            """,
            newRole: role);

    /// <summary>
    /// Takes back <see cref="AddRole"/>. A role that has a member, or whose permissions were changed since, stays whole: removing it
    /// would shut that person out, and <see cref="AddRole"/> finds it again.
    /// </summary>
    public static void RemoveUnusedRole(
        this MigrationBuilder migrationBuilder, Migration migration, string role, IReadOnlyList<string> permissions) =>
        Change(
            migrationBuilder,
            migration,
            "Deleted",
            """
            DELETE FROM identity.tenant_role_permissions p
             USING removed d
             WHERE p.role_id = d.id
            """,
            returning: "p.tenant_id, p.role_id, p.permission",
            first: $"""
            removed AS (
              DELETE FROM identity.tenant_roles r
               WHERE r.name = {Literal(role)}
                 AND NOT EXISTS (SELECT 1 FROM identity.membership_roles m WHERE m.role_id = r.id)
                 AND (SELECT array_agg(p.permission::text ORDER BY p.permission::text COLLATE "C")
                        FROM identity.tenant_role_permissions p WHERE p.role_id = r.id)
                     = ARRAY[{string.Join(", ", Literals([.. permissions.Order(StringComparer.Ordinal)]))}]::text[]
              RETURNING r.id
            )
            """);

    /// <param name="first">A named query the statement reads from, or nothing.</param>
    /// <param name="newRole">The role's name when the same statement adds the role, and so cannot read it back.</param>
    private static void Change(
        MigrationBuilder migrationBuilder,
        Migration migration,
        string action,
        string statement,
        string returning,
        string? first = null,
        string? newRole = null)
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

        var roleName = newRole is null ? "r.name" : Literal(newRole);
        var roles = newRole is null ? "JOIN identity.tenant_roles r ON r.id = c.role_id" : string.Empty;
        var grouping = newRole is null ? ", r.name" : string.Empty;

        migrationBuilder.Sql(
            $"""
            DO {DollarTag}
            BEGIN
              -- Audit migrates last: on an empty database its table does not exist yet, and there is no company to record for.
              IF to_regclass('audit.entries') IS NULL THEN
                {(first is null ? string.Empty : $"WITH {first}")}
                {statement};
              ELSE
                WITH {(first is null ? string.Empty : $"{first},")} changed AS (
                  {statement}
                  RETURNING {returning}
                )
                INSERT INTO audit.entries (id, tenant_id, entity_type, entity_id, action, changes, user_id, occurred_at, correlation_id)
                SELECT gen_random_uuid(), c.tenant_id, 'RolePermission', c.role_id::text, '{action}',
                       jsonb_build_array(
                         {Field("Role", roleName)},
                         {Field("Permission", "string_agg(c.permission, ', ' ORDER BY c.permission)")}),
                       NULL, now(), {Literal(id)}
                  FROM changed c
                  {roles}
                 GROUP BY c.tenant_id, c.role_id{grouping};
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
