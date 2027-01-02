# Payments

## What it is for

The Payments module (`src/Modules/Payments/`) records payments against posted sales invoices and money given back to buyers, undoes a payment or a refund recorded by mistake, lists them, adds up the money of one day, records what the company spends (expenses), keeps the cash of each shop's till with the company's start date and opening money, takes money in advance on a customer order, and computes per-invoice receivable balances (`gross`, `credited`, `paid`, `outstanding`, `refundable`). Payment, refund and expense rows are append-only, and every amount on the wire is a decimal string (`PaymentsEndpoints.cs`, `PaymentAppendOnlyTests.cs`).

## Feature status

| Feature | Status | Evidence |
|---|---|---|
| Transactional `Idempotency-Key` on `POST /api/payments/payments` | DONE | `src/Kernel/ErpCore.Infrastructure/Idempotency/IdempotencyFilter.cs`, `IdempotencyStore.cs`, `IdempotencyRecorder.cs`, `src/Modules/Payments/ErpCore.Modules.Payments/Endpoints/PaymentsEndpoints.cs`, `Infrastructure/PaymentsService.cs`; `tests/ErpCore.IntegrationTests/Payments/IdempotencyTests.cs`, `tests/ErpCore.IntegrationTests/Idempotency/IdempotencyRouteTests.cs` (PR #151, GH #128) |
| Record a payment against a posted invoice (`POST /api/payments/payments`) | DONE | `PaymentsEndpoints.cs` (`PaymentsFlowTests.cs`, `ReceivableLockTests.cs`); screen: **Create based on > Payment receipt** on a posted invoice (`src/Web/erpcore-web/src/documents/PaymentDialog.tsx`, `DocumentActions.test.tsx`; PR #260), needs `payments.write` |
| Give money back to a buyer who is owed it (`POST /api/payments/refunds`), by cash, card or bank | DONE; screen: **Give money back** on a posted invoice (`documents/RefundDialog.tsx`, `RefundDialog.test.tsx`) | `PaymentsEndpoints.cs`, `PaymentsService.cs`, `Migrations/20261223013000_AddRefunds.cs`; `RefundTests.cs`, `RefundTillTests.cs`, `RefundLedgerTests.cs` (GH #95), needs `payments.refund` |
| Undo a payment recorded by mistake (`POST /api/payments/payments/{id}/reverse`) | DONE; screen: **Reverse** in **Sales > Payment receipts** (`journal/ReverseDialog.tsx`, `ReverseDialog.test.tsx`) | `PaymentsEndpoints.cs`, `PaymentsService.cs`, `Migrations/20261223190000_AddPaymentReversal.cs`; `PaymentUndoTests.cs`, `PaymentUndoDatabaseTests.cs`, `PaymentUndoMigrationTests.cs`, `RefundLedgerTests.cs` (GH #95), needs `payments.reverse` |
| Undo a refund recorded by mistake (`POST /api/payments/refunds/{id}/reverse`) | DONE; screen: **Reverse** in **Sales > Payment receipts** (`journal/ReverseDialog.tsx`, `ReverseDialog.test.tsx`) | `PaymentsEndpoints.cs`, `PaymentsService.cs`, `Migrations/20261223233000_AddRefundReversal.cs`; `RefundUndoTests.cs`, `RefundUndoDatabaseTests.cs`, `RefundUndoMigrationTests.cs`, `RefundLedgerTests.cs` (GH #95), needs `payments.reverse` |
| Read the money of one day, by method, person and till (`GET /api/payments/day-totals`) | DONE; screen: **Day total** in **Sales > Payment receipts** (`journal/DayTotal.tsx`, `DayTotal.test.tsx`) | `PaymentsEndpoints.cs`, `PaymentsService.DayTotalsAsync`, `Application/DayTotals.cs`; `DayTotalsTests.cs` (GH #95), needs `payments.read` |
| Close one shop's day: its till today and what it sold and is not paid (`GET /api/payments/day-totals/till`, `GET /api/payments/day-totals/unpaid`), and what several invoices owe (`GET /api/payments/receivables?invoiceId=`) | DONE; screen: **Day total** with one till chosen (`journal/ShopDay.tsx`, `ShopDay.test.tsx`) and the **Payment** column of the sales list (`journal/PaymentCell.tsx`) | `ShopDayEndpoints.cs`, `ShopDayQuery.cs`; `CashierDayTests.cs`, needs `payments.read`, the till also `payments.out` for a member without a warehouse limit |
| Print one till's day on A4 | DONE (on screen only; Firefox and Safari on paper and the button on a phone not tried); screen: **Print** on **Day total** (`journal/DayPrint.tsx`, `journal/readDaySheet.ts`) | `journal/DayPrint.test.tsx` (PR #1584); web only, reads the day-total, till, unpaid, receivables and employee endpoints, needs `payments.read` |
| Read which retail sales owe again (`GET /api/payments/unpaid-retail`) | DONE; screen: a line above **Reports > Receivables** and on **Day total** (`journal/UnpaidRetailSummary.tsx`, `UnpaidRetail.test.tsx`) | `PaymentsEndpoints.cs`, `Infrastructure/UnpaidRetailQuery.cs`; `UnpaidRetailTests.cs`, needs `payments.read` |
| Record an expense, undo a wrong one and list them (`POST /api/payments/expenses`, `POST /api/payments/expenses/{id}/reverse`, `GET /api/payments/expenses`) | DONE; screen: **Cash and bank > Expenses** (`expenses/ExpensesJournal.tsx`, `ExpenseDialog.tsx`, `ReverseExpense.tsx`, `ExpensesJournal.test.tsx`; PR #1219) | `ExpenseEndpoints.cs`, `ExpenseService.cs`, `Migrations/20261224190000_AddMoneyOut.cs`; `ExpenseTests.cs`, `ExpenseLedgerTests.cs`, `MoneyOutDatabaseTests.cs`, `MoneyOutMigrationTests.cs` (GH #81), needs `payments.out`, the undo `payments.reverse` |
| Keep the company's own list of what an expense is for (`GET/POST /api/payments/expense-articles`, `PUT /api/payments/expense-articles/{id}`) | DONE; screen: **Cash and bank > Expense articles** (`expenses/ExpenseArticles.tsx`, `ExpenseArticles.test.tsx`) | `ExpenseArticleEndpoints.cs`, `ExpenseArticleService.cs`, `Migrations/20261224230000_AddExpenseArticles.cs`; `ExpenseArticleTests.cs` (GH #81), needs `payments.articles` (`Admin`) to change, `payments.out` or `payments.articles` to read |
| See the cash in each till and its day (`GET /api/payments/tills`, `GET /api/payments/tills/today`) | DONE (not checked in a browser); screen: **Cash and bank > Tills** (`tills/Tills.tsx`, `Tills.test.tsx`) | `TillEndpoints.cs`, `TillService.cs`, `MoneyRows.cs`; `TillBalanceTests.cs` (GH #81), needs `payments.out` |
| Count the cash of a till, say once why it differs, list the counts (`POST/GET /api/payments/till-counts`, `POST /api/payments/till-counts/{id}/reason`) | DONE on the server; no screen yet |
| Set the company's start date, enter the opening cash and bank money, take a wrong figure back (`PUT /api/payments/openings/start-date`, `GET/POST /api/payments/openings`, `POST /api/payments/openings/{id}/reverse`) | DONE (not checked in a browser); screen: **Cash and bank > Opening money and debts** (`tills/OpeningMoney.tsx`, `OpeningMoney.test.tsx`) | `TillEndpoints.cs`, `OpeningService.cs`, `StartDates.cs`, `Migrations/20261225154953_AddMoneyOpenings.cs`; `OpeningMoneyTests.cs`, `MoneyOpeningMigrationTests.cs`, `ClosingDateLockTests.cs` (GH #81), needs `payments.opening` (`Admin`), `payments.out` to read |
| Move money between tills and the bank, record what the owner put in or took, undo and list both (`POST/GET /api/payments/transfers`, `POST /api/payments/transfers/{id}/reverse`, `POST/GET /api/payments/owner-money`, `POST /api/payments/owner-money/{id}/reverse`) | DONE: on screen under **Cash and bank > Tills** (**Move money**, **Owner's money**, **Moves and owner's money** with **Reverse**; not checked in a browser; [steps](#how-to-test-it-in-the-ui-moving-money-and-the-owners-money-pr-1336)); the tills count them | `tills/MoveMoneyDialog.tsx`, `OwnerMoneyDialog.tsx`, `MoneyMoves.tsx`, `MoneyMoves.test.tsx`; `MoneyMoveEndpoints.cs`, `MoneyMoveService.cs`, `Migrations/20261226054214_AddMoneyMoves.cs`; `MoneyMoveTests.cs`, `MoneyMoveLedgerTests.cs`, `MoneyOutDatabaseTests.cs`, `MoneyMoveMigrationTests.cs` (GH #81), needs `payments.out`, the undo `payments.reverse` too |
| See the debts to suppliers, pay one, enter the opening debts, undo both (`GET /api/payments/payables`, `GET /api/payments/payables/{supplierId}`, `POST/GET /api/payments/supplier-payments`, `POST /api/payments/supplier-payments/{id}/reverse`, `POST/GET /api/payments/supplier-opening-debts`, `POST /api/payments/supplier-opening-debts/{id}/reverse`) | DONE (not checked in a browser); not for a VAT payer; screens: **Purchases > Reports > Whom we owe**, **Cash and bank > Payments to suppliers** and **Opening money and debts** (`payables/Payables.tsx`, `PaySupplierDialog.tsx`, `PayAfterReceipt.tsx`, `SupplierPayments.tsx`, `OpeningSupplierDebts.tsx`); the tills count the payments | `SupplierPaymentEndpoints.cs`, `SupplierPaymentService.cs`, `SupplierOpeningDebtService.cs`, `Migrations/20261226095055_AddSupplierPayments.cs`; `SupplierPaymentTests.cs`, `SupplierPaymentLedgerTests.cs`, `SupplierPaymentMigrationTests.cs`, `MoneyOutDatabaseTests.cs` (GH #81), needs `payments.out` and `inventory.cost.read`, the undo `payments.reverse`, the opening debts `payments.opening` |
| Record what the own shop spent today, as a shop manager (`POST/GET /api/payments/shop-expenses`, `GET /api/payments/shop-expenses/articles`) | DONE; screen: **Cash and bank > Expenses**, the shop's own list (`expenses/ShopExpenses.tsx`, `ShopExpenses.test.tsx`) | `ExpenseEndpoints.cs`, `ExpenseService.cs`; `ShopExpenseTests.cs` (GH #81), needs `payments.shop_expense` |
| Take money in advance on a customer order, give it back, undo a wrong row, use it when the order's invoice is posted, take that back and read what is held (`GET/POST /api/payments/orders/{orderId}/advances`, `POST …/advances/refunds`, `POST /api/payments/advances/{id}/reverse`, `POST /api/payments/advance-applications/{id}/reverse`) | PARTIAL: taking, giving back, undoing and taking back from the invoice are on screen (**Money on this order** on a customer order, PR #1267; not checked in a browser); posting the invoice uses the money by itself; the receipt of money taken is printed from **Sales > Payment receipts** (`documents/readReceipt.ts`) | `OrderForm.tsx`, `OrderMoneyPanel.tsx`, `OrderMoneyDialog.tsx`, `OrderMoney.test.tsx`; `AdvanceEndpoints.cs`, `AdvanceService.cs`, `AdvanceApplier.cs`, `OrderPart.cs`, `Migrations/20261225120348_AddOrderAdvances.cs`; `OrderAdvanceTests.cs`, `OrderAdvanceInvoiceTests.cs`, `OrderAdvanceDatabaseTests.cs`, `OrderAdvanceMigrationTests.cs` (GH #72), needs `payments.write`, `payments.refund`, `payments.reverse`, `payments.read` |
| Name the employee who took or gave the money (`employeeId` on payments, refunds and expenses) | PARTIAL: API only; without it the user's own employee is stored | `PaymentsService.cs`, `ExpenseService.cs`; `ExpenseTests.cs` (GH #81) |
| List payments and read invoice receivable balance (`GET /api/payments/payments`, `GET /api/payments/receivables/{invoiceId}`) | PARTIAL | `PaymentsEndpoints.cs` (`PaymentsFlowTests.cs`); **Sales > Payment receipts** lists payments and money given back and undoes a wrong one, aged receivables are in **Reports**, and the payment window shows the open amount |

## User workflows

`Shop manager` may do everything `Sales` may; it is not repeated below where `Sales` is named. `Cashier` does what a cashier's day needs (reads, saves and posts sales, credits them, records payments and refunds) but cannot record a shop's expense in a company created from now on (that needs `Shop expenses` beside it), send an invoice or undo a payment.

### 1. Check what an invoice owes and record a payment (API)

Role needed: `payments.read` (`Admin`, `Accountant`, or `Sales`) to read; `payments.write` (`Admin`, `Accountant` or `Sales`) to record a payment (`StarterRoles.cs`, `PaymentsPermissions.cs`).

1. Call `GET /api/payments/receivables/{invoiceId}` (`payments.read`) to inspect `{ invoiceId, gross, credited, paid, outstanding, currency, refundable, latestDocumentDate }`. `paid` is what was paid less what was given back.
2. Call `POST /api/payments/payments` (`payments.write`) with `{ "invoiceId": "<guid>", "paymentDate": "yyyy-MM-dd", "method": "bank", "amount": "10.00" }` and an `Idempotency-Key` header (1–200 characters). `method` is `cash`, `card` or `bank`. Cash and card take an optional `warehouseId`, the till that took the money; without it the invoice's warehouse is used. `employeeId`, also optional, is an active employee of the company; without it your own is stored. If that one is no longer active and there are several to choose from, the answer is `400 payments.till_required`; a warehouse that cannot be used, or any `warehouseId` with `bank`, is `400 payments.till_invalid`.
   A wrong `amount` (more than two decimals, or not a number) is `400 payments.amount_format`. A `paymentDate` that cannot be read, or is missing where it is required, is `400 payments.date_invalid`. Both name the field in `errors`; when the amount is wrong and the date cannot be read, the code is `payments.amount_format` and both fields are named (PR #1545, `PaymentsEndpoints.cs`, `IPaymentsService.cs`).
3. Result: inside one database transaction (`PaymentsService.RecordAsync`), the service acquires the invoice receivable lock, verifies the payment does not exceed `outstanding` (`409 payments.exceeds_outstanding`), inserts the payment into `payments.payments`, writes the rendered `201 Created` response into `payments.idempotency_keys` (`IdempotencyRecorder.RecordAsync`), and flushes the Wolverine outbox message for the ledger.
4. The ledger side follows asynchronously from the published `PaymentRecorded`: `PostingRules` debits the account behind the payment's `method` role (`cash`, or `bank` for a card and a bank payment) and credits the account behind the chart's `receivables` role — both resolved from the company's own chart, never hardcoded (`src/Modules/Ledger/ErpCore.Modules.Ledger/Application/PostingRules.cs`). For a company created from `templates/charts-of-accounts/az.json` those roles are `cash` = **221 Kassa** and `bank` = **223 Bank hesablaşma hesabları** (since PR #178) with `receivables` = `211`, so a cash payment debits `221` and a bank payment debits `223`, each crediting `211` (`tests/ErpCore.IntegrationTests/Ledger/LedgerChartTemplateTests.cs`). The other templates map the same roles to their own codes: `pl.json` `100` / `120` / `200`, `de-skr03.json` `1000` / `1200` / `1400`, `ua.json` `301` / `311` / `361`.
5. Repeating the same `POST /api/payments/payments` with the same `Idempotency-Key` within 24 hours returns the original `201 Created` body with `Idempotent-Replay: true` without recording a second payment — even if the server crashed immediately after the transaction committed (`IdempotencyTests.cs`, `IdempotencyRouteTests.cs`). The stored answer is only for the user who sent the request: another user with the same key gets `409 idempotency.key_used`.
6. An overlapping retry sent while the first request still holds the session advisory lock receives `409 Conflict` (`idempotency.in_progress`); a key longer than 200 characters receives `400 Bad Request` (`idempotency.key_invalid`).
7. Call `GET /api/payments/payments?invoiceId=<guid>` (`payments.read`) to list recorded payments and refunds. Each row has `kind` (`payment` or `refund`, and `payment_undo` or `refund_undo` for an undo), `createdBy` and `warehouseId`; a refund's `amount` is negative. An undo is a row of its own with the opposite `amount` of the row it takes back (negative for a payment, positive for a refund), `reversesId` and `reason`; the row it takes back shows `reversedById`. Without `limit` the answer holds every row asked for. With `limit` (1-500) it comes in pages, newest first: pass the `Next-Cursor` response header back as `cursor`. **Sales > Payment receipts** asks for 50 rows at a time. `method` (`cash`, `card` or `bank`) keeps one method, in the list and in its download; another value is `400 payments.method_invalid`.
8. Call `GET /api/payments/payments/totals` (`payments.read`) with the same `invoiceId`, `openingDebtId`, `from`, `to` and `method` to add up every row they ask for, not one page: `{ currency, count, total, methods: [{ method, count, amount }] }`, one line each for `cash`, `card` and `bank`. Money given back and undone is taken off. `GET /api/payments/supplier-payments/totals` (`payments.out`; `from`, `to`, `supplierId`, `method`) does the same for payments to suppliers, with `cash` and `bank` (`PaymentPagesTests.cs`, `SupplierPaymentPagesTests.cs`). **Sales > Payment receipts** and **Cash and bank > Payments to suppliers** show these totals under the list, with a method filter (`journal/useMethodTotals.tsx`; `journal/Journals.test.tsx`, `payables/SupplierPayments.test.tsx`).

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

A sale to a shop's retail buyer is never on credit. The window warns that the invoice will be unpaid; after the undo the invoice says so and offers **Record payment** (to who may record payments), and the buyer's row in **Reports > Receivables** says **Unpaid retail sale**.

Above that report and on the **Day total** tab a line counts the unpaid retail sales, their amount and their invoices, each a link. It says what is owed now, whatever date is picked; a till picked in the day total keeps the sales of that shop. `GET /api/payments/unpaid-retail?warehouseId=` answers the same (`payments.read`; refused to a member limited to some shops).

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

Role needed: `payments.read` (`Admin`, `Accountant`, `Sales`, `Cashier` or `Shop manager`).

On screen: open **Sales > Payment receipts** and choose the **Day total** tab. It starts at the company's today; the arrows, the date box and **Today** change the date, and **Till** (shown when there is more than one warehouse and you may read them) keeps one till. The screen shows the figures by method with a total, the same by person and till, the entries of the date (50 at a time) and, apart from the total, those recorded that day for another date. Money on customer orders is in it with the order's number (a dash, for a member limited to some warehouses, when the order belongs to another one), and **Paid from advances** lists, outside the total, what invoices used of it that day. Names of other people need `audit.entries.read` (`Admin`, `Accountant`); without it you see **You** for your own lines and a dash for the rest. A member limited to some warehouses always has one own till chosen and cannot choose all of them. With one till chosen the screen also shows what should be in that till (today only; for limited members and members with `payments.out`) and what was sold on the date and is not paid, where a payment can be taken (end-user steps: [day total](../user/en/sales-documents.md#day-total)).

On paper (PR #1584): **Print** on **Day total** gives an A4 sheet of one till's day (`journal/DayPrint.tsx`). The figures are read again at each press (`journal/readDaySheet.ts`).

1. With all tills shown, **Print** only asks you to choose one. A company with one warehouse has nothing to choose.
2. The sheet names the shop and the cashier: the employee last chosen on this device, else your own employee record, else the start of your e-mail.
3. **Should be in the till**, all its lines, and the places for **Counted** and **Difference** are on it for today only, and only for limited members and members with `payments.out`.
4. It then shows the money by method, the invoices of the date that are not paid (amount, paid, left and any credit notes) and two places to sign.
5. If a needed read fails, nothing is printed and the screen says so. **Ctrl+P** still prints the screen itself.

By the API:


1. Call `GET /api/payments/day-totals?date=yyyy-MM-dd`. Without `date` you get the company's today; a date that cannot be read, or outside the years 2000 to 2100, is `400 payments.date_invalid`.
2. `cash`, `card` and `bank` each show `in` (payments), `back` (refunds), `undone` (how many undos carry this date and what they add; negative for undone payments) and `result` = `in` − `back` + `undone`. A payment that was undone stays in `in` on its own date.
3. `people` splits the same money by who recorded it and at which till. An undo counts for the person who undid.
4. `rows` are the payments, refunds and undos of the date. `otherDate` are those entered during that day but dated another day; they are in no total here, but in the total of their own date.
5. Add `warehouseId` to see one till. It goes by the till that took or gave the money, not by the invoice's warehouse. Rows without a till show only when you leave `warehouseId` out. A member limited to some warehouses must name an own `warehouseId`, else `403 access.out_of_scope`.
6. `GET /api/payments/day-totals/till?warehouseId=` answers what should be in one shop's till today. A member without a warehouse limit also needs `payments.out`.
7. `GET /api/payments/day-totals/unpaid?warehouseId=&date=` lists that shop's posted invoices of the date that owe money now, with what is left in each currency.
8. `GET /api/payments/receivables?invoiceId=&invoiceId=` answers what several invoices owe, at most 100 in one call (`400 payments.too_many_invoices`). Invoices outside the member's warehouses are left out.

This is what was recorded for the date, not the cash in the drawer: it has no opening balance and leaves expenses out. The cash in a till is under **Cash and bank > Tills** (section 9).

### 6. Record an expense and undo a wrong one

Role needed: `payments.out` (`Admin` or `Accountant`) to record and list; `payments.out` and `payments.reverse` together (`Admin` or `Accountant`) to undo. In a company created before this version, `Accountant` does not have `payments.out`: only `Admin` does.

On screen (end-user steps: [expenses](../user/en/expenses.md)): **Cash and bank > Expenses**, **+ Record expense**; **Reverse** on the row takes a wrong one back. The articles are under **Cash and bank > Expense articles**.

By the API:

1. Call `POST /api/payments/expenses` with `{ "date": "yyyy-MM-dd", "category": "transport", "method": "cash", "amount": "12.50", "warehouseId": "<guid>", "comment": "Taxi to the market" }` and an `Idempotency-Key` header; without the header the answer is `400 payments.key_required`. `category` is the code of an active article: `rent`, `salary`, `transport`, `utilities`, `other` or one the company added (`400 payments.category_invalid`, `409 payments.article_retired`); `method` is `cash` or `bank`.
2. Cash leaves the till of one shop: `warehouseId` names it, and may be left out when the company has one active warehouse or none (`400 payments.till_required`, `400 payments.till_invalid`). Money from the bank has no shop, so `warehouseId` is refused with `bank`. A member limited to some shops can use only the tills of those shops, not the bank.
3. `date` is not after the company's today (`400 payments.date_future`) and not in a closed period (`400 identity.period_closed`).
4. The expense gets a number, `XR/2026/0001`. The ledger debits the account of `expense_transport` or `expense_other` and credits `cash` or `bank`, for the whole amount: see the [posting reference](../user/en/posting-reference.md#expense). `books` in the list says `posted`, `pending` or `failed`.
5. To undo, call `POST /api/payments/expenses/{id}/reverse` with `{ "date": "yyyy-MM-dd", "reason": "Typed twice" }` and an `Idempotency-Key` header. The expense stays; a second row has the same number and the opposite amount. An expense that is not in the journal yet is not undone (`409 payments.original_not_booked`). The rules for the date, the reason and a repeated undo are those of section 3.
6. `GET /api/payments/expenses?from=&to=&warehouseId=&category=&method=` lists the expenses, newest first, with the total of each category. Undone expenses cancel out in the totals.

Expenses are not in the payment list, its files or the day total.

The articles are the company's own list:

- Every company has the five above. They are not renamed (`400 payments.article_builtin`), but can be retired.
- Sign-up creates the five with `transport`, `utilities` and `other` open for the shops (`forShops`). `rent` and `salary` start closed. A company signed up before this has all five closed until an `Admin` opens one.
- An `Admin` adds one with `POST /api/payments/expense-articles` and `{ "name": "Tea" }`. A name is there once, whatever the case (`409 payments.article_exists`). The answer has the `code` to use as `category`.
- `PUT /api/payments/expense-articles/{id}` with `{ "name": "Tea", "active": false, "forShops": false }` renames, retires or brings back. Nothing is deleted. A retired article takes no new expense; its old ones stay in the list and the totals and can be undone.
- An expense keeps the name its article had that day. The totals show the name of now.
- The ledger posts an article the company added to the account of `expense_other`.

### 7. Record what the shop spent today, as a shop manager

Role needed: `payments.shop_expense` (`Admin`, `Shop manager` or `Shop expenses`; an ordinary `Sales` or `Cashier` member does not have it). On screen the shop manager opens **Cash and bank > Expenses** and sees only today's cash expenses of the own shop; there is no undo there (`navigation.ts`, `expenses/ShopExpenses.tsx`). `Shop manager` is everything `Sales` may do plus this right; `Shop expenses` is this right alone. An `Admin` gives either in **Settings > Users and roles**, also as a second role.

**Cash a limited member may pay out.** A member limited to warehouses, without `payments.reverse`, cannot pay more cash out of a till than the program says is in it: a shop expense, an expense, a refund, an order advance given back, a transfer or money to the owner is refused with `409 payments.till_not_enough` (`Infrastructure/TillCover.cs`). What the till holds is named only to a member with `payments.read`. Commands on one till wait for each other until they commit, so two at once cannot both be paid from the same money. Only cash recorded in ErpCore counts: without the till's opening cash the program holds less than the drawer.

1. A new company has `transport`, `utilities` and `other` open already. An `Admin` opens or closes others: `forShops` on the article. `salary` cannot be opened (`400 payments.article_not_for_shops`). With no article open, a shop manager has none to choose.
2. The shop manager reads them with `GET /api/payments/shop-expenses/articles` and calls `POST /api/payments/shop-expenses` with `{ "category": "utilities", "amount": "12.50", "comment": "Light bulb" }` and an `Idempotency-Key` header. The date is today and the money is the till's cash; neither can be chosen. Any other article is `400 payments.category_invalid`.
3. The till is that of the member's own shop: the one the member is limited to, or the only active one of the company. A member limited to several names one in `warehouseId`. In a company with several shops, a member who is not limited has no own shop (`409 payments.own_shop_unknown`). An `Admin` limits a member with **Warehouses** on the row in **Settings > Users and roles**.
4. `GET /api/payments/shop-expenses` shows today's cash expenses of that shop on the open articles, whoever recorded them, and their undos. What the member recorded stays there with its undo, also when the article is closed or retired later that day. The undo of an earlier day's expense is not shown there, so it does not lower today's total. The full list and the undo stay with `Admin` and `Accountant`.

### 8. Money in advance on a customer order

It works only for a company that is not a VAT payer, and only when the chart has an account for the role `customer_advances`. Of the chart templates only `templates/charts-of-accounts/az.json` names one (543). That account is marked "accountant to confirm" in the posting reference: until the accountant says it is right, take no real advance.

On screen (end-user steps: [money on a customer order](../user/en/sales-documents.md#money-on-a-customer-order)):

1. Open a saved customer order with a warehouse. **Create based on > Payment receipt** takes money (`payments.write` and `payments.read`). The button is offered while the server says more can be taken (`OrderForm.tsx`). It can still be offered when the chart has no account for advances; **Save** is then refused. It is not offered for a VAT payer.
2. **Money on this order** (`payments.read`) lists what was taken, given back and undone. **Give money back** needs `payments.refund` (more cash than is left of the cash taken on the order also `payments.reverse`, else `409 payments.cash_above_taken`; `OrderMoneyQuery.CashAsync`), **Reverse** needs `payments.reverse`. It also lists each use on an invoice, with the invoice's number; **Take back** on that row needs `payments.reverse` and is not on a row already taken back (`OrderMoneyPanel.tsx`, `OrderMoney.test.tsx`; not checked in a browser).
3. Make the invoice from the order and post it (`sales.post`). Posting uses the held money by itself, for the ordered goods the invoice sells, at no more than the order's prices (`AdvanceApplier.cs`, `OrderPart.cs`, `OrderAdvanceInvoiceTests.cs`). Nobody chooses an amount. The rest is owed and is paid the ordinary way.
4. While money is held, posting an invoice of the order for another customer or from another warehouse is refused (`409 sales.order_advance_customer_mismatch`, `409 sales.order_advance_other_shop`).
5. While money is on the order, it keeps its prices for members with a selling limit. The first money checks them against whoever takes it. See [Sales, an order with money keeps its prices](sales.md#17-an-order-with-money-keeps-its-prices-pr-1289).
6. **Sales > Payment receipts** (`payments.read`) lists the money of orders among the payments; its tab **Money on orders** lists the orders that hold money at the end of a day (`GET /api/payments/advances/held`, `HeldMoney.tsx`, `AdvanceRegister.cs`, `OrderAdvanceListTests.cs`).

7. A draft invoice made from an order returns `advanceToApply` and `toPay` to a caller with `payments.read`. The invoice form shows them as **From money held on the order** and **To pay** (`InvoiceForm.tsx`). The **Sell** window of the order shows the same two for the ticked lines, and **Stays held on the order** (`SellSums.tsx`; `OrderMoney.test.tsx`, `InvoiceMoney.test.tsx`; not checked in a browser).
8. **Take back** calls `POST /api/payments/advance-applications/{id}/reverse` (`payments.reverse`, `{reason}`, `Idempotency-Key`), which takes a used amount back to the order, once. It is refused while money given back on the invoice rests on it, and for an order marked for deletion.

### 9. Start with the money you have, and read the tills

Role needed: `payments.opening` (`Admin`) to set the date and the figures and to take one back; `payments.out` (`Admin`, and `Accountant` in a company created after that right came) to read. A member limited to some shops gets `403 access.out_of_scope` on every `/openings` route, reading too (`TillEndpoints.cs`). The steps on screen are in the [guide](../user/en/tills.md): **Cash and bank > Opening money and debts** and **Cash and bank > Tills**.

By the API:

1. `PUT /api/payments/openings/start-date` with `{ "date": "yyyy-MM-dd" }`: the company keeps its bank and card money, its cash of no shop and its goods receipts here from the start of that day. The date is not after today. It is refused while one of them is dated earlier (`409 payments.start_has_earlier_rows`, with `earliest`), and it cannot be moved while an opening figure relies on it (`409 payments.start_date_in_use`).
2. `POST /api/payments/openings` with `{ "method": "cash", "amount": "150.00", "warehouseId": "<guid>", "date": "yyyy-MM-dd" }` and an `Idempotency-Key` header: the cash of that till at the start of the day. `method` is `cash` or `bank`; the amount is zero or more. The start date comes first (`409 payments.start_date_missing`). A till may start later than the company, not earlier. The bank takes no shop and the company's date. A second figure for the same till or for the bank is `409 payments.opening_exists`.
3. A figure above zero is booked against the account of the role `opening_balance`: debit cash or bank, credit that account (`PostingRules.cs`, `ChartProvisioner.cs`). It is `000` in the Azerbaijani, Ukrainian and Polish templates and `9000` in the German one (`templates/charts-of-accounts/`). Where the company already uses that code for another account, the figure shows **Posting failed** and cannot be reversed yet. Map the role to an active account with `PUT /api/ledger/roles/opening_balance` `{ "accountCode": "…" }` (add the account first if none fits), then call `POST /api/ledger/posting-failures/retry`. Both need `ledger.manage`. A figure of zero books nothing.
4. A wrong figure: `POST /api/payments/openings/{id}/reverse` with `{ "reason": "Counted wrong" }` and an `Idempotency-Key` header. There is no date: the opposite row takes the figure's own date. A figure above zero is refused until it is in the journal (`409 payments.original_not_booked`); a figure of zero can be reversed at once. The reversal is also refused while its date is in a closed period (`400 identity.period_closed`). Then enter the figure again.
5. From then on a write dated before the start is `400 payments.before_start_date`. Cash of a till follows that till's own start day (`StartDates.cs`). A till without an opening figure has no start day yet, so its cash is not refused, even if dated before the company's start date. A posted goods receipt dated before the company's start date is refused with the same code (`StockPostingService.cs`). A company without a start date works as before.
6. `GET /api/payments/tills`: one row per till with its balance: the opening cash plus cash payments and advances, less money given back, expenses and payments to suppliers, with transfers and the owner's money, and with every undo. `total` equals `bookBalance`, the cash account of the ledger, once every row is posted and nobody posted to that account by hand. A member limited to some shops gets their own tills and `null` for both.
7. `GET /api/payments/tills/today?warehouseId=<guid>` (or `noShop=true` for cash without a shop): today's `start`, `sales`, `returned`, `advancesIn`, `advancesBack`, `expenses`, `supplierPayments`, `transfers`, `ownerMoney`, `now`, and what is still `waiting` for the journal (`TillEndpoints.cs`).

A till below zero is shown with a warning; nothing is blocked (`Tills.tsx`).

### 10. Pay a supplier

On screen: [Whom we owe, and paying a supplier](../user/en/supplier-payments.md), with a UI test. The steps below are the same work through the API.

Roles needed: `payments.out` and `inventory.cost.read` to see the debts and pay, `payments.reverse` too to undo, `payments.opening` for the opening debts. A member limited to some shops gets `403 access.out_of_scope`. A company that is a VAT payer gets `409 payments.supplier_debts_vat_payer`.

1. Once, after the start date is set: `POST /api/payments/supplier-opening-debts` with `{ "lines": [{ "supplierId": "<guid>", "amount": "100.00" }] }`: what each supplier was owed on that day. One per supplier. A wrong one is taken back with `POST …/{id}/reverse` `{ "reason": "Typed wrong" }`, unless a payment covers part of it (`409 payments.supplier_debt_paid`).
2. `GET /api/payments/payables` lists whom the company owes, the oldest debt first: the opening debts and the posted goods receipts, less the payments. `GET /api/payments/payables/{supplierId}` shows each debt and what is paid of it.
3. `POST /api/payments/supplier-payments` with `{ "supplierId": "<guid>", "date": "yyyy-MM-dd", "method": "cash", "warehouseId": "<guid>", "amount": "50.00", "owed": "100.00" }`. `owed` is the debt you saw: if it changed meanwhile, nothing is paid (`409 payments.debt_changed`). More than is owed now, or was owed on that date or on the day of a later payment, is `409 payments.exceeds_outstanding`. The payment closes the oldest debt first (`SupplierDebts.cs`).
4. A wrong payment: `POST /api/payments/supplier-payments/{id}/reverse` with `{ "date": "yyyy-MM-dd", "reason": "Paid twice" }`. The debt is back.

All four `POST` routes need an `Idempotency-Key` header. The entries are in the [posting reference](../user/en/posting-reference.md#payment-to-a-supplier-and-the-opening-debt).

### 11. Pay an old debt of a customer

An old debt is what a customer already owed on the company's start date.

On screen: open **Opening money and debts**, or the customer's card (block **Old debts**), and press **Take payment** on the debt. The window is the one for paying an invoice, with what is left already filled in.

By the API:

1. Call `GET /api/payments/opening-debts?customerId=<guid>` (`payments.read`). `remaining` is what is still owed on each debt.
2. Call `POST /api/payments/payments` (`payments.write`) with `{ "openingDebtId": "<guid>", "paymentDate": "yyyy-MM-dd", "method": "cash", "amount": "10.00" }` and an `Idempotency-Key` header. Send no `invoiceId`. `method`, `warehouseId` (the till) and `employeeId` work as for a payment of an invoice. The date is from the start date to today (also for cash of a till with no opening figure), and the amount is at most `remaining`.
3. A payment recorded by mistake is undone at `POST /api/payments/payments/{id}/reverse`. A debt can be taken back only when its payments are undone.
4. A member limited to some warehouses cannot record such a payment. They see and undo those whose till is in their warehouses.

**Result:** the payment is in the payment list, its file and the day total under the old document number and the customer; cash counts in the till; the receivables report owes that much less.

### 11a. Enter what customers had paid in advance before the start

Role needed: `payments.opening` (`Admin`) to write, `payments.read` to list. A member limited to some shops gets `403 access.out_of_scope`. Steps on screen: [advances from the old program](../user/en/old-debts.md#advances-customers-paid-before-you-started). No real figures before the accountant confirms the accounts.

1. `POST /api/payments/opening-advances` with `{ "lines": [{ "customerId": "<guid>", "amount": "120.50", "number": "AV-17", "documentDate": "yyyy-MM-dd" }] }` and an `Idempotency-Key` header. `number` and `documentDate` are optional. The chart needs an account for `customer_advances` (`409 payments.opening_advance_no_account`), and the company the same things as for an old debt.
2. The ledger debits `opening_balance` and credits `customer_advances` on the start date. No till, bank or day total changes (`OpeningAdvanceService.cs`, `PostingRules.cs`).
3. `GET /api/payments/opening-advances` lists the standing ones; `GET /api/payments/advances/held` has them in `openingAdvances` and in `total`.
4. A wrong one: `POST /api/payments/opening-advances/{id}/reverse` with `{ "reason": "Typed wrong" }`, once it is in the journal and while no invoice uses it and none of it was given back (`409 payments.opening_advance_in_use`).
5. Pay an invoice of the same customer from it (`payments.reverse`): `POST /api/payments/opening-advances/{id}/uses` with `{ "invoiceId": "<guid>", "amount": "40.00" }` and an `Idempotency-Key` header. The ledger debits `customer_advances` and credits `receivables`; no till, bank or day total changes (`OpeningAdvanceUses.cs`). `left` and `uses` in step 3 show the rest.
6. Give money of it back to the customer (`payments.refund`, cash also `payments.reverse`): `POST /api/payments/opening-advances/{id}/refunds` with `{ "method": "bank", "amount": "30.00", "reason": "Customer left" }` and an `Idempotency-Key` header. The ledger debits `customer_advances` and credits the till or the bank, and the day total counts it (`OpeningAdvanceGiveBacks.cs`). `giveBacks` in step 3 lists it; `POST /api/payments/advances/{id}/reverse` with a `reason` undoes it.
6. Take that back: `POST /api/payments/advance-applications/{useId}/reverse` with a `reason`.

### 12. Take a customer's whole debt

On screen: the customer's card says **The customer owes** with one sum over the invoices of all shops and the old debts, and **Take payment** opens a window that pays the oldest document first. User steps: [take a customer's whole debt](../user/en/old-debts.md#take-a-customers-whole-debt-as-one-sum).

By the API:

1. `GET /api/payments/customers/{id}/debt` (`payments.read`): `total` is everything left to pay, `here` what you may take, `rows` what `here` is made of, oldest first. `retailBuyer` is true for a shop's retail buyer, whose `here` is `0.00`.
2. `POST /api/payments/customers/{id}/payment` (`payments.write`, `Idempotency-Key` header) with `{ "method": "cash", "amount": "150.00" }`; add `warehouseId` to name the till. There is no date: the company's today. The answer lists one payment for each document paid. All or nothing.
3. Refusals: `409 payments.exceeds_customer_debt` (more than `here`), `409 payments.retail_buyer_by_invoice`, `409 payments.customer_bank_not_here` (a member limited to shops asks for `bank`).
4. A wrong payment is undone like any other, one by one: `POST /api/payments/payments/{id}/reverse`.
5. For the receipt, `GET /api/payments/payments/{id}/take` (`payments.read`) takes any payment of the take and answers with `documents` (those still standing), their sum `amount`, `customerName` and `stillOwed`, what the customer has left to pay in all.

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

## How to test it in the UI (tills and opening money, PR #1295)

On a local test copy: `scripts/local-up.sh --reset --seed --locale az` (this drops the local database). Sign in as `admin@demo.example.com` / `Demo!Passw0rd#1` and choose **EN** in the top bar.

1. **Cash and bank > Opening money and debts**. Choose today as the **Start date** and press **Save**. **Expected:** it is refused, because the demo has earlier bank payments, and the message names a day. Choose that day and press **Save**. **Expected:** the start date is shown, with a field for each till and one for the bank.
2. In the row of the second warehouse, **Nümayiş salonu** (it has no demo cash), keep the date, type `100` and press **Save**. **Expected:** the figure with its date. **Reverse** appears once the figure is in the journal.
3. **Cash and bank > Tills**, choose that warehouse. **Expected:** under **Till today**, **Start of the day** is 100.00.
4. Note the amount under **In the till**. Press **+ Record expense**, choose what it was spent on, type `10`, leave it paid from the till, and press **Save**. **Expected:** **In the till** is 10.00 less, and the expense is under **Cash expenses of this till this month**.
5. **Reports > Account card**, account 000, with a period that begins on the start date. **Expected:** the opening cash of 100.00.

Written from the code. These steps were not clicked through.

## How to test it in the UI (money in advance, PRs #1267 and #1272)

On a test copy only. Run `scripts/local-up.sh --reset --seed --locale az` (this drops the local database) and sign in as `admin@demo.example.com` / `Demo!Passw0rd#1`.

1. **Settings > Company**, tab **Tax**, card **VAT registration**, **Change status**: **Not a VAT payer**, from today.
2. **Sales > Customer orders** > **Create**. Choose a customer, a warehouse and a product with a price, total above 100. **Save**.
3. **Create based on** > **Payment receipt**. Enter `100.00` and press **Save**. **Expected:** **Money on this order** shows 100.00 held and one row.
4. **Create based on** > **Sales invoice**, then **Post**. **Expected:** the invoice is posted. A warehouse without enough stock refuses it, and the money stays on the order.
5. On the posted invoice choose **Create based on** > **Payment receipt**. **Expected:** the amount still to be paid is the invoice total less 100.00. Close without saving.
6. Open the order again. **Expected:** nothing is held. A row **Used on invoice** with the invoice's number shows the 100.00 taken from it.
7. **Reports > Account card**, account 543. **Expected:** 100.00 received and 100.00 used.
8. **Sales > Payment receipts**. **Expected:** the entry of step 3 shows the order's number. In **Day total** it is in **Money in**, and **Paid from advances** shows 100.00. In **Money on orders** the order is gone.

Written from the code. These steps were not clicked through.

## How to test it in the UI (moving money and the owner's money, PR #1336)

Not checked in a browser. Needs `payments.out` (the **Tills** screen) and, for **Reverse**, `payments.reverse`. The words are those of `locales/en.json` (`move.*`, `ownerMoney.*`).

1. Open **Cash and bank > Tills**, choose a shop and press **Move money**. **Expected:** **From** is that till and **To** is the bank. Under the fields the window shows what each till in the move holds now and, once you type an amount, **after**. The bank's balance is not shown.
2. Type more than the till holds. **Expected:** the warning "the till will be below zero. You can still record it." The button stays on.
3. Choose the same place for **From** and **To**. **Expected:** after you press **Move**, the refusal "Choose two different places" (`refusal.payments.transfer_same_place`).
4. Type a smaller amount and press **Move**. **Expected:** "Recorded." with a number `PK/…`. The list **Moves and owner's money** under the till has the row (`GET /api/payments/transfers`).
5. Press **Owner's money**, choose **Took out**, choose the till, type an amount and save. **Expected:** a row with a number `SP/…` (the list reads `GET /api/payments/owner-money`).
6. Press **Reverse** on that row (it shows once the record is in the books; reload if it is not there yet), choose a date, write a reason. **Expected:** a second row with the same number and the till back where it was. **Reverse** is not on a row already reversed or on an undo row.
7. Choose **All shops**. **Expected:** **Change in the tills** and **Change in the bank** add up the month. Month-end checks 5 and 6 use them ([month end](../user/en/month-end.md)).
8. Sign in as a member limited to one shop. **Expected:** only that shop's till. In **Move money** they give from their own till; **To** still lists other shops' tills, and the bank is not offered. They can reverse the owner's money record of their own till (with `payments.reverse`), but no move (`MoneyMoves.tsx` `canReverse`; `MoneyMoveService.ReverseAsync`).

## How to test it in the UI (refusal messages, PR #1545)

These steps are written from the code and have not been clicked through.

1. Open a posted invoice with money still to be paid. Press **Create based on > Payment receipt**.
2. Type the amount `25.961` and press **Save**. **Expected:** "The payment was not recorded: Enter the amount as a number with at most two decimal places, for example 10.50." Nothing is recorded.
3. Open **Sales > Sales by product**. Stop the API, then change the period. **Expected:** "The report could not be loaded: The server did not answer." **Sales > Income by product** says the same (`reporting/failureReason.ts`).

The third change of PR #1545 has no easy screen test: a price lookup that names a price list which is not there now gets a translated sentence that says to choose another one (`sales.price_list_not_found`, `SalesService.cs`, `locales/en.json`).

## How to test it in the UI (printed day total, PR #1584)

These steps are written from the code and have not been clicked through.

1. As `Admin`, in a company with two warehouses, open **Sales > Payment receipts > Day total** and press **Print** with all tills shown. **Expected:** "Not printed: the sheet is for one till." and no print window.
2. Choose a till and press **Print**. **Expected:** an A4 sheet titled "Till: day total" with the till, the cashier, **Cash**, the methods, the unpaid invoices, **Counted**, **Difference** and two places to sign.
3. Go one day back and press **Print**. **Expected:** no cash part and no **Counted** or **Difference**.
4. As a `Cashier` limited to one shop, press **Print**. **Expected:** that shop's sheet, with the cash part.

## Filter the payment list (API)

Merged in PR #235.

1. Call `GET /api/payments/payments` with optional `invoiceId`, `from` and `to` (payment date, `yyyy-MM-dd`, inclusive) (`PaymentsEndpoints.cs`). Role needed: the same as the existing list route.
2. Result: payments come **newest first** — by payment date, then by creation time (`PaymentsService.cs`). Without `limit` the route returns the whole filtered list; with `limit` (1-500) it comes in pages, the next one named by the `Next-Cursor` response header, which is passed back as `cursor`.
3. Not built: `q` and the customer name on payment rows (needs a locked Contracts change, per the PR body).

## Download the list as CSV or XLSX (PR #287; buttons: PR #297)

1. Call `GET /api/payments/payments/export` (`payments.read`) with the list's filters and `format=csv` or `format=xlsx`.
2. You also need `reporting.export` (starter roles: Admin and Accountant).
3. Result: a file of the payments, and one audit entry. 100,000 rows or more answers `413 reporting.export_too_large`.

On screen: the **CSV** and **XLSX** buttons of **Payment receipts** (period) (`components/ListExportLinks.tsx`). How to test: sign in as Admin, open one of these lists, press **CSV**; expected: a file downloads. A Sales or Warehouse user sees no buttons. Details: [API appendix](../user/en/api-appendix.md#download-lists-csv--xlsx). Tests: `tests/ErpCore.IntegrationTests/Reporting/ListExportTests.cs`.

## Limits and known gaps

- **The payment receipt is offered in some places only:** the line with **Print receipt** follows a payment taken on the invoice, a counter sale or **Post and take payment** posted with **Post**, a payment on an old debt, and a payment of a customer's debt, one receipt for all the documents it paid (`documents/PaidNotice.tsx`, `InvoiceForm.tsx`, `CustomerDebtSum.tsx`, `CustomerDebts.tsx`, `OpeningDebts.tsx`). **Post and close** closes the invoice first, and paying from the invoice list and money on an order show no such line: print from **Sales > Payment receipts** (`journal/RegisterJournals.tsx`). User steps: [print a payment receipt](../user/en/sales-documents.md#print-a-payment-receipt).
- **Payment on screen is per invoice:** record it with **Create based on > Payment receipt** on a posted invoice (PR #260); **Sales > Payment receipts** cannot create one. A payment on an old debt is taken with **Take payment** ([old debts](../user/en/old-debts.md)), and all a customer owes can be taken as one sum from their card.
- **Cash and bank is not complete:** it has **Tills**, **Expenses**, **Payments to suppliers**, **Opening money and debts** and **Expense articles**. Cash receipts and payments, bank statements, cash desks, bank accounts and cash flow have no screen, so they are not in the menu (`navigation.ts`). Moving money between tills and the bank and the owner's own money are on **Tills** (buttons **Move money** and **Owner's money**, `MoveMoneyDialog.tsx`, `OwnerMoneyDialog.tsx`); the list under the till shows this month and last month only (`MoneyMoves.tsx`).
- **A till with cash from before the company's start date:** its opening figure is refused (`409 payments.till_earlier_than_company`). Undo that cash with a date before the day the till starts. If it was already undone with a later date, start the till on a day after that date: today at the latest, so after an undo dated today, from tomorrow (`MoneyRows.StandingBefore`, `OpeningService.cs`).
- **New advances only on an order, and no per-company account choice:** advances from the old program are entered once, at the start (11a). A payment applies to a single posted invoice or a single old debt. Money taken before the invoice belongs to one customer order, only in a company that is not a VAT payer. Posting an invoice of that order uses it, for the ordered goods and at no more than the order's prices (GH #72). **Money on this order** lists each use with the invoice's number, and **Take back** takes it back (`OrderMoneyPanel.tsx`, `payments.reverse`). The account a payment lands in is not chosen on the payment: it comes from the company's chart roles, which for an Azerbaijani company created from `templates/charts-of-accounts/az.json` have been `cash` = **221 Kassa** and `bank` = **223 Bank hesablaşma hesabları** since PR #178 (GH #175, closed). Letting a company pick its own bank or cash account is still GH #95, and that template is still marked `draft – needs accountant review` (GH #41).
- **Idempotency follow-ups:** payload fingerprinting on reused keys, transient refusal replay, and path case normalisation are tracked in GH #147; PostgreSQL TCP keepalives in deploy are tracked in GH #148. Legacy rows in `payments.idempotency_keys` with `body IS NULL` remain `409 idempotency.in_progress` until cleared by an operator (`IdempotencyStore.cs`).
