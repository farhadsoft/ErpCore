# Stock documents: receipt, issue, transfer and count

## Purpose

Post stock in, out and between warehouses, post a stock count, and know what to do when posting fails or gets no answer.

## Prerequisites

- **Goods receipt**, **Goods issue** and **Warehouse transfer** are in the menu only for a member with both `inventory.write` and `inventory.read`. Of the starter roles these are Admin and Warehouse.
- **Stocktaking** and **Stock movements** need `inventory.read` (Admin, Accountant, Sales, Warehouse). Saving and posting a count need `inventory.write`: without it **Stocktaking** has no **Create**; on an existing draft the buttons are shown, but the server refuses.
- An active warehouse and at least one product of the goods kind ([warehouses and stocktaking](stocktaking.md), [products](products.md)).

## The journals

**Goods receipt**, **Goods issue** and **Warehouse transfer** in the **Warehouse** menu each open a journal of that kind of document.

- Columns: **Status**, **Number**, **Date**, **Warehouse** (a transfer has **From warehouse** and **To warehouse**), **Lines** and **Comment**. The newest date is first. A journal shows 50 documents per page.
- Filters: **Period** (by the document date) and **Warehouse**. For a transfer the warehouse matches either side.
- To open a posted document, click its number, double-click the row, or select the row and press Enter or **Open**.
- **Create** (Ins) starts a new document.
- There is no **Copy**, **Post**, **Mark for deletion** or **Print** on these journals yet.
- A document posted before numbering was added shows "—" as its number. An old document whose movements are not all of one kind is in none of the three journals. Use **Stock movements**.

## Receipt, issue and transfer

1. Open **Warehouse > Goods receipt**, **Goods issue** or **Warehouse transfer**, then press **Create**.
2. Choose the **Warehouse**. A transfer asks for **From warehouse** and **To warehouse**, which must differ. Only active warehouses are offered.
3. On each line choose a **Product** (goods only) and enter the **Quantity** (above zero, at most 4 decimals). **Add line** adds more, up to 500 lines. You can also type in a **Warehouse** or **Product** box: a whole name or code is taken when you press Enter or leave the box. A part of a name is not taken: the box is shown empty with "Not chosen: “…”. Pick from the list." The product's code then stands under it, and its unit beside the quantity box.
4. On a receipt also enter **Unit cost without VAT**, in the company's base currency. An issue or a transfer uses the average cost of the source warehouse.
5. On a receipt also choose the **Supplier**: the form does not post without one. A member who cannot read partners has no such box and posts without a supplier. The **Supplier's document number** (up to 64 characters) is optional. For market purchases, an Admin or Accountant creates one supplier named "Bazar" once under **Purchases > Suppliers**; choose it on such receipts.
6. A receipt and an issue have a **Comment** (up to 500 characters). Do not enter personal data: the supplier, their number and the comment cannot be changed after posting.

   ![](../img/stock-documents/01-receipt.png)

5. Press **Post and close** (Ctrl+Enter) or **Post**. The question "Post the document?" opens. It lists each line (name, code, quantity, unit), then **Lines** (their number) and **Total quantity** of each unit. A receipt also shows each line's unit cost and amount, and **Total cost (without VAT)**. The picture below was taken before the lines were added to the question. Press **Yes** (Enter does not confirm). **Post and close** returns to the journal after posting; **Post** keeps the form open.

   ![](../img/stock-documents/02-confirm.png)

The issue and transfer forms before posting:

![](../img/stock-documents/04-issue.png)

![](../img/stock-documents/05-transfer.png)

There is no **Save** button: these documents have no saved draft. The **Draft** badge only means "not posted yet": if you close the form (it asks first) or reload the page, what you typed is lost.

On a new issue or transfer, **Number** and **Date** read **Given when posted**: the server gives both when it posts the document. On a new goods receipt only the number does; its **Date** is a box you can change (see [Date of a goods receipt](#date-of-a-goods-receipt)).

## Date of a goods receipt

**Date** on a new receipt starts at today, by your company's time zone. You can pick an earlier day. It becomes the date of the document, of its stock movements and of its journal entry, and gives the year of the number. More than 31 days back, the question before posting asks you to check the month and year.

A date is refused when it is:

- after today, or before 1 January 2000;
- on or before the day of a posted stock count of one of the receipt's products in that warehouse: the count already covers those goods. Today is always accepted.

The average cost follows the order of posting, not the date: issues and sales already posted keep their cost.

## After posting

- The title and the **Number** and **Date** fields show the new document's number and date.
- If something cost 0, a warning names each such line. See [Cost 0](#cost-0).
- The badge says **Posted** and the form says: "Posted. The document can no longer be changed; see it in the Goods receipt journal." An issue or a transfer names its own journal.
- **Post and close** and **Post** are gone.
- **Create** is the main button. It starts an empty document.
- A posted document cannot be changed or cancelled.
- A receipt and an issue reach the accounts in the background ([posting reference](posting-reference.md)). A transfer writes no journal entry.

![](../img/stock-documents/03-posted.png)

## While posting, and when something fails

While the server is working, the toolbar says "Posting… please wait." and the form is locked.

**The document was refused.** The message starts "The document was not posted:" and says why. Nothing was posted. Correct the form and press **Post** again. For lack of stock it names the product: "Not enough stock of {name} ({code}): {available} available, {requested} requested." A product without a code has no brackets. This applies unless the company allows negative stock ([settings](settings.md)).

**No clear answer.** This happens when the connection drops, the server fails, or there is no answer within 30 seconds. The message says: "No clear answer from the server, so the document may or may not be posted. Press Post again (this form cannot post it twice) or check the Goods receipt journal."

1. Stay on the form.
2. Check the document's journal in the **Warehouse** menu (**Goods receipt**, **Goods issue** or **Warehouse transfer**), or press **Post** again in the same form. That form cannot post the same document twice.
3. If you have already closed the form or reloaded the page, check that journal before you enter the document again. A new form is a new document, so it can post the same goods twice.

**The document was already posted.** The form says "This document was already posted. Check the Goods receipt journal before entering it again." The posting buttons are gone and **Create** starts a new document.

**Reference number.** When the server sends one, "Reference number: …" appears under the error. Give it to support. Do not post it publicly.

## Stock count

Creating, saving and posting a count is described in [warehouses and stocktaking](stocktaking.md#count-stock). A count differs from the three documents above:

- **Save** keeps a draft. **Post** and **Post and close** save what is on screen first, then post.
- The question is "Post the count?". It lists each line with its **Counted quantity** and unit, and the number of **Lines**; it adds up no quantities.
- After **Post** the badge says **Posted**, the form says "A posted count cannot be changed.", and **Save**, **Post** and **Post and close** are gone. A count has no **Create** button on its form: close it and press **Create** in the list.
- While saving or posting, the toolbar says "Posting… please wait."
- If posting gets no clear answer, the screen reads the count again. If it was posted, it is shown as posted. If you still see an error, open **Warehouse > Stocktaking** and check the status of the count before you try again.
- A count writes a journal entry for each line with a difference ([posting reference](posting-reference.md#stock-count)).
- Only active warehouses are offered.

![](../img/stock-documents/06-count.png)

## A posted document

A posted document opens read only, with the note "A posted stock document cannot be changed."

- It shows the number, the date, the warehouse or warehouses, the lines and the comment, if there is one.
- A receipt also shows its supplier, by the name it had at posting, and the supplier's document number, if they were given. Everyone who can open the receipt sees the supplier's name, including Sales; the cost keeps its own right.
- It shows the unit cost and **Total cost** of the lines, and the total at the foot. On a receipt the unit cost column is **Unit cost without VAT**; on an issue or a transfer it is **Unit cost**.
- **Close** returns to the journal. A posted stock document has no **Print**, **Create based on** or **Actions** yet.

Only members with `inventory.cost.read` see costs, the zero-cost mark and the warnings below (Admin, Accountant, Warehouse). For others, such as Sales, the cost columns are left out.

This hides cost on stock documents, stock movements and their downloads. The values in the stock report and the dashboard's stock value need `inventory.cost.read` too. Cost still shows in the ledger screens and the audit log, to anyone allowed to open them.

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

- A saved draft on a receipt, issue or transfer.
- A comment field on the new transfer form.
- **Copy**, **Print**, **Create based on** and **Mark for deletion** for stock documents.

## Known limits

- When you close a document or a new form, the journal starts again: the filters and the page are lost (GH #863).

## Language note

The quoted texts are the English screen. A few server messages are in English in every language, for example the refusal of a service product on a count.

## Related pages

- [stocktaking.md](stocktaking.md), [posting-reference.md](posting-reference.md), [not-yet-on-screen.md](not-yet-on-screen.md)
