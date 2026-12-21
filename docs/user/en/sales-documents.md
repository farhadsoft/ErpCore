# Sales documents: the journal and the invoice form

## Purpose

Find, create, post and print invoices on screen, and view credit notes. Added by PRs #230 and #231 (GH #213). Customer orders, payments and movements are described below.

## Prerequisites

- A signed-in session ([getting-started](getting-started.md)).
- Permissions: `sales.read` to see documents, `sales.write` to create and save, `sales.post` to post. The starter roles Admin, Accountant and Sales have all three; the Warehouse role has none.
- To create an invoice: a customer ([partners](partners.md)), a product ([products](products.md)) and a warehouse ([warehouses](stocktaking.md)).

## The journal

Open **Sales > Sales documents**. It is also the first screen after sign-in.

- Columns: **Status** (an icon with **Draft**, **Posted** or **To delete**), **Date**, **Number** (`—` for a draft), **Customer**, **Warehouse**, **Amount**, **Currency**, **Order**, **Comment**, **Responsible** (the email of the user who created the document; `—` if that is not known or you may not see the company's members). **Order** is a link on an invoice made from a customer order; it opens that order, and **Close** brings you back.
- **Columns** (toolbar) hides or shows any column except **Number** and **Date**; hiding **Status** leaves its icon. The choice is remembered in this browser for each user, separately for sales and returns. Returns have no **Order** or **Comment** column. **Customer orders** has its own **Columns** button, with **Comment** and **Responsible** too.
- Newest documents come first, 50 to a page; the arrows under the table turn the pages. The row count shows "+" while there are more.
- **Total, page** adds the amounts of the rows on screen, one line for each currency. It is not the total of the whole list.
- Click a row to select it (or move with the arrow keys). Click the number, double-click the row or press Enter to open it.

| Button | Key | What it does |
|---|---|---|
| **Create** | Ins | Opens an empty invoice form |
| **Copy** | F9 | Opens a new invoice with the selected document's customer, warehouse, lines, VAT exemption basis and comment. Dates are today; the due date is empty |
| **Post** | | Posts the selected draft after you confirm |
| **Mark for deletion** | Del | Marks the selected draft after you confirm. **Unmark** takes the mark off. Nothing is deleted. A marked draft cannot be posted |
| **Print** | | Downloads the PDF of the selected posted document |

A disabled button shows why when you point at it, for example "Select a row first." or "Only a posted document can be printed." The keys do nothing while you type in a field. A keyboard without Ins uses the button.

The row under the toolbar filters the list. **Period** limits it by issue date: All, This month, Last month, This quarter, This year, or From / To. **Counterparty** picks one customer. **Status** takes Posted, Draft or Marked for deletion, **Warehouse** one warehouse, and **Search** looks in the number and the customer or buyer name. **Clear** removes them all.

**Download.** In the toolbar, **CSV** and **XLSX** download the list with the period, counterparty, search text, status and warehouse you chose. **Customer orders** has the same buttons (period, search text, counterparty and status), and so does **Payment receipts** (period). The order and sales document files end with two columns: **Comment** and **Responsible id**, the internal id of the user who created the document (empty for older documents). The buttons need the list's read permission and `reporting.export` (starter roles Admin and Accountant).

While a save or post is on its way, the invoice and order fields are locked. The invoice tabs still switch.

## Create an invoice

1. Press **+ Create**. The form is titled "New invoice".
2. Choose the **Customer**, the **Warehouse**, the **Date** and the **Sale date** (both dates are today by default). Type part of a name, or press the choose button (or F4) to open a selection window: search, move with the arrow keys, press Enter or double-click to choose, Esc to close. **+ Create** in the window adds a new record. The **Product** field on each line works the same way.
3. On the **Goods** tab, for each line choose the **Product** and enter **Quantity** (1 by default), **Price** and, if needed, **Discount (%)**. Decimals may be typed with a comma or a dot. **Add line** (Ins) adds a line, **Delete line** (Del) removes the current one. Move between rows with the arrow keys; F2 edits a cell and Esc returns to the row. Empty lines are ignored.
4. If needed: **Additional** tab — **Due date** and **VAT exemption basis**; below the table, **Comment** (up to 1000 characters; it is not printed on the PDF).
5. Amount, VAT and Total appear while you type; the server calculates them. Press **Save** to keep the draft.
6. Press **Post** or **Post and close** and confirm with "Yes" (Enter does not confirm; Esc cancels). Unsaved changes are saved first. A posted document gets its number and can no longer be changed; it is corrected with a credit note.
7. For a posted invoice, **Print: Invoice** downloads the PDF.

**Close** (Esc) returns to the list. **Save** also works with Ctrl+S and **Post and close** with Ctrl+Enter; posting always asks for confirmation. If there are unsaved changes it asks "Changes are not saved. Do you want to leave?". Opening another section or item from the menu, or the **ErpCore** name, asks nothing: the document stays in its window as you left it. Closing that window from its tab asks the same question.

On a posted invoice, **Actions** shows its journal entries and stock movements. **Create based on** records a payment or makes a [credit note](#returns-credit-notes).

## Comments on orders and invoices

An order or an invoice can carry a comment of up to 1000 characters. Type it in **Comment**, below the lines on the order or invoice form. Credit notes have none. The journals show it in the **Comment** column.

**Do not enter personal data in a comment.** Once the invoice is posted, its comment cannot be changed or erased: the duty to keep the document overrides a request to erase. An order's comment is locked as soon as its invoice is created, even while the invoice is still a draft.

## Customer orders

Open **Sales > Customer orders**.

1. Press **+ Create**. Choose the customer and the date, add the lines, and press **Save**. **Warehouse** is optional: it is where the goods are reserved (below). **Comment** is optional too; the invoice made from the order gets it.
2. Press **Create based on** and choose **Sales invoice**. The order's warehouse is already chosen; pick one if the order names none. Choose the date, then press **Create**.
3. A draft invoice opens. The order shows **Invoiced** and can no longer be changed.

No invoice is made from an order that is not saved or is marked for deletion.

**Reserved goods.** An open order reserves its goods, and so does the draft invoice made from it, until the invoice is posted or the document is marked for deletion. Services are not reserved. The [stock report](reports.md) shows what is reserved and what is free. An order without a warehouse is counted on the report's **No warehouse** line. A reservation does not stop another document from being posted: posting checks only the stock that is there.

**Low stock warning.** A saved draft invoice that asks for more goods than are free in its warehouse (stock minus what other documents reserve) lists them above the header. It only warns: you can still save and post. The warning is hidden while you have unsaved changes, and needs the permission to read stock.

## Record a payment

You need `payments.write` (roles Admin and Accountant).

1. Open a posted invoice.
2. Press **Create based on** and choose **Payment receipt**.
3. The window shows the invoice total, the credit notes (only when there are some), what was paid, and **Still to be paid**. Check the date, the method (**Bank** or **Cash**) and the amount, then press **Save** (Enter). You see "Payment recorded." While the payment is on its way a second Enter sends nothing.

**Sales > Payment receipts** lists the payments.

## Not enough stock

A posting that needs more than the warehouse holds is refused. The message names the product: "Not enough stock of {code} {name}: {available} available, {requested} requested." The quantities follow the company's number format. Lower the quantity or bring the goods into the warehouse, then post again.

## Returns (credit notes)

**Sales > Returns** lists credit notes; open one to view or print it. Creating one on screen was added by PR #289. It needs `sales.credit`; posting needs `sales.post` and `sales.credit` (starter roles Admin and Accountant).

1. Open a posted invoice. Press **Create based on** and choose **Credit note**. The form is titled "New credit note for {number}".
2. Choose the type: **Goods return** or **Price reduction**. Check the issue date (today by default).
3. For a return, type the quantity returned on each line that applies. Services are not listed: "A service cannot be returned; reduce its price instead." For a price reduction, type the new price.
   Each line also shows **Still creditable** (the invoiced quantity minus what posted returns took) and **Current price** (the price of the latest posted price reduction, else the invoice price). Draft credit notes are not counted. A return cannot be more than **Still creditable**, and a new price must be lower than **Current price** (PR #450).
4. Press **Save**. Amounts are calculated when the draft is saved. The saved draft opens.
5. Press **Post** or **Post and close**.

A credit note draft cannot be changed; create a new one if needed. A price rise would need a debit note, and there is none.

## Document structure

Press **Document structure** on a saved order, invoice or credit note. A window shows the chain: the order, the invoice made from it, its credit notes and its payments, with their amounts. The document you came from is marked "(this document)". For a posted invoice it also shows **Invoice total**, **Credit notes**, **Paid** and **Still to be paid**. A draft credit note is marked "not counted". Without access to payments, the documents still show, but the payments and the four totals are hidden and a note says why. An invoice made from an order before this feature does not store the order: the window opened from that invoice or its credit note does not show the order. Opened from the order, it still shows the invoice.

## Preview a draft as PDF

On an unposted invoice or credit note, press **Preview (PDF)** (PR #289). The button works only when the document is saved and unchanged; otherwise it says "Save it first." The PDF carries a draft watermark and is not stored.

## Common errors

| Message | Meaning | Fix |
|---|---|---|
| "Fill in: …" | A required value is missing; the message names it (with the line number) | Fill it in |
| "The document was not saved: …" | The server refused the save, for example because someone else changed the draft (`sales.stale_version`) | Read the reason; reopen the draft if it changed |
| "The document was not posted: …" | For example not enough stock, a missing VAT exemption basis, or an issue date earlier than the last posted one | Correct the value the reason names |
| "You do not have access to sales documents." | Your role has no permission | Ask an Admin |

## Related pages

- [navigation.md](navigation.md), [partners.md](partners.md), [products.md](products.md), [reports.md](reports.md)
