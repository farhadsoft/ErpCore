# Agent workflow

How to investigate, change and report in this repository. These rules apply to humans and coding agents alike.

## Before changing code

- **Read the whole flow first.** Every file the change touches, and the callers of every signature you change. A small
  diff in the wrong place is a second bug.
- **Measure before planning.** Do not describe a problem you have not reproduced. Quote the command and its output.
- **Reconcile a pre-written plan with the current code.** A plan may describe an older snapshot. Re-verify that the
  target still exists (`git log --oneline -20`, then the current `file:line`). If a commit already fixed it, report that
  and do not re-implement or revert.
- **Grep every caller** before changing a shared member (`lsp references` where the language server has it). A guard in
  the shared function is the root-cause fix; a guard in one caller is a symptom fix that leaves its siblings broken.
- **Code beats the brief.** When a ticket, issue or plan describes a design that the current code contradicts, the code
  wins; say what you found and why you diverged.
- Scratch files go to `/tmp`, never the repository.

## Evidence

- Quote `file:line` for every claim in a review or investigation. "Consider reviewing X" is not a finding.
- Classify findings: **CONFIRMED** (the line proves it), **PLAUSIBLE** (consistent, not proven), **REFUTED** (the line
  contradicts it).
- Look for evidence that could refute your hypothesis, not only evidence that confirms it.
- Read HTTP response bodies, not just status codes. A 500 with a body that names the failing component is the diagnosis.
- Never assert a live configuration value from the repository. Compose defaults and code defaults are not the running
  value; read it from the process that produced the behavior.

## Reporting state

`compiles ≠ tested ≠ committed ≠ deployed ≠ verified live`. Every arrow is a place work stalls. Report exactly which stage
you reached and do not imply a later one. "Staged, not committed, the user commits" is the normal end state.

## Task and issue text

When writing a task for a simpler model or as a GitHub issue, assume zero session context. Each must contain:

- **Problem** — `file:line` plus the quoted code.
- **Why it matters** — the concrete impact.
- **Proposed fix** — the specific design: which files, which change. One approach, so the executor makes no design
  decisions.
- **Constraints — do not touch** — what must stay, and which areas need human review.
- **Tests** — the exact cases and their expected outcomes.
- **Verification** — the commands below, and what "done" means.

A vague task that fails in simpler hands is the author's failure, not the executor's.

## Verification block

Run from the repository root, in order:

```
dotnet build                                                     # 0 Warning(s), 0 Error(s)
dotnet test                                                      # read the totals back
dotnet test --project tests/ErpCore.ArchitectureTests            # the architecture rules
dotnet test --project tests/ErpCore.ArchitectureTests -c Debug   # rules that inspect Debug results
```

For a narrower change, run the one project that exercises it (`dotnet test --project
tests/Modules/ErpCore.Modules.<M>.Tests`) and say which suites you did not run. Docker must be running for the
integration tests, or `ERPCORE_TEST_PG` must point at a PostgreSQL 17 server.

Web changes: `npm run lint` and `npm run build` in `src/Web/erpcore-web`.

## Git

- Stage explicit paths. Never `git add -A` or `git add .`.
- `git reset --hard`, `git checkout -- .` and `git clean -f` discard uncommitted work: confirm with the user first, never
  run them automatically.
- `Closes #N` only when the change fully resolves the issue; otherwise `Refs #N`.
- When N commits are planned, verify their order with `git log --oneline -N` before reporting.
- Subjects are imperative, lower case, no trailing period, `type(scope): subject`, at most 72 characters.

## Test totals

`scripts/test.sh` prints a `total / passed / failed / skipped` line per project and shard, a `GRAND TOTAL`, and exits non-zero on
any failure. With arguments it runs one unsharded `dotnet test` of exactly what was asked; with none it shards the integration
project as before.

## Tooling pitfalls

- `grep -c` exits 1 when the count is zero, so `set -e` or `&&` treats a legitimate "no matches" as a failure. Use
  `grep -c ... || true`, or test with `grep -q`.
- A test filter that matches nothing exits 0 on the Microsoft Testing Platform; read the test count back (see
  [testing](testing.md)).
