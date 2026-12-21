using ErpCore.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ErpCore.Modules.Audit.Infrastructure.Migrations
{
    /// <summary>
    /// Audit retention and GDPR erasure: the only path that changes or removes an audit row. Additive, no data migration.
    /// <list type="bullet">
    /// <item>Role <c>erpcore_audit_maintainer</c> (NOLOGIN, NOINHERIT, NOBYPASSRLS, never granted to anyone) owns three
    /// <c>SECURITY DEFINER</c> functions, which only the migration role may execute: <c>audit.erase_subject</c> (one company),
    /// <c>audit.erase_global_subject</c> and <c>audit.purge_before</c>. The owner-run <c>scripts/audit-maintenance.sh</c> calls them;
    /// <c>erpcore_app</c> never can.</item>
    /// <item>The statement trigger <c>prevent_mutation</c> moves to <c>audit.prevent_mutation_except_maintenance()</c>: UPDATE and DELETE
    /// pass for that role alone, TRUNCATE for nobody. A new function name, so a later <see cref="RlsSql.PreventMutation"/> for an audit
    /// table, which recreates <c>audit.prevent_mutation()</c>, cannot remove the exception or widen it.</item>
    /// <item>The maintainer may update only <c>changes</c> (a column grant). It has no UPDATE policy, so <c>tenant_isolation</c> binds an
    /// erasure to <c>app.tenant_id</c>; it reads and deletes across companies (retention is by time).</item>
    /// <item>The row trigger <c>protect_ledger</c> keeps the maintenance ledger (<c>AuditErasure</c>, <c>AuditRetention</c> rows): nobody
    /// updates or deletes such a row, and only the maintainer inserts one.</item>
    /// <item><c>audit.legal_holds</c>: a company on hold is skipped by every purge. The owner writes it; the maintainer only reads it.</item>
    /// </list>
    /// Creating the role and handing it the functions needs a superuser or <c>CREATEROLE</c> (docs/self-hosting.md). Down keeps the role:
    /// roles belong to the whole cluster.
    /// </summary>
    internal partial class AddAuditMaintenance : Migration
    {
        private const string Role = "erpcore_audit_maintainer";

        private const string Ledger = "('AuditErasure', 'AuditRetention')";

        /// <summary>The role, created once per cluster; an existing one that could log in or bypass row-level security is refused.</summary>
        private const string CreateRole = $$"""
            DO $role$
            BEGIN
              IF NOT EXISTS (SELECT FROM pg_catalog.pg_roles WHERE rolname = '{{Role}}') THEN
                CREATE ROLE {{Role}} NOLOGIN NOSUPERUSER NOBYPASSRLS NOINHERIT NOCREATEDB NOCREATEROLE;
              ELSIF EXISTS (SELECT FROM pg_catalog.pg_roles WHERE rolname = '{{Role}}' AND (rolcanlogin OR rolsuper OR rolbypassrls)) THEN
                RAISE EXCEPTION 'role {{Role}} exists and can log in, is a superuser or bypasses row-level security';
              END IF;
            END $role$;
            GRANT USAGE ON SCHEMA audit TO {{Role}};
            GRANT SELECT, INSERT, DELETE, UPDATE (changes) ON audit.entries, audit.global_entries TO {{Role}};
            CREATE POLICY maintainer_read ON audit.entries FOR SELECT TO {{Role}} USING (true);
            CREATE POLICY maintainer_purge ON audit.entries FOR DELETE TO {{Role}} USING (true);
            """;

        private const string LegalHolds = """
            CREATE TABLE audit.legal_holds (
              tenant_id uuid NOT NULL CONSTRAINT pk_legal_holds PRIMARY KEY,
              reason text NOT NULL,
              since timestamptz NOT NULL DEFAULT now());
            """;

        // A company sees only its own hold (no endpoint reads it); the maintainer reads every hold and writes none.
        private const string LegalHoldGrants = $$"""
            GRANT SELECT ON audit.legal_holds TO erpcore_app;
            GRANT SELECT ON audit.legal_holds TO {{Role}};
            CREATE POLICY maintainer_read_holds ON audit.legal_holds FOR SELECT TO {{Role}} USING (true);
            """;

        private const string Triggers = $$"""
            CREATE FUNCTION audit.prevent_mutation_except_maintenance() RETURNS trigger
            LANGUAGE plpgsql AS $function$
            BEGIN
              -- A statement trigger: TRUNCATE never passes, not even for the maintainer.
              IF TG_OP IN ('UPDATE', 'DELETE') AND current_user = '{{Role}}' THEN
                RETURN NULL;
              END IF;
              RAISE EXCEPTION '%.% is append-only: % is not allowed', TG_TABLE_SCHEMA, TG_TABLE_NAME, TG_OP
                USING ERRCODE = 'restrict_violation';
            END;
            $function$;
            CREATE OR REPLACE TRIGGER prevent_mutation BEFORE UPDATE OR DELETE OR TRUNCATE ON audit.entries
              FOR EACH STATEMENT EXECUTE FUNCTION audit.prevent_mutation_except_maintenance();
            CREATE OR REPLACE TRIGGER prevent_mutation BEFORE UPDATE OR DELETE OR TRUNCATE ON audit.global_entries
              FOR EACH STATEMENT EXECUTE FUNCTION audit.prevent_mutation_except_maintenance();

            -- A row trigger fires before the policy's WITH CHECK, for every role.
            CREATE FUNCTION audit.protect_ledger() RETURNS trigger
            LANGUAGE plpgsql AS $function$
            BEGIN
              IF TG_OP = 'INSERT' THEN
                IF NEW.entity_type IN {{Ledger}} AND current_user <> '{{Role}}' THEN
                  RAISE EXCEPTION 'audit ledger rows are written by maintenance only' USING ERRCODE = 'restrict_violation';
                END IF;
                RETURN NEW;
              END IF;
              IF OLD.entity_type IN {{Ledger}} THEN
                RAISE EXCEPTION 'audit ledger row %: % is not allowed', OLD.id, TG_OP USING ERRCODE = 'restrict_violation';
              END IF;
              RETURN CASE WHEN TG_OP = 'DELETE' THEN OLD ELSE NEW END;
            END;
            $function$;
            CREATE TRIGGER protect_ledger BEFORE INSERT OR UPDATE OR DELETE ON audit.entries
              FOR EACH ROW EXECUTE FUNCTION audit.protect_ledger();
            CREATE TRIGGER protect_ledger BEFORE INSERT OR UPDATE OR DELETE ON audit.global_entries
              FOR EACH ROW EXECUTE FUNCTION audit.protect_ledger();
            """;

        /// <summary>
        /// The matcher (R2): only the string <c>old</c>/<c>new</c> values of each <c>{field, old, new}</c> element are read, never
        /// <c>field</c>. A value matches when it contains an identifier as a whole token, case-insensitively: the identifier is
        /// regex-escaped and bounded by the start, the end or a non-alphanumeric character, so <c>anna@x.pl</c> leaves <c>joanna@x.pl</c>
        /// alone. Equality is the anchored case of the same pattern. Character classes and case folding follow the database's ctype.
        /// </summary>
        private const string Matcher = """
            CREATE FUNCTION audit.uuid_v7() RETURNS uuid
            LANGUAGE sql VOLATILE SET search_path = pg_catalog, pg_temp AS $function$
              SELECT encode(
                set_bit(set_bit(
                  overlay(uuid_send(gen_random_uuid())
                    PLACING substring(int8send(floor(extract(epoch FROM clock_timestamp()) * 1000)::bigint) FROM 3) FROM 1 FOR 6),
                  52, 1), 53, 1),
                'hex')::uuid
            $function$;

            CREATE FUNCTION audit.regex_escape(p_text text) RETURNS text
            LANGUAGE sql IMMUTABLE STRICT PARALLEL SAFE SET search_path = pg_catalog, pg_temp AS $function$
              SELECT regexp_replace(p_text, '([][\\.^$*+?(){}|-])', '\\\1', 'g')
            $function$;

            CREATE FUNCTION audit.subject_patterns(p_identifiers text[]) RETURNS text[]
            LANGUAGE sql IMMUTABLE PARALLEL SAFE SET search_path = pg_catalog, pg_temp AS $function$
              SELECT array_agg('(^|[^[:alnum:]])' || audit.regex_escape(btrim(i.identifier)) || '($|[^[:alnum:]])')
              FROM unnest(p_identifiers) AS i(identifier)
            $function$;

            CREATE FUNCTION audit.value_matches(p_value text, p_patterns text[]) RETURNS boolean
            LANGUAGE sql IMMUTABLE PARALLEL SAFE SET search_path = pg_catalog, pg_temp AS $function$
              SELECT p_value ~* ANY (p_patterns)
            $function$;

            CREATE FUNCTION audit.changes_match(p_changes jsonb, p_patterns text[]) RETURNS boolean
            LANGUAGE sql IMMUTABLE PARALLEL SAFE SET search_path = pg_catalog, pg_temp AS $function$
              SELECT CASE WHEN jsonb_typeof(p_changes) = 'array' THEN EXISTS (
                SELECT
                FROM jsonb_array_elements(p_changes) AS element(value)
                CROSS JOIN (VALUES ('old'), ('new')) AS side(key)
                WHERE jsonb_typeof(element.value -> side.key) = 'string'
                  AND audit.value_matches(element.value ->> side.key, p_patterns))
              ELSE false END
            $function$;

            -- Each matching old/new value becomes "[erased]"; field, the other value and the element order stay as they were.
            CREATE FUNCTION audit.erase_values(p_changes jsonb, p_patterns text[]) RETURNS jsonb
            LANGUAGE sql IMMUTABLE PARALLEL SAFE SET search_path = pg_catalog, pg_temp AS $function$
              SELECT COALESCE(jsonb_agg(
                CASE WHEN jsonb_typeof(element.value) = 'object' THEN
                  element.value
                  || CASE WHEN jsonb_typeof(element.value -> 'old') = 'string' AND audit.value_matches(element.value ->> 'old', p_patterns)
                       THEN jsonb_build_object('old', '[erased]'::text) ELSE '{}'::jsonb END
                  || CASE WHEN jsonb_typeof(element.value -> 'new') = 'string' AND audit.value_matches(element.value ->> 'new', p_patterns)
                       THEN jsonb_build_object('new', '[erased]'::text) ELSE '{}'::jsonb END
                ELSE element.value END
                ORDER BY element.position), '[]'::jsonb)
              FROM jsonb_array_elements(p_changes) WITH ORDINALITY AS element(value, position)
            $function$;

            -- The identifiers never appear in an error: the message reaches the server log.
            CREATE FUNCTION audit.check_erasure(p_identifiers text[], p_reason text, p_dry_run boolean) RETURNS void
            LANGUAGE plpgsql SET search_path = pg_catalog, pg_temp AS $function$
            BEGIN
              IF p_dry_run IS NULL THEN
                RAISE EXCEPTION 'erasure: dry run must be true or false' USING ERRCODE = 'invalid_parameter_value';
              END IF;
              IF p_identifiers IS NULL OR cardinality(p_identifiers) = 0 THEN
                RAISE EXCEPTION 'erasure: at least one identifier is required' USING ERRCODE = 'invalid_parameter_value';
              END IF;
              IF EXISTS (SELECT FROM unnest(p_identifiers) AS i(identifier) WHERE i.identifier IS NULL OR length(btrim(i.identifier)) < 5) THEN
                RAISE EXCEPTION 'erasure: every identifier must be at least 5 characters long' USING ERRCODE = 'invalid_parameter_value';
              END IF;
              IF NOT p_dry_run AND length(btrim(COALESCE(p_reason, ''))) = 0 THEN
                RAISE EXCEPTION 'erasure: a reason is required to apply' USING ERRCODE = 'invalid_parameter_value';
              END IF;
              IF EXISTS (SELECT FROM unnest(p_identifiers) AS i(identifier)
                         WHERE strpos(lower(COALESCE(p_reason, '')), lower(btrim(i.identifier))) > 0) THEN
                RAISE EXCEPTION 'erasure: the reason must not contain an identifier, it is kept forever' USING ERRCODE = 'invalid_parameter_value';
              END IF;
            END;
            $function$;
            """;

        private const string Functions = $$"""
            CREATE FUNCTION audit.erase_subject(p_tenant uuid, p_identifiers text[], p_reason text, p_dry_run boolean DEFAULT true)
              RETURNS TABLE (entity_type text, matched bigint)
            LANGUAGE plpgsql SECURITY DEFINER SET search_path = pg_catalog, pg_temp AS $function$
            #variable_conflict use_column
            DECLARE
              v_previous text := current_setting('app.tenant_id', true);
              v_patterns text[];
              v_counts jsonb;
              v_id uuid;
            BEGIN
              IF p_tenant IS NULL THEN
                RAISE EXCEPTION 'erasure: a company is required' USING ERRCODE = 'invalid_parameter_value';
              END IF;
              PERFORM audit.check_erasure(p_identifiers, p_reason, p_dry_run);
              v_patterns := audit.subject_patterns(p_identifiers);
              -- Row-level security stays on: the maintainer has no UPDATE policy of its own, so tenant_isolation binds the update.
              PERFORM set_config('app.tenant_id', p_tenant::text, true);

              IF p_dry_run THEN
                SELECT COALESCE(jsonb_object_agg(c.entity_type, c.n), '{}'::jsonb) INTO v_counts
                FROM (SELECT e.entity_type, count(*) AS n
                      FROM audit.entries e
                      WHERE e.tenant_id = p_tenant AND e.entity_type NOT IN {{Ledger}} AND audit.changes_match(e.changes, v_patterns)
                      GROUP BY e.entity_type) c;
              ELSE
                WITH erased AS (
                  UPDATE audit.entries e SET changes = audit.erase_values(e.changes, v_patterns)
                  WHERE e.tenant_id = p_tenant AND e.entity_type NOT IN {{Ledger}} AND audit.changes_match(e.changes, v_patterns)
                  RETURNING e.entity_type)
                SELECT COALESCE(jsonb_object_agg(c.entity_type, c.n), '{}'::jsonb) INTO v_counts
                FROM (SELECT erased.entity_type, count(*) AS n FROM erased GROUP BY erased.entity_type) c;

                v_id := audit.uuid_v7();
                INSERT INTO audit.entries (id, tenant_id, entity_type, entity_id, action, changes, user_id, occurred_at, correlation_id)
                VALUES (v_id, p_tenant, 'AuditErasure', v_id::text, 'Erased', jsonb_build_array(
                    jsonb_build_object('field', 'rows', 'old', NULL::text,
                      'new', (SELECT COALESCE(sum(c.value::bigint), 0) FROM jsonb_each_text(v_counts) c)::text),
                    jsonb_build_object('field', 'byEntityType', 'old', NULL::text, 'new', v_counts::text),
                    jsonb_build_object('field', 'reason', 'old', NULL::text, 'new', p_reason),
                    jsonb_build_object('field', 'operator', 'old', NULL::text, 'new', session_user::text)),
                  NULL, now(), NULL);
              END IF;

              PERFORM set_config('app.tenant_id', COALESCE(v_previous, ''), true);
              RETURN QUERY SELECT c.key, c.value::bigint FROM jsonb_each_text(v_counts) c ORDER BY c.key;
            END;
            $function$;

            CREATE FUNCTION audit.erase_global_subject(p_identifiers text[], p_reason text, p_dry_run boolean DEFAULT true)
              RETURNS TABLE (entity_type text, matched bigint)
            LANGUAGE plpgsql SECURITY DEFINER SET search_path = pg_catalog, pg_temp AS $function$
            #variable_conflict use_column
            DECLARE
              v_patterns text[];
              v_counts jsonb;
              v_id uuid;
            BEGIN
              PERFORM audit.check_erasure(p_identifiers, p_reason, p_dry_run);
              v_patterns := audit.subject_patterns(p_identifiers);

              IF p_dry_run THEN
                SELECT COALESCE(jsonb_object_agg(c.entity_type, c.n), '{}'::jsonb) INTO v_counts
                FROM (SELECT g.entity_type, count(*) AS n
                      FROM audit.global_entries g
                      WHERE g.entity_type NOT IN {{Ledger}} AND audit.changes_match(g.changes, v_patterns)
                      GROUP BY g.entity_type) c;
              ELSE
                WITH erased AS (
                  UPDATE audit.global_entries g SET changes = audit.erase_values(g.changes, v_patterns)
                  WHERE g.entity_type NOT IN {{Ledger}} AND audit.changes_match(g.changes, v_patterns)
                  RETURNING g.entity_type)
                SELECT COALESCE(jsonb_object_agg(c.entity_type, c.n), '{}'::jsonb) INTO v_counts
                FROM (SELECT erased.entity_type, count(*) AS n FROM erased GROUP BY erased.entity_type) c;

                v_id := audit.uuid_v7();
                INSERT INTO audit.global_entries
                  (id, entity_type, entity_id, action, changes, user_id, entity_tenant_id, occurred_at, correlation_id)
                VALUES (v_id, 'AuditErasure', v_id::text, 'Erased', jsonb_build_array(
                    jsonb_build_object('field', 'rows', 'old', NULL::text,
                      'new', (SELECT COALESCE(sum(c.value::bigint), 0) FROM jsonb_each_text(v_counts) c)::text),
                    jsonb_build_object('field', 'byEntityType', 'old', NULL::text, 'new', v_counts::text),
                    jsonb_build_object('field', 'reason', 'old', NULL::text, 'new', p_reason),
                    jsonb_build_object('field', 'operator', 'old', NULL::text, 'new', session_user::text)),
                  NULL, NULL, now(), NULL);
              END IF;

              RETURN QUERY SELECT c.key, c.value::bigint FROM jsonb_each_text(v_counts) c ORDER BY c.key;
            END;
            $function$;

            -- Retention: at most p_batch rows per table per call, oldest first, so a caller loops until a call reports 0. The ledger and
            -- every company on legal hold are skipped; p_tenant narrows the run to one company (global rows by entity_tenant_id), and
            -- p_table to one table, so each table can have its own period. A table left out of the run is left out of the result.
            CREATE FUNCTION audit.purge_before(
                p_cutoff timestamptz,
                p_mode text,
                p_reason text,
                p_dry_run boolean DEFAULT true,
                p_batch integer DEFAULT 10000,
                p_tenant uuid DEFAULT NULL,
                p_run_id text DEFAULT NULL,
                p_table text DEFAULT NULL)
              RETURNS TABLE (table_name text, matched bigint, held_tenants bigint)
            LANGUAGE plpgsql SECURITY DEFINER SET search_path = pg_catalog, pg_temp AS $function$
            #variable_conflict use_column
            DECLARE
              v_previous text := current_setting('app.tenant_id', true);
              v_with_entries boolean := p_table IS NULL OR p_table = 'entries';
              v_with_global boolean := p_table IS NULL OR p_table = 'global_entries';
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
                RAISE EXCEPTION 'purge: dry run must be true or false' USING ERRCODE = 'invalid_parameter_value';
              END IF;
              IF p_cutoff IS NULL OR p_cutoff > now() THEN
                RAISE EXCEPTION 'purge: the cutoff must not lie in the future' USING ERRCODE = 'invalid_parameter_value';
              END IF;
              IF p_mode IS NULL OR p_mode NOT IN ('delete', 'blank') THEN
                RAISE EXCEPTION 'purge: the mode is delete or blank' USING ERRCODE = 'invalid_parameter_value';
              END IF;
              IF p_batch IS NULL OR p_batch < 1 THEN
                RAISE EXCEPTION 'purge: the batch size is at least 1' USING ERRCODE = 'invalid_parameter_value';
              END IF;
              IF NOT p_dry_run AND length(btrim(COALESCE(p_reason, ''))) = 0 THEN
                RAISE EXCEPTION 'purge: a reason is required to apply' USING ERRCODE = 'invalid_parameter_value';
              END IF;
              IF length(p_run_id) > 64 THEN
                RAISE EXCEPTION 'purge: the run id is at most 64 characters' USING ERRCODE = 'invalid_parameter_value';
              END IF;
              IF NOT (v_with_entries OR v_with_global) THEN
                RAISE EXCEPTION 'purge: the table is entries or global_entries' USING ERRCODE = 'invalid_parameter_value';
              END IF;

              IF v_with_entries THEN
                SELECT count(DISTINCT e.tenant_id) INTO v_held_entries
                FROM audit.entries e
                WHERE e.occurred_at < p_cutoff AND e.entity_type NOT IN {{Ledger}} AND (p_tenant IS NULL OR e.tenant_id = p_tenant)
                  AND EXISTS (SELECT FROM audit.legal_holds h WHERE h.tenant_id = e.tenant_id);

                IF p_dry_run THEN
                  SELECT count(*) INTO v_entries FROM audit.entries x WHERE {{EntriesDue}};
                ELSIF p_mode = 'delete' THEN
                  DELETE FROM audit.entries e
                  WHERE e.id IN (SELECT x.id FROM audit.entries x WHERE {{EntriesDue}} ORDER BY x.occurred_at LIMIT p_batch);
                  GET DIAGNOSTICS v_entries = ROW_COUNT;
                ELSE
                  -- An update is bound to app.tenant_id (tenant_isolation), so the batch is blanked one company at a time.
                  v_left := p_batch;
                  FOR v_tenant IN
                    SELECT DISTINCT b.tenant_id
                    FROM (SELECT x.tenant_id FROM audit.entries x WHERE {{EntriesDue}} ORDER BY x.occurred_at LIMIT p_batch) b
                  LOOP
                    PERFORM set_config('app.tenant_id', v_tenant::text, true);
                    UPDATE audit.entries e SET changes = '[]'::jsonb
                    WHERE e.id IN (SELECT x.id FROM audit.entries x
                                   WHERE {{EntriesDue}} AND x.tenant_id = v_tenant ORDER BY x.occurred_at LIMIT v_left);
                    GET DIAGNOSTICS v_count = ROW_COUNT;
                    v_entries := v_entries + v_count;
                    v_left := v_left - v_count;
                    EXIT WHEN v_left <= 0;
                  END LOOP;
                  PERFORM set_config('app.tenant_id', COALESCE(v_previous, ''), true);
                END IF;
              END IF;

              IF v_with_global THEN
                SELECT count(DISTINCT g.entity_tenant_id) INTO v_held_global
                FROM audit.global_entries g
                WHERE g.occurred_at < p_cutoff AND g.entity_type NOT IN {{Ledger}} AND (p_tenant IS NULL OR g.entity_tenant_id = p_tenant)
                  AND EXISTS (SELECT FROM audit.legal_holds h WHERE h.tenant_id = g.entity_tenant_id);

                IF p_dry_run THEN
                  SELECT count(*) INTO v_global FROM audit.global_entries x WHERE {{GlobalDue}};
                ELSIF p_mode = 'delete' THEN
                  DELETE FROM audit.global_entries g
                  WHERE g.id IN (SELECT x.id FROM audit.global_entries x WHERE {{GlobalDue}} ORDER BY x.occurred_at LIMIT p_batch);
                  GET DIAGNOSTICS v_global = ROW_COUNT;
                ELSE
                  UPDATE audit.global_entries g SET changes = '[]'::jsonb
                  WHERE g.id IN (SELECT x.id FROM audit.global_entries x WHERE {{GlobalDue}} ORDER BY x.occurred_at LIMIT p_batch);
                  GET DIAGNOSTICS v_global = ROW_COUNT;
                END IF;
              END IF;

              IF NOT p_dry_run THEN
                v_id := audit.uuid_v7();
                INSERT INTO audit.global_entries
                  (id, entity_type, entity_id, action, changes, user_id, entity_tenant_id, occurred_at, correlation_id)
                VALUES (v_id, 'AuditRetention', v_id::text, 'Purged', jsonb_build_array(
                    jsonb_build_object('field', 'cutoff', 'old', NULL::text, 'new', p_cutoff::text),
                    jsonb_build_object('field', 'mode', 'old', NULL::text, 'new', p_mode),
                    jsonb_build_object('field', 'tables', 'old', NULL::text, 'new', COALESCE(p_table, 'entries, global_entries')),
                    jsonb_build_object('field', 'entries', 'old', NULL::text, 'new', v_entries::text),
                    jsonb_build_object('field', 'globalEntries', 'old', NULL::text, 'new', v_global::text),
                    jsonb_build_object('field', 'heldTenants', 'old', NULL::text, 'new', (v_held_entries + v_held_global)::text),
                    jsonb_build_object('field', 'reason', 'old', NULL::text, 'new', p_reason),
                    jsonb_build_object('field', 'operator', 'old', NULL::text, 'new', session_user::text)),
                  NULL, p_tenant, now(), p_run_id);
              END IF;

              RETURN QUERY
                SELECT r.name, r.matched, r.held
                FROM (VALUES ('entries'::text, v_entries, v_held_entries, v_with_entries),
                             ('global_entries'::text, v_global, v_held_global, v_with_global)) AS r(name, matched, held, included)
                WHERE r.included;
            END;
            $function$;
            """;

        /// <summary>Rows of <c>audit.entries</c> (alias <c>x</c>) a purge takes: older than the cutoff, not the ledger, not held.</summary>
        private const string EntriesDue = $$"""
            x.occurred_at < p_cutoff AND x.entity_type NOT IN {{Ledger}}
                    AND (p_tenant IS NULL OR x.tenant_id = p_tenant)
                    AND NOT EXISTS (SELECT FROM audit.legal_holds h WHERE h.tenant_id = x.tenant_id)
                    AND (p_mode = 'delete' OR x.changes <> '[]'::jsonb)
            """;

        /// <summary>Rows of <c>audit.global_entries</c> (alias <c>x</c>) a purge takes; a hold matches the row's <c>entity_tenant_id</c>.</summary>
        private const string GlobalDue = $$"""
            x.occurred_at < p_cutoff AND x.entity_type NOT IN {{Ledger}}
                    AND (p_tenant IS NULL OR x.entity_tenant_id = p_tenant)
                    AND NOT EXISTS (SELECT FROM audit.legal_holds h WHERE h.tenant_id = x.entity_tenant_id)
                    AND (p_mode = 'delete' OR x.changes <> '[]'::jsonb)
            """;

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
        ];

        private static readonly string[] EntryPoints = OwnedFunctions[^3..];

        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("SET LOCAL lock_timeout = '5s';");

            migrationBuilder.CreateIndex(
                name: "ix_global_entries_occurred_at",
                schema: "audit",
                table: "global_entries",
                column: "occurred_at");

            migrationBuilder.CreateIndex(
                name: "ix_entries_occurred_at",
                schema: "audit",
                table: "entries",
                column: "occurred_at");

            migrationBuilder.Sql(CreateRole);

            // Architecture rule 9: the hold table carries tenant_id and its policy in the migration that creates it.
            migrationBuilder.Sql(LegalHolds);
            migrationBuilder.Sql(RlsSql.EnableFor("audit", "legal_holds"));
            migrationBuilder.Sql(LegalHoldGrants);

            migrationBuilder.Sql(Triggers);
            migrationBuilder.Sql(Matcher);
            migrationBuilder.Sql(Functions);

            // The maintainer owns the functions, so a SECURITY DEFINER call runs as that role and nothing more. EXECUTE goes to the
            // migration role alone, for the entry points, never to erpcore_app or PUBLIC; the migration fails unless it is so.
            migrationBuilder.Sql(FunctionCustodySql.Hand(Role, "audit", OwnedFunctions, EntryPoints, []));
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("SET LOCAL lock_timeout = '5s';");
            migrationBuilder.Sql(
                $"""
                CREATE OR REPLACE TRIGGER prevent_mutation BEFORE UPDATE OR DELETE OR TRUNCATE ON audit.entries
                  FOR EACH STATEMENT EXECUTE FUNCTION audit.prevent_mutation();
                CREATE OR REPLACE TRIGGER prevent_mutation BEFORE UPDATE OR DELETE OR TRUNCATE ON audit.global_entries
                  FOR EACH STATEMENT EXECUTE FUNCTION audit.prevent_mutation();
                DROP TRIGGER protect_ledger ON audit.entries;
                DROP TRIGGER protect_ledger ON audit.global_entries;
                {string.Join('\n', OwnedFunctions.Select(function => $"DROP FUNCTION {function};"))}
                DROP FUNCTION audit.protect_ledger();
                DROP FUNCTION audit.prevent_mutation_except_maintenance();
                DROP POLICY maintainer_read ON audit.entries;
                DROP POLICY maintainer_purge ON audit.entries;
                DROP TABLE audit.legal_holds;
                REVOKE ALL ON audit.entries, audit.global_entries FROM {Role};
                REVOKE USAGE ON SCHEMA audit FROM {Role};
                """);

            migrationBuilder.DropIndex(
                name: "ix_entries_occurred_at",
                schema: "audit",
                table: "entries");

            migrationBuilder.DropIndex(
                name: "ix_global_entries_occurred_at",
                schema: "audit",
                table: "global_entries");
        }
    }
}
