# Payments

## What it is for

The Payments module (`src/Modules/Payments/`) records payments against posted sales invoices and money given back to buyers, undoes a payment or a refund recorded by mistake, lists them, adds up the money of one day, records what the company spends (expenses, API only), and computes per-invoice receivable balances (`gross`, `credited`, `paid`, `outstanding`, `refundable`). Payment, refund and expense rows are append-only, and every amount on the wire is a decimal string (`PaymentsEndpoints.cs`, `PaymentAppendOnlyTests.cs`).

## Feature status

| Feature | Status | Evidence |
|---|---|---|
| Transactional `Idempotency-Key` on `POST /api/payments/payments` | DONE | `src/Kernel/ErpCore.Infrastructure/Idempotency/IdempotencyFilter.cs`, `IdempotencyStore.cs`, `IdempotencyRecorder.cs`, `src/Modules/Payments/ErpCore.Modules.Payments/Endpoints/PaymentsEndpoints.cs`, `Infrastructure/PaymentsService.cs`; `tests/ErpCore.IntegrationTests/Payments/IdempotencyTests.cs`, `tests/ErpCore.IntegrationTests/Idempotency/IdempotencyRouteTests.cs` (PR #151, GH #128) |
| Record a payment against a posted invoice (`POST /api/payments/payments`) | DONE | `PaymentsEndpoints.cs` (`PaymentsFlowTests.cs`, `ReceivableLockTests.cs`); screen: **Create based on > Payment receipt** on a posted invoice (`src/Web/erpcore-web/src/documents/PaymentDialog.tsx`, `DocumentActions.test.tsx`; PR #260), needs `payments.write` |
| Give money back to a buyer who is owed it (`POST /api/payments/refunds`), by cash, card or bank | DONE; screen: **Give money back** on a posted invoice (`documents/RefundDialog.tsx`, `RefundDialog.test.tsx`) | `PaymentsEndpoints.cs`, `PaymentsService.cs`, `Migrations/20261223013000_AddRefunds.cs`; `RefundTests.cs`, `RefundTillTests.cs`, `RefundLedgerTests.cs` (GH #95), needs `payments.refund` |
| Undo a payment recorded by mistake (`POST /api/payments/payments/{id}/reverse`) | DONE; screen: **Reverse** in **Sales > Payment receipts** (`journal/ReverseDialog.tsx`, `ReverseDialog.test.tsx`) | `PaymentsEndpoints.cs`, `PaymentsService.cs`, `Migrations/20261223190000_AddPaymentReversal.cs`; `PaymentUndoTests.cs`, `PaymentUndoDatabaseTests.cs`, `PaymentUndoMigrationTests.cs`, `RefundLedgerTests.cs` (GH #95), needs `payments.reverse` |
| Undo a refund recorded by mistake (`POST /api/payments/refunds/{id}/reverse`) | DONE; screen: **Reverse** in **Sales > Payment receipts** (`journal/ReverseDialog.tsx`, `ReverseDialog.test.tsx`) | `PaymentsEndpoints.cs`, `PaymentsService.cs`, `Migrations/20261223233000_AddRefundReversal.cs`; `RefundUndoTests.cs`, `RefundUndoDatabaseTests.cs`, `RefundUndoMigrationTests.cs`, `RefundLedgerTests.cs` (GH #95), needs `payments.reverse` |
| Read the money of one day, by method, person and till (`GET /api/payments/day-totals`) | DONE; screen: **Day total** in **Sales > Payment receipts** (`journal/DayTotal.tsx`, `DayTotal.test.tsx`) | `PaymentsEndpoints.cs`, `PaymentsService.DayTotalsAsync`, `Application/DayTotals.cs`; `DayTotalsTests.cs` (GH #95), needs `payments.read` |
| Record an expense, undo a wrong one and list them (`POST /api/payments/expenses`, `POST /api/payments/expenses/{id}/reverse`, `GET /api/payments/expenses`) | PARTIAL: API only, no screen yet | `ExpenseEndpoints.cs`, `ExpenseService.cs`, `Migrations/20261224190000_AddMoneyOut.cs`; `ExpenseTests.cs`, `ExpenseLedgerTests.cs`, `MoneyOutDatabaseTests.cs`, `MoneyOutMigrationTests.cs` (GH #81), needs `payments.out`, the undo `payments.reverse` |
| Keep the company's own list of what an expense is for (`GET/POST /api/payments/expense-articles`, `PUT /api/payments/expense-articles/{id}`) | PARTIAL: API only, no screen yet | `ExpenseArticleEndpoints.cs`, `ExpenseArticleService.cs`, `Migrations/20261224230000_AddExpenseArticles.cs`; `ExpenseArticleTests.cs` (GH #81), needs `payments.articles` (`Admin`) to change, `payments.out` or `payments.articles` to read |
| Record what the own shop spent today, as a shop manager (`POST/GET /api/payments/shop-expenses`, `GET /api/payments/shop-expenses/articles`) | PARTIAL: API only, no screen yet | `ExpenseEndpoints.cs`, `ExpenseService.cs`; `ShopExpenseTests.cs` (GH #81), needs `payments.shop_expense` |
| Name the employee who took or gave the money (`employeeId` on payments, refunds and expenses) | PARTIAL: API only; without it the user's own employee is stored | `PaymentsService.cs`, `ExpenseService.cs`; `ExpenseTests.cs` (GH #81) |
| List payments and read invoice receivable balance (`GET /api/payments/payments`, `GET /api/payments/receivables/{invoiceId}`) | PARTIAL | `PaymentsEndpoints.cs` (`PaymentsFlowTests.cs`); **Sales > Payment receipts** lists payments and money given back and undoes a wrong one, aged receivables are in **Reports**, and the payment window shows the open amount |

## User workflows

`Shop manager` may do everything `Sales` may; it is not repeated below where `Sales` is named.

### 1. Check what an invoice owes and record a payment (API)

Role needed: `payments.read` (`Admin`, `Accountant`, or `Sales`) to read; `payments.write` (`Admin`, `Accountant` or `Sales`) to record a payment (`StarterRoles.cs`, `PaymentsPermissions.cs`).

1. Call `GET /api/payments/receivables/{invoiceId}` (`payments.read`) to inspect `{ invoiceId, gross, credited, paid, outstanding, currency, refundable, latestDocumentDate }`. `paid` is what was paid less what was given back.
2. Call `POST /api/payments/payments` (`payments.write`) with `{ "invoiceId": "<guid>", "paymentDate": "yyyy-MM-dd", "method": "bank", "amount": "10.00" }` and an `Idempotency-Key` header (1–200 characters). `method` is `cash`, `card` or `bank`. Cash and card take an optional `warehouseId`, the till that took the money; without it the invoice's warehouse is used. `employeeId`, also optional, is an active employee of the company; without it your own is stored. If that one is no longer active and there are several to choose from, the answer is `400 payments.till_required`; a warehouse that cannot be used, or any `warehouseId` with `bank`, is `400 payments.till_invalid`.
3. Result: inside one database transaction (`PaymentsService.RecordAsync`), the service acquires the invoice receivable lock, verifies the payment does not exceed `outstanding` (`409 payments.exceeds_outstanding`), inserts the payment into `payments.payments`, writes the rendered `201 Created` response into `payments.idempotency_keys` (`IdempotencyRecorder.RecordAsync`), and flushes the Wolverine outbox message for the ledger.
4. The ledger side follows asynchronously from the published `PaymentRecorded`: `PostingRules` debits the account behind the payment's `method` role (`cash`, or `bank` for a card and a bank payment) and credits the account behind the chart's `receivables` role — both resolved from the company's own chart, never hardcoded (`src/Modules/Ledger/ErpCore.Modules.Ledger/Application/PostingRules.cs`). For a company created from `templates/charts-of-accounts/az.json` those roles are `cash` = **221 Kassa** and `bank` = **223 Bank hesablaşma hesabları** (since PR #178) with `receivables` = `211`, so a cash payment debits `221` and a bank payment debits `223`, each crediting `211` (`tests/ErpCore.IntegrationTests/Ledger/LedgerChartTemplateTests.cs`). The other templates map the same roles to their own codes: `pl.json` `100` / `120` / `200`, `de-skr03.json` `1000` / `1200` / `1400`, `ua.json` `301` / `311` / `361`.
5. Repeating the same `POST /api/payments/payments` with the same `Idempotency-Key` within 24 hours returns the original `201 Created` body with `Idempotent-Replay: true` without recording a second payment — even if the server crashed immediately after the transaction committed (`IdempotencyTests.cs`, `IdempotencyRouteTests.cs`). The stored answer is only for the user who sent the request: another user with the same key gets `409 idempotency.key_used`.
6. An overlapping retry sent while the first request still holds the session advisory lock receives `409 Conflict` (`idempotency.in_progress`); a key longer than 200 characters receives `400 Bad Request` (`idempotency.key_invalid`).
7. Call `GET /api/payments/payments?invoiceId=<guid>` (`payments.read`) to list recorded payments and refunds. Each row has `kind` (`payment` or `refund`), `createdBy` and `warehouseId`; a refund's `amount` is negative. An undo is a row of the same `kind` as the row it takes back, with the opposite `amount` (negative for a payment, positive for a refund), `reversesId` and `reason`; the row it takes back shows `reversedById`.

### 2. Give money back to the buyer

Role needed: `payments.refund` (`Admin`, `Accountant` or `Sales`).

On screen: open the posted invoice and press **Give money back** beside the amount owed to the buyer, choose the method, give the amount and, for card or bank, the date.

1. A buyer is owed money when a credit note is posted after the invoice was paid: `outstanding` is then below zero and `refundable` says how much can be given back.
2. Call `POST /api/payments/refunds` with `{ "invoiceId": "<guid>", "method": "cash", "amount": "59.00" }` and an `Idempotency-Key` header; without the header the answer is `400 payments.key_required`. `warehouseId` works as for a payment.
3. Cash is given back with the company's date of today, so a cash request carries no date (`400 payments.refund_cash_date`). A card or bank refund needs `refundDate`: not after today (`400 payments.refund_date_future`) and not before the invoice's last payment, credit note or undo of a refund (`409 payments.refund_date_early`).
4. More than `refundable` is refused (`409 payments.exceeds_overpaid`), and so is any refund while the invoice has a payment or credit note dated after today (`409 payments.refund_later_document`).
5. The ledger debits `receivables` and credits `cash`, or `bank` for card and bank. That entry cannot be reversed in the journal (`409 ledger.reverse_payment_instead`); a refund recorded by mistake is undone as in section 4.

### 3. Undo a payment recorded by mistake

Role needed: `payments.reverse` (`Admin` or `Accountant`).

On screen: **Sales > Payment receipts**, choose the row, **Reverse**, give the date and the reason.

1. The screen calls `POST /api/payments/payments/{id}/reverse` with `{ "date": "yyyy-MM-dd", "reason": "Typed twice" }` and, best, an `Idempotency-Key` header. A corrected request needs a new key: the old one repeats its first answer.
2. The payment stays as it is. A second row with the opposite amount and the same invoice, method, currency and till is added, and the invoice owes the money again.
3. `date` is not before the payment's date or the last undo of a refund of the same invoice (`409 payments.reverse_date_early`) and not after the company's today (`400 payments.reverse_date_future`). A payment dated after today is undone on its own date.
4. `reason` is 1 to 500 characters on one line (`400 payments.reason_invalid`). It shows in the payment list and its CSV and XLSX files; the audit log says who undid what, without the reason.
5. A payment is undone once (`409 payments.already_reversed`), an undo is not undone (`422 payments.not_reversible`), and a payment whose money already went back to the buyer cannot be undone (`409 payments.undo_refund_first`).
6. The ledger books the same accounts and amount with debit and credit swapped, on the date you gave. Reports as of an earlier date still count the payment. The journal refuses to reverse any entry of a payment, a refund or an undo by hand (`409 ledger.reverse_payment_instead`).

### 4. Undo a refund recorded by mistake

Role needed: `payments.reverse` (`Admin` or `Accountant`).

On screen: as in section 3, on the row of the money returned.

1. The screen calls `POST /api/payments/refunds/{id}/reverse` with `{ "date": "yyyy-MM-dd", "reason": "Not paid out" }` and an `Idempotency-Key` header; without the header the answer is `400 payments.key_required`. An unknown refund is `404 payments.refund_not_found`.
2. The refund stays as it is. A second row with the opposite amount and the same invoice, method, currency and till is added, and the buyer is owed the money again.
3. `date` is not before the refund's date (`409 payments.reverse_date_early`) and not after the company's today (`400 payments.reverse_date_future`). The rule for `reason` is that of section 3. A refund is undone once (`409 payments.already_reversed`), an undo is not undone (`422 payments.not_reversible`), and the invoice's balance never stands in the way.
4. The ledger books the refund's accounts and amount with debit and credit swapped, on the date you gave. Reports as of an earlier date still count the refund, so neither the next card or bank refund nor the undo of a payment is dated before it. To correct a typing mistake, date the undo on the refund's own date.

### 5. Add up the money of one day

Role needed: `payments.read` (`Admin`, `Accountant` or `Sales`).

On screen: open **Sales > Payment receipts** and choose the **Day total** tab. It starts at the company's today; the arrows, the date box and **Today** change the date, and **Till** (shown when there is more than one warehouse and you may read them) keeps one till. The screen shows the figures by method with a total, the same by person and till, the entries of the date (50 at a time) and, apart from the total, those recorded that day for another date. Names of other people need `audit.entries.read` (`Admin`, `Accountant`); without it you see **You** for your own lines and a dash for the rest.

By the API:


1. Call `GET /api/payments/day-totals?date=yyyy-MM-dd`. Without `date` you get the company's today; a date that cannot be read, or outside the years 2000 to 2100, is `400 payments.date_invalid`.
2. `cash`, `card` and `bank` each show `in` (payments), `back` (refunds), `undone` (how many undos carry this date and what they add; negative for undone payments) and `result` = `in` − `back` + `undone`. A payment that was undone stays in `in` on its own date.
3. `people` splits the same money by who recorded it and at which till. An undo counts for the person who undid.
4. `rows` are the payments, refunds and undos of the date. `otherDate` are those entered during that day but dated another day; they are in no total here, but in the total of their own date.
5. Add `warehouseId` to see one till. It goes by the till that took or gave the money, not by the invoice's warehouse. Rows without a till show only when you leave `warehouseId` out.

This is what was recorded for the date, not the cash in the drawer: it has no opening balance and leaves expenses out.

### 6. Record an expense and undo a wrong one (API)

Role needed: `payments.out` (`Admin` or `Accountant`) to record and list; `payments.out` and `payments.reverse` together (`Admin` or `Accountant`) to undo. In a company created before this version, `Accountant` does not have `payments.out`: only `Admin` does. There is no screen yet.

1. Call `POST /api/payments/expenses` with `{ "date": "yyyy-MM-dd", "category": "transport", "method": "cash", "amount": "12.50", "warehouseId": "<guid>", "comment": "Taxi to the market" }` and an `Idempotency-Key` header; without the header the answer is `400 payments.key_required`. `category` is the code of an active article: `rent`, `salary`, `transport`, `utilities`, `other` or one the company added (`400 payments.category_invalid`, `409 payments.article_retired`); `method` is `cash` or `bank`.
2. Cash leaves the till of one shop: `warehouseId` names it, and may be left out when the company has one active warehouse or none (`400 payments.till_required`, `400 payments.till_invalid`). Money from the bank has no shop, so `warehouseId` is refused with `bank`. A member limited to some shops can use only the tills of those shops, not the bank.
3. `date` is not after the company's today (`400 payments.date_future`) and not in a closed period (`400 identity.period_closed`).
4. The expense gets a number, `XR/2026/0001`. The ledger debits the account of `expense_transport` or `expense_other` and credits `cash` or `bank`, for the whole amount: see the [posting reference](../user/en/posting-reference.md#expense). `books` in the list says `posted`, `pending` or `failed`.
5. To undo, call `POST /api/payments/expenses/{id}/reverse` with `{ "date": "yyyy-MM-dd", "reason": "Typed twice" }` and an `Idempotency-Key` header. The expense stays; a second row has the same number and the opposite amount. An expense that is not in the journal yet is not undone (`409 payments.original_not_booked`). The rules for the date, the reason and a repeated undo are those of section 3.
6. `GET /api/payments/expenses?from=&to=&warehouseId=&category=&method=` lists the expenses, newest first, with the total of each category. Undone expenses cancel out in the totals.

Expenses are not in the payment list, its files or the day total.

The articles are the company's own list:

- Every company has the five above. They are not renamed (`400 payments.article_builtin`), but can be retired.
- An `Admin` adds one with `POST /api/payments/expense-articles` and `{ "name": "Tea" }`. A name is there once, whatever the case (`409 payments.article_exists`). The answer has the `code` to use as `category`.
- `PUT /api/payments/expense-articles/{id}` with `{ "name": "Tea", "active": false, "forShops": false }` renames, retires or brings back. Nothing is deleted. A retired article takes no new expense; its old ones stay in the list and the totals and can be undone.
- An expense keeps the name its article had that day. The totals show the name of now.
- The ledger posts an article the company added to the account of `expense_other`.

### 7. Record what the shop spent today, as a shop manager (API)

Role needed: `payments.shop_expense` (`Admin` or `Shop manager`; an ordinary `Sales` member does not have it). There is no screen yet. `Shop manager` is everything `Sales` may do plus this right. An `Admin` gives it in **Settings > Users and roles**, also as a second role.

1. An `Admin` opens articles for the shops: `forShops` `true` on the article. `salary` cannot be opened (`400 payments.article_not_for_shops`). Until then a shop manager has no article to choose.
2. The shop manager reads them with `GET /api/payments/shop-expenses/articles` and calls `POST /api/payments/shop-expenses` with `{ "category": "utilities", "amount": "12.50", "comment": "Light bulb" }` and an `Idempotency-Key` header. The date is today and the money is the till's cash; neither can be chosen. Any other article is `400 payments.category_invalid`.
3. The till is that of the member's own shop: the one the member is limited to, or the only active one of the company. A member limited to several names one in `warehouseId`. In a company with several shops, a member who is not limited has no own shop (`409 payments.own_shop_unknown`). An `Admin` limits a member with **Warehouses** on the row in **Settings > Users and roles**.
4. `GET /api/payments/shop-expenses` shows today's cash expenses of that shop on the open articles, whoever recorded them, and their undos. What the member recorded stays there with its undo, also when the article is closed or retired later that day. The undo of an earlier day's expense is not shown there, so it does not lower today's total. The full list and the undo stay with `Admin` and `Accountant`.

### Permanent project rule — no riba (no interest of any kind)

ErpCore contains no riba (no interest of any kind):

- Payments record principal settlements only (`src/Modules/Payments/ErpCore.Modules.Payments/Domain/Payment.cs`, `Infrastructure/ReceivableQuery.cs`: `outstanding = gross - credited - paid`, `paid` being net of refunds), and partial payments are interest-free principal reductions.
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
