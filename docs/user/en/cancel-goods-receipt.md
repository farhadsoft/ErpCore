# Cancel a wrong goods receipt

> **Since 0.1.11.** The screen is **Cancel document** on a goods receipt; the server route is `POST /api/inventory/receipts/{id}/cancel`. Not checked in a browser: this page is read from the code and the tests.

## Purpose

Cancel a goods receipt that was posted wrongly: wrong supplier, wrong price, or entered twice. Then enter the right one.

Nothing is deleted or edited. The receipt stays in the list with who cancelled it, when and why. The server writes opposite stock movements and opposite journal entries, all dated today. The receipt's own entries are not changed or marked.

## Status

| Part | Status |
|---|---|
| Cancel on the server (`POST /api/inventory/receipts/{id}/cancel`) | DONE (`StockDocumentService.cs`, tests `ReceiptCancelTests.cs`, `CancelReceiptCostingTests.cs`) |
| **Cancel document** button and window on a posted goods receipt (`inventory/CancelReceipt.tsx`, test `cancelReceipt.test.tsx`) | DONE in code and tests; not checked in a browser |
| Reversing a supplier payment first | DONE: **Cash and bank > Payments to suppliers**, see [supplier-payments.md](supplier-payments.md) |

## Who can do it

- Only an Admin has the right `inventory.receipt.cancel` (`InventoryPermissions.cs`). A member limited to some shops gets 403 `access.out_of_scope`.
- The document must be a **posted goods receipt**. A goods issue, transfer or opening stock document is refused with `inventory.cancel_not_receipt`. A stock count or a sales return has no stock document header, so the route answers 404 `inventory.not_found`.

## Cancel the receipt on the screen

Needs the right `inventory.receipt.cancel`. Without it the button is not shown (`CancelReceipt.tsx`).

1. Open **Warehouse > Goods receipt** and open the posted receipt.
2. Press **Cancel document**. The button is shown only on a posted receipt that is not cancelled yet.
3. The window **Cancel the document?** shows the receipt number, supplier and date, and the total when you may see costs. It lists:
   - each product and how much of it **leaves the stock**;
   - **What we owe** the supplier **goes down** by the total (only when the receipt has a supplier and you may see costs);
   - "The document is not deleted; it stays marked Cancelled."
4. Type the **Reason** (1 to 500 characters). An empty reason shows "Give the reason, 1 to 500 characters." and nothing is sent. The screen sends a reason typed on several lines as one line.
5. Press **Cancel document** in the window. One press sends one request, even if you press twice.
6. The receipt now shows a notice: when it was cancelled, by whom (email) and the reason. In the journal its status is **Cancelled**.
7. If the server refuses, the window shows the reason in plain words and only **Close** is left. Nothing changed. The nine reasons are in the tables below.
8. If no clear answer comes (the connection broke), the window says the receipt may or may not be cancelled. Press **Cancel document** again: a receipt is not cancelled twice. **Close** (Esc) closes the window and reads the receipt again.

Source: `inventory/CancelReceipt.tsx`, `locales/en.json`, `locales/az.json`.

## Cancel the receipt through the API

The call behind the screen is:

1. Send `POST /api/inventory/receipts/{id}/cancel` as an Admin, with the body `{ "reason": "..." }`.
2. The **reason** is required, 1 to 500 characters, with no line breaks or other control or invisible characters. Otherwise the server answers `inventory.request_invalid`. The reason is kept as personal data. Do not type a person's name unless you must.
3. The `Idempotency-Key` header is optional. With the same key, a repeated call gets the stored answer.
4. The answer is the receipt with `cancelledAt`, `cancelledBy`, `cancelReason`, `reversalDocumentId` and the opposite lines (`reversalLines`).
5. An unknown id gives 404 `inventory.not_found`.

Source: `InventoryEndpoints.cs` (route and description), `StockDocumentService.cs`.

What the server does (steps 1 to 5 share one transaction, except the journal entries in step 3):

1. Checks the rules below. If one fails, **nothing is written**.
2. Writes one `receipt_cancel` stock movement for each product and characteristic of the receipt (two lines of one product give one movement), dated **today** in the company's time zone. A cancel is never back-dated.
3. Books one journal entry for each movement, dated today. The ledger books them just after the cancel, from the outbox, not inside the cancel's transaction.
4. Marks the receipt as cancelled.
5. Works out again the last unit cost of each product, from the latest incoming movement (receipt, transfer in, count surplus, opening stock, sales return) of a document that is not cancelled.

A cancel cannot be undone.

## Enter the goods again

1. Create a new goods receipt and post it, as in [stock-documents.md](stock-documents.md).
2. A product cancelled this way can also be entered as opening stock. Receipt, cancel, then opening stock works. A sale in between still refuses it.

## When the cancel is refused

Every refusal is HTTP 409. Nothing is changed. The message column is the server's English text. `inventory.cancel_not_enough_stock`, `inventory.cancel_counted_after` and `inventory.cancel_no_value` also list the products at fault in `products`.

| Code | Server message | What it means | What to do |
|---|---|---|---|
| `inventory.cancel_not_receipt` | "Only a posted goods receipt is cancelled here." | The document is not a posted goods receipt. | Use the cancel that belongs to that kind of document, if there is one (opening documents have their own cancel). |
| `inventory.cancel_already_cancelled` | "The document is already cancelled." | Someone cancelled it already. | Read the receipt again. It shows who cancelled it. |
| `inventory.cancel_not_enough_stock` | "Not cancelled: there is not enough of these products in stock: {products}." The answer also gives `received` and `available` for each product. | Part of the goods was sold, issued or moved. This also applies when negative stock is allowed. | Bring the goods back to this warehouse (a transfer, or a return of goods sold), then cancel again. |
| `inventory.cancel_counted_after` | "Not cancelled: stock was counted after this receipt: {products}." | A stock count of this warehouse, with one of the receipt's products, was posted at or after the receipt. A count with no difference counts too. | If only the quantity is wrong, make a new stock count. Otherwise ask your accountant. |
| `inventory.cancel_entry_reversed` | "Not cancelled: the journal entry of this receipt is already reversed. Ask your accountant." | The books were already corrected by hand. | Ask your accountant. |
| `inventory.cancel_debt_unknown` | "Not cancelled: the supplier's debt for this receipt could not be found." | The receipt has a supplier, but it is not in that supplier's list of debts. The server will not guess. | Ask your accountant. Through the API: open the supplier's debts (`GET /api/payments/payables/{supplierId}`) and tell support if the receipt is missing. |
| `inventory.cancel_paid` | "Not cancelled: this debt is paid, at least in part. Reverse the payment first." To a caller with `payments.out` it names them instead: "Reverse first: {number} of {date}.", and the answer gives `payments` (`id`, `number`, `date`, no amount, newest first, at most 20) and `paymentCount` (how many in all). | A payment applies to this receipt. Payments name no receipt, so the debts are closed in the order below. | Reverse the named payments (`POST /api/payments/supplier-payments/{id}/reverse`). That needs `payments.reverse` as well as `payments.out`; without it ask a colleague who has both. When they are reversed, the total paid no longer reaches this receipt. Then cancel. Without `payments.out` the payments are not named. |
| `inventory.cancel_no_value` | "Not cancelled: the stock on hand has no value, so the receipt's cost cannot be taken out: {products}." | The stock left has no value to take the cost from. | Ask your accountant. |
| `inventory.cancel_period_closed` | "Not cancelled: the books are closed up to {date}." The answer also gives `closedUntil`. | Today is on or before the "closed until" date. | Ask your accountant. |

**What the screen shows.** The screen does not show the server's English text. It shows its own sentence in the user's language (`refusal.inventory.cancel_*` and `refusalFacts.inventory.cancel_*` in `locales/en.json`). For short stock it names the product and says how many were received and how many are left. When several products are short, it says "Not cancelled." once and then lists one line for each product. For a later count and for no value it names the products. For a closed period it gives the date. The sentences:

| Code | On the screen |
|---|---|
| `inventory.cancel_not_receipt` | "Not cancelled: this is not a goods receipt." |
| `inventory.cancel_already_cancelled` | "This document is already cancelled." |
| `inventory.cancel_not_enough_stock` | "Not cancelled. {product}: {received} were received, {available} are left in stock." |
| `inventory.cancel_counted_after` | "Not cancelled: stock was counted after this receipt ({products}). If only the quantity is wrong, correct it with a new stock count; otherwise ask your accountant." |
| `inventory.cancel_entry_reversed` | "Not cancelled: the journal entry of this receipt is already reversed. Ask your accountant." |
| `inventory.cancel_paid` | With the right `payments.out`: "Not cancelled: the debt for this receipt is paid, at least in part. Reverse this payment to the supplier first: {number} of {date}". Each payment stands on its own line, and a click on it closes the question and opens **Payments to suppliers** on that day. Without the right: "Not cancelled: the debt for this receipt is paid, at least in part. Ask a colleague who handles payments to suppliers to reverse the payment first." |
| `inventory.cancel_no_value` | "Not cancelled: the stock left has no value ({products}), so the receipt's cost cannot be taken out. Ask your accountant." |
| `inventory.cancel_debt_unknown` | "Not cancelled: the supplier's debt for this receipt could not be found. Ask your accountant." |
| `inventory.cancel_period_closed` | "Not cancelled: the books are closed up to {date}." |

Source: `StockPostingService.ReceiptCancel.cs`, `StockDocumentService.cs`, `InventoryProblems.cs`. The route description in `InventoryEndpoints.cs` lists the same codes. The checks run in this order: not a receipt, already cancelled, closed period, count after, not enough stock, reversed entry, debt (unknown, then paid), no value. The stock check is also made for each series or characteristic: one series that is short refuses the cancel even if the product total is enough.

### Which receipt is "paid"

You do not choose what a payment pays. A payment to a supplier closes the debts in this order:

1. the opening debt, if there is one;
2. then receipts that are not cancelled, in the order they were **posted** (not by document date).

Example: opening debt 500, receipt A 100, receipt B 200.

- Paid 450: neither A nor B is paid. Both can be cancelled.
- Paid 550: 50 of A is paid. A is refused. B can be cancelled.

A receipt with no supplier skips this check. (`StockPostingService.ReceiptCancel.cs`: the check runs only `if (document.SupplierId is { })`.)

## What happens to the money and the books

The receipt's whole cost leaves the debt to the supplier (account 531, "goods received, not invoiced"). Stock (account 205) goes down only by what the stock can still give. Any difference goes to cost of goods sold (account 701).

| Stock before cancel | Receipt | Entry |
|---|---|---|
| 20 units worth 1,100 | 10 units, 1,000 | Dr 531 1,000; Cr 205 1,000 |
| 10 units worth 150 | 10 units, 200 | Dr 531 200; Cr 205 150; Cr 701 50 |
| 10 units worth 150 | 10 units, 100 | Dr 531 100; Dr 701 50; Cr 205 150 |

The figures are invented. The value that leaves stock is the receipt's own cost, but no more than the stock still holds. If all of a product is taken out, the whole value left goes out (`StockCosting.CancelReceipt`).

## Where else you see it

- The journal shows new entries "Stock receipt cancelled". The receipt's own entries are not marked.
- **Warehouse > Stock movements** names the opposite movement **Receipt cancelled** (`locales/en.json`, key `journal.movement.receiptCancel`).
- The goods receipt journal has a **Cancelled** status for the cancelled receipt (`StockDocumentsJournal.tsx`).

## How to test it in the UI

Use a test company, not real data. Not run in a browser yet.

1. As Admin, post a goods receipt for 10 pieces of one product with a supplier, in **Warehouse > Goods receipt**.
2. Open it. Expected: the button **Cancel document**.
3. Press it. Expected: the window lists the product leaving stock and the supplier's debt going down. Press **Cancel document** with an empty reason. Expected: the red line asking for the reason.
4. Type a reason and press **Cancel document**. Expected: the notice "The document was cancelled ..." with the reason. In **Warehouse > Stock movements** a movement **Receipt cancelled** appears.
5. Post another receipt of 10 pieces. Then sell until fewer than 10 are left (other stock of the same product in the warehouse would let the cancel pass). Open the receipt and cancel it. Expected: the sentence "Not cancelled. ...: 10 were received, ... are left in stock." and **Close**, no change.
6. Sign in as the **Warehouse** role. It can open the receipt but has no `inventory.receipt.cancel`. Expected: no **Cancel document** button.

## Known limits

- Sales made before the cancel keep the cost they had. If the receipt's price was wrong, those sales keep a slightly wrong cost of goods.
- Goods already moved to another warehouse are not followed. That warehouse's average cost stays as it is.
- In a rare case the goods left in stock stay at value 0 until the next receipt.
- The supplier's own tax invoice is outside the system. Cancelling here does not cancel it.
- A cancel cannot be undone.

## Related pages

- [stock-documents.md](stock-documents.md), [stocktaking.md](stocktaking.md), [opening-stock.md](opening-stock.md), [posting-reference.md](posting-reference.md)

## Sources

- Screen: `inventory/CancelReceipt.tsx`, `inventory/StockDocumentView.tsx`, `inventory/api.ts`, `inventory/cancelReceipt.test.tsx`.
- Server: `InventoryEndpoints.cs`, `InventoryProblems.cs`, `StockDocumentService.cs`, `StockPostingService.ReceiptCancel.cs`, `StockCosting.cs`, tests `ReceiptCancelTests.cs` and `CancelReceiptCostingTests.cs`.
- Supplier debts: `SupplierDebts.cs` in the Payments module.
