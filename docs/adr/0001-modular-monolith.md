# ADR-0001: Modular monolith

- Status: accepted
- Deciders: ErpCore maintainers

## Context and Problem Statement

ErpCore covers many business areas (sales, inventory, ledger, numbering, identity, AI configuration, integrations) that must evolve independently but share transactions, tenancy and one database. It targets small and medium businesses that self-host on a 2 GB RAM VPS with two containers, and a small team maintains it. We need a structure that keeps areas separate without paying for distribution.

## Decision Drivers

- Self-hosting on one small VPS: few containers, low memory.
- Transactional consistency inside a business operation (document plus number plus ledger posting).
- Small team and contributors from outside: boundaries must be explicit and machine-checked, not conventions.
- Possible extraction of a module into a service later.
- Plugins from a separate repository must have a stable surface to build against.

## Considered Options

1. Microservices, one service and database per bounded context.
2. Single project monolith with folders.
3. Modular monolith: one process and one database, modules as separate projects with enforced boundaries.

## Decision Outcome

Chosen option: **3, a modular monolith**.

- One deployable (`ErpCore.Api`) hosts 14 modules. Each module is two projects: an implementation (`ErpCore.Modules.<M>`, all types `internal` except one `<M>Module : IModule` entry point) and a public `ErpCore.Modules.<M>.Contracts` (integration events, query interfaces, DTOs).
- A module may reference only SharedKernel, `ErpCore.Contracts`, Infrastructure and other modules' `.Contracts` projects. It owns one PostgreSQL schema and one DbContext. Modules communicate through integration events (Wolverine) or contract query interfaces.
- The rules are enforced by ArchUnitNET and reflection tests in `tests/ErpCore.ArchitectureTests`, run by `dotnet test` and CI (see [architecture](../architecture.md)).

### Consequences

- Good: one process and one database match the two-container target; a business operation uses one local transaction; refactoring across modules stays cheap; no network failure modes between modules.
- Good: boundaries are checked on every build, so they hold as the team and the agents contributing code change.
- Good: a module with a clean `.Contracts` surface and its own schema can later move into a separate service by replacing in-process event delivery.
- Bad: one deployment unit means one release cadence and one failure domain; a module cannot scale on its own.
- Bad: the `IModule` entry point is a deliberate exception to "implementation types are internal", and the tests allow-list it explicitly.
- Bad: two projects per module and the architecture tests add up-front ceremony and build time.

## Pros and Cons of the Options

### Microservices

- Good: independent scaling and deployment.
- Bad: needs a broker, service discovery, distributed transactions or sagas for document numbering and ledger posting; cannot meet the two-container, 2 GB target.

### Single project with folders

- Good: simplest to start.
- Bad: no enforcement; boundaries erode, and a later split is expensive.

### Modular monolith

- Good and bad: see consequences above.
