# Key figures

## Purpose

See the company's state on one screen: the sales of a month and of the month before, open and overdue receivables, the stock value, the sales of the last twelve months, what needs attention, the largest customers, and what each shop sold and took today. The screenshots were taken on the **demo company "Nümunə Ticarət MMC"** (currency **AZN**, VAT 18%): the demo documents live in that company; a new company with no documents shows zero sales.

**Language note:** the navigation and the screen follow the chosen interface language. The screenshots show the Azerbaijani screen.

## Prerequisites

- Permission: `reporting.dashboard`. Admin, Accountant, Sales and Shop manager have it.
- The cards depend on separate permissions: the sales cards on `reporting.sales`, the receivables cards on `reporting.receivables`, the stock cards on `reporting.stock` (and the stock value card also on `inventory.cost.read`). In "Today by shop" the sales need `reporting.sales` and the money `payments.read`. A card whose permission you lack is **not shown at all** — the server decides.
- The data belongs to the selected company (the company menu in the top bar).

## Steps

1. **Open Reports > Key figures** (under **Overview**). **Home** lists the sections and functions and shows only today by shop ([navigation](navigation.md)). The heading is "Key figures". Beside it are **Period** (this month and the eleven before it; a past month is read as of its last day), **Refresh**, and the line "As of <date> · AZN" with the time of the last update. In an Admin session all parts are visible:
   - four cards: the sales of the chosen month and of the month before (without VAT), "Open receivables" with the overdue part, and "Stock value" with the number of products out of stock (products that moved and now hold nothing; where the company keeps stock states, products with nothing left that can be sold);
   - "Sales, last 12 months": a bar chart of posted documents without VAT, negative months in a different colour. "Show as table" gives the same figures as a table. On a phone the chart is replaced by twelve rows, one per month, each with a bar and the figure;
   - "Needs attention": draft invoices not posted and operations missing from the journal, each leading to its screen;
   - "Top customers": the five largest by sales in the chosen month, with their share, and one line for the others;
   - "Today by shop": for each shop with sales or money today, "Sales with VAT" (posted invoices dated today, less credit notes) and "Money received" (payments and order money taken today, less what was given back or undone). The money is the same as in the [day total](sales-documents.md#day-total) of that shop's till: money belongs to the shop where it was taken, a sale to the shop that sold. "No shop" is what was recorded without one. A company that pays no VAT sees "Sales" instead of "Sales with VAT". One line under the table says what is counted. A shop's name opens its day total (with `payments.read`). While nothing is sold or taken, the card says "Nothing sold yet today." The table is there only while the current month is chosen.

   ![](../img/dashboard/01-admin.png)

2. **Compare with a limited role.** The demo company's user `sales@demo.example.com` (Sales role, the public demo password `Demo!Passw0rd#1`) opens the same panel: it has `reporting.sales` and `reporting.dashboard` but not `reporting.receivables` or `reporting.stock` — so the receivables and stock cards are not shown. Any other part the role may not read is left out too:

   ![](../img/dashboard/02-sales-role.png)

## Expected result

- Admin sees everything; Sales does not see the receivables and stock cards.
- **Open receivables** adds only the invoices that still owe, while the **Total** of the [Receivables report](reports.md) also takes overpaid invoices off, so when an invoice is overpaid the card shows more than the report.
- The stock value card is a cost. It needs `inventory.cost.read` as well as `reporting.stock`. Without the cost right the server sends no stock value (`stock.value` is null in `GET /api/reporting/dashboard`), the request still succeeds, and the **Key figures** page shows no **Stock value** card and no "Out of stock" count, which sits in that card (`DashboardPage.tsx`, `DashboardPage.test.tsx`, `StockValueVisibilityTests.cs`, PR #1042).
- Amounts are shown in the company's currency (demo: AZN) with two decimal places.
- The cards and the chart come from the `/api/reporting/dashboard` request; the data is computed in real time. Colleagues of one company with the same rights who open the page at the same moment get the same calculation.

## Common errors

| Code / message | Meaning | Fix |
|---|---|---|
| Key figures is not in the menu | The `reporting.dashboard` permission is missing. | Ask an Admin for the permission. |
| "The figures are being worked out..." | The data is still loading. | Wait; if it persists, refresh the page. |
| `app.report_busy` (503): "Another large report is running. Try again in a moment." | The company already has 8 different calculations of this page running or waiting (other dates or rights). | Wait a moment and press **Try again**. |
| Some cards are missing | This is not an error: the role lacks that card's permission. | Check the role's permissions. |

Note: the panel's figures come from the same source as the reports; the reconciliation banners are explained on the [reports](reports.md) page.

## Related pages

- [reports.md](reports.md) — the sales, stock and receivables reports
- [navigation.md](navigation.md) — switching companies
- [not-yet-on-screen.md](not-yet-on-screen.md) — managing roles (API)
