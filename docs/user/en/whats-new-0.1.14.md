# What is new in 0.1.14

**Before you update, enter the opening cash of each till.** From 0.1.14 a member limited to shops cannot pay more cash out of a till than the program holds in it: expense, money back to a buyer, order advance given back, transfer, payment to a supplier, owner's money out. If the opening cash was never entered, the program may refuse although the drawer has the money. This applies to existing companies too. Admin: **Cash and bank > Opening money and debts**, choose the **Start date**, **Save**; then for each till type the cash and **Counts from**, and press **Save** beside it. If the company already has records, the **Start date** must be on or before the first of them, and each till's **Counts from** on or before its first cash record. The figure is the cash at the start of that day, not what is in the till today. The Admin, the accountant and members not limited to shops are not stopped; card and bank payments are not limited. In a real company, the accountant has to confirm account `000` before opening money is entered ([tills](tills.md#enter-the-opening-money)).

**Advances: account 543 still waits for the accountant. Do not take real money in advance until the accountant says it is right.**

Version 0.1.14 was released on 30 December 2026. The full list is in the [changelog](../../../CHANGELOG.md). Upgrading from 0.1.13: see below and [self-hosting](../../self-hosting.md#upgrading).

## Read before you upgrade

- **Make a backup first.** There are no new `.env` settings.
- **The database changes.** The upgrade does it by itself. On a large database the first start takes longer: the invoice table is rewritten once, and the product table gets new columns (about 1 second per 50,000 products).
- **If two accounts share an email address,** the upgrade stops; `docker compose -f deploy/docker-compose.yml --env-file .env logs erpcore-migrate` shows the reason.
- **The Cashier role changes, in existing companies too.** A cashier adds a customer (no credit limit or group) but can no longer change customers or suppliers. Who needs that gets **Sales**, **Shop manager**, **Accountant** or **Admin**.
- **The goods of an invoice leave stock on the invoice date.** An earlier date may be refused. Goods received today cannot be sold with an earlier date: date the goods receipt the day they arrived.
- **`scripts/backup.sh` now removes old backups.** It keeps every backup of the last 7 days that have one, then the newest of 4 weeks and of 12 months. Backups made by earlier versions are not removed.
- **If you use nginx,** copy the `log_format` and `access_log` lines from the example yourself, so names typed into search stay out of the log ([example](../../self-hosting.md#example-nginx-on-the-same-server)).
- **If you upgrade from 0.1.12 or older,** first read [What is new in 0.1.13](whats-new-0.1.13.md) and the pages it sends you to.
- **If you use the API:** `payments.amount_format` is now `payments.date_invalid` (for a wrong date). Too little cash in a till answers `409` `payments.till_not_enough`. More than 8 different **Key figures** dates at once in one company answer `503` `app.report_busy`. A customer order with more than 500 lines answers `400` `sales.too_many_lines`.
- **Tested for 0.1.14:** on a copy with five years of data (255,000 invoices, 50,000 products) the update stops ErpCore for about 20 seconds, after a backup that stops it for about 1.5 minutes. Old data is unchanged.
- **While the update runs,** a page that is already open may say for that short time "The server could not complete this. Try again; if it keeps happening, contact support." Try again when the update is over.

## Upgrade from 0.1.13

Run the steps in your ErpCore folder.

1. Make a backup. Keep the folder name that the script prints.

   ```sh
   scripts/backup.sh
   ```

2. Get the new version, build it while the old one still runs, then switch. If you went back to an older version earlier, run `git checkout main` first.

   ```sh
   git pull        # installed from a tag: git fetch --tags && git checkout v0.1.14
   APP_BUILD_ID=$(git rev-parse --short HEAD) docker compose -f deploy/docker-compose.yml --env-file .env build --pull
   docker compose -f deploy/docker-compose.yml --env-file .env up -d
   ```

3. Check `curl http://localhost:8080/health` and sign in.

## Going back to 0.1.13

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

- Everyone signs in again.
- `--set-aside` renames your `.env`, `certs`, `data/files` and `plugins` to `.before-restore-<time>` copies first, and nothing is deleted. The copies hold secrets and company files: do not commit them, and delete them when you no longer need them.
- The restore script stops before it changes anything if the folder is not at the backup's version, and it builds the app from the folder.
- More: [Restore](../../self-hosting.md#restore).

## New

- **Save a goods receipt or a transfer and post it later:** **Save** (Ctrl+S). A draft is not in stock, stands at the top of the journal without a number, can be opened on another device and marked for deletion. The receipt date is not kept: choose it again when you post. The draft keeps the **Employee** it was saved with, also when a colleague opens it. A new receipt shows its sum as you type. A goods issue has no draft yet.
- **A customer's debt in one sum.** The customer's card says what the customer owes over all shops and old debts. **Take payment** pays it, oldest document first. A sale on credit says what the customer will owe in all. Money that paid several documents prints one receipt: the whole sum, the documents paid and what is still owed. See [take the whole debt](old-debts.md#take-a-customers-whole-debt-as-one-sum).
- **Workers without email.** **New worker** on **Users and roles** gives a user name and a first password. The password is shown once, is valid for 7 days and can be printed. The worker sets their own at sign-in. See [workers](invitations.md#workers-who-have-no-email).
- **A warning for a repeated article.** The program names the product that has it and asks before saving. The setting **Do not let articles repeat** refuses it; it is off at first.
- **Today's figures by shop:** what each shop sold today and the money it took, at the top of **Home** under **Today**, and on **Key figures** under **Today by shop** (for members who may see the sales report and read payments; on **Home** only if not limited to a shop).
- **The cashier's own first screen:** after sign-in **Home** opens with three large buttons, **Sell**, **Take payment** and **Day total** (for a member who may sell and has no sales reports). See [the cashier's Home](navigation.md#the-cashiers-home).
- **The day total can be printed:** **Print**, one A4 per till.
- **What to do when a customer asks to be removed:** [the steps](partners.md#a-customer-asks-to-be-removed).

## Changed

- **"Day total" has its own line in the Sales menu,** after "Payment receipts" (for members who may read payments).
- **Price and stock show where you choose a product:** on an invoice and a customer order, the price the buyer pays (with VAT in a company that pays VAT) and the stock of the document's warehouse; in the product list, the price and your shop's stock. In a company that pays VAT the price in the line stays without VAT, with the price with VAT shown under it.
- **On a phone, the bar at the foot of a document is lower:** two rows (total and lines; employee and buttons). The box you type in moves above it. The notes of a stock document are folded into **How to fill this in**.
- **A member limited to shops sees the day total of their own shop:** what should be in the till, and what was sold and not paid. The sales list has a **Payment** column.
- **In a new company the Cashier writes no expense.** Also tick **Shop expenses** for whoever may. Existing companies keep the expense right.
- **In a new company** the Transport, Utilities and Other expense articles are open to shops; Rent and Salary are closed.
- **In a company that pays no VAT** the price column is **Unit price (what you paid)**.
- **Stock count:** **Add everything in the warehouse** is new. An empty line is not counted, `0` means none on the shelf. The differences are shown before posting. At most 500 lines in one count.
- **Returns:** a credit note shows its amount before saving; after posting it offers **Give money back** or says the debt went down.
- **Search** finds names typed without Azerbaijani letters: type "sefeq", get "Şəfəq".
- **The goods receipt journal** shows the supplier and the amount without VAT (for members who may see costs).
- **The warehouse card** works like the other cards: **Save and close**, **Save**, **Close**.
- **A customer order holds at most 500 lines,** like an invoice. A longer order saved earlier can still be read, deleted and invoiced in parts.
- **Faster:** Key figures, the stock reports, the receivables report, the money lists and product search.

## Fixed

- **After too many sign-in attempts the browser shows a page that says to try again later,** with **Back to sign in**, instead of raw English data.
- **A printed return or price-reduction note shows no payment due date.** A note printed before keeps its stored copy.
- **Small stops in a sale are gone:** **Enter** saves in a just opened payment window; a new sale with the walk-in buyer starts in the product field (wide screen); after a cash sale the change to hand over and the receipt button stay until you close them; in the debts report a customer's name opens the card. **Users and roles** marks a seller with no lowest price, or who works in all warehouses and so can write an earlier date.
- **A new sale shows its product line without scrolling,** on a 1280×720 computer screen and on a phone.
- **Short goods are said before the money window,** product by product. If posting would refuse the date too (a closed period, a day after today, or an earlier day for a member limited to a shop or a price), the date is said instead. The totals of the sales and credit note lists count posted documents only.
- **Security:** a member limited to shops no longer sees another shop's order number and customer on the day total.
- **A draft sale for a switched-off customer** is not posted.
- **Clearer refusals:** all wrong old-debt lines, lines under a price limit and lines with an inactive product are shown at once; a used code or tax ID names who has it (only to a member who may see that kind of record); a price or opening stock file shows the text of the refused cell; refused opening stock names the documents that moved the stock.
- **Messages in your language:** a lost connection, a missing right, and a refused save in settings, the chart of accounts and the Studio are no longer shown as the server's or the browser's English text. Fourteen more refusals are now said in your language, with what to do next: for example a record that is not found, a change someone else made at the same time, a comment that is too long, or a due date before the document's date. Some messages the program has no sentence for yet are still in English, with a code.
- **A payment amount** with more than two decimals is refused with a message about the amount only; the refusal of a price list that cannot be used is in the app's language; **Sales by product** and **Income by product** say that the server did not answer instead of "HTTP 500".
- **Number and choice boxes:** a half-typed number stays, **Enter** takes the highlighted row, lists inside windows open correctly.
- **Print:** after **Post** on a new goods receipt or transfer, **Print** (and Ctrl+P) works right there.
- **A cashier's small stops:** in a company that pays no VAT the product list shows no VAT rate (the product card and the export keep it). On a computer the cursor waits where you type next: the product list opens in its search, the expense window on the first article, and the money window of a cash sale to the walk-in buyer in **Money received**. After taking a debt payment from the cashier's Home, **Enter** closes the notice. A return is printed with **Print: Return**, a price reduction with **Print: Credit note**.
- **Choosing a product on a phone:** the list under a product field writes the name whole on its own line, then the code, the unit and the price, then the stock. Before, the name could stand one letter a line and the stock was off the screen. In the choice window the price and the stock are under the name.

## Guides

- [Take a customer's whole debt as one sum](old-debts.md#take-a-customers-whole-debt-as-one-sum).
- [Workers who have no email](invitations.md#workers-who-have-no-email).
- [The cashier's Home](navigation.md#the-cashiers-home).
- [A customer asks to be removed](partners.md#a-customer-asks-to-be-removed).
- [Tills: enter the opening money](tills.md#enter-the-opening-money).
- [Self-hosting](../../self-hosting.md): workers without email, removal of old backups, what to do when the upgrade fails, the nginx log.

## Not ready yet

- In a rare case one very large report can still stop the app. Docker then starts it again.
- ErpCore issues no fiscal receipt.
- The owner's money goes to account 002 in the Azerbaijani and Ukrainian charts until the accountant names the right one.
- The German and Polish charts are drafts.
- Old debts cannot be loaded from a file.
- Debts to suppliers and paying a supplier are not there yet for a VAT payer. Customers' old debts are entered only by a company in Azerbaijan or Ukraine that pays no VAT, and opening stock only in Azerbaijan or Ukraine.
- The screens for old debts, paying a supplier, moving money and cancelling a receipt were not fully tried by hand against a real server. Try them in a test company first.
- The Azerbaijani, Ukrainian and Polish texts have no native read.
- VAT rates exist for Azerbaijan, Poland, Ukraine and Germany only.
- Money is kept with two decimals in every currency.
