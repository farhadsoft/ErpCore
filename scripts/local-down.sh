#!/usr/bin/env bash
# Stops the local manual-testing stack. Extra arguments go to `docker compose down`, so `-v` also wipes the database.
set -euo pipefail
cd "$(dirname "$0")/.."
exec docker compose -f deploy/docker-compose.local.yml down "$@"
