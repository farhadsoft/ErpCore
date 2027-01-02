# Sales documents: the journal and the invoice form

## Purpose

Find, create, post and print invoices on screen, and view credit notes. Added by PRs #230 and #231 (GH #213). Customer orders, payments and movements are described below.

## Prerequisites

- A signed-in session ([getting-started](getting-started.md)).
- Permissions: `sales.read` to see documents, `sales.write` to create and save, `sales.post` to post. The starter roles Admin, Accountant, Cashier, Sales and Shop manager have all three; the Warehouse role has none.
- To create an invoice: a customer ([partners](partners.md)), a product ([products](products.md)) and a warehouse ([warehouses](stocktaking.md)).

## The journal

Open **Sales > Sales documents**. It is also the first screen after sign-in, except for a Cashier, who starts on the home page.

- Columns: **Status** (an icon with **Draft**, **Posted** or **To delete**), **Date**, **Number** (`—` for a draft), **Customer**, **Warehouse**, **Amount**, **Currency**, **Payment**, **Order**, **Comment**, **Employee** (who the document names), **Entered by** (the email of the user who created the document; `—` if that is not known or you may read neither the company's members nor the audit log). **Order** is a link on an invoice made from a customer order; it shows the order's number, opens that order, and **Close** brings you back.
- **Payment** is on the sales list only and needs `payments.read`. For a posted invoice it says **Not paid**, **Left {amount}** (partly paid; on a phone **Partly paid · left {amount}**), **Paid in full**, **Nothing to pay** or **To give back to the buyer:** with the amount. A draft shows `—`.
- **Columns** (toolbar) hides or shows any column except **Number** and **Date**; hiding **Status** leaves its icon. The choice is remembered in this browser for each user, separately for sales and returns. Returns have no **Order** or **Comment** column. **Customer orders** has its own **Columns** button, with **Comment** and **Entered by** too; **Number** and **Date** cannot be hidden there either.
- A document you can post has an **Employee** field (on a phone: the chosen name beside the post button, which opens the list): it starts with the name chosen last on this device, otherwise your own, and you can change it before posting. A posted document shows it.
- On a phone the bar at the foot of a sale you can post also says the **Total** and the number of lines; a tap goes to the totals.
- Newest documents come first, 50 to a page; the arrows under the table turn the pages. The row count shows "+" while there are more.
- **Total, this page** adds the amounts of the posted documents on screen, one line for each currency. It is not the total of the whole list.
- Click a row to select it (or move with the arrow keys). Click the number, double-click the row or press Enter to open it.

| Button | Key | What it does |
|---|---|---|
| **Create** | Ins | Opens an empty invoice form |
| **Copy** | F9 | Opens a new invoice with the selected document's customer, warehouse, lines, VAT exemption basis and comment. Dates are today; the due date is empty |
| **Post** | | Posts the selected draft after you confirm |
| **Mark for deletion** | Del | Marks the selected draft after you confirm. **Unmark** takes the mark off. Nothing is deleted. A marked draft cannot be posted |
| **Print** | | Downloads the PDF of the selected posted document |

A line under the buttons says why some are greyed and names them, for example "Select a row first: Copy, Post, Mark for deletion, Print." Press a greyed button, or its key, to see the reason beside it; "Post the document first" and "Only for a draft" are two such reasons. The same applies on a sales document. The keys do nothing while you type in a field. A keyboard without Ins uses the button.

The row under the toolbar filters the list. **Period** limits it by issue date: All, This month, Last month, This quarter, This year, or From / To. **Customer** picks one customer. **Status** takes Posted, Draft or Marked for deletion, **Warehouse** one warehouse, and **Search** looks in the number, the customer or buyer name, the names of the goods and the total. A number typed alone, such as `21` or `1 250,40`, finds the documents of exactly that total and those with it in their number or name. **Clear** removes them all.

**Download.** In the toolbar, **CSV** and **XLSX** download the list with the period, counterparty, search text, status and warehouse you chose. **Customer orders** has the same buttons (period, search text, counterparty and status), and so does **Payment receipts** (period and method). The order and sales document files end with two columns: **Comment** and **Responsible id**, the internal id of the user who created the document (empty for older documents). The buttons need the list's read permission and `reporting.export` (starter roles Admin and Accountant).

While a save or post is on its way, the invoice and order fields are locked. The invoice tabs still switch.

## Create an invoice

1. Press **Create**. The form is titled "New invoice".
2. Choose the **Customer**, the **Warehouse**, the **Date** and the **Sale date** (both are today by default; today is the date in the company's [time zone](settings.md), not your device's). Type part of a name and pick from the list under the field, or press the choose button (or F4) to open a selection window: search, move with the arrow keys, press Enter or double-click to choose (on a phone one tap on a row is enough), Esc to close. **Create** in the window adds a new record; it is offered only with the right to add one (customer `parties.write`, product `catalog.write`, warehouse `inventory.write`). The **Product** field on each line works the same way. While you type, **Enter** takes the highlighted row of that list: the one whose whole name or code you typed (the upper one if two have it), otherwise the first. A record you typed in full is put on top if the ten rows would leave it out. If you leave the box without picking, the text is taken only when it is the whole name or code of exactly one record; otherwise the box is shown empty with **Not chosen: “…”. Pick from the list.** Under the **Customer** field a name is followed by the phone number, when the card has one, so two people with one name are told apart.
3. On the **Goods** tab, for each line choose the **Product** and enter **Quantity** (1 by default), **Price** and, if needed, **Discount (%)**. Decimals may be typed with a comma or a dot. If you switch to another window in the middle of a number, typing goes on with it when you come back. If a price appears while you are in an empty **Price** box, it is selected, so what you type replaces it. The price is typed without VAT; where the company is a VAT payer, the line under the box reads what one costs with VAT, before the discount (**With VAT**, `DocumentLines.tsx`, `LinePriceWithVat.test.tsx`). **Add line** (Ins) adds a line, **Delete line** (Del) removes the current one. Move between rows with the arrow keys; F2 edits a cell and Esc returns to the row. Empty lines are ignored.
4. If needed: **Additional** tab — **Due date** (left empty, it is the date plus the company's payment term, see [Settings](settings.md#company)) and **VAT exemption basis**; below the table, **Comment** (up to 1000 characters; it is not printed on the PDF).
5. Amount, VAT and Total appear while you type; the server calculates them. Press **Save** to keep the draft.
6. Press **Post** or **Post and close** and confirm with "Yes" (Enter does not confirm; Esc cancels). Unsaved changes are saved first. A posted document gets its number and can no longer be changed; it is corrected with a credit note.
7. For a posted invoice, **Print: Invoice** downloads the PDF.

### A half-made sale

What you type in a new or edited invoice is kept on this device until it is posted, also after a reload of the page, a closed tab or an ended session. The line under the title says "Kept on this device, not recorded yet." The start screen and a new empty invoice show **Unfinished sale** with **Continue** and **Delete**; a new invoice is never filled by itself. It is not on your other devices and another person does not see it. **Close** (it asks first) and sign-out remove it, and it is dropped after 30 days without a change.

### The date and the stock

The goods leave stock on the invoice's **Date**, and the returned goods of a credit note come back on the credit note's date. A past day's stock report counts them on that day. Documents posted earlier are not changed.

A date before today is refused when, for any line:

- the goods were counted on or after that date (`inventory.sold_before_count`);
- the goods' opening stock in that warehouse is dated after it (`inventory.sold_before_opening`);
- on some day from that date to today there would be fewer than none left (`inventory.short_on_date`). The message says the day, the quantity missing and from which date it would do. A company that allows negative stock is not refused for this.

The message names every such line and what to do; a click on it goes to the line. Today's date is always accepted by these rules. Goods you receive today cannot be sold with an earlier date: give the goods receipt the day the goods arrived.

**Selling at the counter.** For a shop's retail buyer, posting also takes the money, in a payment window instead of the question of step 6: [counter sale](counter-sale.md).

**A sale on debt from a shop.** For a named customer in a shop, the question of step 6 is **Post a sale on credit?**: [sell on debt from a shop](counter-sale.md#sell-on-debt-from-a-shop).

On a phone, **Post and close** and **Save** (on a posted invoice, **Show: Invoice** and, when something can be made from it, **Create based on**) are fixed at the foot of the screen. **More** and **Close** are in a row near the top. The invoice's other buttons named on this page are under **More**, and one that is off says why there.

On a phone, a finished line of a sale you can edit is one row: the product, the quantity × the price with VAT, and the line's total. A tap opens the line; tapping another one folds it again. A line that a message points at stays open. **+ Add goods** under the lines opens the product list and puts the cursor in the quantity of the new line. **✕** takes a line out, and **Undo** in the bar under the lines puts it back until your next change.

On a phone the **Date**, **Warehouse**, **Sale date** and **Price list** of an open sale fold into one row; a tap opens them. They stay open when no warehouse is chosen, when one of them has a fault or when there is a warning about prices. This row is in the version after 0.1.16.

On a phone, where the price is locked for you, an open line reads what one costs **With VAT** in large figures, and the keyboard's done key after the quantity closes the keyboard. This too is in the version after 0.1.16.

**Close** (Esc) returns to the list. **Save** also works with Ctrl+S and **Post and close** with Ctrl+Enter; posting always asks for confirmation. If there are unsaved changes it asks "Changes are not saved. Do you want to leave?". Opening another section or item from the menu, or the **ErpCore** name, asks nothing: the document stays in its window as you left it. Closing that window from its tab asks the same question.

**Price and stock when you choose a product.** On an invoice and on a customer order, the list under the product field and the selection window show each product's price and stock, with nothing to tick (`documents/priceColumn.tsx`, `documents/stockColumn.tsx`, `priceStock.test.tsx`).
- **Price with VAT** is what the buyer pays for one, from the document's price list on its date. A company that is not a VAT payer on that date sees **Price**. A product the list does not price says "no price". The column needs `sales.write`. The line itself still holds the price without VAT.
- The stock column shows the quantity on hand in the document's warehouse, or "none". A service shows "Service". If the line already holds more than the warehouse has, it says "<quantity> · not enough". It needs `inventory.read`. Choose the **Warehouse** first: without one there is no stock to show.

**Show stock on a warehouse document.** On a receipt, opening stock or stock count you can tick **Show stock** where you choose a product (`showStock.test.tsx`). A goods issue and a transfer show the stock without a tick, and under each line's quantity too ([stock documents](stock-documents.md)).
1. Choose the **Warehouse** first: without one the list says "Choose a warehouse to see stock."
2. Tick **Show stock**. One more column shows the quantity on hand in the document's warehouse, or "none". A service shows "Service". On a goods issue or a transfer, where the column is always there, it says "<quantity> · not enough" if the line already holds more than the warehouse has.
3. Press the button on a row (or → on the highlighted row) to see the other warehouses, without choosing the product. This works on invoices and orders too.
4. Quantities only: no cost. A price document shows the total of all warehouses; a member limited to some warehouses sees the total of their own.
5. The tick is off at first. It is remembered for each user in that browser. It needs `inventory.read`: without it there is no tick. If the stock cannot be read, the column shows a dash and you can still choose the product.
6. On a phone, a tap on the product field of a line opens the full-screen selection window. There the price is at the top right of each product with the stock under it, and the stock column reads "Not in stock" instead of "none".

On a posted invoice, **Entries and movements** shows its journal entries and stock movements. **Create based on** records a payment (needs `payments.write`) or makes a [credit note](#returns-credit-notes) (needs `sales.credit`). It offers only what your rights allow; with neither right there is no **Create based on** button.

A posted invoice says under its totals (on a phone, under its status) whether it is **Not paid**, **Partly paid** or **Paid in full**, with the amount still to be paid and any credit notes. If more was paid than is due, it says **To give back to the buyer**; if credit notes cover it all, **Nothing to pay**. The line needs the permission to read payments. The sales list shows it in the **Payment** column.

### A company that is not a VAT payer

When the company is not a VAT payer on the document's date, a draft invoice has no VAT column and one **Total** column, and the form says why above the lines (on a phone, under the line). An order, the question before posting and the posted document show no VAT either, and prices are what the buyer pays. A posted document keeps what it was posted with, whatever the company's status is today.

### Print with or without tax numbers

A company of Azerbaijan that was not a VAT payer has two papers for such an invoice and its credit notes. On **Print**, **Show: Invoice** (on a credit note **Show: Return** or **Show: Credit note**) and **Preview (PDF)** the question **Print form** asks which one: **With tax number** or **Without tax number**, which leaves out the tax number of the seller and of the buyer. Nothing is remembered: the question comes each time. There is no question, and the full paper prints, for a document with VAT, for a company of another country, and where neither the company nor the customer has a tax number (on a posted document: the numbers written on it). On a phone you choose first; **Share**, **Print** and **Download** then use that file.

## Price list on an order or invoice

Where the company has at least one [price list](set-prices.md#price-lists), a new order and a new invoice show **Price list** in the header, with the default list already chosen. **Not selected** leaves every price to be typed. A credit note has no price list.

- Choosing a product fills in its price from the list, for the document's date. A price you typed before choosing the line's first product stays. Choosing a different product replaces the price; the same product again changes nothing.
- A product with no price in the list leaves **Price** empty, with **No price in "…"** under it. Type the price yourself.
- After you change the price list or the date, the prices on the lines stay. **Update prices from the list** replaces them on every line that has a price in the list; the other lines keep theirs, and the screen says how many.
- **Typing prices needs a right.** An Admin, a member with the **Price editor** role and a member with a [selling limit](api-appendix.md#members-lowest-selling-price) type prices and discounts. For everybody else, an Accountant too, **Price**, **Discount (%)** and **Price list** are read-only, and a line above the goods says so:
  - every line takes the price of the default list for today, without a discount; a changed product, customer or date reads the prices again;
  - a product without a price is not sold: the form names the line. Ask the Admin to add the price, or delete the line;
  - a line is added or changed only on a document dated today: **Set today's date** puts the document on today at today's prices;
  - the saved prices of a draft stay until something on the line changes. Where they differ from today's, the price of today stands under the box, and **Update prices from the list** takes it;
  - a copy takes today's prices from the default list, without a discount.
- A saved price never changes by itself when the list changes. For someone who types prices, a copy of a document keeps its list and prices. For a member with a selling limit and without **Price editor**, a list that is neither their own nor the default changes in the copy to their own (or, without one, the default); the prices stay.
- Choosing a list needs `sales.write`; others see only its name. A member with a selling limit and without **Price editor** can choose only their own list, the default one, or the one already on the document while the customer stays the same.

## Comments on orders and invoices

An order or an invoice can carry a comment of up to 1000 characters. Type it in **Comment**, below the lines on the order or invoice form. Credit notes have none. The journals show it in the **Comment** column.

**Do not enter personal data in a comment.** Once the invoice is posted, its comment cannot be changed or erased: the duty to keep the document overrides a request to erase. An order's comment cannot be changed while the order has an invoice that is not marked for deletion, even while that invoice is still a draft.

## Customer orders

Open **Sales > Customer orders**.

**The order number.** An order gets its number the first time it is saved, for example `SF/2026/0007`, and the number does not change afterwards. You see it in the **Number** column of the list, in the title of the order, in **Document structure**, and on an invoice made from the order: the **Order** column of the sales documents and the **Order** field of the invoice. Press the number in the list to open the order; type it in **Search** to find it. If you are not shown the number of another shop's order, the invoice says just **Order** in its place.

1. Press **Create**. Choose the customer and the date, add the lines, and press **Save**. **Warehouse** is optional: it is where the goods are reserved (below). **Comment** is optional too; the invoice made from the order gets it.
2. Press **Create based on** and choose **Sales invoice**. A window lists the lines with their **Price**, **Ordered**, **Already sold**, **Still open** and **Sell now**. Every line with something open is ticked and its whole open quantity is filled in; a fully sold line is shown greyed out. The order's warehouse is already chosen; pick one if the order names none. Choose the date.
3. To sell everything open, press **Create**. To sell part of it, type smaller quantities, or clear a line's tick to leave it out (**All lines** ticks or clears them all). A ticked line needs a quantity above 0 and not above what is open. A draft invoice opens with the chosen lines, at the order's prices and discounts. The order can no longer be changed. Once you post the invoice, the line under the title says the order is partly sold, or sold in full (see below). Once its invoices cover everything on it, its status is **Invoiced**; until then **Create based on** makes the next invoice.

**An order with money taken on it** keeps the order's prices. Where a price has gone down since, the line offers two: **order** (chosen) and **today**; today's price has no discount. With the right to read payments the window also shows **This invoice**, **From money held on the order**, **Stays held on the order** and **To pay**. They are worked out from the lines chosen; the invoice's own figures count. If today's price stops being lower before you press **Create**, nothing is made: the line says so and takes the order's price.

**Sales at an old price.** **Sales > Sales at an old price** (right to override a price) lists what was posted at an order's older price below the lowest price: date, invoice, order, warehouse, product, quantity, price, discount, lowest price, the money taken then (with the right to read payments), who created and who posted. Filter by period and warehouse.

**What an order says: Paid, Moved, Sold.** The **Customer orders** list has three columns, and the line under the title of an open order says the same. Each state is **No**, **Part** or **Full** (in the list; the order says **Not sold**, **Partly sold**, **Sold in full**, and the same for moved and paid).
- **Sold:** how much of the order's lines is on posted invoices. A draft invoice counts for nothing.
- **Moved:** how much of the goods the order's warehouse has taken in from transfers sent for this order. **Full** means something was taken in and nothing is left to send or on the way; goods already sold from the warehouse's own stock need no transfer. A dash means the question does not arise: the order has no goods, or it is sold in full and nothing was ever sent for it.
- **Paid** (only with the right to read payments): **Not paid**, **Partly paid** or **Paid in full**. The list shows the amount paid; the line under the title shows the amount paid and the order's value (for example `180.00 / 405.00`). Neither shows figures while the order is **Not paid**. It counts the money held on the order and what was paid on its posted invoices, less credit notes; extra goods on an invoice do not count. An order that is sold in full with nothing owed reads **Paid in full**, even when the amount is below the order's value (for example sold at today's lower price).
- The states are read from the server. After you save the order or move money on it, the line under the title reads them again. They do not change the order's status badge: it stays **Draft** until its invoices cover everything.
- The columns can be hidden in the list's column choice. Without the right to read payments there is no **Paid** column.

**Line limits.** Each line needs a quantity above 0, a price of 0 or more and a discount from 0 to 100. Otherwise the order is not saved, whether it is new or a change to a saved one, and what you typed stays on screen.

No invoice is made from an order that is not saved or is marked for deletion.

**Selling an order in parts.** The lines of a partly sold order show **Sold** and **Open**; quantities on draft invoices count as sold. Under the lines, **Invoices of this order** lists each invoice with its date, warehouse and state; press one to open it. You see the invoices of your own shops only. Lower a quantity on a draft invoice and save it, or mark that invoice for deletion, and what you took off can be sold again with **Create based on**. If the order changed while the window was open, nothing is created: the window shows the quantities as they are now, cuts a quantity that is above what is open, says what you had entered, and waits for you to press **Create** again. A line that was added, or whose product, price or discount changed, is ticked with all that is open, and the window says the lines changed. A price below your lowest price is refused, and the line names the lowest price.

- While an order has an invoice that is not marked for deletion, the order cannot be changed: saving it is refused. Such an invoice keeps the order's customer.
- An order with an invoice, marked or not, cannot be deleted.
- An order with a draft invoice cannot be marked for deletion. Once its invoices are posted, marking it closes the part not sold; the question says so before you confirm. Remove the mark to sell the rest again.
- A marked invoice cannot be unmarked while its order is marked, after the order's customer was changed, or when the goods have since been invoiced again. If you have a [selling limit](api-appendix.md#members-lowest-selling-price), it is also refused when a price on the invoice is below your lowest price today and the order no longer has that quantity left at the same price and discount.

**Reserved goods.** An open order reserves, in its warehouse, what is not yet on an invoice made from it. A draft invoice made from an order reserves its own goods in its own warehouse. A reservation ends when the invoice is posted or the document is marked for deletion; marking only the invoice gives the goods back to the order. Services are not reserved. The [stock report](reports.md) shows what is reserved and what is free. An order without a warehouse is counted on the report's **No warehouse** line. A reservation does not stop another document from being posted: posting checks only the stock that is there.

**Low stock warning.** A saved draft invoice that asks for more goods than are free in its warehouse (stock minus what other documents reserve) lists them above the header. It is only a warning and you can still save. Posting is refused if the stock on hand is not enough and the company does not allow negative stock. Goods already called short under their line are not listed above again; only what other documents reserve is left there (in the version after 0.1.16). The warning is hidden while you have unsaved changes, and needs the permission to read stock.

## Sending an order's goods to its shop

The warehouse sends the goods of a customer order to the shop named in the order's **Warehouse** field, as a warehouse transfer. You need the permission to send for orders (`sales.order_transfer`; roles Admin and Warehouse; in a company that existed before this permission, only Admin has it until you add it to a role).

1. Open **Warehouse > Send for orders**. It lists the orders with goods left to send, with the shop, the goods, whether any have **Moved** and whether any are **On the way**. Narrow it with **Shop** or **Search** (order number or product). No price, customer or money is shown. From the order itself the same window opens with **Create based on > Warehouse transfer**.
2. Open an order and press **Send**. Choose **From warehouse**. **To warehouse** is the order's shop and the date is today. Every line with something left is ticked with the whole quantity **To send**; lower it or clear the tick. A product kept by series asks for the series. **In stock** shows what the chosen warehouse holds, if you may read stock.
3. Press **Send**. If you manage warehouse settings and transfers move at once, the button reads **Move**.

Then:

- The order can no longer be changed. Its lines show **Moved** and **On the way**, and **Transfers of this order** lists each transfer. An order with goods on the way cannot be marked for deletion.
- While **Receiving must be confirmed** is on, the shop receives the goods as [goods on the way](goods-on-the-way.md).
- Goods the shop has already sold from its own stock are not counted in **To send**.
- A posted transfer cannot be changed or cancelled.

## Money on a customer order

You can take money on an order before the goods are invoiced, give it back, and undo an entry made by mistake. It needs a company that is not a VAT payer and an order that is saved and has a **Warehouse**. When you post the invoice of the order, the money held is used on it by itself, for the ordered goods the invoice sells and at no more than the order's prices; nobody chooses an amount. A draft invoice of the order shows under its totals **From money held on the order** and **To pay** (with `payments.read`; the two lines are hidden while there are unsaved changes), and a posted one shows **From money held on the order**. The rest of the invoice is paid the ordinary way. While money is held, an invoice of the order for another customer or from another warehouse is refused when you post it (`sales.order_advance_customer_mismatch`, `sales.order_advance_other_shop`, 409). **Money on this order** shows each use as a row, **Used on invoice** and its number, with the amount taken from what is held. The rows are in date order, oldest first. **Take back** is on a use row only for a member with `payments.reverse`, and not on a row that was already taken back.

**Who can take money, and when.** Advances are for a company that is **not a VAT payer**. The account that holds the money, 543, is marked "accountant to confirm" in [posting reference](posting-reference.md): until the accountant says it is right, do not take a real advance.

| To | You need |
|---|---|
| see the money on an order | `payments.read` (without it the order shows nothing about money) |
| take money | `payments.write` |
| give money back | `payments.refund` |
| undo an entry, take money back from an invoice | `payments.reverse` |

1. **Take money.** Open the order in **Sales > Customer orders**, press **Create based on** and choose **Payment receipt** (once the order has money, **Payment receipt** is also in **Money on this order**). Choose **Method** and the till, type **Amount** and press **Save**. **Can take up to** is the value of the goods not yet on a posted invoice, less the money already held. A draft invoice does not stop it, also when it covers the whole order.
2. **Give money back.** In **Money on this order** press **Give money back**, choose the method and the till, type the amount and the reason. You cannot give back more than is held. Cash goes back up to the cash the customer paid on this order, less the cash already given back on it and on its invoices; the rest goes back the way it was paid. Only someone who may undo entries (`payments.reverse`) can give back more in cash.
3. **Undo a wrong entry.** Press **Reverse** on its row and type the reason. It is for money that was entered by mistake; money that really goes back to the customer is given back.
4. **Take money back from an invoice.** When money was used on an invoice by mistake, press **Take back** on that row and type the reason. The money is held on the order again, dated today, and the invoice owes it. It cannot be used on that invoice a second time: the invoice is paid the ordinary way. It is refused while money given back on the invoice rests on the amount (undo that refund first) and while the order is marked for deletion.

Every entry is dated today: an earlier date, also the date of a bank statement, cannot be chosen.

While money is on an order:

- While some of it is held, the lines cannot be changed and the order cannot be marked for deletion. The date and the comment can.
- From the first entry on, the customer and the warehouse cannot be changed and the order cannot be deleted, also after all of the money went back.
- The first money checks the order's prices against your [lowest selling price](api-appendix.md#members-lowest-selling-price). An order priced below it needs a member without that limit to take the first money.

## Record a payment

You need `payments.write` (roles Admin, Accountant, Cashier, Sales and Shop manager).

1. Open a posted invoice.
2. Press the yellow **Take payment** button, which stands on the invoice while something is still owed, or press **Create based on** and choose **Payment receipt**. On a retail sale whose payment was taken back, the button is **Record payment**, in the notice above the document.
3. The window shows the invoice total, the credit notes (only when there are some), what was paid, and **Still to be paid**. Check the date, the method (**Cash**, **Card** or **Bank**; it starts at **Cash**) and the amount. An amount has at most two decimal places; with more, the window says "Enter the amount as a number with at most two decimal places, for example 10.50." With more than one active warehouse, cash and card also ask for the **Till**: it starts at the invoice's warehouse. For **Cash** there is also an optional **Money received** box: under it stands the **Change**, or **Short by**; the figure is not saved. Then press **Save** (Enter). You see "Payment recorded." A date after today (in the company's time zone) is refused with "The date cannot be after today." (`payments.date_future`, 400); nothing is recorded. While the payment is on its way a second Enter sends nothing.

**Sales > Payment receipts** lists the payments, the money returned to buyers, and the money taken and given back on customer orders with the order's number. Whoever may read customers also sees the customer's name; others see a dash.

If the customer has an advance from the old program, the invoice can be [paid from it](old-debts.md#pay-an-invoice-from-the-advance).

## Print a payment receipt

The receipt is the paper for money a buyer paid. It is one A4 page with two identical copies, **Buyer’s copy** and **Shop’s copy**, each with lines to sign. With a long list of goods or documents it is two pages. It is not a cash register receipt (`PaymentReceipt.tsx`, `PaymentReceipt.test.tsx`).

**Right after you take the money.** The screen keeps the line "Payment recorded." with **Print receipt** and **Close**; on an invoice, if you may write sales, also **New sale**, which opens an empty sale in the same window. Press **Print receipt**. You can press it again for another paper. You get this line:

- after **Create based on > Payment receipt** on an invoice;
- after a [counter sale](counter-sale.md) that you posted on the invoice with **Post**;
- after **Post** on the invoice, then **Post and take payment**, for a [sale on debt from a shop](counter-sale.md#sell-on-debt-from-a-shop);
- after **Take payment** on an [old debt](old-debts.md);
- after [a customer’s whole debt is taken as one sum](old-debts.md#take-a-customers-whole-debt-as-one-sum).

A counter sale paid in cash also shows this line after **Post and close** and after posting from the invoice list. A card or bank counter sale posted that way has no such line, and neither has money on a customer order. Print the receipt from the list then.

**Later, from the list** (`payments.read`).

1. Open **Sales > Payment receipts**. It starts on the **Entries** tab.
2. Select the row of the money you took.
3. Press **Print receipt**.

Money given back, a reversed payment and a reversing entry have no receipt: **Print receipt** is off and says why.

**What is on the paper**

- The company, the title **Payment receipt**, the number of the invoice, the order or the old document, and the date of the payment. The time is shown too when the payment was entered that same day. A receipt has no number of its own.
- **Buyer**, **Amount paid**, **Method**, **For invoice** (or **Old document**, or **Order**), **Left to pay** and **Taken by**. A line with nothing to say is left out. Money on an order has no **Left to pay**.
- A receipt of one invoice lists its goods under these lines: **Product**, **Quantity** and **Amount**. Both copies fit on one page with up to about eight goods lines (fewer when names are long); with more, the shop’s copy goes to a second page. A receipt for an old document, an order or several documents lists no goods.
- Money that paid several documents at once is one receipt: **Amount paid** is all of it, **Documents paid** lists each document’s number and sum, then **Customer still owes in all**. There is no document number in the title. A long list puts the shop’s copy on a second page.
- A receipt of one document says **Customer still owes in all** only when the customer owes more than what is left on that document.
- A member limited to some shops who may not see every document of that money gets one receipt for each document.
- **Left to pay** is what is owed when you print, not when the money was taken. The date and time it is owed as of are next to it, also on a receipt printed right after the payment.
- A member who is limited to some warehouses gets a receipt for an old debt without **Left to pay**.
- **Paid by** and **Received by**, to sign.

If the receipt cannot be loaded, the screen says so. The payment is recorded: do not enter it again. Press **Print receipt** again.

**How to test it in the UI**

1. As a Sales member, open a posted invoice that is not fully paid. Press **Create based on > Payment receipt**, enter a part of the amount and press **Save**. Expected: "Payment recorded." with **Print receipt**.
2. Press **Print receipt**. Expected: one page with two copies, the amount you typed and the rest as **Left to pay**.
3. Open **Sales > Payment receipts**, select that row and press **Print receipt**. Expected: the same receipt, with today's date and time next to **Left to pay**.

## Give money back

You need `payments.refund` (roles Admin, Accountant, Cashier, Sales and Shop manager). Money is owed to the buyer when a credit note is posted on a paid invoice.

1. Open the posted invoice. Above the header it shows **To give back to the buyer:** and the amount.
2. Press **Give money back**.
3. **Method** starts on the way the sale was paid (when the invoice has both cash and card or bank money: **Cash** if the cash covers what is given back, otherwise whichever took the most). Change it if needed and check **Amount**, which starts at what can be given back. Cash is given back with today's date only. For **Card** and **Bank** you can change **Date**: from the latest payment, credit note or undone refund of the invoice to today. With more than one active warehouse, cash and card also ask for the **Till**.
4. Press **Give money back** (Enter). You see "The money returned is recorded."

More than the buyer is owed is refused, and the most you may give is shown under the field. If the invoice has a payment or credit note dated after today, money cannot be given back before that date. ErpCore issues no fiscal receipt.

**Cash is given back up to the cash taken on the invoice.** Give money paid by card or by bank back the same way. The cash of an invoice is its cash payments and the cash it used from its order's money, less the cash already given back on it. While the order still holds money, the order keeps the cash first. Cash already given back on the order or on its other invoices counts too. Giving more in cash also needs the right to reverse (`payments.reverse`, Admin and Accountant); without it nothing is recorded and you are told that no more than the cash taken can be given back in cash (`payments.cash_above_taken`).

## Day total

You need `payments.read` (roles Admin, Accountant, Cashier, Sales and Shop manager).

1. Open **Sales > Day total** (it is also the **Day total** tab of **Payment receipts**). It starts at today; change the date with the arrows, the date box or **Today**.
2. With one warehouse the day total is that warehouse's. With more, the screen opens on the till last chosen in this browser, and on **All** if none was ever chosen; choose another in **Till**. Under **All**, for today, members with `payments.out` see **Should be in the tills (cash)**: what each till holds, and a tap on a till chooses it. A member limited to some warehouses always has one of their own chosen and cannot choose all tills together; with only one warehouse the screen says **Till:** and its name.
3. On a phone this part is folded when what should be in a till stands above it; tap the heading to open it. Under **Money recorded today** (or **Money recorded for** the date) the screen shows **Money in**, **Returned to buyers**, **Undone** and **Result** for cash, card and bank, the same figures by person and till, and then the entries of the date. Entries recorded that day for another date are listed apart and are not in the total. Money taken on a customer order counts on the day it was taken.
4. **Paid from advances** lists the orders whose money an invoice used on that date. It is not added to the totals, because the money was counted when it was taken. Under **All** it also lists the [advances from the old program](old-debts.md#pay-an-invoice-from-the-advance) that paid an invoice that day.

**The end of one shop's day.** When one till is chosen, two more parts stand above the money:

- **Should be in the till (cash)**, for today only (on a phone the figure also stands large above the lines): **Start of the day**, what moved the money and **Now**. Lines that are zero are left out. It is shown to a member limited to that shop, and to members with `payments.out` (see [tills](tills.md)). For another date the screen says "What should be in the till is shown for today only."
- **Sold today, not paid** (for another date **Sold on** the date**, still not paid**): how many invoices and how much is left, then each invoice with its customer, **Amount** and **Left**. **Record payment** (needs `payments.write`) takes the money there; the number opens the invoice (needs `sales.read`). When nothing is owed it says "Everything sold today is paid."

**On paper.** **Print** gives an A4 sheet of one till's day, with the figures read again as you press it. If all tills are shown together, choose one first. The sheet has:

- the shop and the cashier: the employee last chosen on this device, or your own name;
- for today, and only for those who see **Should be in the till (cash)**: every line of it, zeros too, and room to write **Counted** and **Difference** by hand;
- the money by method;
- each invoice of the date that is not paid, with its amount, what was paid and what is left. Goods given back stand under the customer as **Credit notes**;
- places to sign for the one who hands the till over and the one who receives it.

If a part cannot be read, nothing is printed and the screen says so. Press **Print** again.

In a company with one warehouse a member without a limit has no **Till** to choose, so these two parts are not shown.

The money by method is not the cash in the drawer: there is no opening balance, there are no expenses, and card and bank payments are not part of the cash in the till. Admin and Accountant see the names of other people; others see **You** on their own lines and a dash on the rest.

## Money on orders

You need `payments.read`. In **Sales > Payment receipts** choose the **Money on orders** tab: it lists the customer orders that hold money at the end of the chosen day, and the total. Click an order to open it. After the orders come the [advances from the old program](old-debts.md#advances-customers-paid-before-you-started). If you work in some warehouses only, you see the orders of those and no such advance.

## Reverse a record entered by mistake

Use this only for a wrong entry, for example a wrong amount or a payment typed twice. Money really given back to a buyer is not a reversal. Admin and Accountant can reverse.

1. Open **Sales > Payment receipts** and click the row.
2. Press **Reverse**.
3. Check the **Reversal date** and write the **Reason** in one line. Do not put personal data in it: it is shown in lists and exports.
4. Press **Reverse**.

The row you reversed stays and is marked **Reversed**. A new row **Reversal** with the opposite amount and your reason appears, and the ledger books the opposite entry on the reversal date. A record is reversed once, and a reversal cannot be reversed. A payment whose money already went back to the buyer cannot be reversed: reverse the money returned first.

## Not enough stock

A posting that needs more than the warehouse holds is refused. The message names the product. On a stock document: "Not enough stock of {name} ({code}): {available} available, {requested} requested." When you post a sales invoice from the list, the message names the invoice and the warehouse too: "Draft invoice of {date}, {customer}: warehouse “{warehouse}” has {available} of {name} ({code}); {requested} requested." When several goods are short, all of them are listed. A product without a code has no brackets. The quantities follow the company's number format.

Lower the quantity or, if the wrong warehouse is chosen, choose the right one, then post again. If the goods are in the warehouse but not in stock, they have to be received (`inventory.write`). To a member without that right (a Cashier, for example) the sales screen says to ask the warehouse keeper or an administrator.

In the version after 0.1.16, if you may post the sale, a short line says so under its product as soon as the goods are added or the quantity is typed; stock is checked again when you post. On the invoice, a post refused for stock opens no window: the cursor goes to the first short line. The words are **{available} left, {requested} asked.**, or **None left in stock. Available: {available}.** **Make it {available}** writes what is left into the quantity, and **Delete line** takes the line out (on a phone, **Undo** puts it back until your next change). What the other lines of the same goods take, above or below, is not offered to a short line, and this follows as you change or remove those lines. When nothing is left of any short product, the message does not offer to lower the quantity. The words under a line go away when you change its quantity or product, or the warehouse, and stock is asked again. When the goods are in stock in another condition, the words say so too; for goods kept by series they advise writing the rest on a separate line from another series. Under the first short line stands what else can be done: choose another warehouse or receive the goods, or, without the right to receive them, whom to ask.

On a sales invoice the goods are checked as soon as you press **Post**: when some are short, the window that takes the money does not open and no message appears: the line says it, as above. On 0.1.16 the message appears in a window. A sale stopped by this early check is not saved by it: a new sale stays unsaved. A sale refused later, at posting, stays saved as a draft, and the screen says so: under the first short line when it was refused for stock, otherwise in the message. The totals under the sales list and the credit note list count posted documents only.

## Returns (credit notes)

**Sales > Returns** lists credit notes; open one to view or print it. Creating one on screen was added by PR #289. It needs `sales.credit`; posting needs `sales.post` and `sales.credit` (starter roles Admin, Accountant, Cashier, Sales and Shop manager). Lowering a price with no goods back also needs `sales.credit_price` (Admin and Accountant). Without it you credit returned goods only, and an invoice of services alone offers no credit note.

On a phone, tap a return's row to open it: a draft has no number yet.

With `sales.credit`, **Create** (Ins) on the **Returns** list opens the **Choose the invoice to return** window: choose a posted invoice, and the credit note form of step 1 opens. Without that right the list has no **Create**.

1. Open a posted invoice. Press **Create based on** and choose **Return (credit note)**. The form is titled "New credit note for {number}".
2. With `sales.credit_price`, choose the **Type**: **Goods return** or **Price reduction**. Without that right there is no choice and the form is a return. Check the issue date (today by default). It cannot be before the invoice's date: saving or posting is then refused. A draft dated before its invoice is marked for deletion and created again. A member limited to some warehouses writes today's date only ([several shops](several-shops.md#8-limit-a-member-to-their-own-warehouses)).
3. For a return, type the quantity returned on each line that applies. Services are not listed: "A service cannot be returned; reduce its price instead." For a price reduction, type the new price.
   Each line also shows **Still creditable** (the invoiced quantity minus what posted returns took) and **Current price** (the price of the latest posted price reduction, else the invoice price). Draft credit notes are not counted. A return cannot be more than **Still creditable**, and a new price must be lower than **Current price** (PR #450).
4. The totals show under the lines as you type. Press **Save**. The saved draft opens.
5. Press **Post** or **Post and close**. In the version after 0.1.16, with `sales.post`, the return form itself has **Post** (Ctrl+Enter): it saves the draft and asks once. When money is then owed to the buyer, the window that gives it back opens by itself. In that version, on a phone a return line shows the quantity sold, the price before discount (with VAT for a VAT payer; a discount is added) and the field for the quantity returned.

A credit note draft cannot be changed; create a new one if needed. A price rise would need a debit note, and there is none.

## Document structure

Press **Document structure** on a saved order, invoice or credit note. A window shows the chain: the order, the invoices made from it, their credit notes and payments, with their amounts. When more than one of the order's invoices is posted and you open the window from the order, the totals are shown for each invoice separately, and the payments, oldest first, name their invoice. The document you came from is marked "(this document)". For a posted invoice it also shows **Invoice total**, **Credit notes**, **Paid** and **Still to be paid**. A draft credit note is marked "not counted". Without access to payments, the documents still show, but the payments and the four totals are hidden and a note says why. An invoice made from an order before this feature does not store the order: the window opened from that invoice or its credit note does not show the order. Opened from the order, it still shows that invoice.

## What the printed document shows

- **One line for each product**, with the unit price, the discount and the amounts beside it. Under the lines: how many lines there are, and the quantity for each unit apart (pieces are not added to kilograms).
- **The total and two signature lines**, "Handed over by" and "Received by", on every document. The last two lines always stay on the same page as the total and the signatures.
- **Numbers and dates as on the screen**: the paper follows the company's number and date format ([settings](settings.md)). Until one is saved, it follows the document's language. The paper always shows the currency's code, such as AZN, and two decimals in amounts (up to four in a unit price).
- **The company's phone**, in the seller's block, when it is filled in in the company's details. A document keeps the phone it was posted with; one posted before the phone was filled in, or before this version, prints none.

A document whose PDF was already made keeps that PDF: it is not drawn again. The copy [without tax numbers](#print-with-or-without-tax-numbers) is not kept: it is drawn each time, so it has this layout for an older document too.

## Preview a draft as PDF

On an unposted invoice or credit note, press **Preview (PDF)** (PR #289). The button works only when the document is saved and unchanged; otherwise it says "Save the document first." The PDF carries a draft watermark and is not stored.

## The PDF on a phone

On a phone, **Print** does not download the file at once: the PDF opens on a screen of its own, and on a posted invoice the button is called **Show: Invoice** (on a posted credit note **Show: Return**, or **Show: Credit note** for a price reduction). **Share** hands the file to the apps on the phone (it is not offered where the browser cannot share a file), **Print** prints it and **Download** saves it. Double tap or pinch to enlarge; **Close** or the phone's Back returns to the document. **Preview (PDF)** of a draft opens the same screen with **Download** only.

## Common errors

| Message | Meaning | Fix |
|---|---|---|
| "Fill in: …" | A required value is missing; the message names it (with the line number) | Fill it in |
| "The document was not saved: …" | The server refused the save, for example because someone else changed the draft (`sales.stale_version`) | Read the reason; reopen the draft if it changed |
| "The document was not posted: …" | For example not enough stock, or a missing VAT exemption basis | Correct the value the reason names |
| "The document was not posted: The document changed after you opened it; reload it and try again." (`sales.stale_version`). From an order: "The invoice was not created: …" | The document was changed in another window or by another person, so nothing was posted or created | Reload, check the document, then try again |
| "The document was not posted: The issue date is after today." | The date is after today in the company's time zone | Use today or an earlier date |
| "The document was not posted: The issue date is earlier than the latest posted invoice (date)…" (`sales.issue_date_before_last`) | An invoice with a later date is already posted this year, in any warehouse | Use that date or a later one. If that day has not come yet (possible after an upgrade or a change of time zone), post on that day |
| "The document was not posted: This credit note is dated earlier than the latest posted credit note (date)…" (`sales.credit_note_date_before_last`) | A credit note with a later date is already posted, and a saved credit note cannot be changed | Create a new credit note dated that day or later and mark this one for deletion |
| "The document was not posted: … was counted on (date), so it cannot leave stock on (date)…" (`inventory.sold_before_count`) | The goods were counted on or after the document's date | Date the invoice after the count, or today if the count was today; for a credit note, create a new one dated the same way and mark this one for deletion |
| "The document was not posted: … has opening stock from (date)…" (`inventory.sold_before_opening`) | The document is dated before the goods' opening stock | Use that date or a later one; for a credit note, create a new one and mark this one for deletion |
| "The document was not posted: … on (date) there were … in stock…" (`inventory.short_on_date`) | On some day from the document's date to today the warehouse did not have enough | Use the date or the quantity the message gives, or first enter the missing goods with a goods receipt dated on or before the document |
| "The document was not posted (line {line}): {product}: the unit changed from “{was}” to “{now}” after this draft was saved. Check the quantity and save the draft again." Several such lines are listed one by one (`sales.line_unit_stale`, 400) | The unit of a product on a line was changed after the draft was saved | Open the draft, check the quantity and save it again. |
| "The document was not saved: Correct the lines listed below. …", each line with "This product is inactive or marked for deletion. Choose another product or delete the line." (`sales.product_invalid`, 400). With one such line, the sentence itself gives the reason and the line number | Products on the lines are no longer active or are marked for deletion | Change or delete every marked line, then save again |
| "You do not have access to sales documents." | Your role has no permission | Ask an Admin |

## Related pages

- [navigation.md](navigation.md), [partners.md](partners.md), [products.md](products.md), [reports.md](reports.md)
