#!/usr/bin/env bash
# Runs the test suite: the non-integration projects one after another (about a minute), and the integration project as
# SHARDS independent `dotnet test` processes, each with its own container, database and host lifecycle. The integration suite is
# slow because every test class starts a host; sharding the classes is the only way to overlap that without sharing process state
# (ApiFactory configures its host through environment variables).
#
#   scripts/test.sh                                   # 4 shards, every project, a summary line each and a grand total
#   SHARDS=6 scripts/test.sh                          # more shards, shorter wall time
#   scripts/test.sh --project tests/ErpCore.IntegrationTests --filter-class "*EventuallyTests*"
#                                                     # one unsharded run of exactly that; every other argument reaches
#                                                     # `dotnet test` verbatim, so a filter is never silently dropped
#   scripts/test.sh --shard 2/4                       # CI: integration shard 2 of 4 only, no build (the build job built it)
#   scripts/test.sh --non-integration                 # CI: every project except the integration suite, no build
#
# The exit code is non-zero if any project or shard failed. Each run prints its own total/passed/failed/skipped line, for a
# passing project as much as a failing one, and the numbers add up to the GRAND TOTAL at the end.
#
# Every run writes its logs to a directory of its own, printed first and kept afterwards, so two runs at once (two worktrees on one
# machine) never read each other's totals or failures. ERPCORE_TEST_LOG_DIR names that directory instead.
set -euo pipefail
cd "$(dirname "$0")/.."
# The shard split sorts class names; every CI runner must cut the suite at the same places.
export LC_ALL=C

shards=${SHARDS:-4}
configuration=${CONFIGURATION:-Debug}
integration=tests/ErpCore.IntegrationTests

# A caller argument is either the project to run or a filter for `dotnet test`. A filtered run is one unsharded process: the shard
# split adds its own --filter-class lists and `--filter-class` unions, so a filtered shard would be the whole suite again.
project=$integration
forwarded=()
# all: build, then every project and every shard. shard: one integration shard. unit: the non-integration projects. The two CI modes
# run on separate runners against a build they downloaded, so they never compile.
mode=all
only_shard=
while [ $# -gt 0 ]; do
  case "$1" in
    --shard) only_shard=${2:?--shard needs I/N}; mode=shard; shift 2 ;;
    --shard=*) only_shard=${1#--shard=}; mode=shard; shift ;;
    --non-integration) mode=unit; shift ;;
    --project) project=${2:?--project needs a value}; shift 2 ;;
    --project=*) project=${1#--project=}; shift ;;
    -h|--help) awk 'NR > 1 && /^set -euo/{exit} NR > 1' "$0" | sed 's/^# \{0,1\}//'; exit 0 ;;
    *) forwarded+=("$1"); shift ;;
  esac
done

if [ "$mode" = shard ]; then
  if ! [[ "$only_shard" =~ ^([0-9]+)/([0-9]+)$ ]] || [ "${BASH_REMATCH[1]}" -lt 1 ] || [ "${BASH_REMATCH[1]}" -gt "${BASH_REMATCH[2]}" ]; then
    echo "[test.sh] --shard takes I/N with 1 <= I <= N, got '$only_shard'" >&2
    exit 2
  fi
  shards=${BASH_REMATCH[2]}
  only_shard=$((BASH_REMATCH[1] - 1))
fi
if [ "$mode" != all ] && { [ ${#forwarded[@]} -gt 0 ] || [ "$project" != "$integration" ]; }; then
  echo "[test.sh] --shard and --non-integration take no other arguments" >&2
  exit 2
fi

log_dir=${ERPCORE_TEST_LOG_DIR:-$(mktemp -d "${TMPDIR:-/tmp}/erpcore-test.XXXXXX")}
mkdir -p "$log_dir"
echo "[test.sh] logs in $log_dir"
# A log folder that cannot be written would make every later read fail quietly into a zero total.
if [ ! -d "$log_dir" ] || [ ! -w "$log_dir" ]; then
  echo "[test.sh] the log folder $log_dir is missing or not writable" >&2
  exit 1
fi

# A filtered run is a caller's filter or a project other than the integration suite.
filtered=0
if [ ${#forwarded[@]} -gt 0 ] || [ "$project" != "$integration" ]; then filtered=1; fi

if [ "$mode" = all ]; then
  build_log="$log_dir/build.log"
  # A filtered run builds the asked project and what it references; every other run builds the solution.
  target=()
  [ "$filtered" = 0 ] || target=("$project")
  # runner-test.sh reads the marker: a build that was killed leaves it, and the next run there starts from nothing.
  [ -z "${ERPCORE_BUILD_MARKER:-}" ] || : >"$ERPCORE_BUILD_MARKER"
  built=0
  dotnet build ${target[@]+"${target[@]}"} -c "$configuration" >"$build_log" 2>&1 || built=$?
  [ -z "${ERPCORE_BUILD_MARKER:-}" ] || [ "$built" -ge 128 ] || rm -f "$ERPCORE_BUILD_MARKER"
  if [ "$built" != 0 ]; then
    cat "$build_log"
    echo "[test.sh] dotnet build failed (configuration $configuration)" >&2
    exit 1
  fi
fi

status=0
gt_total=0
gt_passed=0
gt_failed=0
gt_skipped=0

# MTP colours the per-test line and resets the colour right after the label (`\e[31mfailed\e[m ErpCore…`), so every log is
# stripped of ANSI before matching.
plain() { sed $'s/\x1b\\[[0-9;]*m//g' "$1"; }

# The count MTP printed for a key, or 0. The last match wins: a log holds one run, but its output may repeat the block.
count() {
  local value
  value=$(plain "$2" | grep -oE "$1: [0-9]+" | tail -1 | tr -dc '0-9' || true)
  printf '%s' "${value:-0}"
}

duration() {
  local value
  value=$(plain "$1" | grep -oE 'duration: .*' | tail -1 || true)
  printf '%s' "${value#duration: }"
}

# One line per run, and the same numbers into the grand total. A project with no tests (the test plugin) contributes nothing
# rather than a row of zeroes.
summarise() {
  local label=$1 log=$2 total passed failed skipped
  # A log that is gone or unreadable is a failed run, not a run with no tests: a missing log used to read as zero tests and exit 0.
  if [ ! -r "$log" ]; then
    echo "[test.sh] $label: the log $log is missing or unreadable, so no test result was read" >&2
    status=1
    return 0
  fi
  total=$(count total "$log")
  passed=$(count succeeded "$log")
  failed=$(count failed "$log")
  skipped=$(count skipped "$log")
  if [ "$total" = 0 ] && [ "$failed" = 0 ]; then return 0; fi
  printf '%-52s total %4s  passed %4s  failed %4s  skipped %4s  %s\n' \
    "$label" "$total" "$passed" "$failed" "$skipped" "$(duration "$log")"
  gt_total=$((gt_total + total))
  gt_passed=$((gt_passed + passed))
  gt_failed=$((gt_failed + failed))
  gt_skipped=$((gt_skipped + skipped))
}

# A run that asked for tests must print MTP's summary (`total: N`). Without it the log holds a crash, a wrong filter or nothing at all.
require_result() {
  if [ -r "$2" ] && ! plain "$2" | grep -qE 'total: [0-9]+'; then
    echo "[test.sh] $1: no test result line (total: N) in $2" >&2
    status=1
  fi
}

# Every command here is fallible (grep returns 1 on no match) and the script runs with `set -e`: none of them may abort the
# report before the next project and the summary.
report_failure() {
  echo "== $1 FAILED"
  plain "$2" | grep -E '^[[:space:]]*(failed|error) ' -A 25 | head -60 || true
  plain "$2" | tail -20 || true
}

# One unsharded run when the caller narrowed the work, either with a filter or with a project other than the integration suite:
# `--filter-class` unions, so a filtered shard split would be the whole suite again, and a bare `--project <module>` must run that
# module alone rather than the sharded full suite. The integration project with no filter keeps the shard split, because as one
# process it takes about twenty-five minutes instead of seven.
if [ "$filtered" = 1 ]; then
  log="$log_dir/filtered.log"
  label=$(basename "${project%.csproj}")
  echo "== $project ${forwarded[*]:-}"
  if ! dotnet test --no-build -c "$configuration" --project "$project" ${forwarded[@]+"${forwarded[@]}"} > "$log" 2>&1; then
    status=1
    report_failure "$project" "$log"
  fi
  summarise "$label" "$log"
else
  # The module and architecture projects take about a minute together. In the default mode they run while the shards work.
  run_others() {
    local csproj log
    for csproj in $(find tests -name '*.csproj' | grep -v "$integration" | sort); do
      echo "== $csproj"
      log="$log_dir/$(basename "$csproj" .csproj).log"
      if ! dotnet test --no-build -c "$configuration" --project "$csproj" > "$log" 2>&1; then
        # tests/ also holds helper projects (the test plugin): `dotnet test` finds no tests there and exits non-zero.
        if ! grep -q 'No test projects were found' "$log"; then
          status=1
          report_failure "$csproj" "$log"
        fi
      fi
      summarise "$(basename "${csproj%.csproj}")" "$log"
    done
  }

  pids=()
  if [ "$mode" != unit ]; then
    # Test classes and how many tests each carries, largest first and then by name: a balanced split needs the counts, and every
    # runner must compute the same split, so ties never fall back to the listing order.
    classes=$(dotnet test --no-build -c "$configuration" --project "$integration" --list-tests 2>/dev/null | awk '
      /^  ErpCore\.IntegrationTests\./ {
        name = $0
        sub(/^ +/, "", name)
        sub(/\(.*/, "", name)
        last = 0
        for (i = 1; i <= length(name); i++) if (substr(name, i, 1) == ".") last = i
        print substr(name, 1, last - 1)
      }' | sort | uniq -c | sort -k1,1nr -k2,2 || true)

    # An empty listing (a missing build, a changed output format) used to pass with zero integration tests run.
    if [ -z "$classes" ]; then
      echo "[test.sh] no integration test classes were listed for $integration ($configuration); is it built?" >&2
      exit 1
    fi

    # "shard count class" per line: each class goes to the least-loaded shard, the lowest index on a tie.
    assign=$(printf '%s\n' "$classes" | awk -v shards="$shards" '
      { count = $1; name = $2
        target = 0
        for (s = 1; s < shards; s++) if (load[s] < load[target]) target = s
        load[target] += count
        print target, count, name }')

    if [ "$mode" = shard ]; then selected=$only_shard; else selected=$(seq 0 $((shards - 1))); fi
    for shard in $selected; do
      filters=()
      listed=0
      while read -r owner count class; do
        if [ "$owner" = "$shard" ]; then
          filters+=("--filter-class" "$class")
          listed=$((listed + count))
        fi
      done <<< "$assign"

      # A shard without classes would run nothing and pass: more shards than classes is a configuration error, not a green run.
      if [ ${#filters[@]} -eq 0 ]; then
        echo "[test.sh] integration shard $((shard + 1))/$shards has no test classes; use fewer shards" >&2
        exit 1
      fi

      echo "== shard $((shard + 1))/$shards: $((${#filters[@]} / 2)) classes, $listed tests listed"
      dotnet test --no-build -c "$configuration" --project "$integration" "${filters[@]}" > "$log_dir/shard-$shard.log" 2>&1 &
      pids+=("$!:$shard:$listed")
    done
  fi

  if [ "$mode" != shard ]; then run_others; fi

  for entry in ${pids[@]+"${pids[@]}"}; do
    IFS=: read -r pid shard listed <<< "$entry"
    log="$log_dir/shard-$shard.log"
    if ! wait "$pid"; then
      status=1
      report_failure "shard $((shard + 1))/$shards" "$log"
    fi
    require_result "integration shard $((shard + 1))/$shards" "$log"
    summarise "integration shard $((shard + 1))/$shards" "$log"
    # Fewer tests than the listing promised means classes were dropped on the way, not that they passed.
    ran=$(count total "$log")
    if [ "$ran" -lt "$listed" ]; then
      echo "[test.sh] integration shard $((shard + 1))/$shards ran $ran tests, $listed were listed for its classes" >&2
      status=1
    fi
  done
fi

# Nothing ran at all is not a pass, however the individual runs exited.
if [ "$gt_total" = 0 ]; then
  echo "[test.sh] no tests ran: the grand total is 0" >&2
  status=1
fi

printf '%-52s total %4s  passed %4s  failed %4s  skipped %4s\n' \
  "GRAND TOTAL" "$gt_total" "$gt_passed" "$gt_failed" "$gt_skipped"

exit "$status"
