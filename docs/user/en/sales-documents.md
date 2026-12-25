# Sales documents: the journal and the invoice form

## Purpose

Find, create, post and print invoices on screen, and view credit notes. Added by PRs #230 and #231 (GH #213). Customer orders, payments and movements are described below.

## Prerequisites

- A signed-in session ([getting-started](getting-started.md)).
- Permissions: `sales.read` to see documents, `sales.write` to create and save, `sales.post` to post. The starter roles Admin, Accountant and Sales have all three; the Warehouse role has none.
- To create an invoice: a customer ([partners](partners.md)), a product ([products](products.md)) and a warehouse ([warehouses](stocktaking.md)).

## The journal

Open **Sales > Sales documents**. It is also the first screen after sign-in.

- Columns: **Status** (an icon with **Draft**, **Posted** or **To delete**), **Date**, **Number** (`—` for a draft), **Customer**, **Warehouse**, **Amount**, **Currency**, **Order**, **Comment**, **Employee** (who the document names), **Entered by** (the email of the user who created the document; `—` if that is not known or you may not see the company's members). **Order** is a link on an invoice made from a customer order; it opens that order, and **Close** brings you back.
- **Columns** (toolbar) hides or shows any column except **Number** and **Date**; hiding **Status** leaves its icon. The choice is remembered in this browser for each user, separately for sales and returns. Returns have no **Order** or **Comment** column. **Customer orders** has its own **Columns** button, with **Comment** and **Entered by** too.
- A document you can post has an **Employee** field (on a phone, a row of names above the post button): it starts with the name chosen last on this device, otherwise your own, and you can change it before posting. A posted document shows it.
- Newest documents come first, 50 to a page; the arrows under the table turn the pages. The row count shows "+" while there are more.
- **Total, this page** adds the amounts of the rows on screen, one line for each currency. It is not the total of the whole list.
- Click a row to select it (or move with the arrow keys). Click the number, double-click the row or press Enter to open it.

| Button | Key | What it does |
|---|---|---|
| **Create** | Ins | Opens an empty invoice form |
| **Copy** | F9 | Opens a new invoice with the selected document's customer, warehouse, lines, VAT exemption basis and comment. Dates are today; the due date is empty |
| **Post** | | Posts the selected draft after you confirm |
| **Mark for deletion** | Del | Marks the selected draft after you confirm. **Unmark** takes the mark off. Nothing is deleted. A marked draft cannot be posted |
| **Print** | | Downloads the PDF of the selected posted document |

A line under the buttons says why some are greyed and names them, for example "Select a row first: Copy, Post, Mark for deletion, Print." Press a greyed button, or its key, to see the reason beside it; "Post the document first" and "Only for a draft" are two such reasons. The same applies on a sales document. The keys do nothing while you type in a field. A keyboard without Ins uses the button.

The row under the toolbar filters the list. **Period** limits it by issue date: All, This month, Last month, This quarter, This year, or From / To. **Customer** picks one customer. **Status** takes Posted, Draft or Marked for deletion, **Warehouse** one warehouse, and **Search** looks in the number and the customer or buyer name. **Clear** removes them all.

**Download.** In the toolbar, **CSV** and **XLSX** download the list with the period, counterparty, search text, status and warehouse you chose. **Customer orders** has the same buttons (period, search text, counterparty and status), and so does **Payment receipts** (period). The order and sales document files end with two columns: **Comment** and **Responsible id**, the internal id of the user who created the document (empty for older documents). The buttons need the list's read permission and `reporting.export` (starter roles Admin and Accountant).

While a save or post is on its way, the invoice and order fields are locked. The invoice tabs still switch.

## Create an invoice

1. Press **Create**. The form is titled "New invoice".
2. Choose the **Customer**, the **Warehouse**, the **Date** and the **Sale date** (both are today by default; today is the date in the company's [time zone](settings.md), not your device's). Type part of a name, or press the choose button (or F4) to open a selection window: search, move with the arrow keys, press Enter or double-click to choose, Esc to close. **Create** in the window adds a new record; it is offered only with the right to add one (customer `parties.write`, product `catalog.write`, warehouse `inventory.write`). The **Product** field on each line works the same way. If you type without picking from the list and leave the box (or press Enter), the text is taken only when it is the whole name or code of exactly one record; otherwise the box is shown empty with **Not chosen: “…”. Pick from the list.**
3. On the **Goods** tab, for each line choose the **Product** and enter **Quantity** (1 by default), **Price** and, if needed, **Discount (%)**. Decimals may be typed with a comma or a dot. **Add line** (Ins) adds a line, **Delete line** (Del) removes the current one. Move between rows with the arrow keys; F2 edits a cell and Esc returns to the row. Empty lines are ignored.
4. If needed: **Additional** tab — **Due date** and **VAT exemption basis**; below the table, **Comment** (up to 1000 characters; it is not printed on the PDF).
5. Amount, VAT and Total appear while you type; the server calculates them. Press **Save** to keep the draft.
6. Press **Post** or **Post and close** and confirm with "Yes" (Enter does not confirm; Esc cancels). Unsaved changes are saved first. A posted document gets its number and can no longer be changed; it is corrected with a credit note.
7. For a posted invoice, **Print: Invoice** downloads the PDF.

On a phone, **Post and close** and **Save** (on a posted invoice, **Print: Invoice** and, when something can be made from it, **Create based on**) are fixed at the foot of the screen. **More** and **Close** are in a row near the top. The invoice's other buttons named on this page are under **More**, and one that is off says why there.

**Close** (Esc) returns to the list. **Save** also works with Ctrl+S and **Post and close** with Ctrl+Enter; posting always asks for confirmation. If there are unsaved changes it asks "Changes are not saved. Do you want to leave?". Opening another section or item from the menu, or the **ErpCore** name, asks nothing: the document stays in its window as you left it. Closing that window from its tab asks the same question.

On a posted invoice, **Actions** shows its journal entries and stock movements. **Create based on** records a payment (needs `payments.write`) or makes a [credit note](#returns-credit-notes) (needs `sales.credit`). It offers only what your rights allow; with neither right there is no **Create based on** button.

A posted invoice says under its totals (on a phone, under its status) whether it is **Not paid**, **Partly paid** or **Paid in full**, with the amount still to be paid and any credit notes. If more was paid than is due, it says **To give back to the buyer**; if credit notes cover it all, **Nothing to pay**. The line needs the permission to read payments. The journal does not show it yet.

## Price list on an order or invoice

Where the company has at least one [price list](set-prices.md#price-lists), a new order and a new invoice show **Price list** in the header, with the default list already chosen. **Not selected** leaves every price to be typed. A credit note has no price list.

- Choosing a product fills in its price from the list, for the document's date. A price you typed before choosing the line's first product stays. Choosing a different product replaces the price; the same product again changes nothing.
- A product with no price in the list leaves **Price** empty, with **No price in "…"** under it. Type the price yourself.
- After you change the price list or the date, the prices on the lines stay. **Update prices from the list** replaces them on every line that has a price in the list; the other lines keep theirs, and the screen says how many.
- A saved price never changes by itself when the list changes. A copy of a document keeps its list and prices.
- Choosing a list needs `sales.write`; others see only its name.

## Comments on orders and invoices

An order or an invoice can carry a comment of up to 1000 characters. Type it in **Comment**, below the lines on the order or invoice form. Credit notes have none. The journals show it in the **Comment** column.

**Do not enter personal data in a comment.** Once the invoice is posted, its comment cannot be changed or erased: the duty to keep the document overrides a request to erase. An order's comment is locked as soon as its invoice is created, even while the invoice is still a draft.

## Customer orders

Open **Sales > Customer orders**.

1. Press **Create**. Choose the customer and the date, add the lines, and press **Save**. **Warehouse** is optional: it is where the goods are reserved (below). **Comment** is optional too; the invoice made from the order gets it.
2. Press **Create based on** and choose **Sales invoice**. The order's warehouse is already chosen; pick one if the order names none. Choose the date, then press **Create**.
3. A draft invoice opens. The order shows **Invoiced** and can no longer be changed.

**Line limits.** Each line needs a quantity above 0, a price of 0 or more and a discount from 0 to 100. Otherwise the order is not saved, whether it is new or a change to a saved one, and what you typed stays on screen.

No invoice is made from an order that is not saved or is marked for deletion.

**Reserved goods.** An open order reserves its goods, and so does the draft invoice made from it, until the invoice is posted or the document is marked for deletion. Services are not reserved. The [stock report](reports.md) shows what is reserved and what is free. An order without a warehouse is counted on the report's **No warehouse** line. A reservation does not stop another document from being posted: posting checks only the stock that is there.

**Low stock warning.** A saved draft invoice that asks for more goods than are free in its warehouse (stock minus what other documents reserve) lists them above the header. It is only a warning and you can still save. Posting is refused if the stock on hand is not enough and the company does not allow negative stock. The warning is hidden while you have unsaved changes, and needs the permission to read stock.

## Record a payment

You need `payments.write` (roles Admin, Accountant and Sales).

1. Open a posted invoice.
2. Press **Create based on** and choose **Payment receipt**.
3. The window shows the invoice total, the credit notes (only when there are some), what was paid, and **Still to be paid**. Check the date, the method (**Cash**, **Card** or **Bank**; it starts at **Cash**) and the amount. With more than one active warehouse, cash and card also ask for the **Till**: it starts at the invoice's warehouse. Then press **Save** (Enter). You see "Payment recorded." A date after today (in the company's time zone) is refused with "The date cannot be after today." (`payments.date_future`, 400); nothing is recorded. While the payment is on its way a second Enter sends nothing.

**Sales > Payment receipts** lists the payments and the money returned to buyers.

## Give money back

You need `payments.refund` (roles Admin, Accountant and Sales). Money is owed to the buyer when a credit note is posted on a paid invoice.

1. Open the posted invoice. Above the header it shows **To give back to the buyer:** and the amount.
2. Press **Give money back**.
3. Fill in **Method** (it starts at **Cash**) and **Amount**, which opens empty. Cash is given back with today's date only. For **Card** and **Bank** you can change **Date**: from the latest payment, credit note or undone refund of the invoice to today. With more than one active warehouse, cash and card also ask for the **Till**.
4. Press **Give money back** (Enter). You see "The money returned is recorded."

More than the buyer is owed is refused, and the most you may give is shown under the field. If the invoice has a payment or credit note dated after today, money cannot be given back before that date. ErpCore issues no fiscal receipt.

## Day total

You need `payments.read` (roles Admin, Accountant and Sales).

1. Open **Sales > Payment receipts** and choose the **Day total** tab. It starts at today; change the date with the arrows, the date box or **Today**.
2. With more than one warehouse, you can choose one **Till**.
3. The screen shows **Money in**, **Returned to buyers**, **Undone** and **Result** for cash, card and bank, the same figures by person and till, and then the entries of the date. Entries recorded that day for another date are listed apart and are not in the total.

This is not the cash in the drawer: there is no opening balance and there are no expenses. Admin and Accountant see the names of other people; others see **You** on their own lines and a dash on the rest.

## Reverse a record entered by mistake

Use this only for a wrong entry, for example a wrong amount or a payment typed twice. Money really given back to a buyer is not a reversal. Admin and Accountant can reverse.

1. Open **Sales > Payment receipts** and click the row.
2. Press **Reverse**.
3. Check the **Reversal date** and write the **Reason** in one line. Do not put personal data in it: it is shown in lists and exports.
4. Press **Reverse**.

The row you reversed stays and is marked **Reversed**. A new row **Reversal** with the opposite amount and your reason appears, and the ledger books the opposite entry on the reversal date. A record is reversed once, and a reversal cannot be reversed. A payment whose money already went back to the buyer cannot be reversed: reverse the money returned first.

## Not enough stock

A posting that needs more than the warehouse holds is refused. The message names the product: "Not enough stock of {name} ({code}): {available} available, {requested} requested." A product without a code has no brackets. The quantities follow the company's number format. Lower the quantity or bring the goods into the warehouse, then post again.

## Returns (credit notes)

**Sales > Returns** lists credit notes; open one to view or print it. Creating one on screen was added by PR #289. It needs `sales.credit`; posting needs `sales.post` and `sales.credit` (starter roles Admin, Accountant and Sales). Lowering a price with no goods back also needs `sales.credit_price` (Admin and Accountant). Without it you credit returned goods only, and an invoice of services alone offers no credit note.

With `sales.credit`, **Create** (Ins) on the **Returns** list opens the **Choose the invoice to return** window: choose a posted invoice, and the credit note form of step 1 opens. Without that right the list has no **Create**.

1. Open a posted invoice. Press **Create based on** and choose **Return (credit note)**. The form is titled "New credit note for {number}".
2. Choose the type: **Goods return** or **Price reduction**. Check the issue date (today by default).
3. For a return, type the quantity returned on each line that applies. Services are not listed: "A service cannot be returned; reduce its price instead." For a price reduction, type the new price.
   Each line also shows **Still creditable** (the invoiced quantity minus what posted returns took) and **Current price** (the price of the latest posted price reduction, else the invoice price). Draft credit notes are not counted. A return cannot be more than **Still creditable**, and a new price must be lower than **Current price** (PR #450).
4. Press **Save**. Amounts are calculated when the draft is saved. The saved draft opens.
5. Press **Post** or **Post and close**.

A credit note draft cannot be changed; create a new one if needed. A price rise would need a debit note, and there is none.

## Document structure

Press **Document structure** on a saved order, invoice or credit note. A window shows the chain: the order, the invoice made from it, its credit notes and its payments, with their amounts. The document you came from is marked "(this document)". For a posted invoice it also shows **Invoice total**, **Credit notes**, **Paid** and **Still to be paid**. A draft credit note is marked "not counted". Without access to payments, the documents still show, but the payments and the four totals are hidden and a note says why. An invoice made from an order before this feature does not store the order: the window opened from that invoice or its credit note does not show the order. Opened from the order, it still shows the invoice.

## Preview a draft as PDF

On an unposted invoice or credit note, press **Preview (PDF)** (PR #289). The button works only when the document is saved and unchanged; otherwise it says "Save the document first." The PDF carries a draft watermark and is not stored.

## The PDF on a phone

On a phone, **Print** does not download the file at once: the PDF opens on a screen of its own, and on a posted invoice or credit note the button is called **Show: Invoice**. **Share** hands the file to the apps on the phone (it is not offered where the browser cannot share a file), **Print** prints it and **Download** saves it. Double tap or pinch to enlarge; **Close** or the phone's Back returns to the document. **Preview (PDF)** of a draft opens the same screen with **Download** only.

## Common errors

| Message | Meaning | Fix |
|---|---|---|
| "Fill in: …" | A required value is missing; the message names it (with the line number) | Fill it in |
| "The document was not saved: …" | The server refused the save, for example because someone else changed the draft (`sales.stale_version`) | Read the reason; reopen the draft if it changed |
| "The document was not posted: …" | For example not enough stock, or a missing VAT exemption basis | Correct the value the reason names |
| "The document was not posted: The issue date is after today." | The date is after today in the company's time zone | Use today or an earlier date |
| "The document was not posted: The issue date is earlier than the latest posted invoice (date)…" (`sales.issue_date_before_last`) | An invoice with a later date is already posted this year, in any warehouse | Use that date or a later one. If that day has not come yet (possible after an upgrade or a change of time zone), post on that day |
| "The document was not posted: This credit note is dated earlier than the latest posted credit note (date)…" (`sales.credit_note_date_before_last`) | A credit note with a later date is already posted, and a saved credit note cannot be changed | Create a new credit note dated that day or later and mark this one for deletion |
| "The document was not posted: A product's unit changed after this draft was saved; open the draft, check the quantity and save it again." (`sales.line_unit_stale`, 400) | The unit of a product on a line was changed after the draft was saved | Open the draft, check the quantity and save it again. |
| "You do not have access to sales documents." | Your role has no permission | Ask an Admin |

## Related pages

- [navigation.md](navigation.md), [partners.md](partners.md), [products.md](products.md), [reports.md](reports.md)
