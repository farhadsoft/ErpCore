# Code conventions

Rules that are not enforced by the architecture tests live here. The architecture rules in
[architecture.md](../architecture.md#where-the-10-rules-are-enforced) win over anything on this page.

## Clean code

- Simplest that works. If a comment has to explain *what* the code does, rename things or rewrite it; comments explain
  *why*.
- No dead code, no commented-out blocks, no empty `catch {}`, no duplicated helper, no silently shipped `TODO`.
- Before writing, read the surrounding code and match its idiom (LINQ style, result convention, DI pattern, test style).
- A line you cannot justify does not ship. Understand it and rewrite it in this codebase's terms, or leave it out.
- When the bar and the deadline conflict, say so in the report. A stated shortcut is acceptable; a hidden hack is not.

## Naming

- Interfaces start with `I`, everything else PascalCase, private fields `_camelCase` (warnings in `.editorconfig`).
- Test methods read as sentences: `Method_does_something_when_condition`.
- One file, one top-level type, file named after the type.

## Error handling

- `ErpCore.SharedKernel.Result` / `Result<T>` with `Error(Code, Message)` for *expected* failures. Do not add a second
  result type, a `LastError` property or a nullable-return-plus-log convention.
- `Code` is machine-readable and stable (`ledger.unbalanced`); `Message` is for humans.
- Exceptions are for bugs and infrastructure faults: a broken invariant, a missing connection string, a cancelled
  operation. Do not use them as control flow for business failures.
- Never swallow an exception to render an empty state. Catch the specific type and route it to its own branch.

## Layering inside a module

A module is a folder layout, not five projects:

```
src/Modules/<M>/ErpCore.Modules.<M>/
  Domain/          entities, value objects, invariants
  Application/     use cases, ports (interfaces the module needs)
  Infrastructure/  DbContext, EF configuration, adapters implementing Application ports
  Endpoints/       Minimal API endpoint classes
  <M>Module.cs     the only public type: IModule
```

Dependencies point one way: `Endpoints -> Application -> Domain`, and `Infrastructure` implements interfaces declared in
`Application` or `Domain`. `Domain` may use `ErpCore.SharedKernel` and kernel abstractions such as
`ErpCore.Infrastructure.Persistence.ITenantOwned`; it must not use the module's `Application`, `Infrastructure` or
`Endpoints`. The `ModuleLayeringTests` architecture test enforces this.

Module registration stays in `<M>Module.Register`; a port declared in `Application` is bound there to its
`Infrastructure` implementation.

## API design

- Endpoints live in the module's `Endpoints/` folder as static classes with a `MapXxxEndpoints` extension, mapped from
  `<M>Module.MapEndpoints` under `app.MapGroup("/api/<module>")`.
- Errors are RFC 7807 Problem Details. Do not invent a second error envelope.
- Request and response types are `internal` records next to the endpoint. Only `.Contracts` types are public.
- `.Contracts` is versioned (`ErpCore.Contracts.V1`); from 1.0 on a breaking change needs a new `V<n>` namespace, before 1.0 it
  changes in place ([ADR-0006](../adr/0006-contracts-unstable-until-1-0.md)). Either way it needs human review.

## Security

- Cap untrusted input at the point it enters (length, depth, list size). An uncapped recursive parser or unbounded body is
  a crash-loop denial of service.
- Escape `%`, `_` and `\` in any `LIKE`/`ILIKE` pattern built from user input. Parameterisation stops SQL injection, not
  pattern injection.
- Escape user input with `Regex.Escape`; fixed patterns use `[GeneratedRegex]`. Never build a regex from a raw request
  value.
- Rethrow `OperationCanceledException` from per-item `try`/`catch` in loops; one failing item must not cancel the batch or
  mask cancellation.
- Never log credentials, tokens, password hashes, or tenant business data. Skill and entity names are fine; rows are not.
- Never send a request to a production system without an explicit OK from the user in that turn.
- Every predicate that blocks an outbound request needs a test that asserts both the block *and* that nothing was sent.
- Get the current shape of a framework or library API from its official documentation, not from memory.

## Deduplication and deletion

- Delete a helper that becomes a zero-caller delegating wrapper after an extraction. Keep it only if it is a live seam,
  and say so.
- Repoint unit tests at the new implementation, not at a one-line delegate.
- When a value becomes a shared constant, bind every consuming site to it and delete the literal. A constant named in a
  comment is not a single source of truth.
- After deleting a helper, grep for its name in prose and comments; stale documentation is not caught by the compiler.
- When a setter is encapsulated or a new state mutation is introduced, grep the whole solution for other assignments to
  that member before calling it done.

## Configuration

- A new environment key is one change: the code default, the `${VAR}` mapping in `deploy/docker-compose.yml`, and the
  entry in `.env.example`. Reaching the container requires all three.
- Never assert that a configuration value is live from the repository. The compose file and the code default are not the
  running value; read it from the running process or the settings it actually loaded.

## Database changes

- Migrations are additive and safe: nullable columns, no default that rewrites existing rows, no destructive rename.
- Every tenant-owned table gets `tenant_id`, `RlsSql.EnableFor(schema, table)` and `RlsSql.GrantApp(schema, table,
  privileges)` in the same migration. The privilege set is explicit (`TablePrivileges.ReadWrite`, `NoDelete` or
  `AppendOnly`); a journal table is `AppendOnly` and also gets `RlsSql.PreventMutation(schema, table)`.
- Background cleanup that loads rows before deleting caps its per-tick batch and orders oldest-first.
- A module context saves in a transaction it opens itself when the caller has none (`ModuleDbContext.SaveChanges[Async]`), and the
  kernel's audit interceptor joins that transaction: a change and its audit entry commit or roll back together. Do not commit inside a
  save, and do not write a business row outside `SaveChanges`.
- Never bypass the change tracker in an audited context: `ExecuteUpdate`, `ExecuteDelete`, `ExecuteSql*` and `FromSql` write rows the
  audit interceptor never sees. `AuditedWriteTests` pins the allow-list, and the only acceptable entry is a lock or a read
  (Numbering's `SELECT … FOR UPDATE`, for example).
