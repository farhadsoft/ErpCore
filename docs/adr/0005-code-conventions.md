# ADR-0005: Code conventions

- Status: accepted
- Deciders: ErpCore maintainers

## Context and Problem Statement

ErpCore needs written engineering rules: clean-code standards, verification discipline, migration and RLS safety, git etiquette and agent workflow. Without a written standard, the same classes of mistake (an untested regression, a stale plan executed against changed code, a commit that stages unrelated work) are reintroduced by humans and agents alike.

## Decision Drivers

- A contributor or agent must find the rule relevant to the change without reading a product-specific document.
- Every rule that can be enforced mechanically is enforced by a test, an analyzer or a hook, not by memory.
- ErpCore's existing architecture rules and tenancy model stay authoritative.
- The choices must be reviewable: one ADR that lists what was adopted and what was not.

## Decision Outcome

Chosen option: **write the rules down one by one, shaped to ErpCore's architecture, and enforce what can be enforced.**

The rules live in [docs/conventions/code.md](../conventions/code.md), [docs/conventions/testing.md](../conventions/testing.md) and [docs/conventions/agent-workflow.md](../conventions/agent-workflow.md); the maintainers' agent instructions, which are not part of the public tree, carry a one-screen summary that points to them.

### General rules

- Clean code: simplest that works, no dead code, no commented-out blocks, no empty `catch {}`, no duplicated helper, no silently shipped `TODO`.
- Ground framework and library usage in official documentation, never memory.
- After encapsulating a setter or introducing a state mutation, grep the solution for other assignments before merging.
- Code beats the brief; measure before planning; read response bodies, not just status codes.
- Reconcile a stale plan with the current committed code before executing it.
- Quote `file:line`; classify findings CONFIRMED / PLAUSIBLE / REFUTED.
- Scratch files go to `/tmp`, never the repository.
- `grep -c` exits 1 on zero matches, so it must not be used under `set -e`/`&&` where "no matches" is a pass.
- Non-vacuity: a regression test is seen failing first, the failure is quoted, then it is restored and rerun.
- Tests that mutate process-global state run in a `DisableParallelization` collection.
- Every predicate that blocks an outbound request is tested both ways: the request is blocked *and* nothing was dispatched.
- Stage explicit paths; never `git add -A` or `git add .`; destructive git commands need the user's OK.
- `Closes #N` only when the issue is fully resolved, otherwise `Refs #N`; verify a planned commit sequence with `git log --oneline -N`.
- Migrations are additive and safe; background cleanup batches are capped and ordered oldest-first; regression tests for unchanged behavior are preserved.
- Cap untrusted input; escape `LIKE` metacharacters; per-source `try`/`catch` rethrows `OperationCanceledException`.
- Self-contained task/issue text: problem with `file:line`, why it matters, the concrete fix, what not to touch, tests, verification.
- Deduplication rules: delete zero-caller shims, repoint tests at the new implementation, bind every site to a shared constant, update prose that names a deleted helper.
- The code-quality procedure: read the surrounding idiom first, match it, justify every line, write it as if it had always been in the repo.
- Errors as RFC 7807 Problem Details.
- No secrets, tokens or PII in logs or third-party prompts.
- No request against a production system without an explicit OK.
- `.editorconfig` pattern-matching preferences at `warning`; expression-bodied accessors, no expression-bodied constructors, throw expressions, conditional delegate invocation at `suggestion`.
- Commit subjects stay imperative and at most 72 characters.
- The `dotnet-hybrid-cache` skill.
- The destructive-git hook (`reset --hard`, `checkout -- .`, `clean -f`).

### ErpCore-specific rules

- The layers are folders inside a module (`Domain/Application/Infrastructure/Endpoints`) and the direction is enforced by the ArchUnitNET test `ModuleLayeringTests`.
- `Domain` may use `ErpCore.SharedKernel` and kernel abstractions (`ITenantOwned`); it may not use the module's `Application`, `Infrastructure` or `Endpoints`.
- Expected failures use `ErpCore.SharedKernel.Result`/`Result<T>` with `Error(Code, Message)`; exceptions are only for bugs and infrastructure faults. There is no second result type.
- Endpoints stay in the module's `Endpoints/` folder, mapped from `<M>Module.MapEndpoints`; routes are `/api/<module>`. No `/v1` prefix: an API-wide versioning decision is out of scope.
- No auth-claim literals: use `OpenIddictConstants.Claims.*` and `OpenIddictConstants.Permissions.*`, as recorded in the Identity module's agent instructions.
- A test of an external producer's payload feeds a real captured payload, never one serialised with the subject's own options.
- User input never reaches a regex directly: `Regex.Escape` for user input, `[GeneratedRegex]` for fixed patterns.
- Never assert a live configuration value from the repository: a compose default or code default is not the running value.
- ErpCore runs the Microsoft Testing Platform: filter with `--filter-class` / `--filter-method` and read back the reported test count, because a filter matching nothing still exits 0.
- Tests use xUnit `Assert`; never Moq, and no assertion or substitution library is added.
- Every new tenant-owned table has tenant isolation tests in `tests/ErpCore.IntegrationTests/Rls` (A cannot read B; `WITH CHECK` blocks cross-tenant writes), beside the grant checks.
- Tier 1 (tests required in the same change) is the human-review list: Ledger, Numbering, RLS, Identity, Contracts. No coverage percentage: there is no coverage tooling and adding it needs approval.
- A style rule set to `warning` fails the build because ErpCore sets `EnforceCodeStyleInBuild`; a `suggestion` does not.
- The verification commands are `dotnet build`, `dotnet test` and `dotnet test --project tests/ErpCore.ArchitectureTests`, with `-c Debug` for the rules that inspect Debug results.
- A reminder hook matches `Migrations/`, `Rls`, `RlsSql` and `TenantConnectionInterceptor`; its message cites rule 9, the RLS tests and the human-review requirement.
- The issue-resolution loop (`/resolve-issues`) runs `dotnet build` and `dotnet test`, flags the human-review areas and keeps "stage only; the user commits".
- Lessons go to the `docs/conventions/` file they belong to, or to the root or module agent instructions; guardrail edits are proposed, not applied silently.
- The state chain is `compiles ≠ tested ≠ committed ≠ deployed ≠ verified live`.
- A new environment key needs its compose mapping and its `.env.example` entry in the same change.

### Not adopted

| Rule | Reason |
|---|---|
| External code-review and architecture plugin skills | Not available in this repository. |
| FluentValidation, one validator per request DTO | Not a dependency; adding one needs approval. |
| An interface never shares a folder with its implementation | Conflicts with the existing layout (`Persistence/IModuleMigrator.cs` beside `ModuleMigrator.cs`). |
| Direct SQL must also filter `tenant_id` in `WHERE` | ErpCore isolates through RLS; a second mechanism needs an ADR and human review (recorded in backlog). |
| Serilog with tenant enrichment | ErpCore uses OpenTelemetry and `ILogger`. |
| `MSBuildWarningsAsMessages` | Would lower ErpCore's warning standard. |
| A hook that blocks `git commit` and `git push` | It would block commits the user authorises. |

### Enforcement

- **Analyzers:** `EnforceCodeStyleInBuild` is on, so `.editorconfig` severities are build errors when set to `warning`. EF migrations are `generated_code` and the Wolverine `Internal/Generated` output is excluded by a `.editorconfig` section.
- **Architecture tests:** `ModuleLayeringTests` pins the intra-module dependency direction; the existing rules 1–10 are unchanged.
- **Hooks:** `.claude/settings.json` blocks destructive git commands and reminds on migration/RLS edits. The hooks need `jq`; without it they do nothing.

## Consequences

- Good: the standards are written once, in ErpCore's own terms, and are enforceable by tests and analyzers rather than memory.
- Good: an agent session or a new contributor finds a two-screen summary in the agent instructions and the detail in `docs/conventions/`.
- Good: the git and verification rules are the ones that prevent lost work and false green builds.
- Bad: `EnforceCodeStyleInBuild` makes style drift a build failure, so an editor that does not read `.editorconfig` produces surprises.
- Bad: the `.claude` hooks silently do nothing without `jq`, which is a machine-level prerequisite not captured by the build.

## Pros and Cons of the Options

### Copy an existing set of agent files wholesale

- Good: no curation effort.
- Bad: imports rules that are wrong or meaningless here, and can contradict ErpCore's architecture.

### Write the conventions with no prior source

- Good: exactly fits the repository.
- Bad: re-derives rules that already exist and discards the evidence behind them.

### Decide rule by rule in an ADR (chosen)

- Good: every rule has a stated verdict, and the rejections are as reviewable as the adoptions.
- Bad: one more document to keep current.
