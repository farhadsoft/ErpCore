# Reports: sales, stock, receivables (CSV/XLSX downloads; invoice PDFs under Sales documents)

## Purpose

Read, filter and group the three reports (sales, stock, receivables), and download them as CSV or XLSX. Invoice PDFs are not on this screen: print them from [Sales documents](sales-documents.md). The screenshots were taken on the **AZ demo company "Nümunə Ticarət MMC"** (AZN, VAT 18%): the demo documents live in that company.

**Language note:** the report screen follows the **EN / AZ** switch. This page quotes the English screen. When a report is refused, the reason is in the language of the screen; a refusal the program has no sentence for shows the server's English text with a code. A lost connection reads "The server did not answer." The screenshots show the Azerbaijani screen.

## Prerequisites

- Permissions: the Sales tab needs `reporting.sales`, the Stock tab `reporting.stock`, the Receivables tab `reporting.receivables`; the download buttons additionally require `reporting.export`. Admin and Accountant have all of them; the Sales role has only `reporting.sales` (no export).
- The invoice PDF endpoint (`GET /api/sales/invoices/{id}/pdf`) needs the `sales.read` permission. Its button is under **Sales documents**, not here (step 6 below); Admin and the Sales role both hold `sales.read`.
- The demo invoices are dated 2 to 75 days before the day the demo data was created: you may need to widen the "From" date in the sales report (as in screenshot 1).

## Every report

The three reports, **Trial balance** and **Account card** have one layout: the parameters, then **Generate** (Ctrl+Enter), **Print** (the browser's print window) and, where the report has them, **CSV** and **XLSX**. Above the table a summary line shows when the figures were made and how many lines there are. The three reports also show what the figures are of; Account card shows the period and the account, and Trial balance shows the period.

On paper, each of these reports and **Month end** starts with the company name, its tax number and the time of printing; **Month end** also names the month.

The printed page holds the title, the summary line and the table. The top bar, the window strip, the side menu, the report tabs, the parameters with their buttons, the status line and the update banner are left out. It prints in the light theme, also when the screen is dark. A grand total is printed once, after the last line, not at the foot of every page (`components.css`, `screenFixes.test.ts`).

## Large reports wait their turn

A report is built in the server's memory. So the app makes **one large report at a time**, for all companies on the server. The others wait in the order they came.

**What waits:** the three reports and the stock comparison with the journal, **Sales by product**, **Income by product**, **Trial balance**, the lists of money that are read whole (expenses, transfers and the owner's money for more than a month, what you owe suppliers, advances held, old debts) and every **CSV** or **XLSX** download of a list. **Account card**, **Posting failures** and the lists of payment receipts and payments to suppliers, which come in pages, do not wait.

**Selling does not wait.** It never stands in this queue. Nor does what a cashier reads during a sale: the payments of one day, the payments of one invoice, the old debts of one customer, and a shop's own expenses. The lists of expenses and of **Moves and owner's money** (**Cash and bank**) do not wait either, for a period of up to a month; a longer period waits its turn.

### While you wait

On **Key figures** and in a report the screen says **The figures are being worked out...** On **Key figures** it stands where the figures come, and the menu works. In a report it stands above the figures. When you press **Generate** in one of the three reports, or **Refresh** on **Key figures**, without changing anything, the old figures stay under it. On **Sales by product**, **Income by product** and **Trial balance** they are hidden until the new ones arrive. A list of money does not say this (it shows grey loading lines), and a download shows nothing until the file or a message comes. There is no countdown and no place number.

### Busy

A request waits for at most 30 seconds. At most 8 requests wait, and at most 3 of them from one company. A request that finds no place, or whose turn does not come, shows in yellow:

> **Another large report is running. Try again in a moment.**

This is not a fault, and nothing is lost. Press **Try again** after a moment.

- On **Key figures** only the figures say so. The menu and **Needs attention** work. If you already had figures, **Period** and **Refresh** stay.
- On the **Stock** tab the rows can arrive while the comparison with the journal is refused. The line then says **The stock value could not be compared with the journal:** and the reason. The rows stay.
- For a download, a window titled **Please wait** shows the sentence. Press **OK**, then press **CSV** or **XLSX** again later.

Your administrator can change the three numbers: [Large reports](../../self-hosting.md#large-reports).

### Too much data

One report can need more memory than the server has. The message is red:

> **This is too much data for one report. Choose a shorter period or add a filter.**

There is no **Try again**, because the same request gives the same answer. Ask for less:

| Screen | What you can narrow |
|---|---|
| **Sales** | **From** and **To** (a shorter period); **Customer**; **Product** |
| **Stock** | **Settings…**: **Warehouse**, **Product name contains** |
| **Receivables** | **Customer** |
| **Sales by product**, **Income by product** | **From** and **To**; **Warehouse**; **Find a product** |
| **Trial balance** | the period |

Not every filter here helps the same. **Warehouse** and **Product name contains** on **Stock**, **Customer** on **Receivables**, and **Find a product** on **Sales by product** and **Income by product** only make the answer smaller: the app still reads everything first. So the message can stay. Then tell your administrator.

Most filters reload the report as soon as you change them. On **Stock**, **Settings…** applies when you press **Generate** in the window. A download uses the same filters as the screen.

**Key figures** has no filter. Its message is: **There is too much data to work out the figures here. Open the report you need under Reports and narrow it by period or filter.**

**Invoice list downloads** (from **Sales documents** and **Returns**) hold every document of the list, up to 99,999, the same limit as other downloads. With more, a window says: **The export has 100 000 rows or more. Narrow the filter and try again.**

In a rare case one very large report can still stop the app. Docker then starts it again. Narrow the report before you ask for it again.

Source: `HeavyReadGate.cs`, `HeavyReadMiddleware.cs`, the routes marked `HeavyRead()`, `SalesExportEndpoints.cs`, `ReportService.cs`, `ProductReports.cs`, `DashboardPage.tsx`, `ReportsPage.tsx`, `ExportLinks.tsx`; [self-hosting: Large reports](../../self-hosting.md#large-reports).

## Choosing a customer or a product

The **Sales** tab has two optional boxes, **Customer** and **Product**. The **Receivables** tab has **Customer**. An empty box shows **All** and means no filter: all customers, or all products. The Sales customer and the Receivables customer are separate choices.

1. Type in the box. Up to 10 matches appear under it shortly after you stop typing. There is no minimum number of characters: in an empty box, press the down arrow to list 10 records.
2. Click a match, or move to it with the arrow keys and press **Enter**. After you type, one row is highlighted and **Enter** takes it (in an empty box no row is highlighted until you press the down arrow again): the one whose whole name or code you typed (the upper one if two have it), otherwise the first. A record you typed in full is put on top if the ten rows would leave it out. The report reloads with that filter, and the summary line shows **Customer: …** or **Product: …**.
3. For a longer list, press the **…** button or **F4**. A selection window opens with a **Search** box and shows up to 50 records. It says **{count} found**, or **First 50 results** when the page is full: then type more to narrow the list. If your company has groups, you can also browse by group. Select a row and press **Enter**, double-click it, or press **Choose**. You cannot create a record from this window.
4. To remove the filter, delete the text in the box.

**What the search matches.** Products: code, article and name. Customers: name and tax ID. Your company's own text fields are also searched if they are marked filterable. Several words may be typed in any order: each is found anywhere in the same field, so "boya 10" finds "Boya ağ 10 l". Letter case is ignored, and `i`, `ı`, `I` and `İ` count as the same letter, and so do `e` and `ə`, `s` and `ş`, `c` and `ç`, `o` and `ö`, `u` and `ü`, `g` and `ğ`: "sefeq" finds "Şəfəq". The list is not in alphabetical order. Inactive records and products marked for deletion are listed too.

**Typed text.** While the list is showing, **Enter** takes the highlighted row (step 2). If you leave the box, or press **Enter** when no list is showing, the text is taken only when it is the whole name or whole code of exactly one record (the tax ID is not enough). Otherwise the box is shown empty with the note **Not chosen: “…”. Pick from the list.**, and the report is not filtered. Check the summary line: a filter is applied only when it names the customer or product. Typing again after a choice removes the choice, and the report reloads without it.

**No match, or a failed search.** Under the box, no list appears in either case; the **Not chosen** note above comes only when you press Enter or leave the box. The selection window says **Nothing found.** when nothing matches, and shows the error text when the search fails. Searching needs `catalog.read` for products and `parties.read` for customers; the starter roles that can open these two tabs have both.

**Downloads.** **CSV** and **XLSX** hold the same filtered figures as the screen. The file name and the columns do not name the chosen customer or product, so note it yourself if you pass the file on.

**Reconciliation.** It always covers the whole report, not the chosen customer or product. The Sales tab says so in a note; the Receivables tab has no note.

### The product box of the stock report

The **Stock** tab has a different box: **Product name contains**, inside **Settings…**. It filters by a part of the product **name**, typed freely. Choosing a product from the list puts its name in the box, so other products whose names contain that name are included too. A code or an article that you type without choosing is compared with names only. The filter applies when you press **Generate**, and this browser remembers it.

## Text that looks like a formula in downloads

This applies to every **CSV** and **XLSX** download in the app, not only to reports. A text cell that starts with `=`, `+`, `-` or `@` (also after spaces, or in full-width form), or with a tab or line break, gets an apostrophe `'` in front, so a spreadsheet shows it as text and does not run it. The same happens when one of those characters follows a comma, semicolon, tab or line break inside the text. So a name such as `-Sample` is `'-Sample` in the file. Number cells are not text and are not changed this way. Remove the apostrophe if you load the file into another system.

## Steps

1. **Open the Reports section** and pick **Sales analysis**, **Stock balances** or **Receivables** in the sub-menu; each opens its tab. The screen is headed with the report's name, such as **Sales analysis**. It shows only the tabs you may read: **Sales**, **Stock**, **Receivables**. The Sales tab's filters: **From** (start date), **To** (end date), **Group by** (grouping: Customer, Product, Month), and the optional **Customer** and **Product** ([see above](#choosing-a-customer-or-a-product)). Pull the "From" date back so the older demo documents are included:

   ![](../img/reports/01-sales.png)

2. **Grouping by product.** Choose **Product** in "Group by" — the columns: Product, **Net** (excluding VAT), **VAT**, **Gross** (including VAT), **Quantity**; a "Total" row at the end:

   **Units.** A quantity is shown with its unit, on the **Sales** and **Stock** tabs. A total, subtotal or sales row that would add different units shows "—" instead of a quantity. In the **CSV** and **XLSX** files the unit is in its own **Unit** column, written in English (Piece, Kilogram). There the quantity cell of a mixed row is empty. In the API such a quantity is `null` (`quantityText.ts`, `ReportTables.cs`, `ReportingWire.cs`).

   ![](../img/reports/02-sales-by-product.png)

3. **The stock report.** Switch to the **Stock** tab. Balances are shown by warehouse, with the products of each warehouse under it: **Quantity** and **Value** on every line, the warehouse line carrying its subtotal, and a **Total** row at the end. Click a warehouse name to fold or unfold its products. A negative figure is red. On today's report two more columns follow **Quantity**: **Reserved** (held by open orders and the draft invoices made from them) and **Free** (quantity less reserved, negative when more is reserved than is there). Goods of orders that name no warehouse are on the **No warehouse** line. A reserved product with no stock is listed with quantity 0. A past date has neither column, and switching off the **Quantity** indicator hides them too. **Generate** reads the report again.

   ![](../img/reports/03-stock.png)

   **Settings…** holds what the report shows; nothing changes until you press **Generate** in the dialog:
   - **As of** (the date of the balances; it is not remembered, so a newly opened report starts at today);
   - **Grouping**: **Warehouse, then product** or **Product, then warehouse**;
   - **Warehouse** (one or all) and **Product name contains**;
   - **Indicators**: Quantity, Value (at least one stays on);
   - **Show**: **Detail rows** (off: only the group lines), **Grand totals**, **Negative figures in red**;
   - **Series and states** (offered when some stock is of a [series](series.md) or in a state other than New).

   With **Series and states** on, a product that is kept by series has a line for each series under it, **No series** first, then by name. A series line shows the quantity only: reserved, free and value are not kept by series. Click the arrow by the product to fold them. Where a company keeps stock states, the states are written under the quantity, for example New 28 · Damaged 2. **Nothing to sell** marks a product whose whole quantity is in states that may not be sold. **Free** is still quantity less reserved, so it counts goods that may not be sold. The warehouse and **Total** lines carry no series or state figures. The split needs `inventory.read`.

   The line under the buttons says which settings apply. Everything except the date is remembered in this browser, separately for each user. With a warehouse or product filter, the totals are those of the filtered rows, and the comparison with the journal is not shown. The download files follow the date, grouping and filters; they always carry the warehouse, product, quantity, unit and value columns (value: see below), and for today also reserved and free. With **Series and states** on, a row that is split is followed by one line for each series and state. On screen its quantity is under **Quantity**; in the files it is under **Of which**.

   **Value** is a stock cost. The server shows it only with `inventory.cost.read` (and `reporting.stock`). Without that right every money figure is left out, of the report and of its CSV and XLSX files: the **Value** column, the value subtotals and total, and the comparison with the journal. Quantities stay, also in the warehouse lines and the **Total** row, and the request still succeeds. The web shows no empty or zero value column, and the report settings dialog then does not offer the **Quantity** and **Value** switches (`StockReportTable.tsx`, `StockSettingsDialog.tsx`, `StockReport.test.tsx`, `StockValueVisibilityTests.cs`, PR #1042). The value of a past day uses the cost known when the sale was written.

4. **Receivables and ageing.** The **Receivables** tab's filters are **As of** and the optional **Customer**. The columns: Customer, **Current** (not yet due), **1-30**, **31-60**, **61-90**, **90+** (days overdue), **Credit balance**, Total:

   ![](../img/reports/04-receivables-ageing.png)

   If customers still have [advances from the old program](old-debts.md#pay-an-invoice-from-the-advance) on that date, the table **Advances from the old program** under the report lists what is left of them. They are not taken off the debts above. The files carry them in the last column, **Old advance**; a customer who has an advance and owes nothing gets a line of their own.

5. **CSV/XLSX download (working).** On each tab, next to **Generate** and **Print**, are **CSV** and **XLSX** links (`src/Web/erpcore-web/src/pages/ReportsPage.tsx`, requiring the `reporting.export` permission):

   ![](../img/reports/05-export-buttons.png)

   Clicking one downloads the file — for example `sales-2026-12-01-2026-12-09-customer.csv` — and the tab stays on the report. The click does not open the link: the app fetches the file and then saves it to your downloads (`src/Web/erpcore-web/src/components/ExportLinks.tsx`), under the name the server gives it. If the download is refused or fails, you stay on the report and a message appears: **The export has 100 000 rows or more. Narrow the filter and try again.**, **You do not have permission to export this.**, **The file could not be downloaded.** or one of the two sentences about [large reports](#large-reports-wait-their-turn). A second click while the same file is still being fetched does nothing. A click with Ctrl, Cmd, Shift or Alt is left to the browser, which follows the link itself, for example into a new tab; the service worker leaves `/api` to the network (PR #169), so that request reaches the server.

6. **The invoice PDF.** Open **Sales > Sales documents**, select a **posted** row and press **Print**, or open the invoice and press **Print: Invoice** ([sales documents](sales-documents.md)). The file comes from `GET /api/sales/invoices/{id}/pdf` (`sales.read` permission). The screenshot below shows the top of demo invoice **FV/2026/0014** of the AZ demo company. The printed words follow the company's country, not the interface language: Azerbaijani for a company in Azerbaijan, Ukrainian, Polish or German for those countries, English for any other. The screenshot was taken before this change and still shows the old wording:

   ![](../img/reports/06-invoice-pdf.png)

   **Note:** opening `/api/sales/invoices/{id}/pdf` in the address bar of a signed-in tab also works now, because the service worker leaves `/api` to the network (PR #169). The in-app button does not depend on that: it fetches the bytes and saves them from a blob.

## Expected result

- Each tab shows its own table and total row; the totals cover the whole period, not one page.
- **CSV/XLSX:** the export endpoints (`GET /api/reporting/{tab}/export`) send amounts with full decimal precision, and the on-screen links download the file: the app fetches it and saves it (step 5).
- **Invoice PDF:** downloaded with **Print** under **Sales documents**, or from `GET /api/sales/invoices/{id}/pdf` with a signed-in session or a bearer token.

### Reconciliation banners

A banner may appear above the table, in the app language, depending on the state the server sends:
- "Posting in progress (N document(s))" — the posting of N documents is still running; the difference disappears once the figures reach the ledger.
- "N postings failed — see the ledger's posting failures" — N postings failed; see **Reports > Posting failures** ([below](#posting-failures)).
- "Sub-ledger and ledger differ by X AZN" — on the **Sales** and **Receivables** tabs, there is a difference of X between the sub-ledger and the ledger. The amounts show your company's currency; AZN is an example.

On the **Stock** tab the rows appear first, and the comparison with the journal follows. Until it is there the line says "Comparing the stock value with the journal…". If it cannot be made, a message says so and offers **Try again**; the rows stay.

An unfiltered report compares the stock value with the journal:
- "Stock value matches the journal: X AZN" — there is no difference.
- "The difference of X AZN comes from stock counts" — a count explains all of it. The count is already in the stock figures; the journal does not record the difference, and counts posted before this was added are never booked, so tell your accountant.
- "Stock and journal differ by X AZN" — the cause of all or part of it is not shown. Open the report again in a few minutes; if it stays, tell your accountant. Who may read the journal is given a **Month end** link instead of "try again later" and "tell your accountant", under this message and the one above.

With a warehouse or product filter this comparison is not shown.
- Note: "Reconciliation is shown for the unfiltered report only."

## Sales by product and Income by product

Two screens of their own. They are not the **Sales** tab grouped by product.

- **Sales by product** needs `reporting.sales` (starter roles Admin, Accountant, Sales, Shop manager).
- **Income by product** needs `reporting.sales` and `inventory.cost.read` (Admin, Accountant).
- **CSV** and **XLSX** also need `reporting.export` (Admin, Accountant).
- A member limited to locations is refused: **You do not have permission to read this report.**

1. Open **Sales > Sales by product** or **Sales > Income by product**, under **Reports**. The **Reports** section has both too. The period starts as this month up to today.
2. Choose the **Warehouse** (or **All warehouses**), **From** and **To**. The report reloads at once. An invoice without a warehouse is counted only with **All warehouses**.
3. In **Find a product**, type a part of the name or code, or a whole barcode. **Clear the search** removes it.
4. **Sales by product** shows **Product**, **Code**, **Unit**, **Quantity** and **Amount**. With VAT the columns are **Amount without VAT**, **VAT** and **Gross**.
5. **Income by product** shows **Sales amount** (without VAT), **Cost amount** and **Income**. **Income** is sales less cost.
6. In **Compare with**, keep **Cost** for the cost booked when the goods left stock, or choose a price list: then cost is list price × quantity, at the price of each sale's date. Only price lists in the company currency are offered, and only with `catalog.read`.
7. A product with a sale date that has no price in the list shows **no price**. It is left out of the cost and income totals, and a line under **Total** says how many products and how much in sales. A service has no cost.
8. The report shows 100 lines. **Show … more lines** adds the next ones. The totals cover the whole report, not only the lines on screen. After a search they cover only the products found (**Total: found**). **Print** prints only the lines on screen.
9. Press **CSV** or **XLSX** to download every line of the filtered report.

**What is counted:** posted invoices and credit notes by **issue date**. Returns and credit notes are taken off in their own period. A quantity or total that would add different units shows "—".

Source: `SalesByProductPage.tsx`, `IncomeByProductPage.tsx`, `ProductReportFrame.tsx`, `useProductReport.ts`, `navigation.ts`, `ProductReportEndpoints.cs`, `ProductReports.cs`.

## Trial balance

Added by PR #276. Needs `ledger.read` (starter roles Admin and Accountant).

1. Open **Reports > Trial balance**. It opens on this month. For each account it shows **Opening balance**, **Turnover** and **Closing balance**, each as **Debit** and **Credit**, with a **Total** row; a dash means nothing. An account with no line in the period but a balance carried into it is listed too. On a phone each account is a card and the totals stay at the foot of the screen.
2. Choose another period if needed. The opening balance is what the journal held before the start date; with no start date it is nothing. The line above the table says **Totals agree** when debit equals credit and closing equals opening plus turnover. If it says **Totals do not agree**, do not use the figures: tell support. Click an account code to open its card for the same period.
3. If some postings failed to reach the journal, a warning gives their number. The figures may then be incomplete.

There is no download button on this screen.

## Account card

Needs `ledger.read`. The journal, read one account at a time.

1. Open **Reports > Account card** and choose an **Account**. It opens on this month: the **Opening balance**, the lines oldest first (**Date**, **Description**, **Debit**, **Credit**, **Balance debit**, **Balance credit**), then **Turnover** and **Closing balance**.
2. Choose another period if needed. With no start date there is no opening balance row. A warning gives the number of postings that failed to reach the journal.
3. Click a description to see the whole journal entry with all its accounts.

The screen shows 100 lines at a time; **Show 100 more lines** adds the next ones. **Turnover** and **Closing balance** are always of the whole period. **Print** prints only the lines opened on screen and says so. There is no reversal button and no download.

## Posting failures

Needs `ledger.read`.

1. Open **Reports > Posting failures**. Each row is a document that did not reach the journal, with the reason.
2. Tick **Show resolved too** to see the resolved ones.
3. After the cause is fixed, choose **Retry all** (needs `ledger.manage`). Every open failure of the company is posted again, the oldest first. The screen then says how many were posted and how many are still open, each with its reason.

With thousands of rows this takes a while. If it is cut off, what was posted stays posted: choose **Retry all** again for the rest. The list shows the source's internal ID, not the document number.

### Documents without a journal entry

The second list on the same page. It should always be empty. It shows documents recorded more than 15 minutes ago that are neither in the journal nor in the list above: nobody refused them, their entry never arrived. Tell your administrator. **Retry all** does not reach them.

At most the 200 oldest are shown, with the total above the table. Documents that rightly have no entry are not listed: a transfer, goods that cost nothing, an invoice of zero.

Stock counts are listed with a limit:

- A count older than the oldest count in the journal is not listed. Counts were not always written to the journal, and those old ones are not a fault.
- A company with no count in the journal at all is not warned about counts. If its first count is missing from the journal, this list does not show it. After your first count, check the entry yourself on the **Account card**.

## Common errors

| Code | Message on screen | Cause and fix |
|---|---|---|
| `reporting.request_invalid` (400) | "The report could not be loaded: The period starts after it ends." | The From date is after the To date. |
| `reporting.request_invalid` (400) | "The report could not be loaded: A date is yyyy-MM-dd." | The date format is wrong; use yyyy-MM-dd, for example 2026-12-08. |
| `reporting.request_invalid` (400) | "The report could not be loaded: A grouping is period, customer or product." | The grouping value is wrong (in the API). |
| 403 | "You do not have permission to read this report." | The tab's permission is missing (the Sales role has no Stock or Receivables). |
| 403 (download) | "You do not have permission to export this." | The `reporting.export` permission is missing. |
| `app.report_busy` (503) | "Another large report is running. Try again in a moment." | [Wait a moment and try again](#busy). |
| `app.report_too_large` (503) | "This is too much data for one report. Choose a shorter period or add a filter." | [Ask for less](#too-much-data). |

## Related pages

- [dashboard.md](dashboard.md) — the summary cards
- [products.md](products.md), [partners.md](partners.md) — the records the reports are built from
- [sales-documents.md](sales-documents.md) — invoices and their PDFs
- [not-yet-on-screen.md](not-yet-on-screen.md) — the ledger and postings (API)
