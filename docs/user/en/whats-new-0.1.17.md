# What is new in 0.1.17

**Do not take real money in advance from a customer yet.** The accountant who ErpCore asks has not yet confirmed the account an advance goes to (543 for now). This is not your own accountant.

**Do not enter old debts, opening stock or the opening money of a till or the bank with real figures yet.** The accountant who ErpCore asks has not yet confirmed account 000, which they are booked against.

Version 0.1.17 was released on 1 January 2027. The full list is in the [changelog](../../../CHANGELOG.md). Upgrading from 0.1.16: see below and [self-hosting](../../self-hosting.md#upgrading).

## Read before you upgrade

**This section, "Upgrade from 0.1.16" and "Going back to 0.1.16" are for the person who installs the program. Send it to them.**

- **Make a backup first.** There are no new `.env` settings.
- **The database changes.** The upgrade does it by itself. It builds one index on the stock movements, tightens one database function and adds one table for the file choices the company makes. No existing data changes. Posting stock waits while the index is built: 2 to 3 seconds for 2 million movements on our test server.
- **Some own set-ups no longer start.** The start-up check of the database login is stricter. This is about a set-up of your own where the app signs in to the database as a role that owns company or journal tables, is a superuser or `BYPASSRLS` role, or is a member of one of these. Point `ConnectionStrings__erpcore` at `erpcore_app`. The shipped set-up is not affected. See [what the app checks](../../self-hosting.md#database-roles-and-connection-strings).
- **A container that listens on another port than 8080 is no longer shown as `unhealthy`** while it works. With the default settings nothing changes.
- In `/health`, the line `stock_books` shows the result of the nightly check of the stock movements against the accounts.
- **If you upgrade from 0.1.15 or older,** read [What is new in 0.1.16](whats-new-0.1.16.md) too.
- **While the update runs,** a page that is already open may say for that short time "The server could not complete this. Try again; if it keeps happening, contact support." Try again when the update is over.

## Upgrade from 0.1.16

Run the steps in your ErpCore folder.

1. Make a backup. Keep the folder name that the script prints.

   ```sh
   scripts/backup.sh
   ```

2. Get the new version, build it while the old one still runs, then switch. If you went back to an older version earlier, run `git checkout main` first.

   ```sh
   git pull        # installed from a tag: git fetch --tags && git checkout v0.1.17
   APP_BUILD_ID=$(git rev-parse --short HEAD) docker compose -f deploy/docker-compose.yml --env-file .env build --pull
   docker compose -f deploy/docker-compose.yml --env-file .env up -d
   ```

3. Check `curl http://localhost:8080/health` and sign in.

## Going back to 0.1.16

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

**Behind a reverse proxy, set the network range again.** `down -v` also removes the Docker network, and Docker can give the new one another range. Sign-in is then refused while `/health` stays green. Read the range:

```sh
docker network inspect deploy_default -f '{{(index .IPAM.Config 0).Subnet}}'
```

Put it in `FORWARDED_KNOWN_NETWORK` in `.env` (the one the restore brought back), run `docker compose -f deploy/docker-compose.yml --env-file .env up -d` and sign in. The same applies when you go back from 0.1.16 to 0.1.15 with the commands on the 0.1.16 page.

- Everyone signs in again.
- `--set-aside` renames your `.env`, `certs`, `data/files` and `plugins` to `.before-restore-<time>` copies first, and nothing is deleted. The copies hold secrets and company files: do not commit them, and delete them when you no longer need them.
- The restore script stops before it changes anything if the folder is not at the backup's version, and it builds the app from the folder.
- More: [Restore](../../self-hosting.md#restore).

## New

- **The Month end page.** **Reports > Accounting > Month end** (shown to those who may read the journal; checks 5 to 7 also need the right to view payments and to pay out money, else a dash) shows the seven checks of a month side by side: by the documents and by the journal. Each check says **Matches** or shows the difference. The name of a check opens its report or list (for cash and bank, the lists under it), and the account name opens the account card (a VAT check that adds up several accounts links each of them). Above the table you see whether the month is closed. **Before closing** shows the draft documents, the unfinished stock counts and what is not in the journal. The links to draft sales and stock documents say how many each list holds and open those drafts alone. A figure your role may not read is a dash, never a match. In the first 15 days of a month the page opens on the previous month, until that month is closed. See [Month end: the seven checks](month-end-checks.md).
- **Totals by method.** Under **Payment receipts** and **Payments to suppliers** stand the totals of the whole chosen period by method (cash, card, bank; suppliers: cash and bank), not of the page shown. Money given back and undone is taken off. Both lists have a **Method** filter; for payment receipts it also narrows the downloaded file. With the right to read the journal, each method opens its account card for the same period.
- **Suppliers load from a file.** **Load from file** above **Purchases > Suppliers** creates many suppliers from one Excel or CSV file, with the same steps as for customers (for users who may change partners). If a tax ID in the file belongs to a customer, that customer becomes a supplier too, and the other way round: only the role is added, nothing else on the card changes, and the check shows it first. In 0.1.16 a customer file refused such a row. What you owe is not loaded from this file. When an old-debts file names customers or suppliers the program does not have, the page says how many, offers to load them and then checks the debts file again. See [Load suppliers from a file](partners.md#load-suppliers-from-a-file).
- **A file with a title and a total row loads as it is** (products, customers, suppliers, prices, opening stock, old debts). The program looks for the column names in the first ten rows and does not load the rows above them or a row that only adds up the others ("Cəmi", "Yekun", "Total"). It names the rows it left out. While the window asks about the columns, you can pick another row or load a total row. A subtotal with the name of a group is not recognised: delete that row. See [Which column is which](products.md#which-column-is-which).
- **Old debts load from your old program's own list.** When a file of customers' debts or of debts to suppliers has a column the program does not know, it now asks which column is which instead of refusing the file, and **Change columns** opens the same table after a check. The amount and a name or tax ID are needed. A balance column (**Saldo**) is not taken for the debt by itself: you choose it. Debit and credit are not subtracted from each other. In a file of debts to suppliers, document numbers and dates are not saved. See [Load debts from a file](old-debts.md#load-debts-from-a-file).
- **A guide page for moving from an old program:** one path from the first file to the first sale. See [Moving from an old program](moving-from-old-program.md).
- **A file with the same columns is not asked about twice.** What you choose for the columns and words of a file is remembered for the company, for products, customers, suppliers, prices, opening stock, customers' debts and debts to suppliers each. The window says that earlier choices were used, and **Change columns** changes them. A member who may not see costs cannot change the remembered choice of the purchase price column. More names of old programs are known ("Nomenklatura", "Qrup adı"). Where the program is not sure, "Artikul", "Alış qiyməti" and "Satış qiyməti" are only suggested, and you confirm them. See [Which column is which](products.md#which-column-is-which). The company's memory keeps only a fingerprint of a column name or word, not the text.
- **A half-made sale and typed opening stock are kept on the device.** After a reload, a closed browser tab or an ended session, the start screen offers **Unfinished sale** or **Unfinished opening stock**, with **Continue** and **Delete**. They go when the sale or the stock is posted, on **Close** or **Delete**, on sign-out and after 30 days without a change. Other people and your other devices do not see them. See [A half-made sale](sales-documents.md#a-half-made-sale). An entry that old is removed the next time the program is opened on that device, whoever made it.

## Changed

- **Write an amount of money without a thousands separator: `1250`.** If you write `1.250` or `1,250` in a money box, the program does not take it and says what to write instead, because it could be 1250 or one and a quarter. So do the opening stock file and the price file, and a money field your company added, in a product, customer or supplier file. In a price file write `1.1250` instead of `1.125`. **Note:** quantities, % boxes and unit prices typed in a document are read as before (there `1.250` is one and a quarter), and so is a number cell in XLSX.
- **Closing the books names what is still open.** When you save a later closing date under **Settings > Company** and something is still open (a check of that month with a difference, a draft sales or stock document, an unfinished stock count, a document not in the journal), the program lists it with counts and links and asks. It also asks when something could not be checked. **No** has the focus; **Yes** closes anyway. See [End of the month for the accountant](month-end.md).
- **Goods receipt** and **Warehouse transfer** have a **Status** filter. See [Stock documents](stock-documents.md).
- **A printed report says whose it is.** On paper, the reports and **Month end** start with the company name, its tax number and the time of printing; **Month end** also names the month.
- **Shorter ways for the owner's daily work.** **Goods receipt** is in the **Purchases** menu too. **Cash and bank > Payments to suppliers** has a **Pay** button (Ins) that first asks which of the suppliers you owe (for users who may pay money out and see costs; not in a company that pays VAT). A supplier name that is not found can be created from the field, with the name already filled in (for users who may add partners). **Today** on **Home** also lists what should be in each till now (for users who see **Today** and may pay money out). See [Whom we owe, and paying a supplier](supplier-payments.md).
- **Selling is faster.** A line short of stock says so as soon as the goods are added or the quantity typed (for users who may post a sale). A sale refused for stock opens no window and goes to the first short line. On a phone, one tap chooses the goods, and a locked price shows with VAT in large figures.
- **Search finds words typed in any order.** In the product choice of a sale, the search box and the lists, each word you type is looked for on its own, and all of them must be in the same field: "sement 50" finds "Sement M400 50 kq", and "boya 10" finds "Boya ağ 10 l". The letters of Azerbaijani are matched as before. Where a row in the list under a field has the words as you typed them, **Enter** still takes it. See [Products](products.md#search-the-list).
- **An invoice is found by its goods and its total.** **Search** on **Sales > Sales documents**, and in the window where you choose the invoice to return, also finds an invoice by the name of a product on it or by its exact total, such as `21` or `1 250,40`. A number typed alone is read as a total, or as part of a document number or a buyer's name, never as goods. A product is found by its current name, not by its code. See [Sales documents](sales-documents.md).
- **Prices and counted quantities are typed down a column.** In a price document and a stock count, **Enter** or **↓** goes to the same column of the next line, and **↑** to the line before. On a phone, a price document shows one row per price type, with the current price on the left and the new one on the right. The header of a price document is shorter, so more lines are visible. See [Set prices](set-prices.md).
- **A new price document starts without the cost list (Maya) as a column.** Add it with **Add price list** when you want to set cost prices. A copied or saved document keeps its columns, and the warning about a price below cost still works.
- **New sale** stands beside **Print receipt** after the money is taken.
- **A return has a Post button** (for users who may post a sale): one confirm saves and posts. When money is then owed to the buyer and you may read payments and give money back, the window that gives it back opens by itself.
- **On a phone,** a return line shows the quantity sold, the price before discount and the quantity returned. The date, warehouse, sale date and price list of an open sale fold into one row. The sentence about locked prices above the lines is no longer shown; the lock beside the price stays.
- **An opening stock file may name the warehouse** by its code or its name. An unknown warehouse is refused with the codes there are. If the file writes one unknown name and the company has one warehouse, one button uses it for every row.
- **A supplier file from an old program says more of what to do.** The column "Malsatanın adı" is read as the supplier's name, in the supplier file and in the file of debts to suppliers. The customer and supplier files say, at the columns and after the load, that debts are not loaded from them, and name **Cash and bank > Opening money and debts** (a link for those who have that page). A row written twice says to keep one and delete the rest. The old debts line on Home says to add customers and suppliers first.
- **The check of a customer or supplier file says more.** A row without a tax ID whose name and phone are those of a card of the other role (a supplier when you load customers, a customer when you load suppliers) names that card, says that a separate card will be made, and how to keep one card instead. Nothing is merged by itself. A tax ID in a number cell is read when it has all the digits of its country. A shorter tax ID is refused, and the row says how many digits it has and needs. The **Kind** column shows whether each new card will be an individual or a legal entity. See [Customers and suppliers](partners.md#load-customers-from-a-file).
- **Error messages of sales, receipts and transfers now name the line, the goods and the document.** When you receive, return or write off a transfer, the message on the screen is still general.
- **The comparison with the accounts under the stock report opens faster:** about one second for a full-size company. A past date and the first minutes after a start still take longer. Every night the program checks the stock movements, except stock counts, against the accounts.
- **If you try to pay a supplier more cash than the till holds, the program asks first.** It shows what is in the till, the payment and what would be left, and offers to record the owner's money. **Pay anyway** stays. See [Supplier payments](supplier-payments.md).
- **If a till is below zero, the program says so and names the till.** When you count such a till, the difference is called **Money not recorded**, not a surplus. **Month end** names under **Before closing** the tills below zero on the month's last day and the till counts that differ. See [Tills](tills.md).
- **A goods receipt price above the product's sale price is marked** on the line, in the question before posting and on the posted receipt. Nothing is blocked. See [Stock documents](stock-documents.md).
- **A posted sale that still owes money has a Take payment button** (for users who may record payments).
- **A cashier sees more and less:** the list under the customer field shows the phone number beside the name, the payment receipt of one invoice lists its goods, and the menu leaves out **Suppliers**, **Goods receipt**, **Goods issue** and **Stocktaking** for users who may not change them. On a phone the search box no longer says "(Ctrl+F)", and a sale of a company that charges no VAT has no note about VAT above the lines.
- **Debt files and the start date say what to do.** A start date still to come is answered with what to do, without a support code. In a debt file, a minus amount says to take the row out, and where that money is entered by hand or that this screen does not take it. A row with 0 is no longer called empty, and the question before loading counts it among the rows left out. The first screen says your own file from the old program will do, and the button of the suppliers' file is above their list. In every file load, the table of which column is which no longer scrolls inside itself. See [Old debts](old-debts.md).

## Fixed

- **The sale stays on screen after every way of paying,** not only cash. After a card or bank sale, or a shop's sale left on credit, the screen says the sale is done and offers the receipt (the invoice where no money was taken), **New sale** and **Close**, so a sale is not rung up twice.
- **When you give money back, the program picks the way the sale was paid** (an order advance included), not always **Cash**. If the buyer paid both in cash and by card or bank, it picks **Cash** when the cash part covers what is given back, otherwise card or bank, whichever took more.
- **On a phone, a tap on a row of Returns opens it.** A draft return could be opened only by tapping "—".
- **The program opens in the language you signed up in** (same browser). A language chosen in the program still wins.
- **Less searching when you close a month.** A post refused because the books are closed names the invoice (date and customer) or the goods receipt and says what to do: if it happened on that day, ask the administrator to move the closing date back; otherwise change the date. The warning above the stock report has a **Month end** link for those who may read the journal. **Entered by** on documents shows the name to an Accountant too, not only to an Admin.
- **Cancelling a goods receipt is faster** when several people do it at once.
- **When the same goods are on two lines of a sale and there is not enough stock,** the program does not offer the same stock to both lines.
- **A quantity with more than 4 digits after the decimal point is refused** on orders, invoices, sales from an order and returns. Before, it was priced as typed and stored rounded, so the posted invoice showed another amount.
- **If a quantity, price or amount is too large,** the program does not take it and shows the line. An order saved earlier with such amounts no longer breaks the order list: that order shows no total, and no more money can be taken in advance on it.
- **A sales document dated after 31 December 2100 is refused,** with every such date named.
- **The zero-cost warning on a stock document** names the right row and the product.
- **Posting a stock count lists every faulty line at once,** each with its row, the product, the series, what is wrong and what to do. A click goes to the field. Before, it stopped at the first fault. Saving a count still stops at the first fault.
- **The page that confirms your email shows which address is being confirmed.** "I do not know that password" opens the password reset with the address filled in.
- **The audit log names changes of company settings** in your language.
- **A price document posted just after midnight belongs to the new day.** The year in its number and the check that a price does not start in the past follow the company's time zone, not UTC.
- **When one line of a sale is short of stock and a box is empty,** the program now shows both.
- **A refused VAT rate in an import says what the file holds and which rates the company offers,** for example "18%" against 18, 0, zw, np.
- **Loading your own old-debts file no longer answers that another file is being read.** If the books changed while the file was being loaded and no row is wrong, the screen says that no debt was written: keep the same file and press **Load** again.
- **An opening figure of a till or the bank is shown back before it is saved.** Its **Reverse** button appears by itself once the journal has the figure.
- **A refused change of a product's unit names the documents that hold the product,** up to 5 of each kind, and says what to do: remove the product's line from a draft or an open order, or create a new product when posted documents hold it. The documents are named only to those who may read them, in their own warehouses; others see the kind of document alone.
- **The checklist bar above a screen keeps "Ready: 2 / 7" on one line,** and a new warehouse form starts in the name box.

## Security

- **A web address inside a company name is no longer a link** in the invitation mail. The stored name does not change.
- **A web address in the seller's or the customer's name is no longer a link** in the mail that carries an invoice. The stored names and the attached invoice do not change.

## Guides

- [Month end: the seven checks](month-end-checks.md).
- [Moving from an old program](moving-from-old-program.md).
- [Counter sale](counter-sale.md).

## Not ready yet

- In a rare case one very large report can still stop the app. Docker then starts it again.
- ErpCore issues no fiscal receipt.
- The owner's money goes to account 002 in the Azerbaijani and Ukrainian charts until the accountant who ErpCore asks names the right one.
- The German and Polish charts are drafts.
- Debts to suppliers and paying a supplier are not there yet for a VAT payer. Customers' old debts are entered only by a company in Azerbaijan or Ukraine that pays no VAT, and opening stock only in Azerbaijan or Ukraine.
- The screens for old debts, paying a supplier, moving money and cancelling a receipt, the file loads and the new Month end page should be tried in a test company first.
- With a document in another currency, checks 1 to 4 of the month end can return an error instead of figures.
- The Azerbaijani, Ukrainian and Polish texts have not yet been checked by a native speaker.
- VAT rates exist for Azerbaijan, Poland, Ukraine and Germany only.
- Money is kept with two decimals in every currency.
