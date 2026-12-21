# Reports: sales, stock, receivables (CSV/XLSX downloads; invoice PDFs under Sales documents)

## Purpose

Read, filter and group the three reports (sales, stock, receivables), and download them as CSV or XLSX. Invoice PDFs are not on this screen: print them from [Sales documents](sales-documents.md). Screenshots 1 and 4 were taken on the **AZ demo company "Nümunə Ticarət MMC"** (AZN, VAT 18%): the demo documents live in that company. The other screenshots were taken on the PL demo company "Demo Sp. z o.o." (PLN, VAT 23%) and show the earlier sidebar.

**Language note:** the report screen follows the **EN / AZ** switch. This page quotes the English screen. The reason in a server error stays English. Screenshots 1 and 4 show the English screen; the other screenshots are older and show Azerbaijani navigation labels.

## Prerequisites

- Permissions: the Sales tab needs `reporting.sales`, the Stock tab `reporting.stock`, the Receivables tab `reporting.receivables`; the download buttons additionally require `reporting.export`. Admin and Accountant have all of them; the Sales role has only `reporting.sales` (no export).
- The invoice PDF endpoint (`GET /api/sales/invoices/{id}/pdf`) needs the `sales.read` permission. Its button is under **Sales documents**, not here (step 6 below); Admin and the Sales role both hold `sales.read`.
- The demo documents are about 20 days old: you may need to widen the "From" date in the sales report (as in screenshot 1).

## Every report

The three reports, **Trial balance** and **Account card** have one layout: the parameters, then **Generate** (Ctrl+Enter), **Print** (the browser's print window) and, where the report has them, **CSV** and **XLSX**. Above the table a summary line says what the figures are of, when they were made and how many lines there are.

The printed page holds the title, the summary line and the table. The top bar, the window strip, the side menu, the report tabs, the parameters with their buttons, the status line and the update banner are left out. It prints in the light theme, also when the screen is dark.

## Text that looks like a formula in downloads

This applies to every **CSV** and **XLSX** download in the app, not only to reports. A text cell that starts with `=`, `+`, `-` or `@` (also after spaces, or in full-width form), or with a tab or line break, gets an apostrophe `'` in front, so a spreadsheet shows it as text and does not run it. The same happens when one of those characters follows a comma, semicolon, tab or line break inside the text. So a name such as `-Sample` is `'-Sample` in the file. Number cells are not text and are not changed this way. Remove the apostrophe if you load the file into another system.

## Steps

1. **Open the Reports section** and pick **Sales analysis**, **Stock balances** or **Receivables** in the sub-menu; each opens its tab. The "Reports" screen has three tabs: **Sales**, **Stock**, **Receivables**. The Sales tab's filters: **From** (start date), **To** (end date), **Group by** (grouping: Customer, Product, Month). Pull the "From" date back so the older demo documents are included:

   ![](../img/reports/01-sales.png)

2. **Grouping by product.** Choose **Product** in "Group by" — the columns: Product, **Net** (excluding VAT), **VAT**, **Gross** (including VAT), **Quantity**; a "Total" row at the end:

   ![](../img/reports/02-sales-by-product.png)

3. **The stock report.** Switch to the **Stock** tab. Balances are shown by warehouse, with the products of each warehouse under it: **Quantity** and **Value** on every line, the warehouse line carrying its subtotal, and a **Total** row at the end. Click a warehouse name to fold or unfold its products. A negative figure is red. On today's report two more columns follow **Quantity**: **Reserved** (held by open orders and the draft invoices made from them) and **Free** (quantity less reserved, negative when more is reserved than is there). Goods of orders that name no warehouse are on the **No warehouse** line. A reserved product with no stock is listed with quantity 0. A past date has neither column, and switching off the **Quantity** indicator hides them too. **Generate** reads the report again. The screenshot is older and shows the earlier single list of products:

   ![](../img/reports/03-stock.png)

   **Settings…** holds what the report shows; nothing changes until you press **Generate** in the dialog:
   - **As of** (the date of the balances; it starts at today every time);
   - **Grouping**: **Warehouse, then product** or **Product, then warehouse**;
   - **Warehouse** (one or all) and **Product name contains**;
   - **Indicators**: Quantity, Value (at least one stays on);
   - **Show**: **Detail rows** (off: only the group lines), **Grand totals**, **Negative figures in red**.

   The line under the buttons says which settings apply. Everything except the date is remembered in this browser, separately for each user. With a warehouse or product filter, the totals are those of the filtered rows, and the reconciliation stays that of the whole report. The download files follow the date, grouping and filters; they always carry the warehouse, product, quantity and value columns, and for today also reserved and free.

4. **Receivables and ageing.** On the **Receivables** tab the columns: Customer, **Current** (not yet due), **1-30**, **31-60**, **61-90**, **90+** (days overdue), **Credit balance**, Total:

   ![](../img/reports/04-receivables-ageing.png)

5. **CSV/XLSX download (working).** On each tab, next to **Generate** and **Print**, are **CSV** and **XLSX** links (`src/Web/erpcore-web/src/pages/ReportsPage.tsx`, requiring the `reporting.export` permission):

   ![](../img/reports/05-export-buttons.png)

   Clicking one downloads the file — for example `sales-2026-12-01-2026-12-09-customer.csv` — and the tab stays on the report. The links are plain `<a href="/api/reporting/...">` navigations, and since PR #169 the service worker's `navigateFallbackDenylist` (`src/Web/erpcore-web/src/hostPaths.ts`, imported by `vite.config.ts`) leaves every host path — `/api`, `/bff`, `/connect`, `/Account`, the OpenID Connect callbacks, `/.well-known`, `/health`, `/alive`, `/mcp`, `/openapi` — to the network instead of answering with the cached app shell. Before that fix, a click returned `index.html`; `scripts/smoke-image.sh` now reads the denylist out of the built `/sw.js` and fails the image if a host path is missing from it.

6. **The invoice PDF.** Open **Sales > Sales documents**, select a **posted** row and press **Print**, or open the invoice and press **Print: Invoice** ([sales documents](sales-documents.md)). The file comes from `GET /api/sales/invoices/{id}/pdf` (`sales.read` permission). The screenshot below shows demo invoice **FV/2026/0001** of the AZ demo company:

   ![](../img/reports/06-invoice-pdf.png)

   **Note:** opening `/api/sales/invoices/{id}/pdf` in the address bar of a signed-in tab also works now, because the service worker leaves `/api` to the network (PR #169). The in-app button does not depend on that: it fetches the bytes and saves them from a blob.

## Expected result

- Each tab shows its own table and total row; the totals cover the whole period, not one page.
- **CSV/XLSX:** the export endpoints (`GET /api/reporting/{tab}/export`) send amounts with full decimal precision, and the on-screen links download the file: the service worker leaves `/api` to the network (PR #169).
- **Invoice PDF:** downloaded with **Print** under **Sales documents**, or from `GET /api/sales/invoices/{id}/pdf` with a signed-in session or a bearer token.

### Reconciliation banners

A banner may appear above the table, in the app language, depending on the state the server sends:
- "Posting in progress (N document(s))" — the posting of N documents is still running; the difference disappears once the figures reach the ledger.
- "N postings failed — see the ledger's posting failures" — N postings failed; see **Reports > Posting failures** ([below](#posting-failures)).
- "Sub-ledger and ledger differ by X PLN" — there is a difference of X between the sub-ledger and the ledger.
- "X PLN is in stock movements the ledger does not post itself (transfers, count adjustments)" — this amount sits in stock movements (transfers, count adjustments) that the ledger does not post itself.
- Note: "Reconciliation is shown for the unfiltered report only."

## Trial balance

Added by PR #276. Needs `ledger.read` (starter roles Admin and Accountant).

1. Open **Reports > Trial balance**. The page shows "Currency: …" and the columns **Account**, **Debit**, **Credit**, **Difference (debit − credit)**, with a **Total** row for debit and credit.
2. Choose a period if needed; the default is all time. With a start date the screen says: "No opening balance is included: these figures are only the entries of the chosen period."
3. If some postings failed to reach the journal, a warning gives their number. The figures may then be incomplete.

There is no download button on this screen.

## Account card

Needs `ledger.read`. The journal, read one account at a time.

1. Open **Reports > Account card** and choose an **Account**. The lines appear oldest first: **Date**, **Description**, **Debit**, **Credit**, **Balance (debit − credit)**.
2. Choose a period if needed. No opening balance is included.
3. Click a description to see the whole journal entry with all its accounts.

The screen shows at most 500 lines and says so when it reaches that number. Choose a shorter period to see the rest. There is no reversal button and no download.

## Posting failures

Needs `ledger.read`.

1. Open **Reports > Posting failures**. Each row is a document that did not reach the journal, with the reason.
2. Tick **Show resolved too** to see the resolved ones.

Retrying has no screen yet. The list shows the source's internal ID, not the document number.

## Common errors

| Code | Message on screen | Cause and fix |
|---|---|---|
| `reporting.request_invalid` (400) | "The report could not be loaded: The period starts after it ends." | The From date is after the To date. |
| `reporting.request_invalid` (400) | "The report could not be loaded: A date is yyyy-MM-dd." | The date format is wrong; use yyyy-MM-dd, for example 2026-12-08. |
| `reporting.request_invalid` (400) | "The report could not be loaded: A grouping is period, customer or product." | The grouping value is wrong (in the API). |
| 403 | "You do not have permission to read this report." | The tab's permission is missing (the Sales role has no Stock or Receivables). |
| 403 (download) | "You do not have permission to export this." | The `reporting.export` permission is missing. |

## Related pages

- [dashboard.md](dashboard.md) — the summary cards
- [products.md](products.md), [partners.md](partners.md) — the records the reports are built from
- [sales-documents.md](sales-documents.md) — invoices and their PDFs
- [not-yet-on-screen.md](not-yet-on-screen.md) — the ledger and postings (API)
