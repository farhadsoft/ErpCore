# Warehouses and stocktaking

## Purpose

Keep the list of warehouses, receive, issue and transfer stock, and record a physical count so that stock matches what is on the shelf.

## Prerequisites

- `inventory.read` to see; `inventory.write` (roles Admin and Warehouse) to save and post.
- At least one product of the goods kind ([products](products.md)).

## Add or change a warehouse

1. Open **Warehouse > Warehouses**.
2. Press **Create**, or open a row. Without `inventory.write` there is no **Create**.
3. Enter **Code** and **Name**. Clear **Active** to retire a warehouse. A code another warehouse has is refused: "The code {code} is already on the warehouse “{name}”. Type another code." If that warehouse is retired, "(not active)" follows its name.
4. Press **Save**.

## Receive, issue or transfer stock

See [stock documents](stock-documents.md): the three forms, what happens after **Post**, and what to do when posting fails.

## Print a count sheet

A count sheet is a list to count the shelves with, on paper (`CountSheetDialog.tsx`, `CountPrint.tsx`, `useCountGoods.ts`, `countSheet.test.tsx`). Printing it saves nothing and does not start a count.

1. Open **Warehouse > Stocktaking** and press **Count sheet**. The button shows only to a member who may read products.
2. Choose the **Warehouse**. If the list is filtered to one warehouse, it is already chosen.
3. Press **Print**. Printing starts when the whole list has been read.

**What is on the paper**

- **Count sheet**, the warehouse, today's date and the company, with a line for **Date and time of the count**.
- Every product with stock in that warehouse, also a switched-off one, by name in Azerbaijani alphabetical order. Each has its code, unit and an empty **Counted quantity** box.
- A product kept by series has one line for each series in stock. A member who is limited to some warehouses gets these lines only for their own warehouses.
- The number of lines, **Counted by** and **Checked by** to sign, and the time of printing.

The sheet shows no quantity from the books and no cost. A product without stock in the books is not on it: if you find one on the shelf, write it down and add its line to the count.

For a warehouse with no stock the window says "No product has stock in “…”, so there is nothing to print. Choose another warehouse." and **Print** is off.

**How to test it in the UI**

1. Open **Warehouse > Stocktaking**, press **Count sheet**, choose a warehouse that has stock and press **Print**. Expected: an A4 list with empty boxes and no quantities.
2. Choose a warehouse with no stock. Expected: the message above, and **Print** is off.
3. Close the window. Expected: no new count in the list.

After counting, enter the figures as below.

## Count stock

**Not ready yet:** count a shop when it is closed or nothing moves in it. A count typed while the shop sells can book differences that are not there. The program does not warn of it yet.

1. Open **Warehouse > Stocktaking**.
2. Press **Create** and choose the warehouse. It cannot be changed afterwards.
3. Add a line for each product (its code stands under it, its unit beside the box) and enter the **Counted quantity** (zero or more, at most 4 decimals). A negative number is refused: the screen names the line and says "Enter 0 or a positive number with at most 4 decimals.", and the API answers "A counted quantity is zero or more." In the quantity box, **Enter** or **↓** goes to the quantity of the next line, and **↑** to the one before. You can also type a product or warehouse: while you type, **Enter** takes the highlighted row of the list, and if you leave the box instead, only a whole name or code is taken ([stock documents](stock-documents.md#receipt-issue-and-transfer)).

   **Find a product in a long list.** Once the list has two or more products, a search box stands above it. Type a part of the name or of the code, with or without the letters of Azerbaijani: only the matching lines stay, and the screen says how many of the products are shown. The other lines are only hidden: what you typed stays and is saved. A line without a product is always shown. **Escape** empties the box, and so does **Save** when a line cannot be saved. For goods that are not in the list, press **+ Add line**; on a phone it is **+ Add goods**, under the list.

4. Press **Save** to keep a draft. If **Save** fails because the connection dropped, look in the list before you try again: a draft may already be there. Pressing **Save** again without changing anything does not make a second draft.
5. Press **Post** or **Post and close** and confirm with "Yes" (Enter does not confirm). The question says how many lines were counted, match and differ, and lists only the lines that differ.

### Invoices and returns that are not posted yet

As soon as the count has a warehouse and a product, the program looks for unposted invoices and returns of that warehouse that hold a counted product, and shows them above the lines: the kind, the date, the customer and the quantity of each counted product. It reads again when you change the products, when you come back to the count and before it asks you to post. No price or amount is shown.

A long list is folded (5 invoices, 3 on a phone); **Show … more invoices** opens the rest. The newest 20 are listed and the older ones only counted. **Open** opens a document in its own window and the count stays as it is. A member who may not see sales, such as the Warehouse role, has no **Open**: ask a seller or an Admin.

The question before posting says only how many there are. It is a warning: you can still post the count. But goods that have already left or come back while their document is not posted are counted as short or surplus, and posting the document later moves them a second time. So:

- have such a document posted before you post the count. If you had saved the count before that, the count is then refused: press **Counted again** on the marked lines ([below](#when-the-stock-changed-after-you-counted));
- a document that will not happen is marked for deletion, and is then no longer named;
- if the goods have not been handed over or brought back yet, you can post the count;
- a credit note that only corrects a price moves no goods and is not named.

**Yes** waits until the program has looked. If it cannot look, it says so, and **Check again** above the lines tries once more. You can also post without the check.

### When the stock changed after you counted

The program keeps the book quantity of each product from the moment the product is first saved on the draft. Correcting the number of a line later does not change it. If the stock has changed since (a sale, a receipt, a transfer), posting is refused, nothing is written and the lines are marked. Count the product again, enter the quantity and press **Counted again** on that line. Drafts saved before this update have no kept quantity, so they have to be counted again too.

- Save right after counting. A number counted on paper and typed in after a sale cannot be caught by the program.
- While you count, do not sell, receive or move the products on this count, and post each count at once.
- If the count was changed in another window, saving is refused: close the window and open the count again.

A service product has no stock, so it cannot be counted. A count offers only goods. A draft that already has a service on it is refused at posting: "The document was not posted: A service has no stock. Remove its line or choose a product that is not a service." Nothing is posted and the count stays a draft. Remove the line and post again. A support reference in brackets may follow. A count posted before PR #446 is not corrected by it.

### When the warehouse is switched off

A count cannot be posted for a warehouse that was retired meanwhile (**Active** cleared). The warehouse box gets a red border (`CountForm.tsx`, `postedPrint.test.tsx`).

- On a count that is not saved yet, choose another warehouse.
- A saved count keeps its warehouse. The message names it. Tick **Active** under **Warehouse > Warehouses** and press **Save**, or ask an administrator to, and post again.

## Download the lists

**Warehouses**, **Stocktaking** and **Stock movements** have **CSV** and **XLSX** buttons. Stocktaking downloads with the chosen period, status and warehouse (a posted count belongs to its document date, a draft to the day it was started); Stock movements with the period and warehouse; Warehouses with everything. You need `inventory.read` and `reporting.export` (starter roles Admin and Accountant).

## Expected result

- The stock of each counted product becomes the counted quantity.
- The posted count shows **Expected** and **Difference** per line and can no longer be changed.
- Each product with a difference writes a journal entry a moment later: a surplus as income, a shortage as an expense ([posting reference](posting-reference.md#stock-count)). Do not use a count to enter opening stock: it would be booked as income.

## Related pages

- [stock-documents.md](stock-documents.md), [navigation.md](navigation.md), [reports.md](reports.md), [not-yet-on-screen.md](not-yet-on-screen.md)
