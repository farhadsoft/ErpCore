# Opening stock

> The screen texts on this page were read from the code and its tests, not from a running screen.

## Purpose

Enter the goods the company already had before it started to use ErpCore: quantity and unit cost in each warehouse, as of a date you choose.

Use this document for such goods, not a goods receipt. A goods receipt records their value as a debt to a supplier. Opening stock does not.

## Do this first: before any receipt or count

Enter the opening stock **before** the first goods receipt, goods issue, transfer or stock count of the warehouse. The server refuses opening stock for a product that already has any stock movement in that warehouse, and names every such product (`inventory.opening_stock_moved`, `StockPostingService`, tests `OpeningStockTests`). A product with no movement there can still be entered later.

## Prerequisites

- The permission `inventory.opening`. Of the starter roles only Admin has it. To read the documents you need `inventory.read`.
- A company in Azerbaijan or Ukraine.
- An active warehouse and goods products. A service has no stock.
- The chart of accounts can take the entry (see [When it is refused](#when-it-is-refused)).

> Do not enter real company data until the accountant has confirmed the counter-account. See [In the accounts](#in-the-accounts).

## Enter opening stock on screen

Names and texts below are read from the code and the English texts of the screen.

1. Open **Warehouse > Documents > Opening stock**. The item shows only for a member with `inventory.opening` and `inventory.read`; without them the page says "Only an administrator can enter opening stock." An empty list says "No opening stock has been entered yet."
2. Press **+ Create**.
3. Choose the **Date**: the day the quantities are true for. The screen offers the 1st of the month. It cannot be after today and cannot be before the year 2000. The number is given at posting.
4. Choose the **Warehouse**. Each document is for one warehouse.
5. On each line choose a **Product**, and enter the **Quantity** and the **Unit cost without VAT** in the company's base currency. Both must be above zero, with at most 4 decimals. A product is entered once. A document has at most 500 lines. The form shows each line's **Total cost** and the document's **Total cost** at the foot, so compare it with your old records.
6. Press **Post and close** (the main button) or **Post**. A window asks for confirmation: "The document goes into stock and the accounts at once. It cannot be changed. If it is wrong, you can cancel it and enter it again, as long as its products have not moved since." Confirm. **Post and close** then returns to the list.
7. The posted document cannot be changed ("A posted document cannot be changed. If it is wrong, cancel it and enter it again, as long as its products have not moved since."). **Actions** opens its stock movements.

There is no saved draft: the server keeps none (code comment in `StockPostingForm.tsx`). If a line is wrong, the form lists it: "Line 2: the quantity must be greater than zero, with at most 4 decimals.", "Line 2: the unit cost must be greater than zero, with at most 4 decimals.", "Line 3: “Tea” is repeated (line 1). Each product is entered once.", "The date cannot be after today.", "The date cannot be before the year 2000." If a product has already moved in the warehouse, the screen says "The document was not posted and nothing was written. These products have already moved in this warehouse:", names each line and says "Opening stock is entered only for a product that has not moved. Delete these lines." with the link **See the stock movements**.

On a new **Goods receipt** form a hint points here for goods that were already there: "For goods already in the warehouse when you started, use Opening stock. A receipt records a debt to the supplier for them." Members without `inventory.opening` see the same hint without the link ("…an administrator enters it.").

Source: `navigation.ts`, `StockPostingForm.tsx`, `OpeningDocument.tsx`, `StockDocuments.tsx`, `locales/en.json` (`openingStock.*`); tests `openingStock.test.tsx`.

## Load from a file

For many products, load a file instead of typing the documents. It needs the permission `inventory.opening`. The warehouses and products must exist already.

1. Open **Warehouse > Documents > Opening stock** and press **Load from file**.
2. Press **Download the template**. It is an Excel file with the columns **Warehouse**, **Code**, **Quantity**, **Unit cost (excl. VAT)** and **Name**, and a sheet that explains them. One row is one product in one warehouse. **Warehouse** and **Code** are the codes of a warehouse and a product you already have. **Name** is only for your own reading.
3. Fill it in. An `.xlsx` or a UTF-8 `.csv` file is accepted. A file holds at most 2,000 rows and 2 MB. If you have more, load the next file after it.
4. Choose the **Date**: the day the balances are of, the same for the whole file. The screen offers the 1st of the month.
5. Press **Choose file**. The file is checked at once and **nothing is written**.
6. Read the check:
   - A summary counts the rows: to load, already loaded, with no stock and with errors. Numbers with more than 4 decimals are rounded, and those rows are counted too.
   - **By warehouse: compare with your old records** shows, for each warehouse, the number of lines and the total cost. Compare them with your old records.
   - **Rows of the file** says what happens to each row and, for a row with an error, why. **Show only rows with errors** hides the rest.
7. Press **Load** and confirm. One document is made for each warehouse, all of them or none. A document made from a file can have up to 2,000 lines.
8. The screen lists the documents made, each with its number. **Load the next file** starts again.

How the rows are treated:

- A row with an empty quantity or 0 is skipped, unless an opening document already holds that product in that warehouse: then it is refused as a row that differs (below).
- A row that is already loaded with the same quantity and cost is skipped, so the same file can be loaded again.
- A row that differs from what an opening document already holds is refused, and the document's number is named. Cancel that document and load the file again. If the document cannot be cancelled because one of its products has moved, correct a quantity with a stock count; for a wrong cost ask the accountant.
- Nothing can be loaded while any row has an error. Correct the file and choose it again.
- Without the permission `inventory.cost.read` no cost is shown.

Check the totals before the first sale. One wrong row means cancelling the whole document, and a document cannot be cancelled once one of its products has moved (see [Cancel a wrong document](#cancel-a-wrong-document)).

If the server gives no clear answer, the screen says the file may or may not have been loaded. Press **Load** again without changing the file or the date: what was saved is not added twice.

Source: `OpeningFile.tsx`, `OpeningFileTables.tsx`, `locales/en.json` (`openingFile.*`), `OpeningFileCheck.cs`, `OpeningFileReader.cs`, `OpeningStockTemplate.cs`; tests `openingFile.test.tsx`.

## Through the API

This works today (once parts 1 and 2 are merged). It needs the permission `inventory.opening`.

1. Call `POST /api/inventory/opening-stock` with this body:

   ```json
   { "warehouseId": "<id>", "asOf": "2026-01-01",
     "lines": [ { "productId": "<id>", "quantity": "100", "unitCost": "3.5" } ],
     "sourceKey": "optional text" }
   ```

   `asOf` is required. Quantity and unit cost are decimal strings, not numbers.
2. The answer is the posted document (`201`).
3. You may send an `Idempotency-Key` header: a repeat with the same key gets the first answer back.
4. To read the document: `GET /api/inventory/documents/{id}`. `GET /api/inventory/documents?kind=opening` lists them.

Source: `InventoryEndpoints.cs` (`/opening-stock`), `InventoryWire.cs` (`OpeningStockBody`). Details and error codes: [api-appendix.md](api-appendix.md).

## What posting does

- The document gets a number such as `IQ/2026/0001`.
- The document and its stock movements carry the date you chose.
- The year in the number is the year you post in. Example: stock as of 31 December 2026, posted on 5 January 2027, gets `IQ/2027/0001`, dated 31 December 2026.
- The stock and the average cost of each product in that warehouse change, as with a receipt.
- The document cannot be changed or deleted.

## In the accounts

For each line the accounts get, in the background, one entry dated with your chosen date:

| Country | Debit | Credit |
|---|---|---|
| Azerbaijan | 205 Goods | 000 Opening balances (auxiliary) |
| Ukraine | 281 | 000 Opening balances (auxiliary) |

- The table shows the standard chart. If your company chose other accounts for goods or opening balances, those are used.
- If the company already has a chart of accounts, account 000 is added at the first opening document.
- No supplier debt and no VAT are recorded.
- This entry cannot be reversed by hand in the journal. Reversing it would remove the value and leave the quantity. Use [Cancel a wrong document](#cancel-a-wrong-document) instead. The journal text of the entry is "Opening stock"; the cancel entry says "Opening stock cancelled" (`PostingTexts.cs`).
- Account 000 is not part of the official chart of accounts. It is waiting for the accountant's answer.

## When it is refused

Nothing is written and no number is used. The API answers with the codes shown. On screen the form first lists what to put right ("To post the document, put right:"), line by line, and marks the field. Texts below are from the screen's English locale file.

| Cause | What to do |
|---|---|
| A product already has a stock movement in this warehouse. All such products are named (`409 inventory.opening_stock_moved`). | Remove those lines. Stock that has moved cannot be set with this document. |
| The date is missing, after today or before 1 January 2000 (`400`, field `asOf`) | Correct the date. |
| The date is on or before the day the company's books are closed until (`400 identity.period_closed`, see [Settings](settings.md#company)) | Use a later date, or ask the administrator who closed the books. |
| Quantity or unit cost is zero or less, or has more than 4 decimals | Correct the line. |
| The same product is on two lines | Keep one line. |
| The company is not in Azerbaijan or Ukraine (`400 inventory.opening_country_unsupported`) | Opening stock is not available. |
| The chart of accounts cannot take the entry: account code 000 is already used for something else, an account needed for the entry is inactive, or no account is set for goods (`409 inventory.opening_chart_unready`) | Ask the accountant. On screen: "Opening stock cannot be entered in this company yet." |

You can enter a second document for the same warehouse later, for products that have no movement there yet.

## Cancel a wrong document

The button is on the posted document (on screen). It also works through the API. It needs `inventory.opening`.

1. On screen: **Warehouse > Documents > Opening stock**, open the posted document and press **Cancel document**.
2. A window asks **Cancel the document?** and shows the document, date, warehouse, number of lines and amount. It says: "Stock and the accounts go back to how they were before the document: reversing movements are written, and the document and its number stay. It cannot be cancelled if one of its products has moved since." Confirm with **Cancel document**.
3. Through the API instead: `POST /api/inventory/opening-stock/{id}/cancel` with no body.

On screen the cancelled document shows a note: "The document was cancelled …. Stock and the accounts were taken back with reversing movements; the document and its number stay. To correct a mistake, enter a new Opening stock document." The button is off with the reason "The document is already cancelled." If a product has moved since, nothing is written and the screen names each such product line ("The document was not cancelled and nothing was written. These products have moved since it, so their balances cannot go back to zero:"). If the server gives no clear answer, the screen says the document may or may not be cancelled; press **Cancel document** again (a document is not cancelled twice).

- The stock is taken back by reversal movements of the same quantities and costs, dated like the document. The journal entry is the mirror of the one the opening made, on the same accounts, even if the account mapping changed since. The document and its number stay. It shows who cancelled it and when.
- While the opening's own journal entry is not posted yet, the cancel waits among the posting failures (`ledger.original_entry_missing`) until it can be retried.
- Cancel is refused (`409`) if the document is already cancelled (`inventory.cancel_already_cancelled`), is not an opening document (`inventory.cancel_not_opening`), or is dated in the closed period (`400 identity.period_closed`), or **any** product of it has another stock movement in that warehouse (`inventory.opening_cancel_moved`; all such products are named). Movements of cancelled opening documents do not count. So check the totals before the first sale.
- After a cancel you can enter the same products again.
- After one of these products has moved, this document cannot correct it.

## Known limits

- One warehouse per document. A document typed on screen has at most 500 lines; one made from a file at most 2,000.
- A file holds at most 2,000 rows and 2 MB.
- If you already entered old stock as a goods receipt, this document does not remove the supplier debt. It is also refused for that product, because the product has a movement. A goods receipt cannot be cancelled yet.
- Customer debts, supplier debts, cash and bank balances are not entered here.

## Related pages

- [stock-documents.md](stock-documents.md), [first-day.md](first-day.md), [posting-reference.md](posting-reference.md), [api-appendix.md](api-appendix.md)
