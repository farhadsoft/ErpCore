# Testing conventions

## Prove the test can fail

A test that was never seen failing proves nothing. For every regression test and every architecture rule:

1. Write the test.
2. Make the change that should break it (or revert the fix), run the narrowest filter, and quote the failure.
3. Restore, rerun, and confirm green.

Leave no mutation behind: a source grep for the temporary probe must return nothing.

A test that passes both before and after the fix is not a regression test; replace it or delete it.

## Reading the result back

Tests run on the Microsoft Testing Platform (xUnit v3). Filters use the xUnit options, not the VSTest ones:

```
dotnet test --project tests/ErpCore.ArchitectureTests --filter-class "*ModuleLayeringTests"
dotnet test --project tests/ErpCore.IntegrationTests --filter-method "*Startup_fails_outside_Development*"
```

The xUnit options are `--filter-class`, `--filter-method`, `--filter-namespace`, `--filter-trait`. There is no
`--filter`.

A filter that matches nothing still exits 0. Read the reported pass count back and confirm it equals the number of tests
you expect. A green run that executed three tests out of a dozen is not a green run.

Integration tests need PostgreSQL 17: Testcontainers by default, or `ERPCORE_TEST_PG` (a superuser connection string) when
Docker is unavailable. A `RequiresDatabase`-style skip is not a pass; say which tests did not run.

`ERPCORE_TEST_TIMEOUT_SCALE` multiplies every wait bound in the integration tests: default `1.0`, and a value that is not a
positive number fails the run instead of being ignored. A slow host takes `ERPCORE_TEST_TIMEOUT_SCALE=3` rather than a code
edit; it only stretches the upper bound, so a wait that finishes early is never delayed.

## Where tests are mandatory in the same change

The areas that require human review are also the areas where an untested change is unacceptable:

- `Ledger` (append-only journal, balancing, reversal)
- `Numbering` (gapless series, transaction handling)
- RLS policies (`RlsSql`, `TenantConnectionInterceptor`, role grants, `[TenantGlobal]`)
- `Identity` (users, roles, OpenIddict, tokens)
- `ErpCore.Contracts` (public versioned API)

No coverage percentage is tracked; the requirement is a test for the behavior you changed, in the same commit.

## Row-level security

Every tenant-owned table needs tests in `tests/ErpCore.IntegrationTests/Rls` that prove:

1. Tenant A cannot read tenant B's rows.
2. Tenant A cannot write a row for tenant B (`WITH CHECK`).
3. The runtime role has exactly the grants the table needs (`TablePrivileges.ReadWrite`: `SELECT, INSERT, UPDATE, DELETE`;
   `NoDelete`: `SELECT, INSERT, UPDATE`; journals `AppendOnly`: `SELECT, INSERT` only, and the table owner hits the `PreventMutation` trigger).

Points 1 and 2 are automatic. `TenantTablesTests` finds every table with a `tenant_id` column in the database the fixture
migrated (the migrations of every module) and proves both. It generates a row per table, so a column type it cannot fill, or a
`CHECK` constraint its values violate, makes it fail until `TenantTablesTests.ValueFor` is taught about it; do not exclude the
table. Point 3 stays a test of its own, because only the table's author knows the intended set (`AppendOnlyTableTests` shows
the pattern).

`TenantMigrationTests` (architecture) is the static half: a migration that creates the table of an `ITenantOwned` entity must
also call `RlsSql.EnableFor` and `RlsSql.GrantApp` for it.

"Looks like the other tables" is not a test. A wrong `OR` in a policy exposes every tenant.

## External payloads

A DTO produced by an external service keeps its explicit `[JsonPropertyName]` attributes, and its test feeds the real
captured wire payload. Never build the fixture by serialising the same type with the subject's own serializer options: that
test proves the serializer round-trips itself, not that the contract matches the producer.

## Process-global state

Tests that mutate process-global state (environment variables, static caches, culture) stay in one collection: one test
process runs its classes one at a time, and that is deliberate. `ApiFactory` sets environment variables because the host
reads them while it is built; a second host started in the same process clears the variables the first one was built
from, so in-process collection parallelism is not available to the integration suite. Parallelism lives one level up.

## Integration suite: shard the processes

`dotnet test` on `tests/ErpCore.IntegrationTests` takes about 25 minutes because every test class starts a full host. The
same suite runs in about 7 minutes as `scripts/test.sh`, which asks the assembly for its test classes, splits them by
their test counts into `SHARDS` balanced shards (4 by default), and runs one `dotnet test` process per shard. Each
process starts its own PostgreSQL container (or uses `ERPCORE_TEST_PG`) and its own database, so shards share nothing and
a test keeps exactly the isolation it has in a single-process run. Inside a process classes still run one at a time.
`SHARDS=6 scripts/test.sh` is usually a little faster; the cost is one container per shard.

Windows runs the script from Git Bash or WSL. The non-integration projects run one after another first (about a minute),
then the shards; any failing shard fails the script and prints its `failed` lines.

## Doubles

Use xUnit assertions and real objects; do not add Moq. A mock library would let a test assert the shape of a call instead
of the behavior; a fake or a real instance is preferred. NSubstitute is not a dependency.

## Preserve regression tests

Do not rewrite a test suite wholesale. Diff the file against `HEAD` and justify every removed test in the report. A removed
boundary or edge-case test is a silent hole: the old behavior may still be live but is no longer pinned.

When behavior is added, existing tests for unchanged behavior stay as they are, except where the contract genuinely
changed; then update the contract test and say so.

## Architecture tests

`tests/ErpCore.ArchitectureTests` encodes the rules listed in [architecture.md](../architecture.md#where-the-10-rules-are-enforced). They run on every build. A new rule
ships with its test; an exemption (`[TenantGlobal]`) ships with an edit to the test that enumerates exemptions, so it is
visible in review.
