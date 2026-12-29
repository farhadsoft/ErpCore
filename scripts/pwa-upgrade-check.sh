#!/usr/bin/env bash
# A rebuild must produce a different shell and the running image must name its own build.
#
# Two images are built from the same tree with different APP_BUILD_ID values. Each one is booted exactly like self-hosting (through
# scripts/smoke-image.sh, which now also asserts that /api/build answers its id and that /, /index.html and /sw.js are `no-cache`),
# and then the shell files are copied out of both images and compared: the service worker and the hashed bundle must differ, or a
# tab has nothing to switch to.
#
# Usage: scripts/pwa-upgrade-check.sh   (exit 0 only when both boots are healthy and both shells differ)
set -euo pipefail

root="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
suffix="$$"
v1="erpcore:pwa-${suffix}-v1"
v2="erpcore:pwa-${suffix}-v2"
work="$(mktemp -d /tmp/erpcore-pwa.XXXXXX)"
trap 'rm -rf "$work"; docker image rm -f "$v1" "$v2" >/dev/null 2>&1 || true' EXIT

# One image build at a time on the test server (decision 63). macOS has no flock.
image_build() {
  if command -v flock >/dev/null 2>&1; then
    flock -n "$HOME/.erpcore-image-build.lock" true || echo "pwa: waiting for another image build"
    flock -o "$HOME/.erpcore-image-build.lock" docker build "$@" >/dev/null
  else
    docker build "$@" >/dev/null
  fi
}

echo "pwa: building v1"
image_build -f "$root/deploy/docker/Dockerfile" --build-arg APP_BUILD_ID=v1 -t "$v1" "$root"
echo "pwa: booting v1"
ERPCORE_EXPECT_BUILD=v1 "$root/scripts/smoke-image.sh" "$v1"

echo "pwa: building v2"
image_build -f "$root/deploy/docker/Dockerfile" --build-arg APP_BUILD_ID=v2 -t "$v2" "$root"
echo "pwa: booting v2"
ERPCORE_EXPECT_BUILD=v2 "$root/scripts/smoke-image.sh" "$v2"

extract() {
  local image="$1" name
  name="$(docker create "$image")"
  docker cp "$name:/app/wwwroot/sw.js" "$work/$2-sw.js" >/dev/null
  docker cp "$name:/app/wwwroot/index.html" "$work/$2-index.html" >/dev/null
  docker rm "$name" >/dev/null
}

extract "$v1" v1
extract "$v2" v2

for file in sw.js index.html; do
  if cmp -s "$work/v1-$file" "$work/v2-$file"; then
    echo "pwa: $file is identical between v1 and v2; a tab has no new shell to load" >&2
    exit 1
  fi
  echo "pwa: $file differs between v1 and v2"
done

# The bundle the page loads must be the one baked with the build id: the index points at a hashed asset, and that asset is in the
# image. A stale index referencing a missing asset is the failure this check exists for.
asset="$(grep -oE '/assets/index-[A-Za-z0-9_-]+\.js' "$work/v1-index.html" | head -1)"
[ -n "$asset" ] || { echo "pwa: v1 index.html references no hashed bundle" >&2; exit 1; }
name="$(docker create "$v1")"
docker cp "$name:/app/wwwroot${asset}" "$work/v1-bundle.js" >/dev/null
docker rm "$name" >/dev/null
# Built as `buildId ?? `v1``; the minifier keeps the literal, so match the initializer rather than a quoted string.
grep -qE 'buildId *\?\? *[`"'"'"']v1[`"'"'"']' "$work/v1-bundle.js" \
  || { echo "pwa: the v1 bundle does not carry the v1 build id" >&2; exit 1; }
echo "pwa: v1 bundle $asset carries the v1 build id"

echo "pwa: ok — v1 and v2 boot with their own build ids, and the shell changes between them"
