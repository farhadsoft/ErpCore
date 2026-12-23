#!/usr/bin/env bash
# Smoke-runs a built ErpCore image exactly the way self-hosting starts it: ASPNETCORE_ENVIRONMENT=Production (so Wolverine's
# TypeLoadMode.Static default reads the pre-built handlers), a fresh PostgreSQL 17 with the restricted
# erpcore_app role from deploy/postgres/init, self-signed Identity certificates, and migrations in their own `--migrate` run, which
# alone gets the database owner's connection string.
# Exit 0 only when /health turns green and stays green for 15 seconds and the app container holds no owner credential; on any
# failure the app's log tail is printed.
# Usage: scripts/smoke-image.sh <image>
set -euo pipefail

image="${1:?usage: scripts/smoke-image.sh <image>}"
root="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
name="erpcore-smoke-$$"
tmp="$(mktemp -d /tmp/erpcore-smoke.XXXXXX)"
# The image runs as uid app(10001); on Linux a bind mount carries host permissions, so the mount root must be world-readable.
chmod 755 "$tmp"

cleanup() {
  docker rm -f "$name-app" "$name-migrate" "$name-pg" >/dev/null 2>&1 || true
  docker network rm "$name-net" >/dev/null 2>&1 || true
  rm -rf "$tmp"
}
trap cleanup EXIT

docker network create "$name-net" >/dev/null

# The probe sidecar must exist before the timing loops: an un-pullable image would otherwise look like an unhealthy app.
docker image inspect curlimages/curl:8.11.1 >/dev/null 2>&1 || docker pull -q curlimages/curl:8.11.1 >/dev/null

# Self-signed certificates for the token server: the app only needs to load them, nobody validates the chain.
openssl req -x509 -newkey rsa:2048 -keyout "$tmp/key.pem" -out "$tmp/cert.pem" -days 2 -nodes -subj /CN=smoke >/dev/null 2>&1
for kind in signing encryption dataprotection; do
  openssl pkcs12 -export -out "$tmp/$kind.pfx" -inkey "$tmp/key.pem" -in "$tmp/cert.pem" -passout pass:smoke 2>/dev/null
  # A missing pfx must fail here, not as "certificate not found" from a container that exited for an unprintable reason.
  if [ ! -s "$tmp/$kind.pfx" ]; then
    echo "smoke: could not create $kind.pfx" >&2
    exit 1
  fi
  chmod 644 "$tmp/$kind.pfx"
done

docker run -d --name "$name-pg" --network "$name-net" \
  -e POSTGRES_USER=erpcore -e POSTGRES_PASSWORD=smoke_pg -e POSTGRES_DB=erpcore \
  -e ERPCORE_APP_PASSWORD=smoke_app \
  -v "$root/deploy/postgres/init:/docker-entrypoint-initdb.d:ro" \
  postgres:17 >/dev/null

# The entrypoint's temporary initdb server answers on the unix socket inside the container, so pg_isready must probe over TCP from
# the network: only the real postmaster binds 5432 there. The streak guards a second restart just in case.
pg_ready() { docker run --rm --network "$name-net" postgres:17 pg_isready -h "$name-pg" -U erpcore -d erpcore >/dev/null 2>&1; }
streak=0
for _ in $(seq 1 90); do
  if pg_ready; then streak=$((streak + 1)); if [ "$streak" -ge 3 ]; then break; fi; else streak=0; fi
  sleep 1
done
if [ "$streak" -lt 3 ]; then
  echo "smoke: postgres did not become ready" >&2
  docker logs --tail 50 "$name-pg" 2>&1 || true
  exit 1
fi

# What the shipped compose gives both of its erpcore containers (x-erpcore-environment), with the smoke values.
shared_env=(
  -e ASPNETCORE_ENVIRONMENT=Production
  -e "ConnectionStrings__erpcore=Host=$name-pg;Database=erpcore;Username=erpcore_app;Password=smoke_app;GSS Encryption Mode=Disable"
  -e Storage__Path=/tmp/files
  -e Plugins__Path=/tmp/no-plugins
  -e Identity__SigningCertificate__Path=/certs/signing.pfx
  -e Identity__SigningCertificate__Password=smoke
  -e Identity__EncryptionCertificate__Path=/certs/encryption.pfx
  -e Identity__EncryptionCertificate__Password=smoke
  -e DataProtection__Certificate__Path=/certs/dataprotection.pfx
  -e DataProtection__Certificate__Password=smoke
  -e Email__From=noreply@smoke.local
  -e Email__Smtp__Host=smtp.smoke.local
  -e Email__Smtp__Port=587
  -e Identity__PublicOrigin=http://localhost:8080
  -e Identity__Bff__ClientSecret=smoke-secret
  -e Identity__Bff__BackchannelBaseUrl=http://localhost:8080
)

# The erpcore-migrate service: the only container that gets the database owner's connection string. It applies and exits.
docker run --rm --name "$name-migrate" --network "$name-net" "${shared_env[@]}" \
  -e "ConnectionStrings__erpcore_migrations=Host=$name-pg;Database=erpcore;Username=erpcore;Password=smoke_pg;GSS Encryption Mode=Disable" \
  -v "$tmp:/certs:ro" \
  "$image" --migrate >"$tmp/migrate.log" 2>&1 || {
  echo "smoke: --migrate failed" >&2
  tail -n 200 "$tmp/migrate.log" >&2
  exit 1
}

docker run -d --name "$name-app" --network "$name-net" "${shared_env[@]}" \
  -v "$tmp:/certs:ro" \
  "$image" >/dev/null

# /health maps every readiness check, including postgres and dead_letters; /alive is liveness only, so the docker
# HEALTHCHECK (which the image cannot even run: chiseled has no curl) would miss a crashed migration or a dead Wolverine.
# The chiseled image has no curl, so the probe runs as a sidecar container on the same network.
probe() { docker run --rm --network "$name-net" curlimages/curl:8.11.1 -fsS -m 5 -H 'Host: localhost:8080' "http://$name-app:8080/health" >/dev/null 2>&1; }
running() { [ "$(docker inspect -f '{{.State.Running}}' "$name-app" 2>/dev/null || echo false)" = "true" ]; }
fail() {
  echo "smoke: $1" >&2
  docker logs --tail 200 "$name-app" 2>&1 || true
  exit 1
}

start=$SECONDS
healthy=no
for _ in $(seq 1 40); do
  running || fail "container exited before becoming healthy"
  if probe; then healthy=yes; break; fi
  sleep 3
done
[ "$healthy" = "yes" ] || fail "not healthy within $((SECONDS - start))s"

# Stability: a hosted service that starts after the first green probe (Wolverine) and then throws must not pass.
for _ in $(seq 1 5); do
  sleep 3
  running || fail "unhealthy after first healthy check"
  probe || fail "unhealthy after first healthy check"
done

echo "smoke: healthy after $((SECONDS - start))s and stable for 15s"

# The running app must not have been handed the owner's login in any form. Read into a variable first: under pipefail, a
# `grep -q` that stops early can fail the pipe and pass the check. The environment itself is never printed.
app_environment="$(docker inspect -f '{{range .Config.Env}}{{println .}}{{end}}' "$name-app")"
if grep -qE 'erpcore_migrations|MigrateOnStartup|POSTGRES_PASSWORD|smoke_pg' <<<"$app_environment"; then
  fail "the app container was given the database owner's credentials"
fi
echo "smoke: migrated in its own step; the app runs without the owner's connection string"

# The SPA's shell must revalidate and the server must name its build, or a tab keeps running the bundle it was opened with.
shell() { docker run --rm --network "$name-net" curlimages/curl:8.11.1 -fsS -m 5 -H 'Host: localhost:8080' "http://$name-app:8080$1"; }
headers() { docker run --rm --network "$name-net" curlimages/curl:8.11.1 -fsS -m 5 -o /dev/null -D - -H 'Host: localhost:8080' "http://$name-app:8080$1"; }
build="$(shell /api/build)" || fail "/api/build does not answer"
echo "smoke: /api/build -> $build"
echo "$build" | grep -q '"id"' || fail "/api/build names no build id"
if [ -n "${ERPCORE_EXPECT_BUILD:-}" ]; then
  echo "$build" | grep -q "\"id\":\"${ERPCORE_EXPECT_BUILD}\"" || fail "/api/build is not ${ERPCORE_EXPECT_BUILD}: $build"
fi
# The service worker must leave every path the host answers to the network, or a link such as a CSV export gets the cached app
# shell instead. Read the denylist out of the built worker and require each host path as a whole alternative in it.
worker="$(shell /sw.js)" || fail "/sw.js does not answer"
denylist="$(printf '%s' "$worker" | grep -o 'denylist:\[[^]]*\]' | head -n 1 || true)"
[ -n "$denylist" ] || fail "/sw.js has no navigateFallback denylist"
alternatives="$(printf '%s' "$denylist" | sed -E 's/^denylist:\[\/\^\\\/\((\?:)?([^)]*)\).*/\2/' | tr '|' '\n')"
for host_path in api bff connect Account signin-oidc signout-callback-oidc '\.well-known' health alive mcp openapi; do
  if ! printf '%s\n' "$alternatives" | grep -qxF -- "$host_path"; then
    echo "smoke: /sw.js denylist: $denylist" >&2
    fail "the service worker answers /${host_path#\\} with the app shell: it is missing from the navigateFallback denylist"
  fi
done
echo "smoke: the service worker leaves the host's paths to the network: $denylist"
for path in / /index.html /sw.js /sales/invoices; do
  # A missing header is the failure this loop exists for: read it without letting grep's "no match" kill the script under set -e.
  raw="$(headers "$path")"
  cache="$(printf '%s' "$raw" | tr -d '\r' | grep -i '^cache-control:' | sed 's/.*: *//' || true)"
  if [ "$cache" != "no-cache" ]; then
    echo "smoke: $path answered:" >&2
    printf '%s\n' "$raw" >&2
    fail "$path is served with Cache-Control '${cache:-none}', expected no-cache"
  fi
  clean="$(printf '%s' "$raw" | tr -d '\r')"
  sniff="$(printf '%s' "$clean" | grep -i '^x-content-type-options:' | sed 's/[^:]*: *//' || true)"
  csp="$(printf '%s' "$clean" | grep -i '^content-security-policy:' | sed 's/[^:]*: *//' || true)"
  hsts="$(printf '%s' "$clean" | grep -i '^strict-transport-security:' || true)"
  if [ "$sniff" != "nosniff" ] || [ "$csp" != "frame-ancestors 'none'" ] || [ -n "$hsts" ]; then
    echo "smoke: $path answered:" >&2
    printf '%s\n' "$raw" >&2
    fail "$path: expected X-Content-Type-Options nosniff, Content-Security-Policy frame-ancestors 'none' and no HSTS over plain http"
  fi
done
echo "smoke: shell files revalidate and carry nosniff and frame-ancestors 'none' (no HSTS over http), /api/build answers ${build}"
