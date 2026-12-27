# What is new in 0.1.12

**Advances: the account that holds money taken in advance, 543, still waits for the accountant. Do not take real money in advance until the accountant says it is right.**

Version 0.1.12 was released on 27 December 2026. The full list is in the [changelog](../../../CHANGELOG.md). Upgrading from 0.1.11: see below and [self-hosting](../../self-hosting.md#upgrading).

## Read before you upgrade

- **The database changes.** The upgrade adds one table, for price history, and fills it from the prices on the product cards. It applies the change by itself. Make a backup first.
- **The upgrade also adds one index to the payments table** (`ix_payments_tenant_date`), so that payment receipts can be read a page at a time. It applies it by itself; there is nothing for you to do.
- **If you upgrade from 0.1.10 or older,** first read [What is new in 0.1.11](whats-new-0.1.11.md) and the pages it sends you to.
- **PostgreSQL gets more shared memory:** 256 MB instead of 64 MB. The new `deploy/docker-compose.yml` sets this, and the database container is created again. Your data stays. If you keep your own compose file, add `shm_size: 256mb` to its `postgres` service.
- **A posted price is no longer replaced.** If a posted price document already set a price for the same product, price list and date, another document or the product card cannot set it again. To change it, unpost that document first.
- **If a program of yours uses the search API** (`GET /api/search`): a document hit is now `kind`, `id`, `number`, `date`, `name`, `reference`. Before it was `issueDate`, `customerId`, `buyerName`. `documents` holds more kinds, and `more` names the kinds with more than five hits.
- **If a program of yours posts invoices** for a shop's retail buyer: the post now needs the whole payment in the same request (`payment` with `method`, `amount` and, if you like, `date`) and the right `payments.write`. The amount is what is left after money already held on the order; if nothing is left, send no payment. The invoice must be from the buyer's own shop. Without the payment it is refused. A later payment on such an invoice must take all it still owes. An old debt cannot be written on a retail buyer. Invoices for other customers work as before.
- **If a program of yours reads reports or downloads:** large ones are now made one at a time. It can get `503` `app.report_busy` with `Retry-After` (try again later) or `503` `app.report_too_large` (ask for a shorter period or add a filter). One download of the invoice list with more than 20,000 documents gets `413` `sales.invoice_export_too_large`.

## Upgrade from 0.1.11

Run the steps in your ErpCore folder. There are no new `.env` settings.

1. Make a backup. Keep the folder name that the script prints.

   ```sh
   scripts/backup.sh
   ```

2. Get the new version, build it while the old one still runs, then switch. If you went back to an older version earlier, run `git checkout main` first.

   ```sh
   git pull
   APP_BUILD_ID=$(git rev-parse --short HEAD) docker compose -f deploy/docker-compose.yml --env-file .env build --pull
   docker compose -f deploy/docker-compose.yml --env-file .env up -d
   ```

3. Check `curl http://localhost:8080/health` and sign in.

## Going back to 0.1.11

Going back restores the backup you made before the upgrade. **Work entered after that backup is lost.** Invoice numbers issued after the upgrade are handed out again: keep the PDFs of those invoices and tell the buyers.

Before you go back, make sure that nothing is still on its way to the journal:

1. Stop entering documents and payments. Wait 20 minutes.
2. `curl http://localhost:8080/health` must answer `Healthy`.
3. In every company, **Reports > Posting failures** must be empty, including **Documents without a journal entry**.

Then run these commands. `<backup folder>` is the folder that `scripts/backup.sh` printed before the upgrade.

```sh
scripts/backup.sh &&                                                   # keeps what was entered after the upgrade
git checkout "$(cat <backup folder>/version.txt)" &&
docker compose -f deploy/docker-compose.yml --env-file .env down -v && # deletes the database
scripts/restore.sh <backup folder> --set-aside
```

Everyone signs in again. More in [self-hosting](../../self-hosting.md#upgrading).

## New

- **Counter sale.** A shop sells to its "retail buyer" and takes the money in one step. On a new invoice the shop's warehouse fills in the retail buyer. **Post**, on the invoice or in the list, opens the payment window. The invoice, the stock movement and the payment are saved together, or not at all. An Admin makes the retail buyer on **Warehouse > Warehouses** with **Create**, on the warehouse form, or on a new invoice. ErpCore issues no fiscal receipt. See [counter sale](counter-sale.md).
- **An unpaid retail sale is marked.** If the payment of a retail sale is reversed, the invoice shows that it is unpaid and has **Record payment**. **Receivables** marks the buyer's row **Unpaid retail sale**. The reversal window warns first.
- **Unpaid retail sales are counted.** **Receivables** and **Day total** show how many retail sales owe, how much in all, and each invoice by number, whatever date is picked. On **Day total**, a picked till keeps the sales of its shop. The line is shown to members who may read payments and are not limited to some shops. In the API, `GET /api/payments/unpaid-retail` gives the same.
- **Show stock.** Where you choose a product in a document, tick **Show stock** to see the quantity on hand in the document's warehouse. A button on each row shows the other warehouses. Quantities only. It needs `inventory.read`. See [sales documents](sales-documents.md).
- **Price history on the product card:** every price the product was given, with the time, the person and the price in force today. Prices set on a card before the upgrade have no time and no person, and only the last one of each start date is known. See [price history](set-prices.md#price-history).
- **Price warnings.** Before you post a price document, ErpCore warns of a price below cost (only to members who may read costs) and of a wholesale price above the sales price. The warnings stop nothing.

## Changed

- **A sale refused for stock says which sale:** the date, customer and warehouse of the draft, on the invoice and in the list.
- **Enter takes the highlighted entry** in a product, customer, warehouse or account box: the one whose whole name or code you typed, otherwise the first row. Tab works as before.
- **Documents and cards open in windows of their own.** Invoices, credit notes, customer orders, warehouse documents, price documents, a supplier's debt (from **Whom we owe**) and the cards of customers, suppliers and products each get a tab. The list stays as you left it. Several new documents and cards can be open at once. A list does not post or mark for deletion a document whose window holds unsaved changes. See [navigation](navigation.md).
- **The search box finds more.** It offers menu items by name. It finds customer orders, invoices and credit notes by number or customer name, and other documents by number (a goods receipt also by supplier and the supplier's document number). Azerbaijani letters may be typed without their marks in menu item names. Each kind follows your rights and shows no amount.
- **On a phone,** a tap on the product field of a document line opens a full-screen list.
- **A refused price document names every fault at once:** the line, the product, the price list and what to do. Press a line to go to its box. **Post** saves the draft first. **Change by %** lists every price it cannot make. When posting cannot be cancelled, the message names the line or the invoice and what to do.
- **A posted price document leads to the next one** with a price for the same product.
- **A company with one active warehouse** has it filled in on a new invoice.
- **A refused counter sale says which invoice, customer or warehouse it is about.**
- **The home page, the sales reports, Sales by product and the list of tills are faster.** The figures are the same.
- **Choosing and searching products is faster** on a large catalogue. The same products are found.
- **Sales > Payment receipts** and **Cash and bank > Payments to suppliers** show 50 rows at a time, newest first, with arrows for the next page. After you undo a row in **Payment receipts**, the list starts again at the newest rows. In the API, `GET /api/payments/payments` and `GET /api/payments/supplier-payments` take `limit` (1-500) and `cursor` and answer with a `Next-Cursor` header. Without `limit` they return every row, as before.
- **Refusals say what is wrong and what is allowed:**
  - A customer order lists every wrong quantity, price, discount and retired product at once. Press one to go to its box.
  - A goods receipt, goods issue, transfer or stock count lists every wrong line with its product and what you typed. Press one to go to its box. A shortage marks the lines of the product that is short.
  - On invoices and orders, a missing price names the price list, the product code and the date. A wrong quantity, price or discount shows what you typed and what is allowed. A short stock also says what the other goods states hold.
  - A payment or refund that is too high names the invoice or order, what may still be taken or given back, and what you typed. A supplier payment names the supplier. A till or expense article that cannot be used is named.
  - A credit note lists every wrong line at once, with the line number, the product, what you typed and what is allowed. Press a line to go to it. Nothing is sent until the values are corrected.
  - A sale or a sending from a customer order that is refused names the product of the line. An order that cannot be changed or marked for deletion names the order and the invoices and transfers that hold it.
  - **Old debts** of customers and suppliers: every line with a missing or wrong value is listed at once, with the customer or supplier, what you typed and what to do. Press a line to go to its box. A supplier typed on two lines is marked when you press **Save**, and nothing is saved. A refusal from the server, such as a number already entered, names one line at a time.
- **Reports > Stock balances shows the rows first.** The comparison with the journal follows, with the same figures. If it cannot be made, the rows stay and **Try again** is offered. In the API, `GET /api/reporting/stock/reconciliation` gives the comparison on its own, and `reconciliation=false` leaves it out of `GET /api/reporting/stock`.

## Fixed

- **A number box takes the new number instead of adding to the old one.** In 0.1.11 and earlier, when you came into a price, quantity or sum box with Tab, what you typed could be added to the old value: 25 typed over a price of 10 became 1025. **If you typed prices, quantities or sums with Tab in 0.1.11 or an earlier version, look through them once.** Now the old value is selected when you come into the box. A second click or tap puts the cursor inside it.
- **Several large reports at once no longer stop the app.** The app makes one large report or download at a time, and the others wait their turn. While you wait, a report says **The figures are being worked out...** If your turn does not come, a yellow line says **Another large report is running. Try again in a moment.** If one report is too much data, a red message asks for a shorter period or a filter. Selling does not wait. See [large reports](reports.md#large-reports-wait-their-turn).
- **One download of the invoice list holds at most 20,000 documents.** With more, a window says how many were found. Choose a shorter period.
- **On the price screen,** the reasons of a refused posting are cleared as soon as you edit, save or post again.
- **The refusal of a part payment on a retail invoice** names the currency.
- **Large reports,** such as the trial balance, no longer fail for lack of database shared memory.
- **A refused receipt cancel** separates several product names with semicolons.
- **The product list under a document line** stays on the screen. With no room below, it opens upward.
- **A press on a fault in a price document** brings its row into view.
- **The list of open windows** is wider, so a second line is not cut.
- **A posted invoice** shows the quantity and price without extra zeros ("1", not "1.0000").
- **Some refusals on sales documents are no longer in English:** a sale date more than 60 days after the document date (Polish companies), a wrong VAT exemption basis, a price list that is in another currency or is not found, a year outside 2000 to 9999, and two credit note refusals that showed an internal number.

## Guides

- New page: [a cashier's day](../az/cashier-day.md), one page to print, in Azerbaijani.
- [Reports](reports.md#large-reports-wait-their-turn) explains waiting for a large report and what to do when there is too much data.
- New page: [counter sale](counter-sale.md).
- [Navigation](navigation.md) lists every menu item and describes document and card windows and the search box.
- [Set prices](set-prices.md#price-setting) describes the price document's window, price history, a refused document and the warnings.
- The guide describes **Show stock**.
- [Opening stock](opening-stock.md) now says that a cancelled goods receipt or opening document does not block a typed opening or a cancel.
- [Month end](month-end.md) now counts payments to suppliers in the cash and bank checks, and covers a wrong goods receipt and unpaid retail sales.
- [Self-hosting](../../self-hosting.md#upgrading) says how to upgrade an installation that already runs for the new memory setting.
- [Self-hosting](../../self-hosting.md), "On Windows", names the two messages that the start script prints.

## Not ready yet

- In a rare case one very large report can still stop the app. Docker then starts it again.
- ErpCore issues no fiscal receipt.
- Account 543 waits for the accountant. The owner's money goes to account 002 in the Azerbaijani and Ukrainian charts until the accountant names the right one.
- The German and Polish charts are drafts: an accountant of the country still has to confirm their accounts.
- Old debts cannot be loaded from a file.
- Debts to suppliers and paying a supplier are not there yet for a VAT payer.
- The screens for old debts, paying a supplier, moving money and cancelling a receipt were not tried by hand in a browser. Try them in a test company first.
- The Azerbaijani, Ukrainian and Polish texts have no native read.
