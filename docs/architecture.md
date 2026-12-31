# Architecture

ErpCore is a modular monolith: one deployable process (`ErpCore.Api`), one PostgreSQL database, many modules with hard boundaries. The boundaries are enforced by tests, not by convention. Rationale: [ADR-0001](adr/0001-modular-monolith.md), [ADR-0002](adr/0002-postgresql-centric.md).

```mermaid
flowchart TB
    subgraph Host
        Api[ErpCore.Api<br/>composition root, plugin loader, serves SPA]
        AppHost[ErpCore.AppHost<br/>Aspire]
        SD[ErpCore.ServiceDefaults<br/>OpenTelemetry, health]
    end
    subgraph Modules
        Sales[Sales]
        Ledger[Ledger]
        Numbering[Numbering]
        Metadata[Metadata]
        Ai[Ai]
        Other[Studio, Rules, Identity, Parties, Catalog,<br/>Inventory, Payments, Reporting, Integration, Importing, Audit]
    end
    subgraph Kernel
        Infra[ErpCore.Infrastructure<br/>DbContext base, RLS, outbox, storage, caching, IModule]
        Contracts[ErpCore.Contracts<br/>public, versioned: V1]
        SK[ErpCore.SharedKernel<br/>Money, Result, IDs, Clock, TenantId]
    end
    PG[(PostgreSQL 17<br/>schema per module + wolverine)]
    Plugins[/plugins/name/name.dll<br/>private repo or third party/]

    Api --> Modules
    Api --> Infra
    Modules --> Infra
    Modules --> Contracts
    Modules --> SK
    Infra --> SK
    Contracts --> SK
    Ledger -. "Sales.Contracts" .-> Sales
    Sales -. "Numbering.Contracts" .-> Numbering
    Ai -. "Metadata.Contracts" .-> Metadata
    Modules --> PG
    Plugins -- "implements ErpCore.Contracts.V1" --> Contracts
    Api -- "AssemblyLoadContext" --> Plugins
```

Dotted edges are the cross-module dependencies the scaffold exercises. They point at the other module's `.Contracts` project, never at its implementation.

## Layout

```
src/Kernel/ErpCore.SharedKernel      Money (decimal + Currency), Result, strongly typed IDs (UUIDv7), IClock, TenantId
src/Kernel/ErpCore.Contracts/V1      plugin contracts: IErpPlugin, ICountryCompliancePack, IAccountingExtension,
                                     IMigrationProvider, IAiModelProvider, IIndustryTemplateProvider, ILicenseValidator
src/Kernel/ErpCore.Infrastructure    ModuleDbContext, TenantConnectionInterceptor, RlsSql, migrator, caching, storage, Wolverine setup, IModule
src/Modules/<M>/ErpCore.Modules.<M>            internal implementation: Domain/ Application/ Infrastructure/ Endpoints/ + <M>Module.cs
src/Modules/<M>/ErpCore.Modules.<M>.Contracts  public: integration events, query interfaces, DTOs
src/Host/ErpCore.Api                 Program.cs, plugin loader, community license validator, SPA hosting
```

Allowed dependency directions:

- A module implementation references SharedKernel, Contracts, Infrastructure, its own `.Contracts`, and other modules' `.Contracts`.
- A `.Contracts` project references SharedKernel only.
- Kernel projects never reference modules. `ErpCore.Contracts` references only SharedKernel and Microsoft abstractions packages (DI, configuration, AI).
- Only the host references module implementations, and only to instantiate each `<M>Module`. The module list in `Program.cs` is explicit, with no reflection.

Each module exposes one public type, `<M>Module : IModule` (`Name`, `Register(IServiceCollection, IConfiguration)`, `MapEndpoints(IEndpointRouteBuilder)`). Everything else is `internal`; test assemblies see internals via `InternalsVisibleTo`. The one exception is message handlers: Wolverine discovers public handler types only, so a module's handlers are `public static` classes in `ErpCore.Modules.<M>.Handlers`, and the one port each takes is a `public interface` in that namespace, implemented by an internal service. `VisibilityTests` allow-lists that namespace for static classes and interfaces only.

## Tenancy

Every tenant-owned table has a `tenant_id` column and a row-level security policy.

- `RlsSql.EnableFor(schema, table)` runs `ENABLE` and `FORCE ROW LEVEL SECURITY` and creates the policy `tenant_isolation`: `USING` and `WITH CHECK` compare `tenant_id` with `NULLIF(current_setting('app.tenant_id', true), '')::uuid`.
- `TenantConnectionInterceptor` runs `set_config('app.tenant_id', <tenant>, false)` and `set_config('app.user_id', <user>, false)` when a connection opens and resets both to `''` before the connection returns to the pool. The settings are session-level so that non-transactional EF reads see them, and the reset means a pooled connection reused without a tenant or user sees zero rows. With no tenant, the `tenant_isolation` policy matches nothing.
- The tenant and the user come from `ITenantContext` (scoped: `Current` and `UserId`). HTTP middleware fills them from the `tenant_id` and `sub` claims.
- RLS does not apply to superusers, to roles with `BYPASSRLS`, or (without `FORCE`) to table owners. Therefore the runtime connection (`ConnectionStrings:erpcore`) uses role `erpcore_app`: LOGIN, NOSUPERUSER, NOBYPASSRLS, not the table owner. Migrations use `ConnectionStrings:erpcore_migrations` (owner or superuser) and call `RlsSql.GrantApp(schema, table, privileges)` to grant `erpcore_app` an explicit set: `TablePrivileges.ReadWrite` (`SELECT, INSERT, UPDATE, DELETE`), `TablePrivileges.NoDelete` (`SELECT, INSERT, UPDATE`) or `TablePrivileges.AppendOnly` (`SELECT, INSERT`). There is no default set. Journal tables use `AppendOnly` and also `RlsSql.PreventMutation(schema, table)`, a trigger that refuses `UPDATE`, `DELETE` and `TRUNCATE` for every role, the owner included: a grant cannot bind the owner. Migrations never create the role: `deploy/postgres/init/01-roles.sql` (compose) or the test fixture does. See [self-hosting](self-hosting.md).
- Two modules are exempt (`[TenantGlobal]`), Identity and Audit. Identity: `IdentityDbContext` (schema `identity`) is marked `[TenantGlobal]` and is exempt from rules 6 and 9. It holds the Identity and OpenIddict tables, which are framework-defined, and `tenants` (`Tenant`, also `[TenantGlobal]`), a global table read by id once a membership check passed. Its tenant-owned tables (`tenant_memberships`, `tenant_roles`, `tenant_role_permissions`, `membership_roles`) still carry `tenant_id` and a policy. `tenant_memberships` uses `RlsSql.EnableForUserOrTenant`: one policy per command (`membership_select` and `membership_update` admit a row whose `user_id` equals `app.user_id` or whose `tenant_id` equals `app.tenant_id`, so a user can list their own companies before choosing one; `membership_insert` admits only the current company), no `DELETE` policy and the `TablePrivileges.NoDelete` grant, and the `guard_memberships` trigger: `user_id` and `tenant_id` never change, and a user acting on their own row, outside the row's company, can only accept an invitation (`Invited` to `Active`). Code that reads it still filters by the user or the tenant it means. Audit: `GlobalAuditEntry` (`audit.global_entries`) records changes to rows that belong to no company (a user, an OpenIddict client), so it has no tenant to filter on; it is append-only like `audit.entries`. `TenantOwnershipTests` pins the exempt set to exactly `IdentityDbContext`, `Tenant` and `GlobalAuditEntry`.
- Verified by integration tests on real PostgreSQL: the runtime role has `rolsuper=false` and `rolbypassrls=false`; tenant A cannot read or insert tenant B rows; a pooled connection reused without a tenant sees zero rows.

## Authentication and sessions

The Identity module *is* the OpenID Connect provider, and the host is its only client:

- **Token server (Identity module).** OpenIddict issues authorization codes with PKCE and refresh tokens; the password flow is off. `sub` and `tenant_id` go into both the access token and the identity token; no permission claim is stored, because permissions are read from the database. The access token lives 15 minutes, and a reused refresh token is refused at once (`SetRefreshTokenReuseLeeway(TimeSpan.Zero)`). Codes and refresh tokens also carry the user's security stamp (no destination, so it never reaches the client); the exchange refuses one whose stamp is no longer current, and the login cookie is checked against the stamp on every request (`SecurityStampValidatorOptions.ValidationInterval = 0`). A password reset changes the stamp and revokes the user's authorizations and tokens, so it ends every other session; access tokens already issued run out within 15 minutes.
- **Account pages (host, Razor Pages).** `/Account/{Login,SignUp,ConfirmEmail,ForgotPassword,ResetPassword,ResendConfirmation}` sign the user in to the token server's own cookie (`__Host-erpcore-identity`) and send them back to `/connect/authorize`. **They never reveal whether an address has an account**: sign-up answers a taken address exactly like a new one and emails the owner instead, login says "confirm your email" only once the password matched, and the reset and resend pages answer the same for unknown, confirmed and unconfirmed addresses. **A confirmation link alone confirms nothing** (GH #1719): the address is confirmed by the password chosen at sign-up posted with the link, or by a password reset, so a sign-up made with somebody else's address never becomes theirs to use. The mail of the anonymous pages is sent behind the answer (`IAccountMail`), so its time and its failures tell nothing about an address. Signing in to the token server as another account ends the app session the browser held.
- **Backend for frontend (host).** The host is a confidential client (`erpcore-bff`) of that server: `/bff/login` starts the flow, `/signin-oidc` stores the tokens in the `__Host-erpcore` cookie (HttpOnly, Secure, SameSite=Strict), and `/bff/user` answers `{ userId, email, tenantId, permissions }` plus an antiforgery token. `permissions` are the member's in the session's company, read as the permission policies read them; the app only uses them to hide controls, and every route still checks its own. When the access token is close to expiring, `BffTokenRefresher` redeems the refresh token on the backchannel and re-issues the cookie; a refused refresh ends the session. **The browser never holds a token.**
- **Company.** `TenantResolutionMiddleware` publishes `sub` and `tenant_id` into `ITenantContext` and refuses a company whose membership is no longer active (403, `tenancy.membership_inactive`); `GET /api/identity/me/tenants` lists the user's companies and `POST /bff/tenant` moves the session to another one through a server-side refresh, so no token reaches the browser.
- **Requests.** The default scheme `erp` picks the OpenIddict validation handler when the request carries `Authorization: Bearer` (machine clients, MCP), the session cookie otherwise. A token is taken from that header only: the `access_token` query parameter and form field are not read. A state-changing request that rides on the cookie must carry `X-XSRF-TOKEN` (`BffAntiforgeryMiddleware`); a bearer request is exempt.
- **Permissions.** Every endpoint requires a permission (`RequirePermission(X.Permissions.Y)`, policy `permission:<permission>`); the permission set is declared per module with `AddPermissions` and an unknown permission fails the first request. The answer comes from the database through `ITenantAccessResolver` (60 s cache), never from a claim, so a role change applies within a minute. `EndpointAuthorizationTests` fails on any endpoint that is neither authorized nor on the explicit open list.
- **Limits.** Per client address on the account pages; the sign-in page, a worker's own-password page and the sign-in callback in a bucket of their own (`RateLimiting:SignIn`, 30 a minute, for a shop behind one address); per client address in a bucket of its own on the confirmation link (`RateLimiting:Confirm`), per account on the account pages, per user on refresh grants (`RateLimiting:*`, docs/self-hosting.md).
- **Keys.** The Data Protection key ring lives in `identity.data_protection_keys` (application name `ErpCore`), each key encrypted with the Data Protection certificate (`DataProtection:Certificate:Path`, required outside Development, GH #7), so sessions and email links survive a restart and every instance shares them; `DataProtection:KeysPath` switches to a folder instead. The browser session itself lives in `identity.bff_sessions`; the cookie only names it. Logging out revokes the session's refresh token at the token server.
- **Proxy trust.** `X-Forwarded-For` and `X-Forwarded-Proto` are believed only from `ForwardedHeaders:KnownProxies`/`KnownNetworks`, plus the loopback the host's own backchannel uses.
- **Referrer-Policy.** Every response the host makes carries `Referrer-Policy: no-referrer`, so the token in an invitation, password-reset or confirmation link never leaves in a `Referer` header. `ReferrerPolicyMiddleware` runs first and sets it when the response starts, so the antiforgery 400, the rate-limit 429 and the exception handler's 500 carry it too.
- **Browser hardening.** `SecurityHeadersMiddleware`, registered right after it and for the same reasons, sets `X-Content-Type-Options: nosniff` and `Content-Security-Policy: frame-ancestors 'none'` on every response. `Strict-Transport-Security: max-age=<SecurityHeaders:Hsts:MaxAgeSeconds>` is added only in Production, while `SecurityHeaders:Hsts:Enabled` is on, when the request is HTTPS as the host trusts it (direct TLS or `X-Forwarded-Proto` from a known proxy) and the host name is not loopback. `app.UseHsts()` is not used: it cannot see a header the exception handler cleared.

## Audit

Who changed what and when, for every module: the kernel's `AuditSaveChangesInterceptor` collects the change tracker's entries, redacts them (a `[Sensitive]` property or a credential name becomes `***`, a personal one `[personal]`) and hands them to the Audit module's `IAuditSink`, which writes `audit.entries` (per company) or `audit.global_entries` (a row with no company, such as a user) **inside the same transaction** as the change. Both tables are append-only: `TablePrivileges.AppendOnly` stops the runtime role and `RlsSql.PreventMutation` stops everyone else. `AuditCaptureTests` pins the redaction order and `AuditAtomicityTests` pins the atomicity.

A migration that changes role permissions runs past the interceptor, so it goes through the Identity module's `PermissionMigrations` helper, which writes the trail in the same statement: one row per company and role changed, with no user and the migration id as the correlation id. SQL typed directly by the database owner or the application role leaves no row; that is accepted.

## Messaging and consistency

Cross-module communication uses integration events (records in a module's `.Contracts`, for example `SalesInvoicePosted`, `JournalEntryPosted`) delivered by Wolverine, or contract query interfaces. Wolverine's transactional outbox lives in PostgreSQL schema `wolverine`, in the same database, so a business change and its outgoing event commit atomically and no broker is needed. EF Core transactions integrate through `UseEntityFrameworkCoreTransactions`, with durable local queues. The `wolverine` schema is owned by `erpcore_app` and holds no tenant data.

## Idempotency (`Idempotency-Key`)

Command routes that create or post something accept an optional `Idempotency-Key` header (at most 200 characters; `400 idempotency.key_invalid` above that): payments, refunds, expenses, money on a customer order and their undos; sales orders, invoices, credit notes and posting; and the stock postings, counts, receipts and opening stock of Inventory (`IdempotencyEndpointExtensions.Idempotent<TView>`; the integration tests' `IdempotentRoutes` names every route, and a test fails when one is missing). Each module maps its own `<module>.idempotency_keys` table (rule 2).

- **Written in the command's transaction.** `IdempotencyRecorder.RecordAsync` adds an `IdempotencyEntry.Answered` row (status code and rendered response body) inside the command's own transaction, so the business rows, outbox messages, audit rows and key row commit or roll back together. A process crash after commit leaves the finished answer in place, never a stuck bodyless row (`IdempotencyRouteTests`).
- **Unique index is the guard; advisory lock is the in-progress signal.** The unique index on `(tenant_id, key, endpoint)` prevents a double execution: if two concurrent requests both see the key free, only one commits, and the loser rolls back and replays the winner (`IdempotencyConstraintTests`). `IdempotencyLock` (`pg_try_advisory_lock(hashtext(@class), hashtext(@resource))`) is a session lock on the same `DbConnection` that only turns an overlapping repeat into an immediate `409 idempotency.in_progress` and drops automatically if the backend dies (`IdempotencyLockReleaseTests`). Because both `app.tenant_id` and the session lock live on the server session, `ModuleDbContextExtensions` refuses `Multiplexing=true` at startup.
- **An answer is its user's.** A key row names the user of the request, and only that user gets it replayed, a remembered refusal included. Another user's repeat of the key, also one that lost the unique index, is a `409 idempotency.key_used`: nothing of the stored answer is sent and the command does not run. A row without a user (written before rows named one) replays as before until it expires. The user is not part of the unique index: one key still runs once per company and route.
- **Replay, refusals, and sweep.** A repeat within 24 hours (`IdempotencyEntry.Lifetime`) replays the stored status and body with `Idempotent-Replay: true`. A `4xx` refusal that left no open transaction or tracked changes is remembered via `RememberAsync`; a `5xx` stores nothing. `IdempotencySweeper` deletes expired rows with `body IS NOT NULL` hourly; legacy rows with `body IS NULL` stay `in_progress` and are never re-executed or deleted.

## Numbering (gapless)

Legal document numbers (`FV/2026/0001`) must not have gaps. `INumberSeriesService.NextAsync(seriesCode, year, DbTransaction, ct)` therefore never opens a transaction of its own:

1. The caller opens a transaction (the one that saves the document) and passes it in.
2. `NextAsync` runs `UPDATE numbering.number_series SET last_value = last_value + 1 WHERE code = @code AND year = @year RETURNING prefix, last_value` on the caller's connection and transaction. RLS limits the row to the current tenant.
3. The row lock is held until the caller commits or rolls back. Concurrent callers queue behind it, so numbers are issued strictly in commit order.
4. If the document save fails, the rollback undoes the increment and the next caller gets the same number.

Numbers are formatted `{prefix}/{year}/{last_value:D4}`. `NextAsync` returns `Result<string>`: a missing series (or one that belongs to another tenant) is the failed result `numbering.series_not_found`, which consumes no number and leaves the caller's transaction usable. Document numbers never derive from IDs (rule 8). Tests: 200 concurrent allocations yield exactly `FV/2026/0001..0200`; a failed save releases its number.

### Catalog codes

`ICodeSeriesService` gives a product or a warehouse a code (`P-00001`, or `P-2026-00001` with a year part) when nobody typed one. No module calls it yet. The format per company and catalog is a row in `numbering.series_formats` (prefix, digits, year part, start number, on or off); without a row the owning module's default applies. The counter is a `number_series` row, in year 0 when the format has no year part.

`AssignAsync` works on the transaction that saves the record, so a failed save releases the number here too. A new counter starts after the highest typed code, and a number whose code was typed is skipped. A wait of more than 5 seconds on another save is `numbering.series_busy`. `PreviewAsync` shows the next code without a lock and reserves nothing.

## Ledger (append-only)

`JournalEntry` and `JournalLine` are immutable after creation. `JournalEntry.Create` returns `Result<JournalEntry>` and rejects entries with fewer than two lines, a line with both debit and credit, mixed currencies, or Σdebit ≠ Σcredit. There are no update, delete, remove or set methods. A correction is a reversal (storno): `Reverse(date)` creates a new entry that swaps debit and credit per line and records `ReversesEntryId`. The application role receives only `SELECT, INSERT` on journal tables (`TablePrivileges.AppendOnly`), and `RlsSql.PreventMutation` makes the table refuse updates, deletes and truncates for every other role as well, so the database refuses them even if code or a later migration tried.

## Inventory (append-only movements, moving average cost)

`inventory.stock_movements` is the journal: the runtime role gets `SELECT, INSERT` (`TablePrivileges.AppendOnly`) and `RlsSql.PreventMutation` refuses `UPDATE`, `DELETE` and `TRUNCATE` for every role, the owner included. A movement carries a signed quantity and a signed total cost (positive into a warehouse, negative out of it) and its unit cost is positive. `inventory.stock_balances` is derived from those rows and rewritten through EF in the same transaction; it is not a second source of truth.

Posting locks every touched balance (`INSERT … ON CONFLICT DO NOTHING`, then `SELECT … FOR UPDATE`) in one fixed order — warehouse, then product — so two postings cannot deadlock and a second issue waits for the first and sees its result. Two concurrent issues of the last unit therefore produce exactly one success and one `inventory.insufficient_stock`, and a balance can never be oversold by a race. `allow_negative_stock` in `inventory.settings` (default false) lets the check pass; a company without a settings row uses the default.

The cost is the moving weighted average, in the company's base currency:

- A receipt adds `round2(quantity × unitCost)` to the total cost and records its unit cost as the last one.
- An issue takes `unit = round4(totalCost / quantity)` (the last unit cost when the balance is empty) and `cost = round2(unit × quantity)`. When the issue empties the balance (`quantity − issued == 0`), `cost` is the whole remaining total cost, so no rounding residue stays behind and an empty balance is exactly zero.
- A transfer is an issue from the source and a receipt into the target at that same total cost.
- A count adjustment is a receipt at the current average (`+`) or an issue (`−`), one movement per non-zero difference, with the expected quantity read from the locked balance.
- When negative stock is allowed, an issue below zero is costed at the last unit cost, so the average is approximate until the stock is replenished.

Rounding is `Math.Round(…, n, MidpointRounding.AwayFromZero)`: four decimals for a unit cost, two for a total. The rule lives in `Inventory/Domain/StockCosting.cs`; `StockCostingTests` proves with FsCheck that the balance total is the sum of its movement costs and is zero whenever the quantity is. A posting with the same `sourceKey` twice answers `inventory.already_posted`; the partial unique index `(tenant_id, source_key, line_no, warehouse_id)` is what makes that safe under a race. `IStockService` never begins, commits or rolls back a caller's transaction: it joins the transaction on a context of its own, moved onto the connection that transaction belongs to (a connection that already carries the company) and dropped with the posting. The whole posting runs under a savepoint in that transaction, so a posting that fails in any way (a refusal, which is returned, or a fault such as a lock timeout, which is rethrown) rolls back to the savepoint and leaves the transaction usable, the caller's earlier work intact and no placeholder balance row behind. With none it owns one and publishes one `StockMoved` per movement through the Wolverine outbox in the same transaction, so a failed posting publishes nothing.

Over HTTP every inventory quantity and cost, in a request and in a response, is a decimal string, never a JSON number (`Inventory/Endpoints/InventoryWire.cs`); the in-process contracts keep `decimal`. One codec serves every module (`SharedKernel/DecimalText.cs`): `DecimalText.TryParse` is the parser — the payment amount included (#104) — `DecimalText.Amount` writes a **money amount at 2 dp** (`"0.00"`, never `"0"` or `"0.0"`, and it throws rather than round a value that carries more precision), and `DecimalText.Format` keeps a unit price, unit cost, quantity or rate at its own scale.

## Metadata and AI

Entities, fields and forms are JSON definitions (`schemas/entity-definition.schema.json`, JSON Schema 2020-12), stored as JSONB. The web app renders forms from them. The schema does not allow `float` or `double` field types.

The definitions that ship with the product are embedded (`Definitions/*.json`) and validated when the process first reads them: an invalid one is a build fault, never a tenant's mistake. A company's changes are an *overlay* (`schemas/entity-overlay.schema.json`): a label, the presentation of base fields, its own `x_` fields, an order and a form. An overlay change is a JSON Patch with a fixed allow-list (`PatchGuard`): a base field's name, type, required flag, reference and options are unreachable, a custom field's name and reference never change, and a custom field is archived rather than removed. An enum option that a record holds cannot be removed, by a change or a rollback (`metadata.option_in_use`). Applying a patch validates the overlay, applies the per-company limits (`Metadata:Limits`), checks field permanence, merges the overlay over the base definition and validates the result.

Versions are append-only in `metadata.entity_overlays` (`TablePrivileges.AppendOnly` plus `RlsSql.PreventMutation`), and `metadata.entity_overlay_heads` names the active one, so a rollback only moves the head and an editor whose version is no longer active is told to reload (`metadata.overlay_stale`). Two rules survive every version: a field name may come back with its type or a wider one but never another type (`metadata.field_name_reused`), and a field declared personal data never stops being personal (`metadata.personal_downgrade_refused`), because the audit trail keeps blanking it out. The effective definition is cached by tenant, entity, active version and a hash of the embedded base definition, so a release that changes a base definition gets a new cache key instead of serving a stale merge.

An overlay `form` replaces the base form entirely: a company that customized its form keeps it, so a later release's improvements to the base form do not reach that company.

Records are the values companies put under those fields: one row per record in `metadata.records`, the values as a `jsonb` document (`data`), guarded by the generated schema of the entity it belongs to (`GET /api/metadata/entities/{name}/schema`) — no key the definition does not have, every number and money amount carried as a decimal string (a JSON number would pass through a double), a `date` that is a real `yyyy-MM-dd` date. Money is parsed into `ErpCore.SharedKernel.Money` and a `reference` must point at a record that exists in the same company. A row has an optimistic concurrency version, so a stale editor is refused with `metadata.record_stale` rather than overwriting; the table is `TablePrivileges.NoDelete` and a `data` update keeps every key whose field was archived or rolled back, which the API then stops returning. The runtime role may read, insert and update a record, never delete one, and the audit trail blanks the values of `personal` fields inside `data` (`IJsonPersonalData`). Records of `customer` live here until Phase 4.1 gives Parties its own table with a `custom` column.

A list (`GET /api/metadata/records/{entity}`) follows the same definition: a `where` condition only on a filterable field, only an operator the type allows (`lt…gte` on numbers, money amounts and dates; `contains` on text; `eq`/`ne`/`in` on everything), and a value checked against the field's schema fragment. A money range names its currency — `{ "amount": "5000", "currency": "USD" }` — and rows in another currency never match, because amounts of different currencies are not comparable; a bare amount is refused. Sorting a money field orders by `(currency, amount)`, and the keyset cursor carries both. The statement is built from fixed fragments with every field name and value bound as a parameter, and the page is a keyset over the sort expression and the row id, so a page never duplicates or skips a row when new ones are inserted before it.

An entity a module keeps in its own tables is *bound*: its base definition names the module (`"source": { "module": "parties" }`), and the generic API validates the submitted values, then delegates create, read, update and list to that module's one `IRecordProvider`. The rows live in the module's schema, and the record routes authorize the module's permission (`parties.read` / `parties.write`) instead of `metadata.records.*`, decided per request from the definition. The list still runs through the same filter, sort and keyset code, over a source subquery the module supplies. `customer` and `supplier` are two role-filtered views of the `parties.parties` row. An overlay can never change `source` (`metadata.source_immutable`).

`ErpCore.Modules.Metadata.Contracts` publishes three read-only interfaces for other modules: `IMetadataValidator` (entity-definition schema validation), `IEntityConfigurationReader` (an entity's cloned effective definition, active overlay and version, plus the company's entity listing — definitions only, never business records, isolated under the caller's company), and `IOverlayPreviewer` (previews a JSON Patch through `OverlayChangeService.PreviewAsync` — `PatchGuard`, overlay schema, `MetadataLimits`, `source` immutability, field permanence and merged-definition validation — while locking and writing nothing; `OverlayPreviewerTests`, `MetadataContractsTests`). There is deliberately no contract that applies or rolls back an overlay: changes apply only through Studio's `POST /api/metadata/entities/{name}/overlay` endpoint under `metadata.definitions.manage`.

AI configuration flow ([ADR-0003](adr/0003-metadata-driven-ai-metadata-only.md), [ADR-0008](adr/0008-ai-configuration-assistant.md)):

```mermaid
flowchart LR
    U[Instruction] --> M[Mask personal data]
    M --> L[ConfigurationAssistant<br/>IChatClient, six tools]
    L --> C[PatchCompiler<br/>overlay JSON Patch]
    C --> V{PatchVerifier:<br/>permission, then Studio preview}
    V -- yes --> P[MetadataPatchProposal<br/>not applied]
    V -- no --> R[ai.proposal_rejected, nothing changes]
    P --> S[Admin reviews the diff and applies in Studio]
```

`IConfigurationAssistant.ProposeAsync(ConfigurationRequest)` returns `Result<MetadataPatchProposal>`: a base version, an overlay JSON Patch, a rationale and warnings ([ADR-0008](adr/0008-ai-configuration-assistant.md), GH #179, in progress). The model never produces code and the Ai module never applies anything: the admin applies a proposal, if at all, through the Studio's own apply with its base version.

The pieces live in `src/Modules/Ai/ErpCore.Modules.Ai/Application/`. `ToolVocabulary` publishes the six additive tools with closed argument schemas. `PatchCompiler` turns tool calls into an add-only JSON Patch on the overlay (all-or-nothing, named `ai.*` refusal codes, at most 25 operations, money fixed at two decimals). `ProhibitedTerms` refuses interest words in any proposed name, label or option (every `faiz` form included, per [ADR-0007](adr/0007-no-riba.md)). `PersonalDataHints` marks personal-looking fields whatever the model claimed. `PatchVerifier` checks `metadata.definitions.manage` itself before it lets `IOverlayPreviewer` run (`PreviewerGateTests` keeps it the only Ai holder of the previewer). `ConfigurationAssistant` masks the instruction (`InstructionMasker`), builds the versioned, snapshot-tested prompt (`PromptBuilder`), runs at most four model round-trips, lets the model correct one refusal, and logs one line of counts and ids, never text. The model client comes from `IChatClientSource`; until a provider is configured the source is empty and the answer is `ai.not_configured` (no fake answers in production). `/api/ai` is still an empty group: the endpoint arrives with PR 5, so none of this is reachable from a screen or an HTTP call yet.

## Plugins

Commercial and third-party extensions load from `/plugins/<name>/<name>.dll` through a custom `AssemblyLoadContext`, and implement the V1 contracts. A plugin loads only if its required contracts major equals the host's and its required version is not newer. The core runs with an empty plugins folder. Details: [plugin-guide.md](plugin-guide.md). Boundary and licensing: [ADR-0004](adr/0004-open-core-boundary.md).

## Host

- `ErpCore.Api`: registers every module explicitly, loads plugins, serves the SPA (`wwwroot`) with a fallback to `index.html`. Endpoints: `/health`, `/alive`, `/openapi/v1.json`, `/mcp`, `/api/<module>/...`. Errors are RFC 7807 Problem Details (`AddProblemDetails`, `UseStatusCodePages`, and outside Development `UseExceptionHandler`, so an unhandled exception is a 500 problem without its stack trace). An unknown `/api/...` route is a 404 problem; it never falls back to `index.html`.
- Migrations: `Database:MigrateOnStartup` is false by default, true in Development and in `docker-compose.local.yml`; `docker-compose.yml` runs `--migrate` in its one-shot `erpcore-migrate` service instead. `--migrate` applies migrations and exits (0 ok, 1 failure). `--healthcheck` does an HTTP GET on `/alive` and exits 0 or 1 (the chiseled image has no curl). Each module context keeps its own history table, `public.__ef_history_<module>`, so one module's migrations never look applied to another's schema.
- Observability: OpenTelemetry via `ErpCore.ServiceDefaults`; the OTLP exporter is enabled only when `OTEL_EXPORTER_OTLP_ENDPOINT` is set.
- **Security:** `/mcp` requires a bearer token (never the browser session) and its tools see only the token's tenant; `/openapi` is open in Development and authenticated elsewhere. Every other endpoint requires a permission, and `EndpointAuthorizationTests` pins the open list.

## Where the 10 rules are enforced

All in `tests/ErpCore.ArchitectureTests/` (ArchUnitNET plus reflection and a design-time EF model; `ModelFactory.cs` and `Solution.cs` are shared helpers).

| # | Rule | Test |
|---|---|---|
| 1 | Modules reference only SharedKernel, Contracts, Infrastructure and other `.Contracts` | `ModuleReferenceTests.cs` |
| 2 | One schema and DbContext per module, no cross-schema access | `SchemaOwnershipTests.cs` |
| 3 | Cross-module communication through contracts only | `ImplementationLeakTests.cs` (with rule 1) |
| 4 | Implementation types are `internal` (only `IModule` implementations are public) | `VisibilityTests.cs` |
| 5 | No `double`/`float` in `Domain` namespaces | `NoFloatingPointInDomainTests.cs` |
| 6 | Strongly typed keys, no `int`/`serial` | `StronglyTypedIdTests.cs` |
| 7 | Ledger journal is append-only | `AppendOnlyJournalTests.cs` |
| 8 | Numbers come from Numbering | `NumberingOwnsNumbersTests.cs` |
| 9 | Tenant-owned entities carry `tenant_id`; `[TenantGlobal]` set pinned | `TenantOwnershipTests.cs` (existence of the RLS policy is proven in `tests/ErpCore.IntegrationTests`) |
| 10 | Contracts live in `ErpCore.Contracts.V<n>` | `ContractsVersioningTests.cs` |

`ModuleCatalogTests.cs` checks that every folder under `src/Modules` is covered by the tests above.

`NoInterestTests.cs` enforces the permanent no-riba rule ([ADR-0007](adr/0007-no-riba.md)): `Chart_templates_have_no_interest_account_or_role` fails on any interest word (`interest`, `faiz\p{L}*`, `sələm\p{L}*`, `riba`, `usury`, `odsetk*`, `відсотк*`, `проценти`, `zins*`) in `templates/charts-of-accounts/*.json` account names or role keys — since PR #187 `faiz` and `sələm` match with any letter suffix, so *Faizli kredit* and *Sələmçilik* are caught too — and it first proves through `Counts()` that each template really yields more than `0` account names and more than `0` role keys, so a renamed JSON property cannot make the check pass vacuously. `Module_and_kernel_code_has_no_interest_type_or_member` fails on `Interest`, `Riba`, `Usury`, `Faiz`, `LateFee`, `LatePayment`, `Penalty`, or `FinanceCharge` in any module, `.Contracts`, `SharedKernel`, `Contracts`, or `Infrastructure` type, member, parameter **or namespace** name; the namespace scan (PR #187) means `ErpCore.Modules.Sales.Interest` fails even when every type inside it is neutral. There is no exemption for `"faiz"` (flagged in every sense, including percent; C# string literals and web locale catalogs are not scanned), and `Allowed` is empty in a locked test folder so any exception requires owner review. Two pinned theories record the owner's decision of 2026-12-10: `Approved_non_interest_names_pass` (`DiscountPercent`, `IsOverdue`, `CreditLimit`, `InstalmentPlan` pass both checks) and `Suffixed_azerbaijani_interest_words_are_flagged`. Since PR #190 two further checks cover what this guard does not read: `tests/Modules/ErpCore.Modules.Catalog.Tests/VatRatesTests.cs` (`No_vat_label_uses_an_interest_word`) scans every country's VAT rate labels, and the Ai module's `ProhibitedTerms` (`src/Modules/Ai/ErpCore.Modules.Ai/Application/prohibited-terms.json`) refuses interest words in an assistant-proposed field name, label or option — a deliberately broader list, and the two are not unified. 37/37 architecture tests pass at `8bd5ddb`, with the Ai module's new `Application` types under the same namespace scan.
