using ErpCore.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ErpCore.Modules.Audit.Infrastructure.Migrations
{
    /// <summary>
    /// Network data retention: security events store the client address and the user agent raw under the fixed fields
    /// <c>ip</c> and <c>userAgent</c> (personal data). Additive, no data migration, no model change: one more SECURITY DEFINER
    /// function of the NOLOGIN role <c>erpcore_audit_maintainer</c> that <see cref="AddAuditMaintenance"/> created.
    /// <list type="bullet">
    /// <item><c>audit.erase_network_before</c> blanks those values to <c>[erased]</c> in both audit tables after a cutoff: the
    /// row, its actor, its company and every other field stay. Batched per company under <c>app.tenant_id</c> (the maintainer has
    /// no UPDATE policy of its own, so <c>tenant_isolation</c> binds the update), skipping the maintenance ledger and every company
    /// on legal hold. Each applied call writes one <c>AuditRetention</c> ledger row.</item>
    /// <item>Only the migration role may execute it, through <c>scripts/audit-maintenance.sh erase-network</c>; <c>erpcore_app</c>
    /// never can. The helpers it calls are owned by the maintainer and closed to everyone else.</item>
    /// </list>
    /// Down keeps the role: roles belong to the whole cluster.
    /// </summary>
    internal partial class AddAuditNetworkRetention : Migration
    {
        private const string Role = "erpcore_audit_maintainer";

        private const string Ledger = "('AuditErasure', 'AuditRetention')";

        /// <summary>
        /// A row is due when its changes array carries an <c>ip</c> or <c>userAgent</c> element with a string old/new value that is
        /// not already <c>[erased]</c>: only those two field names, never a lookalike (<c>ipAddress</c>) and never another field.
        /// </summary>
        private const string NetworkMatcher = """
            CREATE FUNCTION audit.network_match(p_changes jsonb) RETURNS boolean
            LANGUAGE sql IMMUTABLE PARALLEL SAFE SET search_path = pg_catalog, pg_temp AS $function$
              SELECT CASE WHEN jsonb_typeof(p_changes) = 'array' THEN EXISTS (
                SELECT
                FROM jsonb_array_elements(p_changes) AS element(value)
                CROSS JOIN (VALUES ('old'), ('new')) AS side(key)
                WHERE element.value ->> 'field' IN ('ip', 'userAgent')
                  AND jsonb_typeof(element.value -> side.key) = 'string'
                  AND element.value ->> side.key <> '[erased]')
              ELSE false END
            $function$;

            -- Each ip/userAgent old/new string becomes "[erased]"; field names, every other element and the order stay as they were.
            CREATE FUNCTION audit.erase_network_values(p_changes jsonb) RETURNS jsonb
            LANGUAGE sql IMMUTABLE PARALLEL SAFE SET search_path = pg_catalog, pg_temp AS $function$
              SELECT COALESCE(jsonb_agg(
                CASE WHEN jsonb_typeof(element.value) = 'object' AND element.value ->> 'field' IN ('ip', 'userAgent') THEN
                  element.value
                  || CASE WHEN jsonb_typeof(element.value -> 'old') = 'string' AND element.value ->> 'old' <> '[erased]'
                       THEN jsonb_build_object('old', '[erased]'::text) ELSE '{}'::jsonb END
                  || CASE WHEN jsonb_typeof(element.value -> 'new') = 'string' AND element.value ->> 'new' <> '[erased]'
                       THEN jsonb_build_object('new', '[erased]'::text) ELSE '{}'::jsonb END
                ELSE element.value END
                ORDER BY element.position), '[]'::jsonb)
              FROM jsonb_array_elements(p_changes) WITH ORDINALITY AS element(value, position)
            $function$;
            """;

        /// <summary>Rows of <c>audit.entries</c> (alias <c>x</c>) a network erasure takes: older than the cutoff, not the ledger, not held.</summary>
        private const string EntriesDue = $$"""
            x.occurred_at < p_cutoff AND x.entity_type NOT IN {{Ledger}}
                    AND (p_tenant IS NULL OR x.tenant_id = p_tenant)
                    AND NOT EXISTS (SELECT FROM audit.legal_holds h WHERE h.tenant_id = x.tenant_id)
                    AND audit.network_match(x.changes)
            """;

        /// <summary>Rows of <c>audit.global_entries</c> (alias <c>x</c>) a network erasure takes; a hold matches the row's <c>entity_tenant_id</c>.</summary>
        private const string GlobalDue = $$"""
            x.occurred_at < p_cutoff AND x.entity_type NOT IN {{Ledger}}
                    AND (p_tenant IS NULL OR x.entity_tenant_id = p_tenant)
                    AND NOT EXISTS (SELECT FROM audit.legal_holds h WHERE h.tenant_id = x.entity_tenant_id)
                    AND audit.network_match(x.changes)
            """;

        private const string Function = $$"""
            -- Network retention: at most p_batch rows per table per call, oldest first, so a caller loops until a call reports 0.
            -- The ledger and every company on legal hold are skipped; p_tenant narrows the run to one company (global rows by
            -- entity_tenant_id). Only the ip/userAgent values change; the row, its actor and every other field stay.
            CREATE FUNCTION audit.erase_network_before(
                p_cutoff timestamptz,
                p_reason text,
                p_dry_run boolean DEFAULT true,
                p_batch integer DEFAULT 10000,
                p_tenant uuid DEFAULT NULL,
                p_run_id text DEFAULT NULL)
              RETURNS TABLE (table_name text, matched bigint, held_tenants bigint)
            LANGUAGE plpgsql SECURITY DEFINER SET search_path = pg_catalog, pg_temp AS $function$
            #variable_conflict use_column
            DECLARE
              v_previous text := current_setting('app.tenant_id', true);
              v_entries bigint := 0;
              v_global bigint := 0;
              v_held_entries bigint := 0;
              v_held_global bigint := 0;
              v_left bigint;
              v_count bigint;
              v_tenant uuid;
              v_id uuid;
            BEGIN
              IF p_dry_run IS NULL THEN
                RAISE EXCEPTION 'network erasure: dry run must be true or false' USING ERRCODE = 'invalid_parameter_value';
              END IF;
              IF p_cutoff IS NULL OR p_cutoff > now() THEN
                RAISE EXCEPTION 'network erasure: the cutoff must not lie in the future' USING ERRCODE = 'invalid_parameter_value';
              END IF;
              IF p_batch IS NULL OR p_batch < 1 THEN
                RAISE EXCEPTION 'network erasure: the batch size is at least 1' USING ERRCODE = 'invalid_parameter_value';
              END IF;
              IF NOT p_dry_run AND length(btrim(COALESCE(p_reason, ''))) = 0 THEN
                RAISE EXCEPTION 'network erasure: a reason is required to apply' USING ERRCODE = 'invalid_parameter_value';
              END IF;
              IF length(p_run_id) > 64 THEN
                RAISE EXCEPTION 'network erasure: the run id is at most 64 characters' USING ERRCODE = 'invalid_parameter_value';
              END IF;

              SELECT count(DISTINCT e.tenant_id) INTO v_held_entries
              FROM audit.entries e
              WHERE e.occurred_at < p_cutoff AND e.entity_type NOT IN {{Ledger}} AND (p_tenant IS NULL OR e.tenant_id = p_tenant)
                AND audit.network_match(e.changes)
                AND EXISTS (SELECT FROM audit.legal_holds h WHERE h.tenant_id = e.tenant_id);

              SELECT count(DISTINCT g.entity_tenant_id) INTO v_held_global
              FROM audit.global_entries g
              WHERE g.occurred_at < p_cutoff AND g.entity_type NOT IN {{Ledger}} AND (p_tenant IS NULL OR g.entity_tenant_id = p_tenant)
                AND audit.network_match(g.changes)
                AND EXISTS (SELECT FROM audit.legal_holds h WHERE h.tenant_id = g.entity_tenant_id);

              IF p_dry_run THEN
                SELECT count(*) INTO v_entries FROM audit.entries x WHERE {{EntriesDue}};
                SELECT count(*) INTO v_global FROM audit.global_entries x WHERE {{GlobalDue}};
              ELSE
                -- An update is bound to app.tenant_id (tenant_isolation), so the batch is erased one company at a time.
                v_left := p_batch;
                FOR v_tenant IN
                  SELECT DISTINCT b.tenant_id
                  FROM (SELECT x.tenant_id FROM audit.entries x WHERE {{EntriesDue}} ORDER BY x.occurred_at LIMIT p_batch) b
                LOOP
                  PERFORM set_config('app.tenant_id', v_tenant::text, true);
                  UPDATE audit.entries e SET changes = audit.erase_network_values(e.changes)
                  WHERE e.id IN (SELECT x.id FROM audit.entries x
                                 WHERE {{EntriesDue}} AND x.tenant_id = v_tenant ORDER BY x.occurred_at LIMIT v_left);
                  GET DIAGNOSTICS v_count = ROW_COUNT;
                  v_entries := v_entries + v_count;
                  v_left := v_left - v_count;
                  EXIT WHEN v_left <= 0;
                END LOOP;
                PERFORM set_config('app.tenant_id', COALESCE(v_previous, ''), true);

                UPDATE audit.global_entries g SET changes = audit.erase_network_values(g.changes)
                WHERE g.id IN (SELECT x.id FROM audit.global_entries x WHERE {{GlobalDue}} ORDER BY x.occurred_at LIMIT p_batch);
                GET DIAGNOSTICS v_global = ROW_COUNT;

                v_id := audit.uuid_v7();
                INSERT INTO audit.global_entries
                  (id, entity_type, entity_id, action, changes, user_id, entity_tenant_id, occurred_at, correlation_id)
                VALUES (v_id, 'AuditRetention', v_id::text, 'NetworkErased', jsonb_build_array(
                    jsonb_build_object('field', 'cutoff', 'old', NULL::text, 'new', p_cutoff::text),
                    jsonb_build_object('field', 'fields', 'old', NULL::text, 'new', 'ip, userAgent'),
                    jsonb_build_object('field', 'entries', 'old', NULL::text, 'new', v_entries::text),
                    jsonb_build_object('field', 'globalEntries', 'old', NULL::text, 'new', v_global::text),
                    jsonb_build_object('field', 'heldTenants', 'old', NULL::text, 'new', (v_held_entries + v_held_global)::text),
                    jsonb_build_object('field', 'reason', 'old', NULL::text, 'new', p_reason),
                    jsonb_build_object('field', 'operator', 'old', NULL::text, 'new', session_user::text)),
                  NULL, p_tenant, now(), p_run_id);
              END IF;

              RETURN QUERY
                SELECT r.name, r.matched, r.held
                FROM (VALUES ('entries'::text, v_entries, v_held_entries),
                             ('global_entries'::text, v_global, v_held_global)) AS r(name, matched, held);
            END;
            $function$;
            """;

        private static readonly string[] OwnedFunctions =
        [
            "audit.network_match(jsonb)",
            "audit.erase_network_values(jsonb)",
            "audit.erase_network_before(timestamptz, text, boolean, integer, uuid, text)",
        ];

        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("SET LOCAL lock_timeout = '5s';");
            migrationBuilder.Sql(NetworkMatcher);
            migrationBuilder.Sql(Function);

            // Same custody as AddAuditMaintenance: the maintainer owns the functions; EXECUTE goes to the migration role alone, for
            // the entry point. The helpers stay closed (the owner's implicit EXECUTE serves the call from inside it).
            migrationBuilder.Sql(FunctionCustodySql.Hand(Role, "audit", OwnedFunctions, [OwnedFunctions[^1]], []));
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("SET LOCAL lock_timeout = '5s';");
            migrationBuilder.Sql(string.Join('\n', OwnedFunctions.Reverse().Select(function => $"DROP FUNCTION {function};")));
        }
    }
}
