# ErpCore — Roadmap to the first usable release (v0.1)

**Goal:** a small trading company in Poland (or Azerbaijan) can run its customers, products, stock and invoices in ErpCore. Every invoice automatically produces a ledger entry, and the system runs both self-hosted and on erpcore.cloud.

**Working method (for every task):**
1. Give the task to the agent → ask for a plan first → review the plan → approve.
2. Each task ends in its own commit(s): `dotnet build` 0 warnings, all tests green, CI green.
3. 🔒 tasks touch human-review areas (Ledger, Identity, RLS, Numbering, Contracts): the owner reviews the code personally.
4. When a task is done, change `[ ]` → `[x]` here in the same commit.

**Status:** `[x]` done · `[~]` in progress · `[ ]` pending

---

## Phase 0 — Skeleton ✅

- [x] Repository skeleton: 14 modules, kernel, Contracts V1, plugin loader, Aspire, PWA, Docker, CI
- [x] Architecture rules (10 rules + layering), ArchUnitNET tests
- [x] RLS, runtime role (not superuser), gapless numbering, bounded connection pools
- [x] Code conventions, agent skills and hooks, ADR-0005
- [x] Per-context migration history, Wolverine static codegen, OpenIddict certificates, Renovate
- [x] `jq` installed, private GitHub repo, CI green
- [x] Self-compliance audit

---

## Phase 1 — Audit fixes (current)

- [x] **1.1 🔒 GrantApp privilege set + mutation-blocking trigger for journals** (audit #1)
  - Done when: on an AppendOnly table the app role cannot UPDATE/DELETE; the owner hits the trigger; tests exist.
- [x] **1.2 🔒 Migration scanner + all modules migrated in the test fixture** (audit #2)
  - Done when: a tenant table without `EnableFor`/`GrantApp` breaks a test; one generic RLS test covers every tenant-owned table.
- [x] **1.3 🔒 `INumberSeriesService` → `Result<string>`, ADR-0006** (audit #4)
- [x] **1.4 RFC 7807 Problem Details** (audit #5)
  - Done when: unknown `/api/*` returns a 404 problem (not the SPA); no stack traces outside Development.

---

## Phase 2 — Authentication, tenancy and permissions 🔒

Must be finished **before** the first business flow, because every module depends on the tenant context.

- [x] **2.1 Tenant and user model**
  - `Tenant` (name, country, currency, tax ID), user ↔ tenant membership (one user can belong to several companies).
  - Sign-up flow: new company + first admin.
- [x] **2.2 Login and tokens**
  - OpenIddict authorization code + PKCE (for the SPA), refresh tokens. Password flow disabled.
  - Login/sign-up pages (simple, server-rendered or in the SPA).
- [x] **2.3 Tenant middleware**
  - `tenant_id` claim from the token → `ITenantContext`; tenant switcher for users with several companies.
  - No tenant data is ever returned without a tenant (proven by tests).
- [x] **2.4 Roles and permissions**
  - Starter roles: Admin, Accountant, Sales, Warehouse. Permission list per module operation.
  - Every endpoint has `RequireAuthorization` + a permission policy; an architecture or integration test proves no endpoint is anonymous except an explicit allow-list (health, login).
- [x] **2.5 Protect `/mcp` and `/openapi`**
  - MCP: token required. OpenAPI: open in Development, authenticated in Production.
- [x] **2.6 Audit module**
  - Who changed what and when (entity, old/new values). Ledger and Identity changes are always recorded.

- [x] **Done when:** two tenants exist and a user of tenant A cannot see any of tenant B's data via API, MCP or direct queries (integration tests) — proven by `TwoTenantIsolationTests`.

---

## Phase 3 — Metadata core (before the first business modules)

Business modules are built on metadata, so the core comes first.

- [x] **3.1 Metadata storage**
  - Per-tenant entity definitions in the database (JSONB), versioned; standard definitions ship in code (embedded) and tenant changes are stored as overrides.
- [x] **3.2 Custom fields**
  - Extra fields on standard entities (Customer, Product, Invoice) stored in JSONB; validated with JSON Schema; GIN index for search/filtering.
- [x] **3.3 Generic CRUD API**
  - List/read/write endpoints generated from metadata + OpenAPI; paging, filtering, sorting.
- [x] **3.4 Dynamic UI**
  - List (table) + form renderer; searchable picker for reference fields; validation messages.
- [x] **3.5 Studio (manual configuration)**
  - Visual editor: add/remove/reorder fields, adjust forms. Change → preview → approve → new version, with rollback.

**Done when:** an admin adds a "Discount %" field to Customer; it appears in the form, the list and the API; the change can be rolled back.

---

## Phase 4 — First business flow

`scripts/test.sh` shards the integration suite across parallel test processes and runs the whole
suite in about 8 minutes (it was 25); CI runs the same script. Use it as the loop every business module is developed in.

- [x] **4.1 Parties:** customers/suppliers, individuals/legal entities, tax ID validation per country format (VÖEN/NIP/EDRPOU), addresses, contact persons. Event: `PartyCreated`.
- [x] **4.2 Catalog:** products/services, units of measure, VAT rates (by tenant country), price lists, barcodes.
- [x] **4.3 Inventory:** warehouses, receipts/issues/transfers, balances (append-only movements + materialized balance), negative-stock prohibition (configurable), stock counts. Event: `StockMoved`.
- [x] **4.4 Sales:** order → invoice; lines, discounts, VAT calculation (`Money` + one per-country rounding rule); invoice number from Numbering in the same transaction; posting an invoice issues stock. Event: `SalesInvoicePosted`.
- [x] **4.5 🔒 Ledger:**
  - Configurable chart of accounts; import of country templates (pl, ua, az, de-skr03).
  - Journal tables: AppendOnly + PreventMutation; corrections only via reversal (storno).
  - `SalesInvoicePosted` → automatic entry (receivable / revenue / VAT); `StockMoved` → cost-of-goods entry.
  - Trial balance, account ledger card.
  - FsCheck: every entry is balanced; reversal + original = 0.
- [x] **4.6 Payments (simple):** record payments against invoices (cash/bank), receivables balance, ledger entry for payments.
- [x] **4.7 PDF invoice:** template (tenant logo, company details), print/download, send by email.

**Done when (end-to-end test):** create customer → create product → receive 10 units → invoice 3 units → stock is 7, invoice number `FV/2026/0001`, balanced ledger entry, correct trial balance, PDF generated, payment recorded → receivable 0. — proven by `FirstBusinessFlowE2ETests`, which also pays the invoice and corrects one unit with `KOR/2026/0001`.

---

## Phase 5 — Reports and dashboard

- [x] **5.1** Sales report (by period, customer, product), stock balance report, receivables — each reconciled against the ledger; `src/Modules/Reporting`.
- [x] **5.2** Home dashboard: sales this month, unpaid invoices, stock value. "Low-stock products" has no reorder level to compare with in v0.1, so the tile counts products that moved and now hold nothing.
- [x] **5.3** Excel/CSV export of every report.

---

## Phase 6 — AI configurator (the core differentiator)

- [x] **6.1** Real `IConfigurationAssistant` (`Microsoft.Extensions.AI`): natural-language request → metadata JSON patch (function calling), JSON Schema validation, preview/diff, approval, versioning. The AI never writes code.
- [ ] **6.2** BYOK: tenant supplies its own API key (stored encrypted, never logged).
- [ ] **6.3** Industry templates: 2–3 simple ones in core (`retail`, `services`); interface ready for paid template plugins.
- [ ] **6.4** Security: prompt-injection resistance (patch limited to operations allowed by the metadata schema); tenant data sent to the model only when needed and masked.
  - Shipped with 6.1: a short list of typed tools checked against the metadata schema; an injection test corpus; approval by a person; only metadata and the masked instruction are sent ([ADR-0008](docs/adr/0008-ai-configuration-assistant.md)).
  - Still open: masking covers the instruction only, not labels or options, and is best effort; the cross-border position is not checked; rules for company-supplied endpoints come with 6.2.
- [ ] **6.5** AI usage limits and metering (credit counter for cloud plans).

**Done when:** "I need VIN and compatible-model fields for a car parts shop" → the AI proposes a patch → the admin approves → the fields work.

---

## Phase 7 — Import and migration

- [ ] **7.1** Excel/CSV import: customers, products, opening stock, opening balances; AI-assisted column mapping; dry run + error report.
- [ ] **7.2** Tenant data export/import (Local ↔ Cloud ↔ Self-host): full package (data + files + metadata), collision-free via UUIDv7, number series preserved.

---

## Phase 8 — Self-host and operational readiness

- [x] **8.1** Backup/restore script and docs (pg_dump + files + certificates), with a restore test.
- [ ] **8.2** Upgrade procedure: new version → `--migrate` → restart; rollback notes; CHANGELOG.
- [ ] **8.3** First-run setup wizard: first admin, company, country, chart of accounts.
- [ ] **8.4** Security pass: dependency scan (CI), secret scan, rate limiting (login, API), CORS, security headers, `SECURITY.md` with a real address.
- [ ] **8.5** Localization: UI in en, pl, uk, ru, az; date/number/currency formats.
- [ ] **8.6** Performance baseline: core lists under 500 ms with 10,000 products and 50,000 invoices (simple load test).

---

## Phase 9 — erpcore.cloud (managed offering)

- [ ] **9.1** Hosting: EU region (Germany/Poland), managed PostgreSQL, automated backups, monitoring (OpenTelemetry → Grafana), alerts.
- [ ] **9.2** Sign-up → automatic tenant provisioning, email verification.
- [ ] **9.3** Plans and billing: Stripe (or Paddle, which handles EU VAT as merchant of record), trial, plan limits, AI credits.
- [ ] **9.4** Legal documents: Terms, Privacy Policy, DPA (GDPR), cookie policy — reviewed by a lawyer.
  - Status 2026-12-17: not started. The repository holds no Terms, Privacy Policy, DPA or cookie policy. Proposal for the owner: these belong to erpcore.cloud, not to Core v0.1.0; keep `[ ]` until a lawyer has reviewed them.
- [ ] **9.5** Status page and support channel.

---

## Phase 10 — Open-source launch and first users

- [ ] **10.1** Legal: final `LICENSE-EXCEPTION.md` and `CLA.md`, CLA Assistant bot, repository made public.
  - Status 2026-12-17: partly done. `LICENSE-EXCEPTION.md` and `CLA.md` are in the repository. Still open: the owner's final approval of both texts, the CLA Assistant bot, and making the repository public. Proposal: tick `[x]` only when all three are done and the public repository exists.
- [ ] **10.2** erpcore.dev: landing page, demo (public read-only tenant), docs (quick start, self-hosting, plugin guide).
- [ ] **10.3** README: screenshots, 1-minute demo video, 5-minute start with `docker compose up`.
- [ ] **10.4** v0.1.0 tag → GHCR image, release notes.
- [ ] **10.5** First users: 3–5 real companies (first countries: Azerbaijan, Ukraine; Germany/Poland later), weekly feedback, issues into the backlog.

**v0.1 is ready when:** Phases 1–8 are done, the end-to-end acceptance test is green, and at least one of those companies has used it for real for one month.

---

## After v0.1 (separate private repository)

- Poland pack: KSeF e-invoicing + JPK_VAT (certified against the official test environment)
- Belgium Peppol, Germany XRechnung/ZUGFeRD
- Ukraine tax reports
- Azerbaijan: e-invoice (e-qaimə), NKA online cash register integration
- Bank synchronization, 1C migration tool
- Native mobile app (.NET MAUI, limited offline: stock counts, barcode scanning, order drafts)
- SSO/SAML, self-host license keys (`Licensing`)
