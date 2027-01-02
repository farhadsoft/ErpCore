# Month end: the seven checks

## Purpose

At the end of a month seven figures are compared from two sides: **by the documents** and **by the journal**. This page says where each figure comes from and what to do when the two differ. All the steps up to closing the month are in [End of the month for the accountant](month-end.md). This is not accounting or tax advice.

You need the **Accountant** or **Admin** role.

## The Month end screen

The program from the version after 0.1.16 shows the seven checks on one page.

1. Open **Reports > Accounting > Month end**. The menu shows it to whoever may read the journal (`ledger.read`).
2. Choose the month with the two arrows. A future month cannot be chosen.
3. Read the line about the period: open, partly closed or closed, and the closing date if there is one. An administrator closes it under **Settings > Company**.
4. Read the table. Each check shows **By documents**, **By journal** and **Result**: **✓ Matches**, or **✕ Difference** with the amount.
5. To look into a figure, press the name of the check under **By documents**: its report or list opens. For checks 5 and 6, press one of the lists named under it. Press **Account …** under **By journal** to open the account card. A name is a link only if your role may open that screen. **Transfers and owner's money** is listed only for this month and last month.
6. Read **Before closing**: draft sales documents, draft stock documents and what is not in the journal. The drafts have links. The journal line has a link when something is missing.
7. **Check again** reads the figures once more. **Print** prints the page.

A dash means that the figure was not read: your role may not read it, or the read failed. A failed read shows a message and a button to try again. A row with a dash is not compared. It does not mean that the check agrees. Checks 5 to 7 need `payments.read` and `payments.out`.

To take a figure by hand, or to understand it, use the table below.

Code: `src/Web/erpcore-web/src/ledger/MonthEnd.tsx`; test: `src/Web/erpcore-web/src/App.monthEnd.test.tsx`.

## Which figure comes from where

In the examples the month is December and its last day is 31 December. Account numbers are those of the Azerbaijani chart.

| # | What is checked | By the documents | By the journal |
|---|---|---|---|
| 1 | Value of the stock on 31 December | **Reports > Stock balances**, **Settings…** > **As of** = 31 December, no warehouse or product filter: **Total**, value | 205, closing balance |
| 2 | What customers owe on 31 December | **Reports > Receivables**, **As of** = 31 December, no customer: **Total** | 211, closing balance |
| 3 | Sales of the month without VAT | **Reports > Sales analysis**, December, no customer or product: **Total**, **Net** (**Amount** if the company pays no VAT) | 601, credit minus debit of the month |
| 4 | VAT on the month's sales | The same report: **Total**, **VAT** | 521, credit minus debit of the month |
| 5 | Cash of the month | [The parts below](#5-and-6-the-parts-of-the-money) | 221, debit minus credit of the month |
| 6 | Bank and card money of the month | [The parts below](#5-and-6-the-parts-of-the-money) | 223, debit minus credit of the month |
| 7 | Money customers paid in advance on 31 December (orders and the old program) | **Sales > Payment receipts**, tab **Money on orders**, date = 31 December: total | 543, credit balance |

Take the journal figure from **Reports > Trial balance**:

- 1, 2 and 7: period with no start, end = 31 December. Column **Closing balance**.
- 3 to 6: December only. Column **Turnover**.

### 5 and 6: the parts of the money

| Part | Where | 5: cash | 6: bank and card |
|---|---|---|---|
| Customers' money | **Sales > Payment receipts**, period = the month, under the list | plus **Cash, whole period** | plus **Bank, whole period** and **Card, whole period** |
| Expenses | **Cash and bank > Expenses**, period = the month, by **Paid from** | minus **Till (cash)** | minus **Bank** |
| Payments to suppliers | **Cash and bank > Payments to suppliers**, period = the month, under the list | minus **Cash, whole period** | minus **Bank, whole period** |
| Opening money, if dated in the month | **Cash and bank > Opening money and debts** | plus the cash of each till | plus the **Bank** figure |
| Moves of money and the owner's money | **Cash and bank > Tills**, **All shops** (with one till there is no choice), **Moves and owner's money**, **Month** | **Change in the tills**, with its sign | **Change in the bank**, with its sign |

- Money given back, money on customer orders and undos are already counted, with their signs, in the totals of the lists.
- The row **Card, whole period** shows only when there is card money or **Card** is chosen.
- **Moves and owner's money** shows this month and last month only. Check 5 and 6 in time.

## When there is a difference

**Difference = by the documents minus by the journal.** A positive difference: the documents have more. A negative one: the journal has more. A check agrees only when the difference is zero.

For every check, go in this order:

1. For 5 and 6, check that you took all five parts. For the others, remove the filters and check the dates.
2. Open **Reports > Posting failures**. Both lists must be empty. If a document is there, remove the cause and press **Retry all**; if you do not see the button, tell the Admin.
3. Wait a little and read the figures again: a new document may still be on its way into the journal.
4. Open **Reports > Account card**, choose the account and the month. Compare it with the list of documents by date and amount. Find the line that has no partner.
5. Look for the cause in the table below.
6. If you cannot explain the difference, do not close the month. Send the Admin the month, the number of the check, the two figures and the difference. There is no screen for entering a journal entry by hand.

| # | Look here first |
|---|---|
| 1 | Stock counts posted before posting to the journal was added ([how to explain it](month-end.md#explaining-the-stock-difference-from-older-counts)). An invoice or credit note posted before 0.1.14 with an earlier date, across the month's boundary. |
| 2 | A payment or credit note dated before its invoice, across the month's boundary. |
| 3, 4 | An invoice or credit note not in the journal. An entry reversed through the API: the account card shows it. |
| 5, 6 | An expense, payment to a supplier, move of money, owner's money or opening money marked **Not in the journal yet** or **Posting failed**. In **Expenses** the line under the totals says how much such expenses are. Customers' payments and money given back have no such mark: open **Posting failures** and compare the list with the account card. |
| 7 | Money taken or given back on an order, or an advance from the old program, that is not in the journal. |

The full table of causes: [Where a difference comes from](month-end.md#where-a-difference-comes-from).

## Before you close the month

1. **Sales > Sales documents**, **Draft**: post the invoices and credit notes of the month.
2. In the **Warehouse** menu, look at the draft goods receipts and transfers. A receipt draft has the date it was saved with, a transfer draft the day it was last saved, and either can still change, so look at all of them. The **Month end** screen counts only those dated by the end of the chosen month.
3. **Posting failures** must be empty.
4. Do the seven checks once more, then [close the month](month-end.md#4-close-the-month) (**Admin**).

## Server reads (for the administrator and integrator)

| Request | What it gives | Permission |
|---|---|---|
| `GET /api/reporting/month-end?month=2026-12` | Checks 1 to 4 | `ledger.read` |
| `GET /api/payments/month-end?month=2026-12` | Checks 5 to 7 | `payments.read`, `payments.out` and `ledger.read` |
| `GET /api/sales/invoices/drafts/count?to=2026-12-31` | How many draft invoices and credit notes are dated up to that day | `sales.read` |
| `GET /api/inventory/documents/drafts/count` | How many draft goods receipts and transfers there are, of any date | `inventory.read` |

- Each check has `documents`, `journal`, `difference` and `matches`.
- Without `month`, the company's current month is read.
- The server adds the money up itself: every money row dated in the month, with moves of money, the owner's money and opening money. Card counts as bank.
- Check 1 also needs `reporting.stock` and `inventory.cost.read`, check 2 `reporting.receivables`, checks 3 and 4 `reporting.sales`. Without the permission the figures of that check are empty. An empty figure does not mean it agrees.
- The standard **Accountant** and **Admin** roles have all of these permissions.
- A member limited to some shops cannot use the two `month-end` reads. The draft counts give such a member their own share.
- With a document in another currency, the read of checks 1 to 4 can return an error instead of figures.

More: [API appendix](api-appendix.md).

## Related pages

- [End of the month for the accountant](month-end.md)
- [Reports](reports.md)
- [Posting reference](posting-reference.md)
- [Paying a supplier](supplier-payments.md)
