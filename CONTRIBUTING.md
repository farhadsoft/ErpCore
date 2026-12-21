# Contributing to ErpCore

Thanks for your interest. Please read this page before you write code.

## How contributions reach the code

This repository is a read-only mirror of a private repository. Each release is published here as one snapshot commit and a tag.

**For now, contributions are issues only.** We do not accept pull requests with code yet. A pull request opened now is closed with a pointer to this page.

- **Bug reports, ideas and questions:** open an issue. Use the issue forms.
- **Conduct:** see the [code of conduct](CODE_OF_CONDUCT.md).
- **Security problems:** do not open an issue. See [SECURITY.md](SECURITY.md).
- **Code changes, once CLA signing is open:** open an issue first and describe the change. If a maintainer agrees, open a pull request. A pull request is not merged here. A maintainer ports accepted changes into the private repository by hand. They appear in a later snapshot, and the pull request is then closed.

## Contributor License Agreement

Code contributions will need a signed [CLA](CLA.md). Signing is not open yet. The licence of ErpCore is the [AGPLv3](LICENSE) with the [plugin exception](LICENSE-EXCEPTION.md).

## Plugins

A plugin does not need to be contributed here. See the [plugin guide](docs/plugin-guide.md). The contracts are unstable until 1.0 ([ADR-0006](docs/adr/0006-contracts-unstable-until-1-0.md)).

## Development setup

You need:

- .NET SDK 10.0.400 (`global.json`, newer feature bands are accepted)
- Node 22
- Docker, or a local PostgreSQL 17

```sh
docker compose -f deploy/docker-compose.dev.yml up -d      # PostgreSQL on port 5432
dotnet run --project src/Host/ErpCore.Api                  # API on http://localhost:5080
cd src/Web/erpcore-web && npm ci && npm run dev            # web app on http://localhost:5173
```

`dotnet run --project src/Host/ErpCore.AppHost` starts everything through .NET Aspire. This does not work on macOS 12.

## Build and test

```sh
dotnet build                                               # warnings are errors
dotnet test                                                # whole solution
dotnet test --project tests/ErpCore.ArchitectureTests      # architecture rules
dotnet test --project tests/ErpCore.IntegrationTests --filter-class "*Numbering*"
scripts/test.sh                                            # whole suite, integration tests in 4 parallel shards
```

Tests use xUnit v3 on the Microsoft Testing Platform. Filter with `--filter-class` or `--filter-method`, not `--filter`.

Integration tests need PostgreSQL 17. By default they start it in Docker. To use a running server, set `ERPCORE_TEST_PG` to a superuser connection string.

For the web app, run these in `src/Web/erpcore-web`:

```sh
npm run lint
npm run lint:css
npm test
npm run build
```

## Architecture rules

- A module references only SharedKernel, Contracts, Infrastructure and other modules' `.Contracts` projects. Modules talk through integration events or contract query interfaces.
- Each module owns one PostgreSQL schema and one DbContext. No SQL across schemas.
- Implementation types are `internal`. The only public type in a module is its `<Name>Module` class.
- No `double` or `float` in domain code. Money is the `Money` type: a decimal and a currency.
- IDs are strongly typed UUIDv7. Document numbers come only from the Numbering module, inside the document's own transaction.
- Every tenant-owned table has `tenant_id` and a row-level security policy. The application never connects as a superuser or table owner.
- Ledger entries are append-only. Corrections are reversal entries.
- AI proposes metadata changes only, never code, and never applies them.
- No interest: ErpCore never creates, calculates, prints, accrues or posts interest of any kind ([ADR-0007](docs/adr/0007-no-riba.md)).

More in [docs/architecture.md](docs/architecture.md) and [docs/conventions/code.md](docs/conventions/code.md).

## Areas that need the owner's review

A change in one of these areas needs the owner's review, whatever the tests say. Discuss it in an issue before you write it.

- **Ledger:** the append-only journal, balancing and reversal.
- **Identity:** users, roles, OpenIddict and tokens.
- **Row-level security:** the policies (`RlsSql`), `TenantConnectionInterceptor`, role grants and `[TenantGlobal]`.
- **Numbering:** gapless series and their transaction handling.
- **Contracts:** `src/Kernel/ErpCore.Contracts`, the public, versioned API for plugins.
- **Interest and fees:** anything that adds interest, a late-payment charge, an early-payment discount or a fixed fee. The owner decides ([ADR-0007](docs/adr/0007-no-riba.md)).

The owner also reviews money and VAT, idempotency, every database migration, workflows, and the license and contribution files (`LICENSE`, `LICENSE-EXCEPTION.md`, `CLA.md`, `CONTRIBUTING.md`).

## Signing the CLA

There is no CLA bot or signing workflow yet, and no pull request is accepted yet. Signing opens later, and the maintainers announce how in this file and in the repository's issues.

1. Today, open an issue and get a maintainer to agree to the change.
2. Read [CLA.md](CLA.md). It names Farhad Mammadov as the Project Owner.
3. When signing opens, a change is accepted only after you have signed. Until then, a maintainer ports an accepted change by hand and credits you.
4. If you contribute for an employer, make sure you are allowed to sign, or ask about a corporate agreement.

You keep the copyright in your work.

## Pull requests

- One logical change per pull request. Branch from `main`.
- The build has no warnings and all tests pass.
- Behavior changes come with tests and updated documentation.
- Do not commit secrets, `.env` files, or anything under `data/` or `plugins/`.

## Commit messages

`type(scope): subject`. Imperative, lower case, no final period, at most 72 characters. Types: `feat`, `fix`, `refactor`, `test`, `docs`, `build`, `ci`, `chore`. Example: `feat(ledger): reject entries with mixed currencies`.

## Security

Do not open a public issue for a vulnerability. See [SECURITY.md](SECURITY.md).
