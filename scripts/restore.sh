#!/usr/bin/env bash
# Restores a folder written by scripts/backup.sh, from a clone checked out at the commit in the backup's version.txt:
#
#   scripts/restore.sh <backup folder>              # refuses a folder or database that is not empty
#   scripts/restore.sh <backup folder> --set-aside  # first renames .env, certs, data/files, plugins to *.before-restore-<time>
#   scripts/restore.sh <backup folder> --force      # --set-aside, and replaces the database (never on a real installation)
#
# Steps: check the clone's version; unpack files, plugins, certs and .env; start PostgreSQL; create the audit and idempotency roles;
# build the app from this clone; pg_restore; empty identity.bff_sessions; start the app; wait for /health; compare five row counts
# with counts.txt. Exit non-zero on any failure. ERPCORE_UP_ARGS goes to the last `up -d`; COMPOSE_PROJECT_NAME picks the
# compose project; BACKUP_HELPER_IMAGE is the image that unpacks the files (default postgres:17). It never prints a secret value.
set -euo pipefail
cd "$(dirname "$0")/.."

usage() {
  sed -n '2,12p' "$0" | sed 's/^# \{0,1\}//'
}

FORCE=false
SET_ASIDE=false
FROM=""
while [[ $# -gt 0 ]]; do
  case "$1" in
    --force) FORCE=true; SET_ASIDE=true ;;
    --set-aside) SET_ASIDE=true ;;
    --help | -h) usage; exit 0 ;;
    -*) echo "restore: unknown argument '$1'" >&2; usage >&2; exit 2 ;;
    *)
      if [[ -n "$FROM" ]]; then echo "restore: one backup folder only" >&2; exit 2; fi
      FROM=$1
      ;;
  esac
  shift
done
if [[ -z "$FROM" ]]; then usage >&2; exit 2; fi
FROM=$(cd "$FROM" 2>/dev/null && pwd) || { echo "restore: backup folder not found" >&2; exit 2; }
for f in erpcore.dump files.tar.gz secrets.tar.gz counts.txt; do
  if [[ ! -s "$FROM/$f" ]]; then echo "restore: $FROM/$f is missing or empty" >&2; exit 2; fi
done
HELPER_IMAGE=${BACKUP_HELPER_IMAGE:-postgres:17}
ROOT=$(pwd)

dc() { docker compose -f deploy/docker-compose.yml --env-file .env "$@"; }
psql_owner() { dc exec -T postgres sh -c 'psql -U "$POSTGRES_USER" -d "$POSTGRES_DB" -v ON_ERROR_STOP=1 -At'; }

COUNT_SQL="select 'identity.tenants=' || count(*) from identity.tenants union all
select 'parties.parties=' || count(*) from parties.parties union all
select 'catalog.products=' || count(*) from catalog.products union all
select 'sales.invoices=' || count(*) from sales.invoices union all
select 'ledger.journal_entries=' || count(*) from ledger.journal_entries"

# Both roles belong to the whole server, not to the database, so the dump does not carry them and pg_restore needs them first.
ROLES_SQL=""
for role in erpcore_audit_maintainer erpcore_idempotency_sweeper; do
  ROLES_SQL+="DO \$\$ BEGIN IF NOT EXISTS (SELECT FROM pg_roles WHERE rolname = '$role') THEN CREATE ROLE $role NOLOGIN NOSUPERUSER NOBYPASSRLS NOINHERIT NOCREATEDB NOCREATEROLE; END IF; END \$\$;"$'\n'
done

total=$SECONDS
step=$SECONDS
lap() { echo "$1: $((SECONDS - step))s"; step=$SECONDS; }

# 1. The app is built from this clone, so the clone must be the version that made the backup: a newer app would migrate the
# restored database forward and still report a healthy restore. Checked before anything is touched.
wanted=$(tr -d '[:space:]' <"$FROM/version.txt" 2>/dev/null || true)
here=$(git rev-parse HEAD 2>/dev/null || true)
if [[ -z "$wanted" || "$wanted" == unknown ]]; then
  echo "restore: WARNING: the backup does not say which version made it; the app is built from this folder as it is" >&2
elif [[ "$here" != "$wanted" ]]; then
  echo "restore: the backup was made by version $wanted, this folder is at ${here:-an unknown version}." >&2
  echo "restore: nothing was changed. Run: git checkout $wanted   then run the restore again." >&2
  exit 1
fi

# 2. What is already here is never overwritten: it is refused, or renamed first when asked.
present=""
[[ -e .env ]] && present+=" .env"
for d in certs data/files plugins; do
  [[ -e "$d" ]] || continue
  # A folder this user cannot read is not an empty one (data/files can belong to the app's user with mode 700).
  if [[ ! -r "$d" || ! -x "$d" || -n "$(find "$d" -mindepth 1 ! -name .gitkeep -print -quit 2>/dev/null)" ]]; then present+=" $d"; fi
done
if [[ -n "$present" ]]; then
  if ! $SET_ASIDE; then
    echo "restore: this folder already holds:$present. Nothing was changed." >&2
    echo "restore: to keep them under another name and restore, stop the app first:" >&2
    echo "restore:   docker compose -f deploy/docker-compose.yml --env-file .env down" >&2
    echo "restore: (add -v to also delete the database, which a restore needs empty; take a backup first), then run:" >&2
    echo "restore:   scripts/restore.sh <backup folder> --set-aside" >&2
    exit 1
  fi
  env_args=()
  [[ -f .env ]] && env_args=(--env-file .env)
  running=$(docker compose -f deploy/docker-compose.yml ${env_args[@]+"${env_args[@]}"} ps -q)
  if [[ -n "$running" ]]; then
    echo "restore: ErpCore is still running from this folder. Nothing was changed. Stop it with: docker compose -f deploy/docker-compose.yml --env-file .env down" >&2
    exit 1
  fi
  suffix="before-restore-$(date +%Y%m%d-%H%M%S)"
  for item in $present; do
    if [[ -e "$item.$suffix" ]]; then echo "restore: $item.$suffix already exists" >&2; exit 1; fi
    mv "$item" "$item.$suffix"
    echo "restore: kept the old $item as $item.$suffix"
  done
fi

mkdir -p data/files plugins certs
docker run --rm --user 0 -e "HOST_UID=$(id -u)" -e "HOST_GID=$(id -g)" \
  -v "$ROOT:/work" -v "$FROM:/in:ro" "$HELPER_IMAGE" \
  sh -c 'set -e; cd /work; tar -xzpf /in/files.tar.gz; tar -xzpf /in/secrets.tar.gz; chown -R 1654:1654 data/files; chown "$HOST_UID:$HOST_GID" .env'
chmod 600 .env
lap "unpack files, plugins, certs, .env"

# Always built from this clone: an image left from another version would otherwise start on the restored data. Built before the
# database is touched, so a failed build leaves it as it was.
APP_BUILD_ID=$(git rev-parse --short HEAD 2>/dev/null || echo local)
export APP_BUILD_ID
dc build >&2
lap "build app"

dc up -d postgres >&2
# Over TCP: the image's temporary init server listens on the socket only, so a socket probe can pass before 01-roles.sql has run.
ready=false
for _ in $(seq 1 60); do
  if dc exec -T postgres sh -c 'pg_isready -h 127.0.0.1 -U "$POSTGRES_USER" -d "$POSTGRES_DB"' >/dev/null 2>&1; then ready=true; break; fi
  sleep 2
done
if ! $ready; then echo "restore: PostgreSQL was not ready after 120s" >&2; exit 1; fi
lap "start postgres"

tables=$(psql_owner <<<"select count(*) from pg_tables where schemaname not in ('pg_catalog', 'information_schema', 'wolverine')")
if [[ "$tables" != 0 ]] && ! $FORCE; then
  echo "restore: the database already holds $tables tables. It was not changed; the files of the backup are now in this folder." >&2
  echo "restore: to empty it (this DELETES the database, take a backup first): docker compose -f deploy/docker-compose.yml --env-file .env down -v" >&2
  echo "restore: then run again with --set-aside." >&2
  exit 1
fi

psql_owner <<<"$ROLES_SQL" >/dev/null
lap "create roles"

dc exec -T postgres sh -c 'pg_restore -U "$POSTGRES_USER" -d "$POSTGRES_DB" --clean --if-exists --exit-on-error' <"$FROM/erpcore.dump"
lap "pg_restore"

# A session signed out after the backup must not come back.
psql_owner <<<"DELETE FROM identity.bff_sessions" >/dev/null
lap "empty bff_sessions"

# shellcheck disable=SC2086
dc up -d ${ERPCORE_UP_ARGS:-} >&2
lap "start app"

port=${ERPCORE_PORT:-$(grep -E '^ERPCORE_PORT=' .env | tail -1 | cut -d= -f2- || true)}
# Read a .env value as compose does: without a comment, quotes or a carriage return.
port=$(printf '%s' "${port%%[[:space:]]#*}" | tr -d "\"' \t\r")
port=${port:-8080}
# compose also takes ADDRESS:PORT here (127.0.0.1:8080, [::1]:8080): ask that address. A wildcard answers on loopback.
host=localhost
if [[ "$port" == *:* ]]; then
  host=${port%:*}
  port=${port##*:}
  case "$host" in
    0.0.0.0) host=127.0.0.1 ;;
    '[::]' | '::') host='[::1]' ;;
    '['*) ;;
    *:*) host="[$host]" ;;
  esac
fi
url="http://$host:$port/health"
healthy=false
for _ in $(seq 1 90); do
  # -g: the brackets of an IPv6 address are not a curl range.
  if curl -g -fsS -o /dev/null "$url" 2>/dev/null; then healthy=true; break; fi
  sleep 2
done
if ! $healthy; then
  echo "restore: $url was not green after 180s" >&2
  dc logs --tail 40 erpcore-app >&2 || true
  exit 1
fi
lap "wait for /health"

after=$(psql_owner <<<"$COUNT_SQL")
if [[ "$after" != "$(cat "$FROM/counts.txt")" ]]; then
  echo "restore: row counts differ from counts.txt" >&2
  diff <(cat "$FROM/counts.txt") <(echo "$after") >&2 || true
  exit 1
fi
lap "compare row counts"
echo "$after"
echo "restore: done in $((SECONDS - total))s; row counts match, /health is green. Everyone signs in again."
