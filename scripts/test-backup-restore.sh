#!/usr/bin/env bash
# Tests backup.sh and restore.sh against a fake docker, so no database, image or network is used: scripts/test-backup-restore.sh
set -euo pipefail

here=$(cd "$(dirname "$0")" && pwd)
tmp=$(mktemp -d "${TMPDIR:-/tmp}/erpcore-backup-test.XXXXXX")
trap 'rm -rf "$tmp"' EXIT
failed=0
MARKER="marker-secret-7f3a91c2"

# The fake daemon logs every call to $FAKE_LOG. FAKE_DUMP_FAIL=1 makes pg_dump fail, FAKE_TABLES is the table count of the
# "database", FAKE_COUNTS the five counts it holds after a restore. `docker run` (the file packer) creates the archives with the
# fake's own umask, so the script's chmod is what makes them 600. FAKE_ENV is a line of the unpacked .env. The fake curl logs the
# address it is asked for to $CURL_LOG; with FAKE_HEALTH_URL set only that address answers.
mkdir -p "$tmp/bin"
cat >"$tmp/bin/docker" <<'FAKE'
#!/usr/bin/env bash
args="$*"
case "$args" in
  *"pg_dump"*) echo "$args" >>"$FAKE_LOG"; if [ "${FAKE_DUMP_FAIL:-0}" = 1 ]; then echo "pg_dump: error: connection failed" >&2; exit 1; fi; printf 'PGDMP-fake-dump'; exit 0 ;;
  *" ps -q --status running"*"erpcore-app") echo "$args" >>"$FAKE_LOG"; [ "${FAKE_APP_NEVER_STARTED:-0}" = 1 ] || echo app-id; exit 0 ;;
  *" ps -q"*) echo "$args" >>"$FAKE_LOG"; printf '%s' "${FAKE_RUNNING:-}"; exit 0 ;;
  *" build") echo "$args APP_BUILD_ID=${APP_BUILD_ID:-}" >>"$FAKE_LOG"; exit "${FAKE_BUILD_FAIL:-0}" ;;
  *" start erpcore-app"*) echo "$args" >>"$FAKE_LOG"; exit "${FAKE_APP_NEVER_STARTED:-0}" ;;
  *" stop erpcore-app"* | *" up -d"* | *"pg_isready"*) echo "$args" >>"$FAKE_LOG"; exit 0 ;;
  "run "*)
    echo "$args" >>"$FAKE_LOG"
    case "$args" in
      *"tar -czf"*)
        # Like docker: only an absolute path is a folder of the host; a bare name is a volume, and nothing reaches the folder.
        out=$(printf '%s\n' "$args" | sed -n 's/.* -v \([^ ]*\):\/out .*/\1/p')
        case "$out" in
          /*) [ "${FAKE_NO_ARCHIVE:-0}" = 1 ] || { echo fake >"$out/files.tar.gz"; echo fake >"$out/secrets.tar.gz"; } ;;
        esac ;;
      *"tar -xzpf"*) mkdir -p data/files certs; echo fake >data/files/f; printf '%s\n' "${FAKE_ENV:-}" >>.env ;;
    esac
    exit 0 ;;
esac
# Everything else is an exec that gets its SQL (or a dump) on stdin; the log keeps the SQL, so the tests can read it.
in=$(cat)
echo "$args <<< $in" >>"$FAKE_LOG"
case "$args $in" in
  *"pg_restore"*) exit 0 ;;
  *"from pg_tables"*) echo "$FAKE_TABLES"; exit 0 ;;
  *"count(*) from identity.tenants"*) printf '%s\n' "$FAKE_COUNTS"; exit 0 ;;
  *"psql"*) exit 0 ;;
  *) echo "fake docker: unexpected '$args'" >&2; exit 99 ;;
esac
FAKE
cat >"$tmp/bin/curl" <<'FAKE'
#!/usr/bin/env bash
url=${!#}
echo "$url" >>"$CURL_LOG"
[ -z "${FAKE_HEALTH_URL:-}" ] || [ "$url" = "$FAKE_HEALTH_URL" ] || exit 7
FAKE
printf '#!/usr/bin/env bash\nexit 0\n' >"$tmp/bin/sleep"
chmod +x "$tmp/bin/docker" "$tmp/bin/curl" "$tmp/bin/sleep"

# A fresh install folder: the scripts under test and a .env with a marker password in it.
install_dir() {
  local dir=$1
  mkdir -p "$dir/scripts" "$dir/deploy" "$dir/data/files"
  : >"$dir/data/files/.gitkeep"
  cp "$here/backup.sh" "$here/restore.sh" "$dir/scripts/"
  chmod +x "$dir/scripts/backup.sh" "$dir/scripts/restore.sh"
  : >"$dir/deploy/docker-compose.yml"
  (cd "$dir" && git init -q . && GIT_AUTHOR_DATE="2026-01-01T00:00:00Z" GIT_COMMITTER_DATE="2026-01-01T00:00:00Z" git -c user.name=t -c user.email=t@t -c commit.gpgsign=false commit -q --allow-empty -m t)
}
COUNTS=$'identity.tenants=2\nparties.parties=30\ncatalog.products=12\nsales.invoices=9\nledger.journal_entries=14'

check() { # <name> <ok: true|false> [detail file]
  if [ "$2" = true ]; then echo "pass  $1"; else echo "FAIL  $1"; [ -n "${3:-}" ] && sed 's/^/      /' "$3" | tail -8; failed=$((failed + 1)); fi
}
line_of() { grep -n -m1 -- "$1" "$FAKE_LOG" | cut -d: -f1 || true; }

export FAKE_LOG="$tmp/log" CURL_LOG="$tmp/curl.log" FAKE_COUNTS="$COUNTS" FAKE_TABLES=0
unset ERPCORE_PORT FAKE_ENV FAKE_HEALTH_URL
export POSTGRES_PASSWORD="$MARKER" ERPCORE_APP_PASSWORD="$MARKER" OPENIDDICT_SIGNING_CERT_PASSWORD="$MARKER"
export PATH="$tmp/bin:$PATH"

# Backup, healthy run.
b="$tmp/b1"
install_dir "$b"
mkdir -p "$b/data/files" "$b/plugins" "$b/certs"
echo "POSTGRES_PASSWORD=$MARKER" >"$b/.env"
: >"$FAKE_LOG"
status=0
"$b/scripts/backup.sh" --out "$tmp/out1" >"$tmp/o1" 2>"$tmp/e1" || status=$?
check "a healthy backup exits 0" "$([ "$status" = 0 ] && echo true || echo false)" "$tmp/e1"

stop=$(line_of "stop erpcore-app"); dump=$(line_of "pg_dump"); start=$(line_of "start erpcore-app")
check "the app is stopped, then dumped, then started (a)" "$([ -n "$stop" ] && [ -n "$dump" ] && [ -n "$start" ] && [ "$stop" -lt "$dump" ] && [ "$dump" -lt "$start" ] && echo true || echo false)" "$FAKE_LOG"

mode_ok=true
[ "$(stat -c %a "$tmp/out1" 2>/dev/null || stat -f %Lp "$tmp/out1")" = 700 ] || mode_ok=false
for f in "$tmp"/out1/*; do
  [ "$(stat -c %a "$f" 2>/dev/null || stat -f %Lp "$f")" = 600 ] || { mode_ok=false; echo "      $f is not 600" >&2; }
done
check "the folder is 700 and every file in it is 600 (c)" "$mode_ok"

all_files=true
for f in erpcore.dump files.tar.gz secrets.tar.gz counts.txt version.txt install.txt; do [ -e "$tmp/out1/$f" ] || all_files=false; done
check "the folder holds the dump, both archives, the counts, the version and the install it came from" "$all_files"
check "counts.txt holds the five counts" "$([ "$(cat "$tmp/out1/counts.txt")" = "$COUNTS" ] && echo true || echo false)"

# Backup, dump fails: the app must come back, and nothing half written stays.
: >"$FAKE_LOG"
status=0
FAKE_DUMP_FAIL=1 "$b/scripts/backup.sh" --out "$tmp/out2" >"$tmp/o2" 2>"$tmp/e2" || status=$?
check "a failed dump exits non-zero" "$([ "$status" != 0 ] && echo true || echo false)" "$tmp/e2"
stop=$(line_of "stop erpcore-app"); start=$(line_of "start erpcore-app")
check "the app is started again when the dump fails (b)" "$([ -n "$stop" ] && [ -n "$start" ] && [ "$stop" -lt "$start" ] && echo true || echo false)" "$FAKE_LOG"
check "a failed backup leaves no folder behind" "$([ ! -e "$tmp/out2" ] && echo true || echo false)"

# Backup after a failed upgrade: the site is down and the app container never ran. The backup is still taken and kept.
: >"$FAKE_LOG"
status=0
FAKE_APP_NEVER_STARTED=1 "$b/scripts/backup.sh" --out "$tmp/out4" >"$tmp/o9" 2>"$tmp/e9" || status=$?
check "a backup with an app that never started exits 0 and is kept (o)" "$([ "$status" = 0 ] && [ -s "$tmp/out4/erpcore.dump" ] && echo true || echo false)" "$tmp/e9"
check "that app is neither stopped nor started (o)" "$([ -z "$(line_of "stop erpcore-app")" ] && [ -z "$(line_of "start erpcore-app")" ] && echo true || echo false)" "$FAKE_LOG"

# --out with a bare name: every file is in that folder, not in a docker volume of the same name.
status=0
"$b/scripts/backup.sh" --out mybackup >"$tmp/o7" 2>"$tmp/e7" || status=$?
all_files=true
for f in erpcore.dump files.tar.gz secrets.tar.gz counts.txt version.txt; do [ -s "$b/mybackup/$f" ] || all_files=false; done
check "--out with a bare name writes all five files into that folder" "$([ "$status" = 0 ] && [ "$all_files" = true ] && echo true || echo false)" "$tmp/e7"

# The packer reports success but leaves no archive: that is a failed backup, not a finished one.
: >"$FAKE_LOG"
status=0
FAKE_NO_ARCHIVE=1 "$b/scripts/backup.sh" --out "$tmp/out3" >"$tmp/o8" 2>"$tmp/e8" || status=$?
check "a missing archive fails the backup and leaves no folder" "$([ "$status" != 0 ] && [ ! -e "$tmp/out3" ] && grep -q "files.tar.gz is missing or empty" "$tmp/e8" && echo true || echo false)" "$tmp/e8"
check "the app is started again when an archive is missing" "$([ -n "$(line_of "start erpcore-app")" ] && echo true || echo false)" "$FAKE_LOG"

# Restore onto an empty folder.
r="$tmp/r1"
install_dir "$r"
: >"$FAKE_LOG"
status=0
"$r/scripts/restore.sh" "$tmp/out1" >"$tmp/o3" 2>"$tmp/e3" || status=$?
cp "$FAKE_LOG" "$tmp/log-r1"
check "a restore onto an empty install exits 0" "$([ "$status" = 0 ] && echo true || echo false)" "$tmp/e3"
roles=$(line_of "erpcore_audit_maintainer"); pgr=$(line_of "pg_restore")
check "the roles are created before pg_restore (e)" "$([ -n "$roles" ] && [ -n "$pgr" ] && [ "$roles" -lt "$pgr" ] && echo true || echo false)" "$FAKE_LOG"
check "the sweep role is created too (e)" "$(grep -q "erpcore_idempotency_sweeper" "$FAKE_LOG" && echo true || echo false)"
check "the restored sessions are emptied" "$(grep -q "DELETE FROM identity.bff_sessions" "$FAKE_LOG" && echo true || echo false)" "$FAKE_LOG"

# Restore refuses a non-empty target: files already there, then a database that holds tables.
: >"$FAKE_LOG"
status=0
"$r/scripts/restore.sh" "$tmp/out1" >"$tmp/o4" 2>"$tmp/e4" || status=$?
check "a restore onto existing files is refused (d)" "$([ "$status" != 0 ] && ! grep -q pg_restore "$FAKE_LOG" && echo true || echo false)" "$tmp/e4"
r2="$tmp/r2"
install_dir "$r2"
: >"$FAKE_LOG"
status=0
FAKE_TABLES=40 "$r2/scripts/restore.sh" "$tmp/out1" >"$tmp/o5" 2>"$tmp/e5" || status=$?
check "a restore onto a database that holds tables is refused (d)" "$([ "$status" != 0 ] && ! grep -q pg_restore "$FAKE_LOG" && grep -q "already holds 40 tables" "$tmp/e5" && echo true || echo false)" "$tmp/e5"

# Restore with counts that differ from counts.txt fails.
r3="$tmp/r3"
install_dir "$r3"
status=0
FAKE_COUNTS=$'identity.tenants=2\nparties.parties=29\ncatalog.products=12\nsales.invoices=9\nledger.journal_entries=14' \
  "$r3/scripts/restore.sh" "$tmp/out1" >"$tmp/o6" 2>"$tmp/e6" || status=$?
check "a restore with different row counts exits non-zero" "$([ "$status" != 0 ] && grep -q "row counts differ" "$tmp/e6" && echo true || echo false)" "$tmp/e6"

# The app is built from the clone, with the clone's commit as its build id.
built=$(grep -n -m1 " build APP_BUILD_ID=$(git -C "$r" rev-parse --short HEAD)\$" "$tmp/log-r1" | cut -d: -f1 || true)
loaded=$(grep -n -m1 pg_restore "$tmp/log-r1" | cut -d: -f1 || true)
check "the app is built from this clone before the database is loaded (g)" "$([ -n "$built" ] && [ -n "$loaded" ] && [ "$built" -lt "$loaded" ] && echo true || echo false)" "$tmp/log-r1"

# A clone at another version than the backup's is refused before anything is touched.
r4="$tmp/r4"
install_dir "$r4"
(cd "$r4" && git -c user.name=t -c user.email=t@t -c commit.gpgsign=false commit -q --allow-empty -m newer)
: >"$FAKE_LOG"
status=0
"$r4/scripts/restore.sh" "$tmp/out1" >"$tmp/o9" 2>"$tmp/e9" || status=$?
check "another version than the backup's is refused and nothing is touched (h)" "$([ "$status" != 0 ] && [ ! -s "$FAKE_LOG" ] && [ ! -e "$r4/.env" ] && grep -q "git checkout $(cat "$tmp/out1/version.txt")" "$tmp/e9" && echo true || echo false)" "$tmp/e9"

# A folder that already holds .env, certs and data/files: refused with the way out, then --set-aside keeps every old file.
occupied() {
  install_dir "$1"
  mkdir -p "$1/certs"
  echo old-env >"$1/.env"
  echo old-cert >"$1/certs/old.pfx"
  echo old-file >"$1/data/files/old.txt"
}
kept() { # <dir>
  [ "$(cat "$1"/.env.before-restore-* 2>/dev/null)" = old-env ] && [ "$(cat "$1"/certs.before-restore-*/old.pfx 2>/dev/null)" = old-cert ] &&
    [ "$(cat "$1"/data/files.before-restore-*/old.txt 2>/dev/null)" = old-file ]
}
r5="$tmp/r5"
occupied "$r5"
status=0
"$r5/scripts/restore.sh" "$tmp/out1" >"$tmp/o10" 2>"$tmp/e10" || status=$?
check "the refusal names what is there and --set-aside (i)" "$([ "$status" != 0 ] && grep -q "already holds: .env certs data/files" "$tmp/e10" && grep -q -- "--set-aside" "$tmp/e10" && [ "$(cat "$r5/.env")" = old-env ] && echo true || echo false)" "$tmp/e10"

: >"$FAKE_LOG"
status=0
FAKE_RUNNING=abc123 "$r5/scripts/restore.sh" "$tmp/out1" --set-aside >"$tmp/o11" 2>"$tmp/e11" || status=$?
check "--set-aside moves nothing while ErpCore runs (j)" "$([ "$status" != 0 ] && [ "$(cat "$r5/.env")" = old-env ] && [ -f "$r5/data/files/old.txt" ] && ! grep -q pg_restore "$FAKE_LOG" && echo true || echo false)" "$tmp/e11"

status=0
"$r5/scripts/restore.sh" "$tmp/out1" --set-aside >"$tmp/o12" 2>"$tmp/e12" || status=$?
check "--set-aside keeps the old .env, certs and data/files and restores (k)" "$([ "$status" = 0 ] && kept "$r5" && [ -f "$r5/data/files/f" ] && [ ! -e "$r5/data/files/old.txt" ] && grep -q "kept the old .env" "$tmp/o12" && echo true || echo false)" "$tmp/e12"

r6="$tmp/r6"
occupied "$r6"
status=0
FAKE_TABLES=40 "$r6/scripts/restore.sh" "$tmp/out1" --force >"$tmp/o13" 2>"$tmp/e13" || status=$?
check "--force keeps the old files too (l)" "$([ "$status" = 0 ] && kept "$r6" && echo true || echo false)" "$tmp/e13"

# A folder this user cannot read holds something as far as restore knows: it is refused, never written over.
for d in data/files certs; do
  r7="$tmp/r7-${d##*/}"
  install_dir "$r7"
  mkdir -p "$r7/$d"
  echo keep >"$r7/$d/keep"
  chmod 000 "$r7/$d"
  status=0
  "$r7/scripts/restore.sh" "$tmp/out1" >"$tmp/o14" 2>"$tmp/e14" || status=$?
  chmod 700 "$r7/$d"
  check "an unreadable $d is refused, not overwritten (m)" "$([ "$status" != 0 ] && grep -q "already holds:.* $d" "$tmp/e14" && [ "$(cat "$r7/$d/keep")" = keep ] && [ ! -e "$r7/.env" ] && echo true || echo false)" "$tmp/e14"
done

# A build that fails leaves the database alone.
r8="$tmp/r8"
install_dir "$r8"
: >"$FAKE_LOG"
status=0
FAKE_BUILD_FAIL=1 "$r8/scripts/restore.sh" "$tmp/out1" >"$tmp/o15" 2>"$tmp/e15" || status=$?
check "a failed build stops before the database (n)" "$([ "$status" != 0 ] && ! grep -q pg_restore "$FAKE_LOG" && echo true || echo false)" "$FAKE_LOG"

# ERPCORE_PORT may carry the address the port is published on: /health is asked there. A wildcard address is asked on loopback.
health_case() { # <ERPCORE_PORT line of .env> <expected address>
  local dir="$tmp/h$((++cases))" status=0
  install_dir "$dir"
  : >"$CURL_LOG"
  FAKE_ENV="$1" FAKE_HEALTH_URL="$2" "$dir/scripts/restore.sh" "$tmp/out1" >"$tmp/oh" 2>"$tmp/eh" || status=$?
  check "restore with '$1' asks $2 and succeeds (p)" "$([ "$status" = 0 ] && grep -qxF "$2" "$CURL_LOG" && echo true || echo false)" "$tmp/eh"
}
cases=0
health_case "" http://localhost:8080/health
health_case "ERPCORE_PORT=9090" http://localhost:9090/health
health_case "ERPCORE_PORT=127.0.0.1:8081" http://127.0.0.1:8081/health
health_case "ERPCORE_PORT=192.168.1.5:8081" http://192.168.1.5:8081/health
health_case "ERPCORE_PORT=0.0.0.0:8081" http://127.0.0.1:8081/health
health_case "ERPCORE_PORT=[::1]:8081" "http://[::1]:8081/health"
health_case "ERPCORE_PORT=[::]:8081" "http://[::1]:8081/health"
health_case "ERPCORE_PORT=::1:8081" "http://[::1]:8081/health" # compose also takes IPv6 without brackets
health_case 'ERPCORE_PORT="127.0.0.1:8081"' http://127.0.0.1:8081/health
health_case "ERPCORE_PORT='127.0.0.1:8081'  # behind the proxy" http://127.0.0.1:8081/health
health_case $'ERPCORE_PORT=127.0.0.1:8081\r' http://127.0.0.1:8081/health

# The same from the shell's environment, which compose prefers to .env.
r9="$tmp/r9"
install_dir "$r9"
status=0
ERPCORE_PORT=127.0.0.1:8082 FAKE_ENV="ERPCORE_PORT=9090" FAKE_HEALTH_URL=http://127.0.0.1:8082/health \
  "$r9/scripts/restore.sh" "$tmp/out1" >"$tmp/o16" 2>"$tmp/e16" || status=$?
check "an address in the environment's ERPCORE_PORT wins over .env (p)" "$([ "$status" = 0 ] && echo true || echo false)" "$tmp/e16"

# Old backups: only the default folder ($HOME/erpcore-backup) is cleaned, so HOME is a folder of the test's own. Every
# seeded folder is a copy of a real backup of the same install, under an older name.
h="$tmp/home"
mkdir -p "$h"
all="$h/erpcore-backup"
o="$tmp/old"
install_dir "$o"
mkdir -p "$o/plugins" "$o/certs"
echo "POSTGRES_PASSWORD=$MARKER" >"$o/.env"
run_backup() { # <stdout> <stderr> [arguments]
  local out=$1 err=$2
  shift 2
  status=0
  HOME="$h" "$o/scripts/backup.sh" "$@" >"$out" 2>"$err" || status=$?
}
run_backup "$tmp/o17" "$tmp/e17"
first=$(ls "$all")
mv "$all/$first" "$tmp/template"
seed() { local n; for n in "$@"; do cp -Rp "$tmp/template" "$all/$n"; done; }

# Ten days in a row (2025-06-01 is a Sunday) with two backups on the last one, then one at each month end back to 2024-01.
series=(2025-06-10-021500 2025-06-10-190000 2025-06-09-021500 2025-06-08-021500 2025-06-07-021500 2025-06-06-021500
  2025-06-05-021500 2025-06-04-021500 2025-06-03-021500 2025-06-02-021500 2025-06-01-021500
  2025-05-31-021500 2025-04-30-021500 2025-03-31-021500 2025-02-28-021500 2025-01-31-021500
  2024-12-31-021500 2024-11-30-021500 2024-10-31-021500 2024-09-30-021500 2024-08-31-021500 2024-07-31-021500
  2024-06-30-021500 2024-05-31-021500 2024-04-30-021500 2024-03-31-021500 2024-02-29-021500 2024-01-31-021500)
seed "${series[@]}"
# Today's backup takes one day, week and month. So of the series: 6 days (06-10 twice to 06-05), 3 weeks (06-01 is the
# Sunday that ends its week) and 11 months (back to 2024-08).
expected=(2025-06-10-190000 2025-06-10-021500 2025-06-09-021500 2025-06-08-021500 2025-06-07-021500 2025-06-06-021500
  2025-06-05-021500 2025-06-01-021500 2025-05-31-021500 2025-04-30-021500 2025-03-31-021500 2025-02-28-021500
  2025-01-31-021500 2024-12-31-021500 2024-11-30-021500 2024-10-31-021500 2024-09-30-021500 2024-08-31-021500)
removed=(2025-06-04-021500 2025-06-03-021500 2025-06-02-021500 2024-07-31-021500 2024-06-30-021500 2024-05-31-021500
  2024-04-30-021500 2024-03-31-021500 2024-02-29-021500 2024-01-31-021500)

# Folders older than everything above, which must stay whatever their age.
seed 2020-01-01-000001 2020-01-02-000002 2020-01-03-000003 before-upgrade
rm "$all/2020-01-01-000001/version.txt"                        # not complete
rm -f "$all/2020-01-02-000002/install.txt"                     # made by hand or by an older script
echo /srv/another-erpcore >"$all/2020-01-03-000003/install.txt" # another installation on this server
# Copied from a server with another host name and ErpCore in the same folder: a real backup, made under that name.
mkdir -p "$tmp/otherhost"
printf '#!/usr/bin/env bash\necho another-host\n' >"$tmp/otherhost/uname"
chmod +x "$tmp/otherhost/uname"
PATH="$tmp/otherhost:$PATH" run_backup "$tmp/o22" "$tmp/e22" --out "$all/2020-01-05-000005"
seed 2020-01-04-000004
mv "$all/2020-01-04-000004" "$tmp/linked"
ln -s "$tmp/linked" "$all/2020-01-04-000004"                   # a link to a backup kept elsewhere
others=(2020-01-01-000001 2020-01-02-000002 2020-01-03-000003 2020-01-04-000004 2020-01-05-000005 before-upgrade)
listing() { ls "$all" | sort; }
wanted() { printf '%s\n' "$@" | sort; }

before=$(listing)
FAKE_DUMP_FAIL=1 run_backup "$tmp/o18" "$tmp/e18"
check "a failed backup removes nothing (q)" "$([ "$status" != 0 ] && [ "$(listing)" = "$before" ] && echo true || echo false)" "$tmp/e18"
run_backup "$tmp/o19" "$tmp/e19" --out "$tmp/out5"
check "a backup to --out removes nothing (r)" "$([ "$status" = 0 ] && [ "$(listing)" = "$before" ] && echo true || echo false)" "$tmp/e19"

run_backup "$tmp/o20" "$tmp/e20"
today=$(sed -n "s|^backup: $all/||p" "$tmp/o20" | tail -1)
listing >"$tmp/have"
wanted "$today" "${expected[@]}" "${others[@]}" >"$tmp/want"
diff "$tmp/want" "$tmp/have" >"$tmp/diff" 2>&1 || true
check "7 days, 4 weeks and 12 months are kept, and what the script did not make stays (s)" "$([ "$status" = 0 ] && [ -n "$today" ] && [ ! -s "$tmp/diff" ] && echo true || echo false)" "$tmp/diff"
sed -n "s|^backup: removed the old backup $all/||p" "$tmp/o20" | sort >"$tmp/said"
wanted "${removed[@]}" >"$tmp/gone"
diff "$tmp/gone" "$tmp/said" >"$tmp/diff2" 2>&1 || true
check "it says what it removed (t)" "$([ ! -s "$tmp/diff2" ] && grep -qF "19 kept and 10 removed" "$tmp/o20" && grep -qF "5 more folder(s)" "$tmp/o20" && echo true || echo false)" "$tmp/o20"

# An old backup that cannot be removed: it is reported, and tonight's backup is still a success.
rm -rf "${all:?}/$today" # the next run may start within the same second
seed 2023-01-31-021500
chmod 500 "$all/2023-01-31-021500"
run_backup "$tmp/o21" "$tmp/e21"
chmod 700 "$all/2023-01-31-021500" 2>/dev/null || true
today=$(sed -n "s|^backup: $all/||p" "$tmp/o21" | tail -1)
check "a removal that fails is reported and the new backup is kept (u)" "$([ "$status" = 0 ] && [ -n "$today" ] && [ -s "$all/$today/erpcore.dump" ] && grep -q "could not remove all of $all/2023-01-31-021500" "$tmp/e21" && echo true || echo false)" "$tmp/e21"

# No marker password in anything the scripts printed (f).
leak=false
grep -q -- "$MARKER" "$tmp"/o* "$tmp"/e[0-9]* 2>/dev/null && leak=true
check "a marker password set in the environment never reaches stdout or stderr (f)" "$([ "$leak" = false ] && echo true || echo false)"

echo "$failed failed"
[ "$failed" = 0 ]
