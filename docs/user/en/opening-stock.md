# Opening stock

> The screen texts on this page were read from the code and its tests, not from a running screen.

## Purpose

Enter the goods the company already had before it started to use ErpCore: quantity and unit cost in each shop or warehouse, as of the start of its first day in ErpCore.

Use this document for such goods, not a goods receipt. A goods receipt records their value as a debt to a supplier. Opening stock does not.

## The shop's first day

Each shop and warehouse starts on its own day: its **first day** in ErpCore. Count the evening before. Then, on the first day and before selling, load the [file](#load-from-a-file) (or [type the document](#enter-opening-stock-on-screen)) with that day's date. The date means the **start** of the day. It cannot be after today.

- A **file** loads on any day, also after goods have moved. It books only what the file holds and the book does not.
- A **typed** document is still refused for a product that already has any stock movement in that warehouse (a cancelled goods receipt and a cancelled Opening stock document do not count), and names every such product (`inventory.opening_stock_moved`, `StockPostingService`, tests `OpeningStockTests`). For such a product use a file. It is also refused for a product with goods sent to the shop before its date and not received before that date (`inventory.opening_stock_not_received`).
- A transfer is posted in one step unless **Receiving must be confirmed** is on: the shop's book then has the goods from the day they were sent. Goods still on the road are then in the book and not in the file, and the load books the shop short. Let them arrive before you count.
- Enter transfers on the day they happen. Goods moved by hand but not entered are counted twice.
- When transfers are sent and received in two steps ([goods on the way](goods-on-the-way.md)), press **Receive** on the day goods arrive, also before the shop's own count. A product with goods sent to the shop before its first day, and not received before that date, is not booked from the file, and a typed document refuses it too.
- Keep **Allow stock to go below zero** off until all shops have started.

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
3. Type the **Date**: the shop's first day. The field starts empty, and nothing is posted without it. It cannot be after today and cannot be before the year 2000. The number is given at posting.
4. Choose the **Warehouse**. Each document is for one warehouse.
5. On each line choose a **Product**, and enter the **Quantity** and the **Unit cost without VAT** in the company's base currency. Both must be above zero, with at most 4 decimals. A product is entered once; a product kept by series, once for each series. A document has at most 500 lines. The form shows each line's **Total cost** and the document's **Total cost** at the foot, so compare it with your old records. In a company that pays no VAT the field is called **Unit price (what you paid)**: enter the price as you paid it.
6. Press **Post and close** (the main button) or **Post**. A window asks for confirmation: "The document goes into stock and the accounts at once. It cannot be changed. If it is wrong, you can cancel it and enter it again, as long as none of its products has been moved or counted since." Confirm. **Post and close** then returns to the list.
7. The posted document cannot be changed ("A posted document cannot be changed. If it is wrong, cancel it and enter it again, as long as none of its products has been moved or counted since."). **Entries and movements** opens its stock movements.

There is no saved draft: the server keeps none (code comment in `StockPostingForm.tsx`). If a line is wrong, the form lists it: "Line 2, Sugar: quantity “0”. Enter a number greater than 0, with at most 4 decimals.", "Line 2, Sugar: unit cost “0”. Enter a number greater than 0, with at most 4 decimals.", "Line 3: “Tea” is repeated (line 1). Each product is entered once.", "This is the shop's first day: enter the opening stock on that day.", "The date cannot be before the year 2000." If a product has already moved in the warehouse, the screen says "The document was not posted and nothing was written. These products have already moved in this warehouse:", names each line and says "Opening stock is entered only for a product that has not moved. Delete these lines." with the link **See the stock movements**.

What you type is kept on this device until you post it. After a reload of the page, a closed tab or an ended session, the start screen and a new empty Opening stock form show **Unfinished opening stock** with **Continue** and **Delete**. It is not on your other devices and another person does not see it. **Close** (it asks first) and sign-out remove it, and it is dropped after 30 days without a change.

On a new **Goods receipt** form a hint points here for goods that were already there: "For goods already in the warehouse when you started, use Opening stock. A receipt records a debt to the supplier for them." Members without `inventory.opening` see the same hint without the link ("…an administrator enters it.").

Source: `navigation.ts`, `StockPostingForm.tsx`, `OpeningDocument.tsx`, `StockDocuments.tsx`, `locales/en.json` (`openingStock.*`); tests `openingStock.test.tsx`.

## Load from a file

For many products, load a file instead of typing the documents. It needs the permission `inventory.opening`. The products must exist already, and so must a warehouse; the page can make the first one.

1. Open **Warehouse > Documents > Opening stock** and press **Load from file**.
   - While the company has no active warehouse, the page says so. **Create “Main warehouse” (code A-001)** makes one in one press: it is a shop, and its code follows the company's code rule (**ANB-1**, or the next free ANB number, where the rule is switched off). It needs the permission to create warehouses; without it the page says whom to ask.
2. Get the template. Once there are products and a warehouse, **Download the filled template** gives a file with a row for every active product: warehouse code, product code, name and unit are written, and the unit cost too where the cost list has one and you may see costs. Type the quantities and any cost left empty. With several warehouses, choose the warehouse first. A file holds 2,000 products; with more there is one button for each file, and each is loaded on its own. **Download the empty template** (**Download the template** while there is nothing to fill in) is an Excel file with the columns **Warehouse**, **Code**, **Quantity**, **Unit cost (excl. VAT)** and **Name**, and a sheet that explains them. One row is one product in one warehouse. **Warehouse** is the code or the name of a warehouse you already have, and **Code** is the code of a product you already have. **Name** is only for your own reading. In a file from another program, usual names such as "Malın kodu", "Product code", "Qalıq" or "Qty" are read too. A purchase price column is not taken for the unit cost, because it may include VAT. While the company keeps [stock by series](series.md), the template also has a **Series** column: one row is then one series of a product kept by series, and the column stays empty for other products. For a company that pays no VAT the price column is called **Unit price (what you paid)**.
3. Fill it in. An `.xlsx` or a UTF-8 `.csv` file is accepted. A file holds at most 2,000 rows and 2 MB. If you have more, load the next file after it. A unit cost such as `1.250` or `1,250` is refused, because it can mean 1250 or 1.25: write `1250` or `1,25`. A quantity may be written so, and a number cell in XLSX is read as the number it holds.
4. Type the **Date**: the shop's first day, the same for the whole file. The field starts empty, and nothing is checked or loaded without it. A date after today is refused: "This is the shop's first day: load the file on that day."
5. Press **Choose file**. The file is checked at once and **nothing is written**.
   - If the program does not know a column name, it asks [which column is which](products.md#which-column-is-which); **Change columns** above the check opens the same table. What you choose there is remembered for the next opening stock file, except that while the company does not keep series, a column the program does not know and you leave out is not remembered: it is asked again, so that a batch column is not lost once series are switched on. A title above the column names and a total row are not loaded, and the check names them. A file without a warehouse column is about one warehouse: choose it under the table. Then press **Check (rows: n)**.
6. Read the check:
   - The **Warehouse** column takes the code of a warehouse or its name; a code wins over a name. Any other word is an error on the row, and the error names the codes there are. A name that two warehouses have is an error too: write the code. Where the file writes one unknown word in the warehouse column and the company has one warehouse, **Use … for all rows** above the totals checks the whole file again for that warehouse, without the file's warehouse column.
   - If a spreadsheet dropped the zeros a code starts with, the row is an error and the reason names the code it may be: "It may be this code: 00001." Write the code with its zeros in the file.
   - A summary counts the rows: to load, in the book already, with no stock, not booked and with errors. Numbers with more than 4 decimals are rounded, and those rows are counted too.
   - A series the load would create is marked **new series** on its row. A note above the rows names the new series with their product codes, and the question before loading counts them. Check the spelling: a mistyped one becomes a separate series.
   - A series without any letter or digit, such as “?”, is not refused. A note says how many rows have one and which rows they are. Loaded so, different batches count as one series: if you know the series, write it in the file and choose the file again.
   - **By warehouse: compare with your old records** shows, for each warehouse, the quantities **In the file**, **In the book**, **Will be added** and **Moved since**, the lines to load, the cost to add and the lines already in the book. When nothing is wrong, the rows are folded under **Show the rows of the file**. Once a file is chosen, the help and the template fold into **How to fill the file, and the template**.
   - **Rows of the file** says what happens to each row: its result, the four quantities, the unit cost and the cost in the file. **Show only rows with errors** and **Show only rows to look at** hide the rest.
   - **In the book, not in the file: count it** lists the products the book holds that the file does not name. Goods that came only from opening stock of the same date are not listed, so one warehouse can be loaded in several files.
7. A row can add to a product that already has opening stock in that warehouse; for a product kept by series, to the same series or to stock entered without one. It names that document and its date, and you must tick **I counted again** before **Load** works. If this is the same paper with a later date, goods already sold would be booked again. Another date or file clears the tick. A later file only adds. If an earlier file of the same date had a wrong product or series, the next one neither lists it nor asks: cancel that document before any of its goods are sold or counted, then load the corrected file. If the corrected file is already loaded and holds any product of that document, the wrong document can be cancelled only after the newer one: cancel the newer document, then the wrong one, and load the corrected file again.
8. Press **Load** and confirm. If the date is more than a month back, the window says so; it does not refuse it. Check that it is the shop's first day. If goods moved on the date or after it, the window says for how many rows: those pieces stay on top of the file. If you counted them with the rest, the date is too early. One document is made for each warehouse that gets something, all of them or none. A document made from a file can have up to 2,000 lines.
9. The screen lists the documents made, each with its number. **Load the next file** starts again. The files loaded since you opened the screen are listed with their date, warehouses, documents and total cost. The date is empty: type the date of that file, or press **Use the last file’s date**. To see what is still to count, choose the same file again.

What the four quantities mean:

| Column | Meaning |
|---|---|
| In the file | What the file says the warehouse held at the start of the date |
| In the book | What ErpCore holds for that moment: the movements dated before the date, and every opening already loaded for the product |
| Will be added | In the file less In the book, at the file's cost |
| Moved since | Movements dated on the date or later. They stay on top of the file |

What happens to each row:

| Result | Meaning and what to do |
|---|---|
| **Will be added** | The difference is booked. |
| **Already in the book** | The book holds the same quantity, so nothing is added and the same file can be loaded again. If the file's cost differs, the book's stays. |
| **No stock, skipped** | An empty quantity or 0, and nothing in the book. |
| Not booked: goods sent here before the date were not taken in before it | Receive them, then count. |
| Not booked: the book holds more than the file | Count it. A 0 in the file against pieces in the book is this case. |
| Not booked: the stock at the date, or today, is below zero | Count it. |
| Not booked: counted on or after the date | Count it. |
| Not booked: it has opening stock of a later date | Count it. |
| Not booked: the book holds pieces without a cost | Ask the accountant. |
| **Not right** (an error) | For example an unknown code, or no cost on a row that would be added. Nothing is loaded while any row has an error: correct the file and choose it again. A row with several errors names all of them at once. |

With stock by series a row is also **Not right** when a product kept by series has no series, a series is written for a product that is not, the series is switched off, its name is longer than 100 characters or holds a line break or hidden characters, or the same series of a product stands twice for one warehouse. With series switched off, empty the series cells, or press **Change columns**, choose **Not loaded** for that column and press **Check (rows: n)**.

A row that is not booked does not stop the others. Without the permission `inventory.cost.read` no cost is shown.

A row whose book already equals the file gets no opening line. A receipt dated before the file's date is therefore still accepted for that product, and can count the goods twice. Do not enter such a receipt for goods that were already counted.

Check the totals before the first sale. One wrong row means cancelling the whole document, and a document cannot be cancelled once one of its products has been moved or counted (see [Cancel a wrong document](#cancel-a-wrong-document)).

A large file can take some time to load; the screen waits up to five minutes. If the server gives no clear answer, the screen says the file may or may not have been loaded. Press **Load** again without changing the file or the date: what was saved is not added twice.

Where the result may differ from your old system:

- Pieces transferred to a shop keep the cost of the warehouse they came from. With 4 pieces sent at 8 and 6 added from the file at 10, the shop holds 92, not 100.
- A shop can sell, before it starts, more of a product than its own old stock. The transferred pieces then leave by a stock count as a loss, while their money comes in as opening cash. No goods are really missing, and account 000 is too high by the same sum. ErpCore has no entry for this: tell your accountant.

Source: `OpeningFile.tsx`, `OpeningFileTables.tsx`, `locales/en.json` (`openingFile.*`), `OpeningFileCheck.cs`, `OpeningFileReader.cs`, `OpeningStockTemplate.cs`, `StockPostingService.OpeningFile.cs`; tests `openingFile.test.tsx`, `OpeningStockTests`.

## Through the API

It needs the permission `inventory.opening`.

1. Call `POST /api/inventory/opening-stock` with this body:

   ```json
   { "warehouseId": "<id>", "asOf": "2026-01-01",
     "lines": [ { "productId": "<id>", "quantity": "100", "unitCost": "3.5" } ],
     "sourceKey": "optional text" }
   ```

   `asOf` is required. Quantity and unit cost are decimal strings, not numbers.
2. The answer is the posted document (`201`).
3. You may send an `Idempotency-Key` header: a repeat with the same key by the same user gets the first answer back. Another user with that key gets `409 idempotency.key_used`.
4. To read the document: `GET /api/inventory/documents/{id}`. `GET /api/inventory/documents?kind=opening` lists them.

Source: `InventoryEndpoints.cs` (`/opening-stock`), `InventoryWire.cs` (`OpeningStockBody`). Details and error codes: [api-appendix.md](api-appendix.md).

## What posting does

- The document gets a number such as `IQ/2026/0001`.
- The document and its stock movements carry the date you typed. From a file, a product that has moved after that date gets its movement dated like its latest one.
- The year in the number is the year you post in. Example: stock as of 31 December 2026, posted on 5 January 2027, gets `IQ/2027/0001`, dated 31 December 2026.
- The stock and the average cost of each product in that warehouse change, as with a receipt.
- The document cannot be changed or deleted.

## In the accounts

For each line the accounts get, in the background, one entry dated like its stock movement (your chosen date, or later for a file row whose product has moved since):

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
| Typed document only: a product already has a stock movement in this warehouse (cancelled goods receipts and opening documents do not count). All such products are named (`409 inventory.opening_stock_moved`). | Remove those lines and load them from a [file](#load-from-a-file). |
| Typed document only: goods of a product were sent to this warehouse before the date and were not taken in before it. All such products are named (`409 inventory.opening_stock_not_received`). | Receive them, count, then load these goods from a [file](#load-from-a-file) dated after the day they were received. |
| The date is after today (`400 inventory.opening_date_future`) | It is the shop's first day: enter or load it on that day. |
| The date is missing or before 1 January 2000 (`400`, field `asOf`) | Correct the date. |
| The date is on or before the day the company's books are closed until (`400 identity.period_closed`, see [Settings](settings.md#company)) | Use a later date, or ask the administrator who closed the books. |
| Quantity or unit cost is zero or less, or has more than 4 decimals | Correct the line. |
| The same product is on two lines | Keep one line. |
| The company is not in Azerbaijan or Ukraine (`400 inventory.opening_country_unsupported`) | Opening stock is not available. |
| The chart of accounts cannot take the entry: account code 000 is already used for something else, an account needed for the entry is inactive, or no account is set for goods (`409 inventory.opening_chart_unready`) | Ask the accountant. On screen: "Opening stock cannot be entered in this company yet." |

You can enter a second typed document for the same warehouse later, for products that have no movement there yet (cancelled goods receipts and opening documents do not count). A second file follows the same rules as the first.

After the opening, a goods receipt dated (by you, not today) before a product's latest opening stock in that warehouse is refused (`409 inventory.opened_since`): the opening already holds what had arrived. The screen names the product and the date. For goods that arrived on that date or later, choose that date or a later one.

## Cancel a wrong document

The button is on the posted document (on screen). It also works through the API. It needs `inventory.opening`.

1. On screen: **Warehouse > Documents > Opening stock**, open the posted document and press **Cancel document**.
2. A window asks **Cancel the document?** and shows the document, date, warehouse, number of lines and amount. It says: "Stock and the accounts go back to how they were before the document: reversing movements are written, and the document and its number stay. It cannot be cancelled if one of its products has been moved or counted in this warehouse since." Confirm with **Cancel document**.
3. Through the API instead: `POST /api/inventory/opening-stock/{id}/cancel` with no body.

On screen the cancelled document shows a note: "The document was cancelled …. Stock and the accounts were taken back with reversing movements; the document and its number stay. To correct a mistake, enter a new Opening stock document." The button is off with the reason "The document is already cancelled." If a product has been moved or counted since, nothing is written and the screen names each such product line ("The document was not cancelled and nothing was written. These products were moved or counted since it, so it cannot be taken back:"). If the server gives no clear answer, the screen says the document may or may not be cancelled; press **Cancel document** again (a document is not cancelled twice).

- The stock is taken back by reversal movements of the same quantities and costs, each dated like the movement it takes back. The journal entry is the mirror of the one the opening made, on the same accounts, even if the account mapping changed since. The document and its number stay. It shows who cancelled it and when.
- While the opening's own journal entry is not posted yet, the cancel waits among the posting failures (`ledger.original_entry_missing`) until it can be retried.
- Cancel is refused (`409`) if the document is already cancelled (`inventory.cancel_already_cancelled`), is not an opening document (`inventory.cancel_not_opening`), or is dated in the closed period (`400 identity.period_closed`), or **any** product of it was moved or counted in that warehouse after the document was posted (`inventory.opening_cancel_moved`; all such products are named). A count that matched counts too. Movements recorded before the document do not block, and neither do those of cancelled opening documents or cancelled goods receipts. The cancel takes back exactly its quantity and cost, and the last cost paid before it is kept. So check the totals before the first sale.
- After a cancel you can enter the same products again.
- After one of these products has been moved or counted, this document cannot be taken back.

## Known limits

- One warehouse per document. A document typed on screen has at most 500 lines; one made from a file at most 2,000.
- A file holds at most 2,000 rows and 2 MB.
- If you already entered old stock as a goods receipt, this document does not remove the supplier debt. A typed document is refused for that product, because the product has a movement; a file counts the received pieces as already in the book and adds only the rest. An Admin can cancel that receipt first, if the program allows it; then enter the product as opening stock. A sale in between still refuses it. See [Cancel a wrong goods receipt](cancel-goods-receipt.md).
- Customer debts, supplier debts, cash and bank balances are not entered here.

## Related pages

- [stock-documents.md](stock-documents.md), [first-day.md](first-day.md), [posting-reference.md](posting-reference.md), [api-appendix.md](api-appendix.md)
