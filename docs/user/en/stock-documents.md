# Stock documents: receipt, issue, transfer and count

## Purpose

Post stock in, out and between warehouses, post a stock count, and know what to do when posting fails or gets no answer.

## Prerequisites

- **Goods receipt**, **Goods issue** and **Warehouse transfer** are in the menu for a member with `inventory.read` (Admin, Accountant, Cashier, Sales, Shop manager, Warehouse). Creating and posting need `inventory.write` as well; of the starter roles Admin and Warehouse have it. Without it the three journals are read only: no **Create** (Ins does nothing), a posted document opens as usual, and a draft opens without **Save** and **Post**. Costs still need `inventory.cost.read`.
- **Stocktaking** and **Stock movements** need `inventory.read` (Admin, Accountant, Cashier, Sales, Shop manager, Warehouse). Saving and posting a count need `inventory.write`: without it **Stocktaking** has no **Create**; a draft opens without **Save**, **Post** and **Post and close**.
- An active warehouse and at least one product of the goods kind ([warehouses and stocktaking](stocktaking.md), [products](products.md)).

## The journals

**Goods receipt**, **Goods issue** and **Warehouse transfer** in the **Warehouse** menu each open a journal of that kind of document. **Goods receipt** is in the **Purchases** menu too; a click on **Purchases** still opens **Suppliers**.

- Columns: **Status**, **Number**, **Date**, **Warehouse** (a transfer has **From warehouse** and **To warehouse**), **Lines**, **Employee** and **Comment**. A goods receipt also shows its **Supplier** and its **Amount without VAT** (**Amount** in a company that pays no VAT), with the total of the page; a cancelled receipt and a draft are not in the total. On a phone the receipt's card and the total say "without VAT" beside the sum. Without the right to see costs there is no amount and no total. The newest date is first. A journal shows 50 documents per page.
- Filters: **Period** (by the document date) and **Warehouse**. For a transfer the warehouse matches either side.
- To open a posted document, click its number, double-click the row, or select the row and press Enter or **Open**.
- **Create** (Ins) starts a new document.
- The drafts of receipts and transfers stand above the posted documents, on the first page, whatever **Period** says. A draft has the mark **Draft**, "—" as its number ("No number yet" on a phone) and its date: a receipt shows the date it was saved with, a transfer the day it was last saved. One not saved for more than a month also says for how many days it has been a draft. Nothing removes a draft by itself.
- Receipts and transfers have a **Status** filter. **Draft** and **Marked for deletion** show those drafts alone, and then **Period** applies to them by that date; **Posted** hides the drafts. The counts under **Before closing** on **Month end** open these lists already filtered.
- There is no **Copy**, **Post**, **Mark for deletion** or **Print** on these journals yet. A draft has **Post** and **Mark for deletion** in its own window; a posted goods receipt and a posted transfer have their own **Print** button.
- A document posted before numbering was added shows "—" as its number. An old document whose movements are not all of one kind is in none of the three journals. Use **Stock movements**.

**Stock movements** has a **Document** column with the number of what moved the goods: a receipt, issue, transfer, opening stock document, count, sales document or credit note. Click the number to open it. A cancellation shows the number of the document it cancelled. The number of a sales document or credit note shows only to a member who may read sales, and an opening stock number is a link only with `inventory.opening`. The downloads (CSV, XLSX) do not have this column.

## Receipt, issue and transfer

On a phone the bar at the foot of the form always shows the number of lines, and on a receipt the **Amount** too (to a member who may see the cost; a tap goes to the last line). The notes over the fields are folded into one line, **How to fill this in**. The chosen employee is one button in the same bar.

On a phone a new receipt, issue or transfer has no empty line. Press **+ Add goods** under the lines: the product list opens, and after the choice the cursor is in the quantity. **✕** at the top of a line takes it out. A new receipt or issue starts with the warehouse last chosen on this phone; choose another at any time. The phone forgets it when you sign out or switch company. A member limited to one warehouse starts with that one, as before. A transfer and a wide screen work as before.

1. Open **Warehouse > Goods receipt**, **Goods issue** or **Warehouse transfer**, then press **Create**.
2. Choose the **Warehouse**. A transfer asks for **From warehouse** and **To warehouse**, which must differ. Only active warehouses are offered.
3. On each line choose a **Product** (goods only) and enter the **Quantity** (above zero, at most 4 decimals). **Add line** adds more, up to 500 lines. You can also type in a **Warehouse** or **Product** box. While you type, **Enter** takes the highlighted row of the list under it: the one whose whole name or code you typed, otherwise the first. If you leave the box instead, only a whole name or code is taken. A part of a name is not taken then: the box is shown empty with "Not chosen: “…”. Pick from the list." The product's code then stands under it, and its unit beside the quantity box.
4. On a receipt also enter **Unit cost without VAT**, in the company's base currency. An issue or a transfer uses the average cost of the source warehouse. In a company that pays no VAT the field is called **Unit price (what you paid)**: enter the price as you paid it. A member who may see costs has, under the field, the **Average cost** of the product in the chosen warehouse. If the typed price is more than twice that, or under half of it, the field and the sentence turn red and say how many times, and the same sentence stands under the line in the question before posting. It is a warning only: nothing is filled in and posting is not blocked. With none of the product in that warehouse, nothing is said. If the typed price is above the product's sale price of today, from the default price list, **Above the sale price** and that price stand under the line, in the question before posting and on the posted receipt. A member who may set prices has a **Set a new sale price** button there, which opens the product card. In a VAT payer company the sale price there is said to be without VAT.
5. On a receipt also choose the **Supplier**: the form does not post without one. A member who cannot read partners has no such box and posts without a supplier. The **Supplier's document number** (up to 64 characters) is optional. For market purchases, an Admin or Accountant creates one supplier named "Bazar" once under **Purchases > Suppliers**; choose it on such receipts. Typing a name that is not in the list shows that it was not found and **+ Create “name”** (for a member who may add partners): a click or Enter opens the new supplier form with **Name** already filled in.
6. A receipt and an issue have a **Comment** (up to 500 characters). Do not enter personal data: the supplier, their number and the comment cannot be changed after posting.

   ![](../img/stock-documents/01-receipt.png)

5. Press **Post and close** (Ctrl+Enter) or **Post**. The question "Post the document?" opens. It lists each line (name, code, quantity, unit), then **Lines** (their number) and **Total quantity** of each unit. A receipt also shows each line's unit cost and amount, and **Total cost (without VAT)**. Press **Yes** (Enter does not confirm). **Post and close** returns to the journal after posting; **Post** keeps the form open.

   ![](../img/stock-documents/02-confirm.png)

The issue and transfer forms before posting:

![](../img/stock-documents/04-issue.png)

![](../img/stock-documents/05-transfer.png)

A goods issue has no **Save** button: it has no saved draft. If you close its form (it asks first) or reload the page, what you typed is lost. A receipt and a transfer can be saved: see [Save a receipt or a transfer and post it later](#save-a-receipt-or-a-transfer-and-post-it-later).

On a new issue or transfer, **Number** and **Date** read **Given when posted**: the server gives both when it posts the document. On a new goods receipt only the number does; its **Date** is a box you can change (see [Date of a goods receipt](#date-of-a-goods-receipt)).

**Windows and stock.** Each of these documents opens in a window of its own, beside its journal ([navigation](navigation.md)). On a goods receipt, tick **Show stock** where you choose a product to see the quantity in the document's warehouse ([sales documents](sales-documents.md), `documents/stockColumn.tsx`). A goods issue and a transfer need no tick: the choice shows the quantity in the issuing or sending warehouse at once, and under each line's quantity the form says it too, for example "Main warehouse: 24 Piece". When the line asks for more, the words end "not enough"; when there is none, "none". This is a warning only; nothing is blocked on the form. It needs the right to see stock (`inventory.read`) (`inventory/lineStock.tsx`).

## Save a receipt or a transfer and post it later

Press **Save** (Ctrl+S). The document stays open and says "Saved. Not in stock yet." Nothing goes into stock or the accounts until you post it.

- Only the warehouse is needed to save (for a transfer, **From warehouse**). The rest can wait: the supplier, a quantity, a cost. A line with nothing in it is not saved. A line with a quantity or a cost needs its product.
- To go on, open the draft from the journal. Any member who may write stock can change it, on any device. The draft keeps the **Employee** it was saved with, also when a colleague opens it, unless you choose another or that name was switched off.
- **Post** and **Post and close** save what is on screen first, then post. The question before posting is the same. If posting is refused, the draft stays as it was saved.
- A receipt keeps its date. A saved receipt opens on the date it was saved with, not on today, and is posted on it unless you choose another. When that date is not today, the form says "The draft is saved with the date …", and **Put today’s date** changes it to today. A member limited to shops writes a receipt on today's date only, so for them it opens on today.
- **Mark for deletion** marks a draft you do not need. It stays in the journal and cannot be posted. **Unmark** makes it an ordinary draft again.
- If a colleague saved the draft after you opened it, your save is refused with "The draft was changed meanwhile." What you typed stays on screen; close the window and open the draft again to see theirs. If a colleague posted it, you are told that it is posted.
- Without the right to see costs, a cost already in the draft reads "A cost is entered". It is kept unless you type another. Such a member sees no sum.

### How to test it in the UI

1. **Goods receipt** > **Create**: choose only the warehouse and one product, press **Save**. **Expected:** "Saved. Not in stock yet."; **Stock movements** has nothing new.
2. Close the window. **Expected:** the draft is first in the journal, marked **Draft**, and is not in the total of the page.
3. Open it, enter the supplier, the quantity and the cost, press **Post and close** and **Yes**. **Expected:** the draft is gone and the receipt is in the journal with its number.
4. Save another draft and press **Mark for deletion**, then **Yes**. **Expected:** **Post** is off and says why.

## Date of a goods receipt

**Date** on a new receipt starts at today, by your company's time zone. You can pick an earlier day. It becomes the date of the document, of its stock movements and of its journal entry, and gives the year of the number. More than 31 days back, the question before posting asks you to check the month and year.

A date is refused when it is:

- after today, or before 1 January 2000;
- on or before the day of a posted stock count of one of the receipt's products in that warehouse: the count already covers those goods;
- earlier than the date of the opening stock of one of the receipt's products in that warehouse: the opening stock already holds those goods. Today is always accepted.

The average cost follows the order of posting, not the date: issues and sales already posted keep their cost.

## After posting

- The title and the **Number** and **Date** fields show the new document's number and date.
- If something cost 0, a warning names each such line. See [Cost 0](#cost-0).
- The badge says **Posted** and the form says: "Posted. The document can no longer be changed; see it in the Goods receipt journal." An issue or a transfer names its own journal.
- **Post and close** and **Post** are gone.
- **Create** is the main button. It starts an empty document.
- A posted document cannot be changed. An issue and a transfer cannot be cancelled either.
- A posted goods receipt can be cancelled by an Admin (right `inventory.receipt.cancel`): open it, press **Cancel document**, type the **Reason** and press **Cancel document**. The receipt stays in the journal, marked **Cancelled**, with who, when and why. It is refused, with the reason on screen, when the goods are no longer all in that warehouse, were counted afterwards, or the debt is paid in part or in full. See [Cancel a wrong goods receipt](cancel-goods-receipt.md).
- A receipt and an issue reach the accounts in the background ([posting reference](posting-reference.md)). Posting a transfer writes no journal entry.

![](../img/stock-documents/03-posted.png)

## While posting, and when something fails

While the server is working, the toolbar says "Posting… please wait." and the form is locked.

**The document was refused.** The message starts "The document was not posted:" and says why. Nothing was posted. Correct the form and press **Post** again. For lack of stock it names the product: "Not enough stock of {name} ({code}): {available} available, {requested} requested." A product without a code has no brackets. This applies unless the company allows negative stock ([settings](settings.md)).

**No clear answer.** This happens when the connection drops, the server fails, or there is no answer within 30 seconds. The message says: "No clear answer from the server, so the document may or may not be posted. Press Post again (this form cannot post it twice) or check the Goods receipt journal." On a receipt or transfer not yet saved as a draft, **Save** is then off until you close the form: a draft saved now could enter the same goods twice.

1. Stay on the form.
2. Check the document's journal in the **Warehouse** menu (**Goods receipt**, **Goods issue** or **Warehouse transfer**), or press **Post** again in the same form. That form cannot post the same document twice.
3. If you have already closed the form or reloaded the page, check that journal before you enter the document again. A new form is a new document, so it can post the same goods twice.

**The document was already posted.** The form says "This document was already posted. Check the Goods receipt journal before entering it again." The posting buttons are gone and **Create** starts a new document.

**Reference number.** When the server sends one, "Reference number: …" appears under the error. Give it to support. Do not post it publicly.

## Transfers in two steps: send, then receive

Normally the goods are in the other warehouse as soon as the transfer is posted. A company can require that receiving is confirmed: on the **Warehouse settings** tab, under **Transfers**, tick **Receiving must be confirmed** (`inventory.settings.manage`; see [settings.md](settings.md)). The box is off by default. A transfer posted while it is on is **On the way**: the goods are in no warehouse and cannot be sold. If you untick the box, the transfers already on the way stay on the way and are closed in the same way. A warehouse with a transfer on the way cannot be deactivated.

Who can do what:

| Action | Button | Roles | Member of which warehouse |
|---|---|---|---|
| Receive | **Receive** | Admin, Warehouse, Sales, Shop manager | receiving |
| Receive what was sent back | **Receive returned goods** | Admin, Warehouse, Sales, Shop manager | sending |
| Take back what never arrived | **Return to sender** | Admin, Warehouse | sending |
| Write off as a loss | **Write off** | Admin only | sending |

"Member of which warehouse" matters only for a member who is limited to warehouses. Nobody is limited by default: a member with no limit does everything their role allows, in every warehouse. To let a seller receive only for their own shop, limit that seller to it ([several-shops.md](several-shops.md)).

Goods on the way are listed in **Warehouse > Goods on the way**.

**Receiving.** Open the document (press **Receive** if needed) and enter the quantity that arrived on each line. If it differs, choose the reason:

- **Short**: what did not arrive stays on the way.
- **Wrong goods**: the expected goods stay on the way; write in the note what came instead.
- **Damaged**: enter the damaged quantity and choose whether to take it into stock or send it back. Goods sent back are on the way until the sending warehouse confirms them.
- **Extra**: goods over what was sent are not received. Write them in the note; the sender posts a second transfer.

**The sending side.** **Receive returned goods** puts goods that were sent back into the sending warehouse. **Return to sender** takes back what has not arrived. **Write off** books lost goods as an expense of the sending warehouse (Dr 701 / Cr 205). Goods come back, or are written off, at the cost they were sent at. These actions cannot be undone. **Receive returned goods** takes one note for all its lines. The **Return to sender** and **Write off** windows have no note field.

**Reports.** Goods on the way are not added to a warehouse's own quantity in the stock report: they are shown in their own groups. Without a warehouse filter they are inside the total value; with one, they are shown apart from the total. The **Stock value** card on the home page names the part on the way.

**Print.** Open a posted transfer from the journal and press **Print**, whether or not receiving must be confirmed. While that document is on screen, **Ctrl+P** (Cmd+P on a Mac) prints the same A4 sheet. The sheet shows no cost. Every page shows the number and the page.

- Until anything is recorded (a receipt, a return or a write-off), the sheet has the quantities sent, their total per unit and two signature lines: send it with the goods. When receiving must be confirmed, it also has an empty **Arrived** column.
- After something is recorded on a two-step transfer, the sheet shows where each quantity went, with the reasons and the history. It has no signature lines and no **Arrived** column.

- After **Post** the form stays open and has **Print** too: the button and Ctrl+P give the same sheet as the transfer opened from the journal.
- The receive form and the returned-goods form have no **Print** button. A member limited to the receiving warehouse lands on the receive form at once. There, press Ctrl+P or use the browser's print menu.

**The sheet waits for the names.** If you ask for it while the names of the products and warehouses are still loading, the screen says "The names of the products and warehouses are still loading. Printing starts as soon as they are here.", and then prints. If they cannot be loaded, nothing is printed and the screen says "Not printed: the names of the products and warehouses could not be loaded. Check the connection and print again. If it happens again, tell your administrator." Press **Print** to try again. Printing from the browser's own menu does not wait: before the names are there it gives a page with one sentence, not the sheet. If only the company's name, address and phone cannot be read, the sheet prints without them.

### How to test it in the UI

1. As Admin, on the **Warehouse settings** tab tick **Receiving must be confirmed** and save.
2. **Warehouse transfer** > **Create**: enter two lines, press **Post and close**, then open the transfer from the journal. **Expected:** the document is marked **On the way** and the goods are listed in **Goods on the way**.
3. Press **Print** on the document. **Expected:** an empty **Arrived** column, signature lines, no cost.
4. **Receive**: enter less on one line and choose **Short**. **Expected:** the mark **Difference**.
5. Close the rest with **Return to sender** or **Write off**. **Expected:** the mark **Closed**, and both steps in the history.
6. Press **Ctrl+P** on the closed document. **Expected:** a sheet with the history, no signature lines and no **Arrived** column.
7. Untick **Receiving must be confirmed** and save. Post a new transfer with **Post and close**, open it from the journal and press **Print**. **Expected:** two signature lines, no **Arrived** column, no cost.

## Stock count

Creating, saving and posting a count is described in [warehouses and stocktaking](stocktaking.md#count-stock). A count differs from the three documents above:

- **Save** keeps a draft. **Post** and **Post and close** save what is on screen first, then post.
- The question is "Post the count?". It says how many lines were counted, match and differ, and lists only the lines that differ, with **Expected**, **Counted quantity** and **Difference**. It also says how many lines were not counted.
- After **Post** the badge says **Posted**, the form says "A posted count cannot be changed.", and **Save**, **Post** and **Post and close** are gone. A count has no **Create** button on its form: close it and press **Create** in the list.
- While saving or posting, the toolbar says "Posting… please wait."
- If posting gets no clear answer, the screen reads the count again. If it was posted, it is shown as posted. If you still see an error, open **Warehouse > Stocktaking** and check the status of the count before you try again.
- A count writes a journal entry for each line with a difference ([posting reference](posting-reference.md#stock-count)).
- Only active warehouses are offered.

![](../img/stock-documents/06-count.png)

## A posted document

A posted document opens read only, with the note "A posted stock document cannot be changed."

- It shows the number, the date, the warehouse or warehouses, the lines and the comment, if there is one.
- A receipt also shows its supplier, by the name it had at posting, and the supplier's document number, if they were given. Everyone who can open the receipt sees the supplier's name; the cost keeps its own right.
- It shows the unit cost and **Total cost** of the lines, and the total at the foot. On a receipt the unit cost column is **Unit cost without VAT**; on an issue or a transfer it is **Unit cost**.
- **Close** returns to the journal. A posted stock document has no **Create based on** or **Entries and movements** yet. A goods receipt and a transfer have **Print**; a goods issue does not.

Only members with `inventory.cost.read` see costs, the zero-cost mark and the warnings below (Admin, Accountant, Warehouse). For others, such as Sales, the cost columns are left out.

This hides cost on stock documents, stock movements and their downloads. The values in the stock report and the dashboard's stock value need `inventory.cost.read` too. Cost still shows in the ledger screens and the audit log, to anyone allowed to open them.

## Print a posted goods receipt

Open a posted goods receipt from the **Goods receipt** journal and press **Print**. While the receipt is on screen, **Ctrl+P** (Cmd+P on a Mac) prints the same A4 sheet. Anyone who can open the receipt can print it (`inventory/ReceiptPrint.tsx`, `inventory/StockDocumentView.tsx`).

The sheet has:

- your company's name, address and phone, the number and the date of the receipt;
- the supplier, if one was recorded, and the warehouse;
- the lines: number, product (with its series), quantity and unit;
- the number of lines and one total quantity for each unit;
- two signature lines, **Handed over by (supplier)** and **Received by (warehouse)**, and the time of printing.

For a member with `inventory.cost.read`, it also has **Price** (the unit cost without VAT), **Amount** and **Total**. For everyone else it has quantities only.

The comment and the supplier's document number are not printed. A cancelled receipt says **Cancelled** and has no signature lines.

After **Post** the form stays open and has **Print** too: the button and Ctrl+P give the same sheet as the receipt opened from the journal. The sheet waits for the names of the products and warehouses, with the same messages as [a transfer's sheet](#transfers-in-two-steps-send-then-receive).

### How to test it in the UI

1. As Admin, post a **Goods receipt** with a supplier and two products in different units. Close it, open it from the journal and press **Print**. **Expected:** an A4 sheet with **Price**, **Amount**, **Total**, one total quantity for each unit and two signature lines.
2. Close the print dialog and press **Ctrl+P**. **Expected:** the same sheet.
3. Sign in as a member with the Sales role. **Expected:** the **Warehouse** menu has no **Goods receipt**, so the receipt cannot be opened or printed.
4. As Admin, [cancel the receipt](cancel-goods-receipt.md) and print it. **Expected:** the sheet says **Cancelled** and has no signature lines.

## Cost 0

A zero cost does not stop the posting.

- Receipt: "Line {line} ({product}): the unit cost is 0. The document is posted; this quantity went into the warehouse's average cost at 0."
- Issue or transfer: "Line {line} ({product}): the total cost is 0. The document is posted; check the cost on this product's goods receipt."

You see the warning on the form right after posting and on the posted document. The journal marks the document "cost 0".

## Document numbers

The server gives every posted receipt, issue, transfer and count a number.

| Document | Number |
|---|---|
| Goods receipt | `MD/2026/0001` |
| Goods issue | `MX/2026/0001` |
| Warehouse transfer | `YR/2026/0001` |
| Stock count | `IV/2026/0001` |

- Each company has its own numbers. Each of the four kinds counts separately and starts again at 0001 every year.
- The number is given at posting. A draft count has none.
- A posting that is refused or fails uses up no number.
- A count takes a number even when nothing differs from the stock on record.
- The number and the document date of a posted document cannot be changed.
- The document date of an issue or a transfer is the date of posting in your company's time zone; a goods receipt takes the date chosen on its form. The number's year follows the document date. Documents posted before this rule keep their UTC date.
- Documents posted before the update that brought numbers have no number, and they get none later.
- A sales invoice creates no stock document. It keeps its own invoice number.

The count list has **Number** and **Date** columns, and a posted count shows both on its form. For a count without a date, the list shows when it was started.

## Not on screen yet

- A saved draft on a goods issue.
- A comment field on the new transfer form.
- **Copy** and **Create based on** for stock documents, and **Mark for deletion** for a posted one; **Print** exists only on a goods receipt and a transfer.

## Known limits

- When you close a document or a new form, the journal stays as it was: the filters and the page are kept.

## Language note

The quoted texts are the English screen. A server message with no translation yet is shown in English with a code.

## Related pages

- [stocktaking.md](stocktaking.md), [posting-reference.md](posting-reference.md), [not-yet-on-screen.md](not-yet-on-screen.md), [series.md](series.md)
