#!/usr/bin/env bash
# One command for manual testing: builds the production image from this working tree, starts it with postgres on
# http://localhost:8080, and waits until the host is healthy.
#
#   scripts/local-up.sh                 # start (or restart) on the current database
#   scripts/local-up.sh --seed          # the same, plus the demo company once the host is up
#   scripts/local-up.sh --reset         # drop the database and volume first, then start
#   scripts/local-up.sh --reset --seed  # a clean demo every time
#   scripts/local-up.sh --reset --seed --locale az   # the demo company of one country: az (AZN), uk (UAH), de (EUR) or pl (PLN, the default)
#   scripts/local-up.sh --no-cache      # cold build of this image only
set -euo pipefail
cd "$(dirname "$0")/.."

RESET=false
SEED=false
NO_CACHE=false
LOCALE=""
DEMO_LOCALES="az uk pl de"

usage() {
  sed -n '2,10p' "$0" | sed 's/^# \{0,1\}//'
}

while [[ $# -gt 0 ]]; do
  case "$1" in
    --reset) RESET=true ;;
    --seed) SEED=true ;;
    --no-cache) NO_CACHE=true ;;
    --locale)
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

if $RESET; then
  echo "reset: dropping the database volume"
  "${COMPOSE[@]}" down -v --remove-orphans
fi

if $SEED; then
  export ERPCORE_DEMO_SEED=true
  if [[ -n "$LOCALE" ]]; then
    export ERPCORE_DEMO_LOCALE=$LOCALE
  fi
fi

ps_errors=$(mktemp "${TMPDIR:-/tmp}/local-up-ps.XXXXXX")
trap 'rm -f "$ps_errors"' EXIT

start=$SECONDS
build=("${COMPOSE[@]}" build)
if $NO_CACHE; then
  build+=(--no-cache)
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
  if ! container=$("${COMPOSE[@]}" ps -q erpcore-app 2>"$ps_errors"); then
    container=""
  fi
  if [[ -z "$container" ]] && $up_failed; then
    # up failed and compose cannot name a container: nothing is starting, so waiting would only hide compose's own message.
    cat "$ps_errors" >&2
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
