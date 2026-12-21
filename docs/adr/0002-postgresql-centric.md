# ADR-0002: PostgreSQL-centric infrastructure

- Status: accepted
- Deciders: ErpCore maintainers

## Context and Problem Statement

ErpCore needs a transactional database, tenant isolation, reliable messaging between modules, caching, and authentication. The self-host target is exactly two containers (`erpcore-app`, `postgres`) on a 2 GB RAM VPS, run by people who are not infrastructure specialists. Every additional service (broker, cache server, identity server) costs memory, configuration and operational risk.

## Decision Drivers

- Two containers, 2 GB RAM total (the compose file caps the app at 768 MB and PostgreSQL at 512 MB).
- Messages and business data must commit atomically (no lost or duplicated events).
- Tenant isolation must hold even if application code forgets a filter.
- Minimal moving parts to install, back up and secure.
- Open-source dependencies without a licence that conflicts with AGPLv3 distribution.

## Considered Options

1. Conventional stack: PostgreSQL + RabbitMQ + Redis + Keycloak.
2. PostgreSQL for everything it can do well, plus in-process components: Wolverine with its PostgreSQL outbox, HybridCache with optional Redis, OpenIddict with ASP.NET Core Identity, row-level security for tenancy.
3. A different database (for example SQL Server).

## Decision Outcome

Chosen option: **2, PostgreSQL 17 as the single stateful dependency.**

- **Messaging:** Wolverine with a transactional outbox in PostgreSQL schema `wolverine`. A business change and its integration event commit in one transaction; no RabbitMQ.
- **Caching:** HybridCache with in-memory L1 by default. Redis is optional: when `ConnectionStrings:redis` is set it becomes the distributed L2 (`AddStackExchangeRedisCache`). Redis is never required.
- **Identity:** OpenIddict (token endpoint) plus ASP.NET Core Identity (users), both on EF Core in schema `identity`, in-process. No Keycloak.
- **Tenancy:** PostgreSQL row-level security. Every tenant-owned table has `tenant_id` and a `tenant_isolation` policy using the session setting `app.tenant_id`, which `TenantConnectionInterceptor` sets on connection open and clears on close.
- **Roles:** superusers and roles with `BYPASSRLS` skip RLS, and the table owner skips it unless forced. The app therefore never connects as either. `ConnectionStrings:erpcore` uses `erpcore_app` (LOGIN, NOSUPERUSER, NOBYPASSRLS, not the owner); `ConnectionStrings:erpcore_migrations` uses the owner and only runs migrations. `deploy/postgres/init/01-roles.sql` creates the role on an empty volume. Integration tests assert `rolsuper=false` and `rolbypassrls=false` for the runtime role.
- **Semi-structured data:** JSONB for metadata definitions.
- **Files:** `IFileStorage` on the local filesystem (`Storage:Path`, volume `./data/files`).

### Consequences

- Good: two containers; one backup target; atomic outbox; isolation enforced by the database.
- Good: Redis can be added for multi-instance deployments without code changes.
- Bad: PostgreSQL is a single point of failure and the throughput ceiling of the queue; very high message volume would need a broker later. Wolverine allows other transports, so this is reversible.
- Bad: RLS requires two roles and two connection strings, plus grants in every migration (`RlsSql.GrantApp`). A misconfigured deployment that runs the app as a superuser silently disables isolation; documented in [self-hosting](../self-hosting.md); the integration tests assert the runtime role flags.
- Bad: OpenIddict gives tokens but no administration UI; user management UI has to be built.
- Bad: the init script runs only on an empty data volume; an existing database needs the role created by hand.

## Pros and Cons of the Options

### Conventional stack (RabbitMQ, Redis, Keycloak)

- Good: mature, each tool is strong in its domain.
- Bad: five or more containers; Keycloak alone needs most of a 2 GB budget; dual writes between database and broker need an outbox anyway.

### PostgreSQL-centric

- Good and bad: see consequences above.

### Other database

- Good: familiar to some operators.
- Bad: not licensed or sized for the self-host target, and changes the RLS and JSONB approach.
