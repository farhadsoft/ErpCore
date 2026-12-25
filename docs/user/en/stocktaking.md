# Warehouses and stocktaking

## Purpose

Keep the list of warehouses, receive, issue and transfer stock, and record a physical count so that stock matches what is on the shelf.

## Prerequisites

- `inventory.read` to see; `inventory.write` (roles Admin and Warehouse) to save and post.
- At least one product of the goods kind ([products](products.md)).

## Add or change a warehouse

1. Open **Warehouse > Warehouses**.
2. Press **Create**, or open a row. Without `inventory.write` there is no **Create**.
3. Enter **Code** and **Name**. Tick **Inactive** to retire a warehouse.
4. Press **Save**.

## Receive, issue or transfer stock

See [stock documents](stock-documents.md): the three forms, what happens after **Post**, and what to do when posting fails.

## Count stock

1. Open **Warehouse > Stocktaking**.
2. Press **Create** and choose the warehouse. It cannot be changed afterwards.
3. Add a line for each product (its code stands under it, its unit beside the box) and enter the **Counted quantity** (zero or more, at most 4 decimals). A negative number is refused: the screen says "A counted quantity is zero or a positive number with at most 4 decimals", and the API answers "A counted quantity is zero or more." A typed product or warehouse is chosen only when it is the whole name or code ([stock documents](stock-documents.md#receipt-issue-and-transfer)).
4. Press **Save** to keep a draft. If **Save** fails because the connection dropped, look in the list before you try again: a draft may already be there. Pressing **Save** again without changing anything does not make a second draft.
5. Press **Post** or **Post and close** and confirm with "Yes" (Enter does not confirm). The question lists the lines and their number.

### When the stock changed after you counted

The program keeps the book quantity of each product from the moment the product is first saved on the draft. Correcting the number of a line later does not change it. If the stock has changed since (a sale, a receipt, a transfer), posting is refused, nothing is written and the lines are marked. Count the product again, enter the quantity and press **Counted again** on that line. Drafts saved before this update have no kept quantity, so they have to be counted again too.

- Save right after counting. A number counted on paper and typed in after a sale cannot be caught by the program.
- If you sell while you count, count shelf by shelf and post each count at once.
- If the count was changed in another window, saving is refused: close the window and open the count again.

A service product has no stock, so it cannot be counted. The product list on a count still offers services and **Save** keeps the draft, but posting is refused: "The document was not posted: The product '{name}' is a service and has no stock. A service product has no stock. (inventory.product_not_stocked)" Nothing is posted and the count stays a draft. Remove the line and post again. The server's sentence is in English in every language. A count posted before PR #446 is not corrected by it.

## Download the lists

**Warehouses**, **Stocktaking** and **Stock movements** have **CSV** and **XLSX** buttons. Stocktaking downloads with the chosen period, status and warehouse (a posted count belongs to its document date, a draft to the day it was started); Stock movements with the period and warehouse; Warehouses with everything. You need `inventory.read` and `reporting.export` (starter roles Admin and Accountant).

## Expected result

- The stock of each counted product becomes the counted quantity.
- The posted count shows **Expected** and **Difference** per line and can no longer be changed.
- Each product with a difference writes a journal entry a moment later: a surplus as income, a shortage as an expense ([posting reference](posting-reference.md#stock-count)). Do not use a count to enter opening stock: it would be booked as income.

## Related pages

- [stock-documents.md](stock-documents.md), [navigation.md](navigation.md), [reports.md](reports.md), [not-yet-on-screen.md](not-yet-on-screen.md)
