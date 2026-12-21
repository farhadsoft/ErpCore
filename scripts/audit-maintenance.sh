#!/usr/bin/env bash
# Owner-run maintenance of the audit trail: GDPR erasure, retention purge, network data retention and legal
# holds. It calls the SECURITY DEFINER functions of migrations AddAuditMaintenance and AddAuditNetworkRetention through psql
# inside the postgres container, as the image's POSTGRES_USER; the application role can never call them. See
# docs/self-hosting.md, "Audit retention and erasure".
#
#   scripts/audit-maintenance.sh erase      --tenant <company id> [--apply --reason <text>]   < identifiers
#   scripts/audit-maintenance.sh erase-user --user <user id> --all-companies [--apply --reason <text>]   < identifiers
#   scripts/audit-maintenance.sh purge      [--tenant <company id>] [--batch <n>] [--apply --reason <text>]
#   scripts/audit-maintenance.sh erase-network [--tenant <company id>] [--batch <n>] [--apply --reason <text>]
#   scripts/audit-maintenance.sh hold       --tenant <company id> --reason <text>
#   scripts/audit-maintenance.sh release    --tenant <company id>
#
# erase, erase-user, purge and erase-network are a dry run (counts only) unless --apply is given, and --apply needs a --reason that names no
# identifier: the reason is kept in the trail forever. Identifiers (an email, a phone, a name, a tax id: one per line, at least 5
# characters) come from --identifiers-file <path>, readable by its owner only, or from stdin; never from the command line, so they
# reach neither `ps` nor the shell history. They travel to psql in the environment and reach the server as bind parameters, never as
# SQL text, so a failed or cancelled erasure logs a placeholder (`$2`) in its STATEMENT line, never an identifier (docs/self-hosting.md).
#
# purge needs the owner's retention decision in the environment and refuses while any of it is unset:
#   AUDIT_RETENTION_DAYS          rows of audit.entries older than this many days
#   AUDIT_GLOBAL_RETENTION_DAYS   rows of audit.global_entries older than this many days
#   AUDIT_RETENTION_MODE          delete (remove the row) or blank (keep the row, empty its values)
#
# erase-network blanks the ip/userAgent values of security events older than AUDIT_NETWORK_RETENTION_DAYS (default 90, the
# documented policy of appsettings Audit:NetworkDataRetentionDays); the row, its actor and every other field stay.
#
# --compose-file <path> (default deploy/docker-compose.yml) and --env-file <path> reach `docker compose`; the service is `postgres`.
set -euo pipefail
cd "$(dirname "$0")/.."

usage() {
  awk 'NR > 1 && /^set -euo/{exit} NR > 1' "$0" | sed 's/^# \{0,1\}//'
}

fail() {
  echo "audit-maintenance: $*" >&2
  exit 2
}

command=${1:-}
[ -n "$command" ] || { usage >&2; exit 2; }
shift
case "$command" in
  erase | erase-user | purge | erase-network | hold | release) ;;
  -h | --help) usage; exit 0 ;;
  *) fail "unknown command '$command'" ;;
esac

tenant="" user="" reason="" apply=false all_companies=false batch=10000 identifiers_file=""
compose_file=deploy/docker-compose.yml env_file=""
while [ $# -gt 0 ]; do
  case "$1" in
    --tenant) tenant=${2:?--tenant needs a value}; shift 2 ;;
    --user) user=${2:?--user needs a value}; shift 2 ;;
    --reason) reason=${2:?--reason needs a value}; shift 2 ;;
    --apply) apply=true; shift ;;
    --all-companies) all_companies=true; shift ;;
    --batch) batch=${2:?--batch needs a value}; shift 2 ;;
    --identifiers-file) identifiers_file=${2:?--identifiers-file needs a value}; shift 2 ;;
    --compose-file) compose_file=${2:?--compose-file needs a value}; shift 2 ;;
    --env-file) env_file=${2:?--env-file needs a value}; shift 2 ;;
    -h | --help) usage; exit 0 ;;
    *) fail "unknown argument '$1'" ;;
  esac
done

uuid='^[0-9a-fA-F]{8}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{12}$'
require_uuid() {
  [[ "$2" =~ $uuid ]] || fail "$1 must be a UUID"
}

compose=(docker compose -f "$compose_file")
if [ -n "$env_file" ]; then
  compose+=(--env-file "$env_file")
fi

# Runs the SQL on stdin in one psql session. Every value is an AUDIT_* environment variable that the SQL reads with \getenv, so none
# appears in a process list. The erasure calls pass theirs as bind parameters (`\bind :var … \g`: the unquoted form hands psql the raw
# value; `:'var'` would hand it the quoted literal); elsewhere `:'var'` interpolates a company or user id, a cutoff or a purge reason.
export AUDIT_TENANT="" AUDIT_USER="" AUDIT_IDS="" AUDIT_REASON="" AUDIT_APPLY=false AUDIT_BATCH="$batch" AUDIT_CUTOFF="" \
  AUDIT_TABLE="" AUDIT_MODE="" AUDIT_RUN_ID="" AUDIT_DAYS=""
run_sql() {
  "${compose[@]}" exec -T \
    -e AUDIT_TENANT -e AUDIT_USER -e AUDIT_IDS -e AUDIT_REASON -e AUDIT_APPLY -e AUDIT_BATCH -e AUDIT_CUTOFF -e AUDIT_TABLE \
    -e AUDIT_MODE -e AUDIT_RUN_ID -e AUDIT_DAYS \
    postgres sh -c 'exec psql -X -q -v ON_ERROR_STOP=1 -U "$POSTGRES_USER" -d "$POSTGRES_DB" "$@"' psql "$@"
}

read_identifiers() {
  local source
  if [ -n "$identifiers_file" ]; then
    [ -f "$identifiers_file" ] || fail "--identifiers-file: no such file"
    # Owner only: the file names a data subject.
    [ "$(ls -ld -- "$identifiers_file" | cut -c5-10)" = "------" ] \
      || fail "--identifiers-file must be readable by its owner only (chmod 600)"
    source=$(cat -- "$identifiers_file")
  elif [ ! -t 0 ]; then
    source=$(cat)
  else
    fail "give the identifiers on stdin or with --identifiers-file, one per line"
  fi
  # One per line, trimmed, blank lines dropped.
  AUDIT_IDS=$(printf '%s\n' "$source" | tr -d '\r' | sed -e 's/^[[:space:]]*//' -e 's/[[:space:]]*$//' | grep -v '^$' || true)
  [ -n "$AUDIT_IDS" ] || fail "no identifiers given"
  local id
  while IFS= read -r id; do
    [ "${#id}" -ge 5 ] || fail "every identifier must be at least 5 characters long"
  done <<<"$AUDIT_IDS"
}

check_apply() {
  $apply || return 0
  [ -n "${reason//[[:space:]]/}" ] || fail "--apply needs --reason"
  if [ -n "$AUDIT_IDS" ]; then
    local id
    while IFS= read -r id; do
      ! grep -qiF -- "$id" <<<"$reason" || fail "the reason must not contain an identifier: it is kept in the trail forever"
    done <<<"$AUDIT_IDS"
  fi
  AUDIT_REASON=$reason
  AUDIT_APPLY=true
}

erase_company() {
  AUDIT_TENANT=$1
  echo "company $1 (audit.entries):"
  run_sql <<'SQL'
\getenv tenant AUDIT_TENANT
\getenv ids AUDIT_IDS
\getenv reason AUDIT_REASON
\getenv apply AUDIT_APPLY
SELECT entity_type, matched
FROM audit.erase_subject($1::uuid, string_to_array($2, E'\n'), NULLIF($3, ''), NOT $4::boolean)
\bind :tenant :ids :reason :apply \g
SQL
}

erase_global() {
  echo "rows of no company (audit.global_entries):"
  run_sql <<'SQL'
\getenv ids AUDIT_IDS
\getenv reason AUDIT_REASON
\getenv apply AUDIT_APPLY
SELECT entity_type, matched
FROM audit.erase_global_subject(string_to_array($1, E'\n'), NULLIF($2, ''), NOT $3::boolean)
\bind :ids :reason :apply \g
SQL
}

dry_run_note() {
  $apply || echo "dry run: nothing changed; repeat with --apply --reason <text> to erase"
}

case "$command" in
  erase)
    require_uuid --tenant "$tenant"
    read_identifiers
    check_apply
    erase_company "$tenant"
    dry_run_note
    ;;

  erase-user)
    require_uuid --user "$user"
    # Every company the user belongs to: whoever authorises that is the owner's decision (docs/self-hosting.md).
    $all_companies || fail "erase-user erases in every company of the user; confirm with --all-companies"
    read_identifiers
    check_apply
    AUDIT_USER=$user
    # The memberships table is FORCE RLS: a user's own rows are visible once app.user_id names them.
    companies=$(run_sql -At <<'SQL'
\getenv user AUDIT_USER
SELECT set_config('app.user_id', :'user', false) \g /dev/null
SELECT DISTINCT tenant_id FROM identity.tenant_memberships WHERE user_id = :'user'::uuid ORDER BY 1;
SQL
)
    for company in $companies; do
      erase_company "$company"
    done
    erase_global
    dry_run_note
    ;;

  purge)
    [ -z "$tenant" ] || require_uuid --tenant "$tenant"
    [[ "$batch" =~ ^[1-9][0-9]*$ ]] || fail "--batch must be a positive number"
    # No default period and no default mode: both are the owner's legal decision.
    for setting in AUDIT_RETENTION_DAYS AUDIT_GLOBAL_RETENTION_DAYS AUDIT_RETENTION_MODE; do
      [ -n "${!setting:-}" ] || fail "$setting is unset; purge refuses without the owner's retention decision"
    done
    for setting in AUDIT_RETENTION_DAYS AUDIT_GLOBAL_RETENTION_DAYS; do
      [[ "${!setting}" =~ ^[1-9][0-9]*$ ]] || fail "$setting must be a positive number of days"
    done
    case "$AUDIT_RETENTION_MODE" in
      delete | blank) ;;
      *) fail "AUDIT_RETENTION_MODE must be delete or blank" ;;
    esac
    check_apply
    AUDIT_TENANT=$tenant
    AUDIT_MODE=$AUDIT_RETENTION_MODE
    AUDIT_RUN_ID="purge-$(date -u +%Y%m%dT%H%M%SZ)-$$"
    for table in entries global_entries; do
      days=$AUDIT_RETENTION_DAYS
      [ "$table" = entries ] || days=$AUDIT_GLOBAL_RETENTION_DAYS
      AUDIT_TABLE=$table
      # One cutoff for the whole run of a table, so a long run does not chase the clock.
      AUDIT_DAYS=$days
      AUDIT_CUTOFF=$(run_sql -At <<'SQL'
\getenv days AUDIT_DAYS
SELECT (now() - make_interval(days => :'days'::integer))::text;
SQL
)
      total=0
      while :; do
        # table_name, matched, held_tenants
        result=$(run_sql -At -F ' ' <<'SQL'
\getenv cutoff AUDIT_CUTOFF
\getenv mode AUDIT_MODE
\getenv reason AUDIT_REASON
\getenv apply AUDIT_APPLY
\getenv batch AUDIT_BATCH
\getenv tenant AUDIT_TENANT
\getenv run_id AUDIT_RUN_ID
\getenv table AUDIT_TABLE
SELECT table_name, matched, held_tenants
FROM audit.purge_before(:'cutoff'::timestamptz, :'mode', NULLIF(:'reason', ''), NOT :'apply'::boolean, :'batch'::integer,
                        NULLIF(:'tenant', '')::uuid, :'run_id', :'table');
SQL
)
        read -r _ matched held <<<"$result"
        total=$((total + matched))
        if ! $apply || [ "$matched" -eq 0 ]; then
          break
        fi
      done
      verb="purged"
      $apply || verb="due"
      echo "audit.$table: $total row(s) $verb before $AUDIT_CUTOFF ($AUDIT_RETENTION_MODE), $held company(ies) on legal hold skipped"
    done
    $apply || echo "dry run: nothing changed; repeat with --apply --reason <text> to purge (run id $AUDIT_RUN_ID)"
    ;;

  erase-network)
    [ -z "$tenant" ] || require_uuid --tenant "$tenant"
    [[ "$batch" =~ ^[1-9][0-9]*$ ]] || fail "--batch must be a positive number"
    # The documented policy is 90 days (appsettings Audit:NetworkDataRetentionDays); the owner's environment may change it.
    days=${AUDIT_NETWORK_RETENTION_DAYS:-90}
    [[ "$days" =~ ^[1-9][0-9]*$ ]] || fail "AUDIT_NETWORK_RETENTION_DAYS must be a positive number of days"
    check_apply
    AUDIT_TENANT=$tenant
    AUDIT_DAYS=$days
    AUDIT_RUN_ID="erase-network-$(date -u +%Y%m%dT%H%M%SZ)-$$"
    # One cutoff for the whole run, so a long run does not chase the clock.
    AUDIT_CUTOFF=$(run_sql -At <<'SQL'
\getenv days AUDIT_DAYS
SELECT (now() - make_interval(days => :'days'::integer))::text;
SQL
)
    entries_total=0 global_total=0 entries_held=0 global_held=0
    while :; do
      result=$(run_sql -At -F ' ' <<'SQL'
\getenv cutoff AUDIT_CUTOFF
\getenv reason AUDIT_REASON
\getenv apply AUDIT_APPLY
\getenv batch AUDIT_BATCH
\getenv tenant AUDIT_TENANT
\getenv run_id AUDIT_RUN_ID
SELECT table_name, matched, held_tenants
FROM audit.erase_network_before(:'cutoff'::timestamptz, NULLIF(:'reason', ''), NOT :'apply'::boolean, :'batch'::integer,
                                NULLIF(:'tenant', '')::uuid, :'run_id');
SQL
)
      matched_sum=0
      while read -r table matched held; do
        case "$table" in
          entries) entries_total=$((entries_total + matched)); entries_held=$held ;;
          global_entries) global_total=$((global_total + matched)); global_held=$held ;;
        esac
        matched_sum=$((matched_sum + matched))
      done <<<"$result"
      if ! $apply || [ "$matched_sum" -eq 0 ]; then
        break
      fi
    done
    verb="erased"
    $apply || verb="due"
    echo "audit.entries: $entries_total row(s) $verb before $AUDIT_CUTOFF (ip, userAgent), $entries_held company(ies) on legal hold skipped"
    echo "audit.global_entries: $global_total row(s) $verb before $AUDIT_CUTOFF (ip, userAgent), $global_held company(ies) on legal hold skipped"
    $apply || echo "dry run: nothing changed; repeat with --apply --reason <text> to erase (run id $AUDIT_RUN_ID)"
    ;;

  hold)
    require_uuid --tenant "$tenant"
    [ -n "${reason//[[:space:]]/}" ] || fail "hold needs --reason"
    AUDIT_TENANT=$tenant AUDIT_REASON=$reason
    # audit.legal_holds is FORCE RLS: the company is published for this transaction, so a table owner without BYPASSRLS can write it.
    run_sql <<'SQL'
\getenv tenant AUDIT_TENANT
\getenv reason AUDIT_REASON
BEGIN;
SELECT set_config('app.tenant_id', :'tenant', true) \g /dev/null
INSERT INTO audit.legal_holds (tenant_id, reason) VALUES (:'tenant'::uuid, :'reason');
COMMIT;
SQL
    echo "company $tenant is on legal hold: purge skips it until release"
    ;;

  release)
    require_uuid --tenant "$tenant"
    AUDIT_TENANT=$tenant
    released=$(run_sql -At <<'SQL'
\getenv tenant AUDIT_TENANT
BEGIN;
SELECT set_config('app.tenant_id', :'tenant', true) \g /dev/null
WITH released AS (DELETE FROM audit.legal_holds WHERE tenant_id = :'tenant'::uuid RETURNING 1) SELECT count(*) FROM released;
COMMIT;
SQL
)
    [ "$released" = 1 ] || fail "company $tenant was not on legal hold"
    echo "company $tenant is released: the next purge includes it"
    ;;
esac
