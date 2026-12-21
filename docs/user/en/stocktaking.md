# Warehouses and stocktaking

## Purpose

Keep the list of warehouses, receive, issue and transfer stock, and record a physical count so that stock matches what is on the shelf.

## Prerequisites

- `inventory.read` to see; `inventory.write` (roles Admin and Warehouse) to save and post.
- At least one product of the goods kind ([products](products.md)).

## Add or change a warehouse

1. Open **Warehouse > Warehouses**.
2. Press **+ Create**, or open a row.
3. Enter **Code** and **Name**. Tick **Inactive** to retire a warehouse.
4. Press **Save**.

## Receive, issue or transfer stock

1. Open **Warehouse > Goods receipt**, **Goods issue** or **Warehouse transfer**.
2. Choose the **Warehouse**. A transfer asks for **From warehouse** and **To warehouse**, which must differ. Only active warehouses are offered.
3. On each line choose a **Product** (goods only) and enter the **Quantity** (above zero, at most 4 decimals). **Add line** adds more. A receipt also asks **Unit cost without VAT**, in the company's base currency. An issue or a transfer uses the average cost of the source warehouse.
4. Press **Post**, then **Post** again in the confirmation dialog. There is no draft, and a posted document cannot be changed or cancelled. These documents have no number and no list of their own: see **Warehouse > Stock movements**.
5. **+ Create** starts the next document.

A receipt and an issue reach the accounts in the background. A transfer does not (GH #42). Without `inventory.write` the form opens, but posting is refused.

## Count stock

1. Open **Warehouse > Stocktaking**.
2. Press **+ Create** and choose the warehouse. It cannot be changed afterwards.
3. Add a line for each product and enter the **Counted quantity** (zero or more, at most 4 decimals). A negative number is refused: the screen says "A counted quantity is zero or a positive number with at most 4 decimals", and the API answers "A counted quantity is zero or more."
4. Press **Save** to keep a draft. If **Save** fails because the connection dropped, look in the list before you try again: a draft may already be there. Pressing **Save** again without changing anything does not make a second draft.
5. Press **Post** or **Post and close** and confirm with "Yes" (Enter does not confirm).

A service product has no stock, so it cannot be counted. The product list on a count still offers services and **Save** keeps the draft, but posting is refused: "The document was not posted: The product '{name}' is a service and has no stock. A service product has no stock." Nothing is posted and the count stays a draft. Remove the line and post again. The server's sentence is in English in every language. A count posted before PR #446 is not corrected by it.

If posting a count is refused for lack of stock, the message names the product and both quantities: "Not enough stock of {code} {name}: {available} available, {requested} requested."

## Download the lists

**Warehouses**, **Stocktaking** and **Stock movements** have **CSV** and **XLSX** buttons. Stocktaking downloads with the chosen period, status and warehouse; Stock movements with the period and warehouse; Warehouses with everything. You need `inventory.read` and `reporting.export` (starter roles Admin and Accountant).

## Expected result

- The stock of each counted product becomes the counted quantity.
- The posted count shows **Expected** and **Difference** per line and can no longer be changed.
- Count differences are not yet written to the accounts (GH #42).

## Related pages

- [navigation.md](navigation.md), [reports.md](reports.md), [not-yet-on-screen.md](not-yet-on-screen.md)
