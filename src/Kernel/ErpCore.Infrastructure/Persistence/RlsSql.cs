using System.Text.RegularExpressions;

namespace ErpCore.Infrastructure.Persistence;

/// <summary>
/// SQL that migrations run for every tenant-owned table. The application connects as <c>erpcore_app</c>, a role that is
/// neither superuser nor table owner, so these policies cannot be bypassed (architecture rule 9).
/// </summary>
public static partial class RlsSql
{
    /// <summary>
    /// Enables and forces row-level security and creates the <c>tenant_isolation</c> policy: a row is visible and writable
    /// only when its <c>tenant_id</c> equals the session setting <c>app.tenant_id</c>. No tenant set means no rows.
    /// </summary>
    public static string EnableFor(string schema, string table)
    {
        Validate(schema, table);
        var qualified = Qualified(schema, table);
        return $"""
            ALTER TABLE {qualified} ENABLE ROW LEVEL SECURITY;
            ALTER TABLE {qualified} FORCE ROW LEVEL SECURITY;
            CREATE POLICY tenant_isolation ON {qualified}
              USING (tenant_id = NULLIF(current_setting('app.tenant_id', true), '')::uuid)
              WITH CHECK (tenant_id = NULLIF(current_setting('app.tenant_id', true), '')::uuid);
            """;
    }

    /// <summary>
    /// Enables and forces row-level security for the table that links users to tenants (<c>user_id</c>, <c>tenant_id</c>,
    /// <c>status</c>), with one policy per command and a trigger that guards updates. With neither <c>app.user_id</c> nor
    /// <c>app.tenant_id</c> set nothing matches.
    /// <list type="bullet">
    /// <item><c>membership_select</c>: a row is visible when its <c>user_id</c> equals <c>app.user_id</c> (a user lists their own
    /// companies before choosing one) or its <c>tenant_id</c> equals <c>app.tenant_id</c> (a company lists its members).</item>
    /// <item><c>membership_insert</c>: only into the current company (<c>tenant_id = app.tenant_id</c>). A user without a company
    /// cannot create a membership, not even their own.</item>
    /// <item><c>membership_update</c>: the rows <c>membership_select</c> shows.</item>
    /// <item>No <c>DELETE</c> policy, and <see cref="TablePrivileges.NoDelete"/> grants no <c>DELETE</c>: a membership is disabled, not removed.</item>
    /// <item>Trigger <c>guard_memberships</c> (<c>BEFORE UPDATE</c>, every role, the owner included): <c>user_id</c> and
    /// <c>tenant_id</c> never change, and outside the row's own company (<c>app.tenant_id</c> empty or another company, that is, a
    /// user acting on their own row) the only change is <c>status</c> from <c>Invited</c> to <c>Active</c>, accepting an invitation.
    /// Inside the company any other change of <c>status</c> is the company's business. Violations are SQLSTATE <c>23001</c>
    /// (<c>restrict_violation</c>), raised before the policy's <c>WITH CHECK</c> is evaluated. A data migration that must change
    /// other memberships disables the trigger for its one statement and enables it again in the same transaction, asserting
    /// afterwards that it is on (<c>AddInvitationExpiry</c> shows how): table-owner privilege, never application code and never a
    /// fixture. <see cref="GuardMemberships"/> later replaces the function with the invitation rules.</item>
    /// </list>
    /// The select and update policies admit both kinds of row at once, so code that reads the table still filters by the user or
    /// the tenant it means. The status strings are those of <c>MembershipStatus</c> in the Identity module.
    /// </summary>
    public static string EnableForUserOrTenant(string schema, string table)
    {
        Validate(schema, table);
        var qualified = Qualified(schema, table);
        return $"""
            ALTER TABLE {qualified} ENABLE ROW LEVEL SECURITY;
            ALTER TABLE {qualified} FORCE ROW LEVEL SECURITY;
            CREATE POLICY membership_select ON {qualified} FOR SELECT
              USING (user_id = {UserSetting} OR tenant_id = {TenantSetting});
            CREATE POLICY membership_insert ON {qualified} FOR INSERT
              WITH CHECK (tenant_id = {TenantSetting});
            CREATE POLICY membership_update ON {qualified} FOR UPDATE
              USING (user_id = {UserSetting} OR tenant_id = {TenantSetting})
              WITH CHECK (user_id = {UserSetting} OR tenant_id = {TenantSetting});
            {GuardFunction(schema, invitationRules: false)}
            CREATE TRIGGER guard_memberships BEFORE UPDATE ON {qualified}
              FOR EACH ROW EXECUTE FUNCTION "{schema}".guard_memberships();
            """;
    }

    /// <summary>
    /// Replaces the function behind the trigger <c>guard_memberships</c> that <see cref="EnableForUserOrTenant"/> created. Without
    /// <paramref name="withInvitationRules"/> it is that original function; with them it also holds the invitation rules, for every
    /// role and inside the company as much as outside it:
    /// <list type="bullet">
    /// <item><c>Invited</c> becomes <c>Active</c> only while <c>expires_at</c> lies after <c>statement_timestamp()</c>, the database's
    /// clock for the statement; a missing expiry counts as expired.</item>
    /// <item>Only <c>Invited</c> (or <c>Revoked</c> itself) becomes <c>Revoked</c>: a member is disabled, not revoked.</item>
    /// <item><c>Revoked</c> only becomes <c>Invited</c> again (the company sends the invitation anew), which outside the company the
    /// rule above already refuses.</item>
    /// </list>
    /// </summary>
    public static string GuardMemberships(string schema, bool withInvitationRules)
    {
        ValidateIdentifier(schema, nameof(schema));
        return GuardFunction(schema, withInvitationRules);
    }

    private const string UserSetting = "NULLIF(current_setting('app.user_id', true), '')::uuid";

    private const string TenantSetting = "NULLIF(current_setting('app.tenant_id', true), '')::uuid";

    // Appended after the original rules, so the function without them stays exactly what AddTenancy created.
    private const string InvitationRules = """

          IF OLD.status = 'Invited' AND NEW.status = 'Active'
            AND (OLD.expires_at IS NULL OR OLD.expires_at <= statement_timestamp()) THEN
            RAISE EXCEPTION '%.%: the invitation has expired', TG_TABLE_SCHEMA, TG_TABLE_NAME
              USING ERRCODE = 'restrict_violation';
          END IF;
          IF NEW.status = 'Revoked' AND OLD.status NOT IN ('Invited', 'Revoked') THEN
            RAISE EXCEPTION '%.%: only a pending invitation can be revoked', TG_TABLE_SCHEMA, TG_TABLE_NAME
              USING ERRCODE = 'restrict_violation';
          END IF;
          IF OLD.status = 'Revoked' AND NEW.status NOT IN ('Revoked', 'Invited') THEN
            RAISE EXCEPTION '%.%: a revoked invitation can only be sent again', TG_TABLE_SCHEMA, TG_TABLE_NAME
              USING ERRCODE = 'restrict_violation';
          END IF;
        """;

    private static string GuardFunction(string schema, bool invitationRules) =>
        $"""
        CREATE OR REPLACE FUNCTION "{schema}".guard_memberships() RETURNS trigger
        LANGUAGE plpgsql AS $function$
        BEGIN
          IF NEW.user_id IS DISTINCT FROM OLD.user_id OR NEW.tenant_id IS DISTINCT FROM OLD.tenant_id THEN
            RAISE EXCEPTION '%.%: user_id and tenant_id cannot change', TG_TABLE_SCHEMA, TG_TABLE_NAME
              USING ERRCODE = 'restrict_violation';
          END IF;
          IF {TenantSetting} IS DISTINCT FROM OLD.tenant_id
            AND NOT (OLD.status = 'Invited' AND NEW.status = 'Active' AND to_jsonb(NEW) - 'status' = to_jsonb(OLD) - 'status') THEN
            RAISE EXCEPTION '%.%: outside its own company a membership can only change from Invited to Active', TG_TABLE_SCHEMA, TG_TABLE_NAME
              USING ERRCODE = 'restrict_violation';
          END IF;{(invitationRules ? InvitationRules : string.Empty)}
          RETURN NEW;
        END;
        $function$;
        """;

    /// <summary>
    /// Grants the application role exactly the privileges of <paramref name="privileges"/> on a table the migration created,
    /// plus <c>USAGE</c> on its schema. There is no default set: a journal cannot silently receive <c>UPDATE</c> and <c>DELETE</c>.
    /// The grant binds only the runtime role; <see cref="PreventMutation"/> binds everyone else.
    /// </summary>
    public static string GrantApp(string schema, string table, TablePrivileges privileges)
    {
        Validate(schema, table);
        var list = privileges switch
        {
            TablePrivileges.AppendOnly => "SELECT, INSERT",
            TablePrivileges.NoDelete => "SELECT, INSERT, UPDATE",
            TablePrivileges.ReadWrite => "SELECT, INSERT, UPDATE, DELETE",
            _ => throw new ArgumentOutOfRangeException(nameof(privileges), privileges, "Unknown table privilege set."),
        };

        return $"""
            GRANT USAGE ON SCHEMA "{schema}" TO erpcore_app;
            GRANT {list} ON {Qualified(schema, table)} TO erpcore_app;
            """;
    }

    /// <summary>
    /// Makes a table append-only for every role, the table owner and superusers included: a statement trigger refuses
    /// <c>UPDATE</c>, <c>DELETE</c> and <c>TRUNCATE</c> with SQLSTATE <c>23001</c> (<c>restrict_violation</c>), even when no row
    /// matches. A grant cannot do this, because the owner needs none. Every journal table uses it together with
    /// <see cref="TablePrivileges.AppendOnly"/>. It stops code and migrations that mutate by mistake; whoever can
    /// <c>ALTER TABLE ... DISABLE TRIGGER</c> or drop the table can still remove it.
    /// <para>
    /// The audit tables are the one exception: migration <c>AddAuditMaintenance</c> points their <c>prevent_mutation</c> trigger at
    /// <c>audit.prevent_mutation_except_maintenance()</c>, which lets UPDATE and DELETE (never TRUNCATE) through for the NOLOGIN role
    /// <c>erpcore_audit_maintainer</c> alone, the owner of the retention and erasure functions. Calling this method for a new
    /// audit table recreates <c>audit.prevent_mutation()</c> without that exception, so the new table stays closed to maintenance until a
    /// migration decides otherwise.
    /// </para>
    /// </summary>
    public static string PreventMutation(string schema, string table)
    {
        Validate(schema, table);
        return $"""
            CREATE OR REPLACE FUNCTION "{schema}".prevent_mutation() RETURNS trigger
            LANGUAGE plpgsql AS $function$
            BEGIN
              RAISE EXCEPTION '%.% is append-only: % is not allowed', TG_TABLE_SCHEMA, TG_TABLE_NAME, TG_OP
                USING ERRCODE = 'restrict_violation';
            END;
            $function$;
            CREATE TRIGGER prevent_mutation BEFORE UPDATE OR DELETE OR TRUNCATE ON {Qualified(schema, table)}
              FOR EACH STATEMENT EXECUTE FUNCTION "{schema}".prevent_mutation();
            """;
    }

    // Identifiers are quoted and interpolated into DDL, so only plain names are accepted (letters, digits, underscore).
    internal static void Validate(string schema, string table)
    {
        ValidateIdentifier(schema, nameof(schema));
        ValidateIdentifier(table, nameof(table));
    }

    /// <summary>Refuses anything that is not a plain SQL identifier; every helper that interpolates a name into DDL calls it.</summary>
    internal static void ValidateIdentifier(string value, string parameterName)
    {
        if (!Identifier().IsMatch(value))
        {
            throw new ArgumentException($"'{value}' is not a plain SQL identifier.", parameterName);
        }
    }

    private static string Qualified(string schema, string table) => $"\"{schema}\".\"{table}\"";

    [GeneratedRegex("^[A-Za-z_][A-Za-z0-9_]*$")]
    private static partial Regex Identifier();
}
