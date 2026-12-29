#!/usr/bin/env bash
# One command for manual testing: builds the production image from this working tree, starts it with postgres on
# http://localhost:8080, and waits until the host is healthy.
#
#   scripts/local-up.sh                 # start (or restart) on the current database
#   scripts/local-up.sh --seed          # the same, plus the demo company once the host is up
#   scripts/local-up.sh --reset         # drop the database and volume first, then start
#   scripts/local-up.sh --reset --seed  # a clean demo every time
#   scripts/local-up.sh --reset --seed --locale az   # the demo company of one country: az (AZN), uk (UAH), pl (PLN) or de (EUR, the default)
#   scripts/local-up.sh --no-cache      # cold build of this image only
#
# Short forms: -s = --seed, -l = --locale (with a value), -r = --reset, -h = --help. Each on its own: -r -s -l az, not -rs.
# At a terminal, --reset asks before it deletes an existing database; --yes or -y does not ask.
set -euo pipefail
cd "$(dirname "$0")/.."

RESET=false
SEED=false
NO_CACHE=false
LOCALE=""
YES=false
DEMO_LOCALES="az uk pl de"
ARGS="$*"

usage() {
  sed -n '2,13p' "$0" | sed 's/^# \{0,1\}//'
}

while [[ $# -gt 0 ]]; do
  case "$1" in
    --reset | -r) RESET=true ;;
    --seed | -s) SEED=true ;;
    --yes | -y) YES=true ;;
    --no-cache) NO_CACHE=true ;;
    --locale | -l)
      if [[ $# -lt 2 ]]; then echo "local-up: --locale needs a value ($DEMO_LOCALES)" >&2; exit 2; fi
      LOCALE=$2
      shift
      ;;
    --locale=*) LOCALE=${1#--locale=} ;;
    --help | -h) usage; exit 0 ;;
    *) echo "local-up: unknown argument '$1'" >&2; usage >&2; exit 2 ;;
  esac
  shift
done

if [[ -n "$LOCALE" ]]; then
  if ! $SEED; then
    echo "local-up: --locale picks the demo company, so it needs --seed" >&2
    exit 2
  fi
  # English has no company to seed: no country pack bills in USD, so an invoice there cannot post.
  case " $DEMO_LOCALES " in
    *" $LOCALE "*) ;;
    *) echo "local-up: no demo company for locale '$LOCALE' (have: $DEMO_LOCALES)" >&2; exit 2 ;;
  esac
fi

COMPOSE=(docker compose -f deploy/docker-compose.local.yml)

errors=$(mktemp "${TMPDIR:-/tmp}/local-up-errors.XXXXXX")
trap 'rm -f "$errors"' EXIT

# Asked before anything is built or dropped, so a machine that cannot run the stack gets one plain sentence.
refuse() {
  echo "local-up: $1" >&2
  exit 1
}
# A plain "bash" in PowerShell starts WSL's Linux, which cannot reach Docker Desktop without its WSL integration; the
# advice for Windows or Linux would mislead there. scripts/test-local-up.sh names another file than /proc/version.
refuse_docker() {
  if grep -qi microsoft "${LOCAL_UP_PROC_VERSION:-/proc/version}" 2>/dev/null; then
    refuse "this is the Linux bash of WSL and Docker does not answer in it; with Docker Desktop running, open Git Bash, or in PowerShell: & \"C:\\Program Files\\Git\\bin\\bash.exe\" scripts/local-up.sh${ARGS:+ $ARGS}"
  fi
  refuse "$1"
}
if ! command -v docker >/dev/null 2>&1 || ! docker compose version >/dev/null 2>&1; then
  refuse_docker "Docker is not installed (or its Compose plugin is missing); on Windows and Mac install Docker Desktop, on Linux Docker Engine with the Compose plugin, then run the command again."
fi
# An older docker client exits 0 with no daemon, so the server's version must be there too.
server=$(docker info -f '{{.ServerVersion}}' 2>"$errors") || server=""
if [[ -z "$server" ]]; then
  # On Linux the daemon may well run and only refuse this user: docker's own message says so, ours would mislead.
  if grep -qi "permission denied" "$errors"; then
    cat "$errors" >&2
    exit 1
  fi
  refuse_docker 'Docker is not running; on Windows and Mac start Docker Desktop, wait for "Engine running", run the command again.'
fi
# The port is read from the compose file (scripts/docs-screenshots.sh moves it). A daemon named by DOCKER_HOST or
# DOCKER_CONTEXT may publish on another machine, so nothing is asked here. Our own running container is a restart, not a clash.
port=$(sed -n 's/.*127\.0\.0\.1:\([0-9][0-9]*\):8080.*/\1/p' deploy/docker-compose.local.yml)
if [[ -z "${DOCKER_HOST:-}${DOCKER_CONTEXT:-}" ]] && (exec 3<>"/dev/tcp/127.0.0.1/$port") 2>/dev/null &&
  [[ -z "$("${COMPOSE[@]}" ps -q erpcore-app)" ]]; then
  refuse "Port $port is already in use by another program; stop that program and run the command again."
fi

if $RESET; then
  # Only a person is asked: at a terminal, without --yes, and when this project has a volume to lose. Tests and other
  # scripts have no terminal or pass --yes.
  if ! $YES && [[ -t 0 ]]; then
    # The project compose would use (COMPOSE_PROJECT_NAME or the file's name). Whatever cannot be read, the question is asked.
    project=$("${COMPOSE[@]}" config 2>/dev/null | sed -n 's/^name: *//p') || project=""
    if [[ -z "$project" ]] || ! volumes=$(docker volume ls -q --filter "label=com.docker.compose.project=$project") ||
      [[ -n "$volumes" ]]; then
      read -r -p "This deletes the local database. Type yes: " answer || answer=""
      if [[ "$answer" != yes ]]; then
        echo "local-up: nothing was deleted" >&2
        exit 1
      fi
    fi
  fi
  echo "reset: dropping the database volume"
  "${COMPOSE[@]}" down -v --remove-orphans
fi

if $SEED; then
  export ERPCORE_DEMO_SEED=true
  if [[ -n "$LOCALE" ]]; then
    export ERPCORE_DEMO_LOCALE=$LOCALE
  fi
fi

start=$SECONDS
build=("${COMPOSE[@]}" build)
if $NO_CACHE; then
  build+=(--no-cache)
fi
# One image build at a time on a shared build machine such as the test server (decision 63). macOS has no flock.
if command -v flock >/dev/null 2>&1; then
  image_lock="$HOME/.erpcore-image-build.lock"
  flock -n "$image_lock" true || echo "local-up: waiting for another image build"
  build=(flock -o "$image_lock" "${build[@]}")
fi
"${build[@]}" erpcore-app
echo "build: $((SECONDS - start))s"

# The image this run built: only a container running it counts as up, so a container left from an earlier run can never pass
# the health check or the seed check below on its behalf.
built=$(docker image inspect erpcore:local -f '{{.Id}}')

up=$SECONDS
# A rebuild makes compose replace the container, and the daemon can answer a call made mid-replacement with "No such
# container: <old id>". The stack is still what it reports on, so the health wait below decides, not this exit code.
up_failed=false
if ! "${COMPOSE[@]}" up -d; then
  up_failed=true
  echo "local-up: compose up reported an error; waiting for the health check anyway" >&2
fi

# The id changes whenever the container is recreated (every rebuild), so it is read again on each pass and a pass that
# cannot read it counts as starting: caching it made a healthy stack fail with the old container's id.
# Two seconds a pass; scripts/test-local-up.sh sets fewer passes so its stale-container case ends quickly.
passes=${LOCAL_UP_HEALTH_PASSES:-150}
health=starting
for _ in $(seq 1 "$passes"); do
  if ! container=$("${COMPOSE[@]}" ps -q erpcore-app 2>"$errors"); then
    container=""
  fi
  if [[ -z "$container" ]] && $up_failed; then
    # up failed and compose cannot name a container: nothing is starting, so waiting would only hide compose's own message.
    cat "$errors" >&2
    echo "local-up: compose up failed and no erpcore-app container exists" >&2
    exit 1
  fi
  if [[ -z "$container" ]]; then
    health=starting
  elif [[ "$(docker inspect -f '{{.Image}}' "$container" 2>/dev/null || true)" != "$built" ]]; then
    health="starting (container $container runs an older image)"
  else
    health=$(docker inspect -f '{{.State.Health.Status}}' "$container" 2>/dev/null || echo starting)
  fi
  if [[ "$health" == "healthy" ]]; then
    break
  fi
  if [[ "$health" == "unhealthy" ]]; then
    echo "local-up: host became unhealthy" >&2
    "${COMPOSE[@]}" logs --tail 80 erpcore-app >&2
    exit 1
  fi
  sleep 2
done

if [[ "$health" != "healthy" ]]; then
  echo "local-up: host was not healthy after $((passes * 2))s (last state: $health)" >&2
  "${COMPOSE[@]}" logs --tail 80 erpcore-app >&2
  exit 1
fi
echo "start: $((SECONDS - up))s"

if $SEED; then
  # The seed runs after the host is up and reports its own outcome; its numbers check is what makes a bad seed fail.
  seeded=false
  for _ in $(seq 1 90); do
    logs=$("${COMPOSE[@]}" logs erpcore-app)
    if grep -Eq 'Demo seed incomplete' <<<"$logs"; then
      grep -E 'Demo seed incomplete' <<<"$logs" | tail -1 >&2
      exit 1
    fi
    if grep -Eq 'Demo data seeded|Demo data already present' <<<"$logs"; then
      grep -E 'Demo data seeded|Demo data already present|Demo seed: unallocated payment skipped' <<<"$logs" | tail -3
      seeded=true
      break
    fi
    if grep -Eq 'Demo seed failed' <<<"$logs"; then
      grep -E 'Demo seed failed' -A 12 <<<"$logs" | tail -14 >&2
      echo "local-up: the demo seed did not finish — run scripts/local-up.sh --reset --seed" >&2
      exit 1
    fi
    sleep 2
  done
  if ! $seeded; then
    echo "local-up: no demo seed result in the log after 180s" >&2
    "${COMPOSE[@]}" logs --tail 40 erpcore-app >&2
    exit 1
  fi
fi

echo
echo "ErpCore: http://localhost:8080 (Chrome/Firefox; Safari drops the Secure OIDC cookies on http)"
if $SEED; then
  echo "Logins: admin@demo.example.com / Demo!Passw0rd#1   sales@demo.example.com / Demo!Passw0rd#1"
fi
echo "Stop: scripts/local-down.sh   Wipe DB: scripts/local-up.sh --reset"
