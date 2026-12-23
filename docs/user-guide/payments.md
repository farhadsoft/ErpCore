# Payments

## What it is for

The Payments module (`src/Modules/Payments/`) records payments against posted sales invoices, lists recorded payments, and computes per-invoice receivable balances (`gross`, `credited`, `paid`, `outstanding`). Payment rows are append-only, and every amount on the wire is a decimal string (`PaymentsEndpoints.cs`, `PaymentAppendOnlyTests.cs`).

## Feature status

| Feature | Status | Evidence |
|---|---|---|
| Transactional `Idempotency-Key` on `POST /api/payments/payments` | DONE | `src/Kernel/ErpCore.Infrastructure/Idempotency/IdempotencyFilter.cs`, `IdempotencyStore.cs`, `IdempotencyRecorder.cs`, `src/Modules/Payments/ErpCore.Modules.Payments/Endpoints/PaymentsEndpoints.cs`, `Infrastructure/PaymentsService.cs`; `tests/ErpCore.IntegrationTests/Payments/IdempotencyTests.cs`, `tests/ErpCore.IntegrationTests/Idempotency/IdempotencyRouteTests.cs` (PR #151, GH #128) |
| Record a payment against a posted invoice (`POST /api/payments/payments`) | DONE | `PaymentsEndpoints.cs` (`PaymentsFlowTests.cs`, `ReceivableLockTests.cs`); screen: **Create based on > Payment receipt** on a posted invoice (`src/Web/erpcore-web/src/documents/PaymentDialog.tsx`, `DocumentActions.test.tsx`; PR #260), needs `payments.write` |
| List payments and read invoice receivable balance (`GET /api/payments/payments`, `GET /api/payments/receivables/{invoiceId}`) | PARTIAL | `PaymentsEndpoints.cs` (`PaymentsFlowTests.cs`); **Sales > Payment receipts** lists payments read-only, aged receivables are in **Reports**, and the payment window shows the open amount |

## User workflows

### 1. Check what an invoice owes and record a payment (API)

Role needed: `payments.read` (`Admin`, `Accountant`, or `Sales`) to read; `payments.write` (`Admin` or `Accountant`) to record a payment (`StarterRoles.cs`, `PaymentsPermissions.cs`).

1. Call `GET /api/payments/receivables/{invoiceId}` (`payments.read`) to inspect `{ invoiceId, gross, credited, paid, outstanding, currency }`.
2. Call `POST /api/payments/payments` (`payments.write`) with `{ "invoiceId": "<guid>", "paymentDate": "yyyy-MM-dd", "method": "bank", "amount": "10.00" }` and an `Idempotency-Key` header (1–200 characters).
3. Result: inside one database transaction (`PaymentsService.RecordAsync`), the service acquires the invoice receivable lock, verifies the payment does not exceed `outstanding` (`409 payments.exceeds_outstanding`), inserts the payment into `payments.payments`, writes the rendered `201 Created` response into `payments.idempotency_keys` (`IdempotencyRecorder.RecordAsync`), and flushes the Wolverine outbox message for the ledger.
4. The ledger side follows asynchronously from the published `PaymentRecorded`: `PostingRules` debits the account behind the payment's `method` role (`cash` or `bank`) and credits the account behind the chart's `receivables` role — both resolved from the company's own chart, never hardcoded (`src/Modules/Ledger/ErpCore.Modules.Ledger/Application/PostingRules.cs`). For a company created from `templates/charts-of-accounts/az.json` those roles are `cash` = **221 Kassa** and `bank` = **223 Bank hesablaşma hesabları** (since PR #178) with `receivables` = `211`, so a cash payment debits `221` and a bank payment debits `223`, each crediting `211` (`tests/ErpCore.IntegrationTests/Ledger/LedgerChartTemplateTests.cs`). The other templates map the same roles to their own codes: `pl.json` `100` / `120` / `200`, `de-skr03.json` `1000` / `1200` / `1400`, `ua.json` `301` / `311` / `361`.
5. Repeating the same `POST /api/payments/payments` with the same `Idempotency-Key` within 24 hours returns the original `201 Created` body with `Idempotent-Replay: true` without recording a second payment — even if the server crashed immediately after the transaction committed (`IdempotencyTests.cs`, `IdempotencyRouteTests.cs`).
6. An overlapping retry sent while the first request still holds the session advisory lock receives `409 Conflict` (`idempotency.in_progress`); a key longer than 200 characters receives `400 Bad Request` (`idempotency.invalid_key`).
7. Call `GET /api/payments/payments?invoiceId=<guid>` (`payments.read`) to list recorded payments.

### Permanent project rule — no riba (no interest of any kind)

ErpCore contains no riba (no interest of any kind):

- Payments record principal settlements only (`src/Modules/Payments/ErpCore.Modules.Payments/Domain/Payment.cs`, `Infrastructure/ReceivableQuery.cs`: `outstanding = gross - credited - paid`), and partial payments are interest-free principal reductions.
- Overdue invoices in the Receivables ageing report (`Current`, `1-30`, `31-60`, `61-90`, `90+` days past `DueDate` in `src/Modules/Reporting/ErpCore.Modules.Reporting/Infrastructure/ReportService.cs`) never accrue late-payment interest, default interest, interest-bearing installments, or system-generated interest income or expense postings.
- Recorded in [ADR-0007](../adr/0007-no-riba.md) (PR #180), and guarded by `tests/ErpCore.ArchitectureTests/NoInterestTests.cs` (PR #186, `781ec08`: `"faiz"` / `"Faiz"` has no exemption in chart-template names/roles or code identifiers, while C# string literals and web locale files are not scanned; early-payment discounts and fixed fees require an owner decision).

## How to test it in the UI (Reports CSV/XLSX download under the service worker, PR #169)

1. Start the demo stack (`scripts/local-up.sh --seed`), open `http://localhost:8080/Account/Login` in Chrome, Edge, or Firefox, and sign in as `admin@demo.example.com` / `Demo!Passw0rd#1`.
2. Reload once if needed so the PWA service worker (`sw.js`) controls the tab (DevTools → **Application** → **Service Workers** shows `activated and is running`).
3. Click **Hesabatlar** in the side navigation (`ReportsPage.tsx`), open **Receivables** (or **Sales** with **From** widened by 30 days, or **Stock**), and click **CSV** and **XLSX**.
   - **Expected result:** both links reach `GET /api/reporting/{sales,stock,receivables}/export` on the host (`200 text/csv` and `.xlsx` starting with `PK`), the browser downloads `receivables-<yyyy-MM-dd>.csv` and `receivables-<yyyy-MM-dd>.xlsx` (`ReportTables.cs`), and the tab stays on the SPA instead of reloading `index.html` (`src/Web/erpcore-web/src/hostPaths.ts`, `vite.config.ts`, `hostPaths.test.ts`, `scripts/smoke-image.sh`).
4. Open `http://localhost:8080/health` and `http://localhost:8080/api/build` directly in the address bar of the same browser profile.
   - **Expected result:** both return the host's own response instead of the cached SPA shell.

## How to test it in the UI (`Idempotency-Key`, PR #151)

1. Start the demo stack (`scripts/local-up.sh --seed`), open `http://localhost:8080/Account/Login` in Chrome, Edge, or Firefox, and sign in as `admin@demo.example.com` / `Demo!Passw0rd#1`.
2. Open DevTools → **Console** on the SPA screen and post the same `1.00` payment twice against the open demo invoice with one `Idempotency-Key`:
   ```js
   const xsrf = document.cookie.split('; ').find(c => c.startsWith('XSRF-TOKEN='))?.split('=')[1];
   // kind=invoice keeps the seeded posted credit note out: /api/payments/receivables/{id} answers 404 for a credit note
   const invoices = await (await fetch('/api/sales/invoices?kind=invoice&status=posted')).json();
   const open = [];
   for (const inv of invoices) {
     const rec = await (await fetch(`/api/payments/receivables/${inv.id}`)).json();
     if (Number(rec.outstanding) >= 1) open.push(rec);
   }
   const target = open[0];
   const body = JSON.stringify({ invoiceId: target.invoiceId, paymentDate: '2026-12-09', method: 'bank', amount: '1.00' });
   const headers = { 'Content-Type': 'application/json', 'X-XSRF-TOKEN': xsrf, 'Idempotency-Key': 'ui-demo-pay-1' };
   const r1 = await fetch('/api/payments/payments', { method: 'POST', headers, body });
   const r2 = await fetch('/api/payments/payments', { method: 'POST', headers, body });
   const after = await (await fetch(`/api/payments/receivables/${target.invoiceId}`)).json();
   console.log('first:', r1.status, r1.headers.get('Idempotent-Replay'), (await r1.json()).id);
   console.log('second:', r2.status, r2.headers.get('Idempotent-Replay'), (await r2.json()).id);
   console.log('paid before -> after:', target.paid, '->', after.paid);
   ```
3. **Expected result:** both responses return `201` with the same payment `id`, `r2` carries `Idempotent-Replay: "true"`, and `paid` increases by `1.00` once (not `2.00`).

## Filter the payment list (API)

Merged in PR #235.

1. Call `GET /api/payments/payments` with optional `invoiceId`, `from` and `to` (payment date, `yyyy-MM-dd`, inclusive) (`PaymentsEndpoints.cs`). Role needed: the same as the existing list route.
2. Result: payments come **newest first** — by payment date, then by creation time (`PaymentsService.cs`). The route has no `cursor` and returns the whole filtered list.
3. Not built: `q` and the customer name on payment rows (needs a locked Contracts change, per the PR body).

## Download the list as CSV or XLSX (PR #287; buttons: PR #297)

1. Call `GET /api/payments/payments/export` (`payments.read`) with the list's filters and `format=csv` or `format=xlsx`.
2. You also need `reporting.export` (starter roles: Admin and Accountant).
3. Result: a file of the payments, and one audit entry. 100,000 rows or more answers `413 reporting.export_too_large`.

On screen: the **CSV** and **XLSX** buttons of **Payment receipts** (period) (`components/ListExportLinks.tsx`). How to test: sign in as Admin, open one of these lists, press **CSV**; expected: a file downloads. A Sales or Warehouse user sees no buttons. Details: [API appendix](../user/en/api-appendix.md#download-lists-csv--xlsx). Tests: `tests/ErpCore.IntegrationTests/Reporting/ListExportTests.cs`.

## Limits and known gaps

- **Payment on screen is per invoice:** record it with **Create based on > Payment receipt** on a posted invoice (PR #260); **Sales > Payment receipts** cannot create one. There is no **Cash and bank** section until it has a screen (`navigation.ts`).
- **Unallocated payments / advances, and no per-company account choice:** payments currently apply to a single posted `invoiceId` (advances are GH #72). The account a payment lands in is not chosen on the payment: it comes from the company's chart roles, which for an Azerbaijani company created from `templates/charts-of-accounts/az.json` have been `cash` = **221 Kassa** and `bank` = **223 Bank hesablaşma hesabları** since PR #178 (GH #175, closed). Letting a company pick its own bank or cash account is still GH #95, and that template is still marked `draft – needs accountant review` (GH #41).
- **Idempotency follow-ups:** payload fingerprinting on reused keys, transient refusal replay, and path case normalisation are tracked in GH #147; PostgreSQL TCP keepalives in deploy are tracked in GH #148. Legacy rows in `payments.idempotency_keys` with `body IS NULL` remain `409 idempotency.in_progress` until cleared by an operator (`IdempotencyStore.cs`).
