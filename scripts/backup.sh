#!/usr/bin/env bash
# One backup of a compose install (deploy/docker-compose.yml), run from the clone that holds .env:
#
#   scripts/backup.sh                  # writes ~/erpcore-backup/<date-time>/
#   scripts/backup.sh --out <folder>   # writes a new folder of your choice (it must not exist yet)
#
# A running erpcore-app is stopped for the dump, so the database and the files match, and started again however the script ends.
# The folder (mode 700) holds, every file mode 600: erpcore.dump (pg_dump -Fc), files.tar.gz (data/files, plugins),
# secrets.tar.gz (certs, .env), counts.txt (row counts of five tables), version.txt. It is a credential bundle:
# keep it encrypted and off this machine. The script prints sizes and seconds, never a secret value.
# COMPOSE_PROJECT_NAME picks another compose project; BACKUP_HELPER_IMAGE the image that packs the files (default postgres:17).
set -euo pipefail
cd "$(dirname "$0")/.."

usage() {
  sed -n '2,10p' "$0" | sed 's/^# \{0,1\}//'
}

OUT=""
while [[ $# -gt 0 ]]; do
  case "$1" in
    --out)
      if [[ $# -lt 2 ]]; then echo "backup: --out needs a folder" >&2; exit 2; fi
      OUT=$2
      shift
      ;;
    --out=*) OUT=${1#--out=} ;;
    --help | -h) usage; exit 0 ;;
    *) echo "backup: unknown argument '$1'" >&2; usage >&2; exit 2 ;;
  esac
  shift
done
OUT=${OUT:-"$HOME/erpcore-backup/$(date +%Y-%m-%d-%H%M%S)"}
HELPER_IMAGE=${BACKUP_HELPER_IMAGE:-postgres:17}
ROOT=$(pwd)

if [[ ! -f .env ]]; then echo "backup: .env not found in $ROOT" >&2; exit 2; fi
if [[ ! -d data/files ]]; then echo "backup: data/files not found in $ROOT" >&2; exit 2; fi
if [[ -e "$OUT" ]]; then echo "backup: $OUT already exists; a backup never overwrites one" >&2; exit 2; fi

dc() { docker compose -f deploy/docker-compose.yml --env-file .env "$@"; }

# The tables whose rows are counted: one from each of five modules. restore.sh runs the same query after the restore.
COUNT_SQL="select 'identity.tenants=' || count(*) from identity.tenants union all
select 'parties.parties=' || count(*) from parties.parties union all
select 'catalog.products=' || count(*) from catalog.products union all
select 'sales.invoices=' || count(*) from sales.invoices union all
select 'ledger.journal_entries=' || count(*) from ledger.journal_entries"

app_stopped=false
created=false
# Runs on every exit: the app comes back also when the dump failed, and a failed backup is removed, never left half written.
finish() {
  local rc=$?
  trap - EXIT
  if $app_stopped; then
    if ! dc start erpcore-app >&2; then
      echo "backup: erpcore-app did not start again; start it with: docker compose -f deploy/docker-compose.yml --env-file .env up -d" >&2
      [[ $rc -ne 0 ]] || rc=1
    fi
  fi
  if [[ $rc -ne 0 ]]; then
    if $created; then rm -rf "$OUT"; fi
    echo "backup: FAILED (exit $rc); nothing was kept" >&2
  fi
  exit "$rc"
}
trap finish EXIT

umask 077
mkdir -p "$(dirname "$OUT")"
mkdir "$OUT"
created=true
chmod 700 "$OUT"
# docker reads "-v name:/out" as a named volume when the name has no slash, and the archives would then miss this folder.
OUT=$(CDPATH='' cd -- "$OUT" && pwd)

total=$SECONDS
step=$SECONDS
lap() { echo "$1: $((SECONDS - step))s"; step=$SECONDS; }

# Only an app that runs now is stopped and started again. After a failed upgrade its container exists but never started, and
# `start` would run the failed migration again, fail, and take the backup with it.
running=$(dc ps -q --status running --status restarting erpcore-app)
if [[ -n "$running" ]]; then
  dc stop erpcore-app >&2
  app_stopped=true
  lap "stop app"
fi

dc exec -T postgres sh -c 'psql -U "$POSTGRES_USER" -d "$POSTGRES_DB" -At' <<<"$COUNT_SQL" >"$OUT/counts.txt"
if [[ $(wc -l <"$OUT/counts.txt") -ne 5 ]]; then echo "backup: the row count query did not return five lines" >&2; exit 1; fi
lap "count rows"

dc exec -T postgres sh -c 'pg_dump -U "$POSTGRES_USER" -Fc "$POSTGRES_DB"' >"$OUT/erpcore.dump"
if [[ ! -s "$OUT/erpcore.dump" ]]; then echo "backup: the database dump is empty" >&2; exit 1; fi
lap "database dump"

# The files belong to the app's user (uid 1654) and the certificates may too, so a helper container packs them as root and gives
# the archives to the person who runs this script. sudo is not needed.
docker run --rm --user 0 -e "HOST_UID=$(id -u)" -e "HOST_GID=$(id -g)" \
  -v "$ROOT:/work:ro" -v "$OUT:/out" "$HELPER_IMAGE" \
  sh -c 'set -e; cd /work; tar -czf /out/files.tar.gz data/files plugins; tar -czf /out/secrets.tar.gz certs .env; chown "$HOST_UID:$HOST_GID" /out/files.tar.gz /out/secrets.tar.gz'
for f in files.tar.gz secrets.tar.gz; do
  if [[ ! -s "$OUT/$f" ]]; then echo "backup: $f is missing or empty" >&2; exit 1; fi
done
lap "pack files and secrets"

git rev-parse HEAD >"$OUT/version.txt" 2>/dev/null || echo unknown >"$OUT/version.txt"
chmod 600 "$OUT"/*
chmod 700 "$OUT"

if $app_stopped; then
  dc start erpcore-app >&2
  app_stopped=false
  lap "start app"
fi

for f in erpcore.dump files.tar.gz secrets.tar.gz counts.txt version.txt; do
  echo "$f: $(wc -c <"$OUT/$f" | tr -d ' ') bytes"
done
echo "backup: $OUT"
echo "backup: done in $((SECONDS - total))s. The folder holds credentials: encrypt it and keep a copy off this machine."
