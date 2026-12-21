using ErpCore.Infrastructure.Persistence;

namespace ErpCore.Infrastructure.Idempotency;

/// <summary>
/// The expired-key sweep as a database function, so the runtime role runs it and the host needs no owner connection.
/// <list type="bullet">
/// <item>Role <c>erpcore_idempotency_sweeper</c> (NOLOGIN, NOINHERIT, NOBYPASSRLS, granted to nobody) owns
/// <c>&lt;schema&gt;.sweep_idempotency_keys()</c>, a <c>SECURITY DEFINER</c> function that only <c>erpcore_app</c> may execute.</item>
/// <item>The role sees and deletes only rows older than the key lifetime (its own policies), across companies, because the sweep
/// has no company; it may not insert or update. A key without a stored answer is counted and kept.</item>
/// <item>The cut-off is the database's clock, never a caller's value, so the app cannot sweep a key that is still valid.</item>
/// </list>
/// Creating the role and handing it the function needs a superuser or <c>CREATEROLE</c>, like the audit maintainer
/// (docs/self-hosting.md). Down keeps the role: roles belong to the whole cluster.
/// </summary>
public static class IdempotencySql
{
    public const string SweeperRole = "erpcore_idempotency_sweeper";

    /// <summary>In step with <see cref="IdempotencyEntry.Lifetime"/> (24 hours).</summary>
    private const string Expired = "created_at <= now() - interval '24 hours'";

    public static string Function(string schema) => $"{Validate(schema)}.sweep_idempotency_keys()";

    /// <summary>The role (once per cluster), its policies and grants on the module's key table, and the function.</summary>
    public static string CreateSweep(string schema)
    {
        Validate(schema);
        return $$"""
            DO $role$
            BEGIN
              IF NOT EXISTS (SELECT FROM pg_catalog.pg_roles WHERE rolname = '{{SweeperRole}}') THEN
                CREATE ROLE {{SweeperRole}} NOLOGIN NOSUPERUSER NOBYPASSRLS NOINHERIT NOCREATEDB NOCREATEROLE;
              ELSIF EXISTS (SELECT FROM pg_catalog.pg_roles WHERE rolname = '{{SweeperRole}}' AND (rolcanlogin OR rolsuper OR rolbypassrls)) THEN
                RAISE EXCEPTION 'role {{SweeperRole}} exists and can log in, is a superuser or bypasses row-level security';
              END IF;
            END $role$;
            GRANT USAGE ON SCHEMA {{schema}} TO {{SweeperRole}};
            GRANT SELECT, DELETE ON {{schema}}.idempotency_keys TO {{SweeperRole}};
            CREATE POLICY sweeper_read ON {{schema}}.idempotency_keys FOR SELECT TO {{SweeperRole}} USING ({{Expired}});
            CREATE POLICY sweeper_delete ON {{schema}}.idempotency_keys FOR DELETE TO {{SweeperRole}} USING ({{Expired}} AND body IS NOT NULL);

            CREATE FUNCTION {{schema}}.sweep_idempotency_keys(OUT deleted bigint, OUT stuck bigint)
            LANGUAGE plpgsql SECURITY DEFINER SET search_path = pg_catalog, pg_temp AS $function$
            BEGIN
              -- Only a row that carries its answer may go: a bodyless row is a command with no recorded outcome, and deleting it
              -- would let the next retry run that command again.
              DELETE FROM {{schema}}.idempotency_keys WHERE {{Expired}} AND body IS NOT NULL;
              GET DIAGNOSTICS deleted = ROW_COUNT;
              SELECT count(*) INTO stuck FROM {{schema}}.idempotency_keys WHERE {{Expired}} AND body IS NULL;
            END;
            $function$;

            -- The role owns the function, so a call runs as that role and nothing more; erpcore_app alone may execute it.
            {{FunctionCustodySql.Hand(SweeperRole, schema, [Function(schema)], [], [Function(schema)])}}
            """;
    }

    public static string DropSweep(string schema)
    {
        Validate(schema);
        return $"""
            DROP FUNCTION IF EXISTS {schema}.sweep_idempotency_keys();
            DROP POLICY IF EXISTS sweeper_delete ON {schema}.idempotency_keys;
            DROP POLICY IF EXISTS sweeper_read ON {schema}.idempotency_keys;
            REVOKE ALL ON {schema}.idempotency_keys FROM {SweeperRole};
            REVOKE USAGE ON SCHEMA {schema} FROM {SweeperRole};
            """;
    }

    private static string Validate(string schema) =>
        schema is "sales" or "inventory" or "payments"
            ? schema
            : throw new ArgumentException($"'{schema}' is not a module with idempotency keys.", nameof(schema));
}
