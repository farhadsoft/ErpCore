# What is new in 0.1.2

Version 0.1.2 is dated 24 December 2026. The full list is in the [changelog](../../../CHANGELOG.md).

## New

- **Invoice on a phone.** The PDF opens on a screen of its own with **Share**, **Print** and **Download**. This was tried in a phone-sized browser, not on a real phone. The invoice and return forms also fit a phone.
- **Stock document numbers and journals.** Each posted goods receipt, goods issue, warehouse transfer and stock count gets a number for the company and year. Documents posted before the upgrade stay without a number. Receipts, issues and transfers open as a list with filters.
- **Company time zone** (**Settings > Company**). Stock documents, journal entries, stock as of a date and report defaults use the company's date, not UTC. A sales document dated after the company's today is refused.
- **Price lists on screen.** Create the standard two lists with one button, or add your own.
- **Invoice and credit note PDFs** have a new layout. They print in Azerbaijani, Ukrainian, Polish or German by the company's country, otherwise in English.
- **Warning after posting.** It names each stock line that went in or out at cost 0.
- **Open windows.** See them all in one list, find the ones with unsaved changes, close all at once.
- **Units in reports.** Each row of the stock report and the sales analysis shows its unit. CSV and XLSX have a **Unit** column. A total that would add different units is empty.
- **Paid or still owed.** A posted invoice says whether it is paid, part paid or still owed. You need the `payments.read` permission.
- **Load products and customers from an XLSX or CSV file.** This is for API users only; there is no screen, and prices are not loaded. It checks first and saves only with `apply=true`. It needs the read and write permission of the record.
- **The question before posting stock shows what you are posting.** A goods receipt, issue, transfer or stocktaking lists its lines, their number and the total quantity of each unit. A receipt also shows each line's amount and the total cost without VAT. A reopened stocktaking waits until its products are read. On a short screen only the list scrolls, so the totals stay in view.
- **So does the question before posting an invoice or a credit note.** It names the warehouse and lists the lines with units and amounts, their number, the total quantity of each unit and the amount. A credit note for a **Price reduction** shows each new price, with no warehouse or total quantity. The amounts include VAT and are labelled as on the document.
- **The screen says why a button is off.** A line under the journal, document, address, contact person and group buttons says what to do first. Press a greyed button to see the reason beside it.

## Changed

- Menu items and buttons with no screen yet are hidden. The **Cash and bank** section is gone until it has a screen.
- PDFs print unit names and words instead of codes. Form labels sit next to their fields.
- A typed name that was not chosen is shown as not chosen. A refused sales line is named.
- A refusal on a document form reads as a plain sentence. The code and trace id stand on their own small line that you can copy for support. Too little stock says what to do next. The warning before posting tells a short warehouse from goods only reserved for other documents. A post refused from the **Sales documents** list is said the same way.
- **Settings > Company** shows the base currency. The stock report says what its difference means.
- Create buttons that your role does not allow are no longer offered, for example a payment receipt or a return for the Sales role. Without the right to change them, the product, customer and supplier lists offer no **Create**, **Copy** or deletion mark, the product card is locked, and customer and supplier cards have no **Copy**. **Warehouses** and **Stocktaking** offer no **Create** without `inventory.write`.
- After sign-in the Warehouse role lands on **Goods receipt**, not on **Customers**.
- **Units of measure** lists the units by name, without the UN code.
- A posted invoice tells a member who cannot make a credit note who can: an accountant or an administrator. A posted credit note no longer shows the notice about correcting it with a credit note.
- Warehouse screens show the product name with its code in grey, not the code alone. This covers stock movements, posted stock documents, stocktaking and the **Actions** window. Saved sales orders and product cells in lists show the name too.
- Quantities on warehouse screens show their unit. They and report quantities have no extra zeros.
- While you enter a stock document, each line shows the product code and the unit. A refusal for lack of stock names the product first.
- The stock count list's period, and its CSV and XLSX downloads, goes by a posted count's document date, the date the list shows. A draft, and a count posted before the upgrade, go by the day they were started in the company's time zone. 0.1.1 used the start day in UTC.

## Who sees cost

- Stock costs need a new permission, "see cost" (`inventory.cost.read`). Admin, Accountant and Warehouse have it. Sales does not. A custom role has it only after you add it.
- Without it, stock balances, movements, documents and exports show quantities but no cost. The API also leaves the cost of goods out of invoice and credit note answers.
- A member who manages members but lacks this permission can no longer assign the Accountant or Warehouse role. That member also cannot change or act on a member who already has either role.

## Fixed

- On a new goods receipt, goods issue or stock count with few lines, the product list opens whole.
- Reports show only the tabs, **Print** and downloads that your rights allow.
- **Close** on a return started from the **Returns** list goes back to the list.
- **Home** says that nothing needs attention also to a member who may read only one of the two counts.
- On a phone, the **Saved.** message stands above the Save bar. Stock document and stocktaking cards no longer show a bare line count or an empty comment. The price table on the product card fits. The groups panel of a list starts folded.
- A tab scrolled almost out of the open-windows strip no longer leaves a lone close button.
- Invoice PDFs made at the same moment could place text past the margin. A stored PDF is served as it is: after upgrading, open the ones that matter and check the layout.
- The language picked on the sign-in page stays after sign-in.
- On a phone, the sales report, receivables, the stock report and the account box on the account card fit the screen.
- On a phone, a long document title keeps its date beside it.
- Saving a new product without a kind says **Kind: choose Goods or Service**, not "Goods: is required".
- A restore no longer reports failure when `ERPCORE_PORT` holds an address, for example `127.0.0.1:8080`.
- A backup can be taken after a failed upgrade.

## Known limits

- Cost still shows in the ledger screens, the stock report, the dashboard's stock value and the audit log, to anyone allowed to open them.
- If you go back to 0.1.1: its restore script reports failure when `ERPCORE_PORT` holds an address. It stops with `/health ... was not green after 180s`, even when the app is healthy, and does not compare the row counts. The data is restored by then: do not run it again. Check `/health` at that address and compare `counts.txt` by hand.
- An invoice dated after the company's today (possible before the upgrade) stops new invoices in that series from posting until that day.
- After going back to 0.1.1, the numbers of invoices issued after the upgrade are handed out again.
- A code rule for products and warehouses can be saved through the API, but no code is assigned from it yet.

## For the administrator

- The upgrade changes the database by itself. No new setting is needed. Make a backup first ([Upgrading](../../self-hosting.md#upgrading)).
- The restore script is stricter. It stops when the clone is not at the backup's version, always builds the app from the clone, and never overwrites `.env`, `certs`, `data/files` or `plugins`. The new `--set-aside` renames them first.

## For API users

- New: `GET /api/inventory/documents` and `/documents/{id}`.
- The `inventory:` source key is reserved on stock receipts, issues and transfers. Other callers get `422 inventory.source_key_reserved`.
- Access tokens are read from the `Authorization` header only. A client that sent one in the `access_token` query parameter or form field must send it in the header.
- In reports, a total that would add different units is `null`.
