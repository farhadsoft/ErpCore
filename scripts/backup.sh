#!/usr/bin/env bash
# One backup of a compose install (deploy/docker-compose.yml), run from the clone that holds .env:
#
#   scripts/backup.sh                  # writes ~/erpcore-backup/<date-time>/
#   scripts/backup.sh --out <folder>   # writes a new folder of your choice (it must not exist yet)
#
# A running erpcore-app is stopped for the dump, so the database and the files match, and started again however the script ends.
# The folder (mode 700) holds, every file mode 600: erpcore.dump (pg_dump -Fc), files.tar.gz (data/files, plugins),
# secrets.tar.gz (certs, .env), counts.txt (row counts of five tables), version.txt, install.txt (the host and folder it was
# taken from). It is a credential bundle: keep it encrypted and off this machine. The script prints sizes and seconds, never a
# secret value.
#
# Old backups in ~/erpcore-backup are removed after a good one: everything from the last 7 days that have a backup is kept,
# then the newest of each of 4 weeks and of 12 months. Only complete backups this script made here are removed. Nothing is
# removed when the backup failed, or with --out.
# COMPOSE_PROJECT_NAME picks another compose project; BACKUP_HELPER_IMAGE the image that packs the files (default postgres:17).
set -euo pipefail
cd "$(dirname "$0")/.."

usage() {
  sed -n '2,15p' "$0" | sed 's/^# \{0,1\}//'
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
# Old backups are removed only from the default folder: a folder named with --out is the caller's to look after.
prune=false
if [[ -z "$OUT" ]]; then
  prune=true
  BACKUPS="$HOME/erpcore-backup"
  OUT="$BACKUPS/$(date +%Y-%m-%d-%H%M%S)"
fi
HELPER_IMAGE=${BACKUP_HELPER_IMAGE:-postgres:17}
ROOT=$(pwd)
# Written into each backup: only this installation's own are removed. A second one on this server shares ~/erpcore-backup,
# and one copied from another server may have the clone at the same path, so the mark names the host too.
MARK="$(uname -n):$(pwd -P)${COMPOSE_PROJECT_NAME:+ $COMPOSE_PROJECT_NAME}"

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

# Day number (Julian), so that day / 7 is a week that starts on Monday; GNU and BSD date differ too much for this.
day_number() { # <yyyy-mm-dd>
  local y=$((10#${1:0:4})) m=$((10#${1:5:2})) d=$((10#${1:8:2})) a
  a=$(((14 - m) / 12))
  y=$((y + 4800 - a))
  m=$((m + 12 * a - 3))
  echo $((d + (153 * m + 2) / 5 + 365 * y + y / 4 - y / 100 + y / 400 - 32045))
}

# A backup of this installation with every file in it. Anything else is never removed.
is_ours() { # <folder>
  local f
  [[ -d "$1" && ! -L "$1" ]] || return 1
  for f in erpcore.dump files.tar.gz secrets.tar.gz counts.txt version.txt install.txt; do
    [[ -s "$1/$f" ]] || return 1
  done
  [[ "$(cat "$1/install.txt" 2>/dev/null)" == "$MARK" ]]
}

# Keeps every backup of the 7 newest days (the going-back steps of an upgrade make a second one the same day, and it must
# not remove the one about to be restored), the newest of each of 4 weeks and of 12 months. Only days, weeks and months
# that have a backup are counted, so a server that stopped backing up keeps what it had. The new one is always kept.
remove_old_backups() {
  local names=() name dir i day week month keep
  local days=0 weeks=0 months=0 last_day="" last_week="" last_month="" kept=0 removed=0 other=0
  # The glob is sorted, so the oldest comes first; the names are the local date and time.
  for dir in "$BACKUPS"/????-??-??-??????; do
    name=${dir##*/}
    [[ -e "$dir" && "$name" =~ ^[0-9]{4}-[0-9]{2}-[0-9]{2}-[0-9]{6}$ ]] || continue
    if is_ours "$dir"; then names+=("$name"); else other=$((other + 1)); fi
  done
  for ((i = ${#names[@]} - 1; i >= 0; i--)); do
    name=${names[i]}
    day=${name:0:10}
    month=${name:0:7}
    week=$(($(day_number "$day") / 7))
    keep=false
    if [[ "$day" != "$last_day" ]]; then days=$((days + 1)); last_day=$day; fi
    if ((days <= 7)); then keep=true; fi
    if [[ "$week" != "$last_week" ]]; then
      weeks=$((weeks + 1))
      last_week=$week
      if ((weeks <= 4)); then keep=true; fi
    fi
    if [[ "$month" != "$last_month" ]]; then
      months=$((months + 1))
      last_month=$month
      if ((months <= 12)); then keep=true; fi
    fi
    if [[ "$name" == "${OUT##*/}" ]]; then keep=true; fi
    if $keep; then
      kept=$((kept + 1))
    elif rm -rf -- "${BACKUPS:?}/$name" 2>/dev/null; then
      removed=$((removed + 1))
      echo "backup: removed the old backup $BACKUPS/$name"
    else
      echo "backup: WARNING: could not remove all of $BACKUPS/$name; remove it by hand" >&2
    fi
  done
  echo "backup: $kept kept and $removed removed in $BACKUPS"
  if ((other > 0)); then
    echo "backup: $other more folder(s) there are left alone: not complete, or not made by this script for this installation"
  fi
}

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
printf '%s\n' "$MARK" >"$OUT/install.txt"
chmod 600 "$OUT"/*
chmod 700 "$OUT"

if $app_stopped; then
  dc start erpcore-app >&2
  app_stopped=false
  lap "start app"
fi

# The backup is complete: nothing that goes wrong from here on may remove it.
created=false
for f in erpcore.dump files.tar.gz secrets.tar.gz counts.txt version.txt install.txt; do
  echo "$f: $(wc -c <"$OUT/$f" | tr -d ' ') bytes"
done
if $prune; then remove_old_backups; fi
echo "backup: $OUT"
echo "backup: done in $((SECONDS - total))s. The folder holds credentials: encrypt it and keep a copy off this machine."
