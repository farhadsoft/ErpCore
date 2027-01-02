# What is new in 0.1.18

**Do not take real money in advance from a customer yet.** The accountant who ErpCore asks has not yet confirmed the account an advance goes to (543 for now). This is not your own accountant.

**Do not enter old debts, customers' advances from the old program, opening stock or the opening money of a till or the bank with real figures yet.** The accountant who ErpCore asks has not yet confirmed account 000, which they are booked against.

Version 0.1.18 was released on 2 January 2027. The full list is in the [changelog](../../../CHANGELOG.md). Upgrading from 0.1.17: see below and [self-hosting](../../self-hosting.md#upgrading).

## Read before you upgrade

**This section, "Upgrade from 0.1.17" and "Going back to 0.1.17" are for the person who installs the program. Send it to them.**

- **Make a backup first.** The advances from the old program (under [New](#new)) bring three database migrations, which the upgrade applies by itself. No other change on this page needs a migration, and there is no new `.env` setting.
- **If you upgrade from 0.1.16 or older,** read [What is new in 0.1.17](whats-new-0.1.17.md) too.
- **While the update runs,** a page that is already open may say for that short time "The server could not complete this. Try again; if it keeps happening, contact support." Try again when the update is over.
- **One database setting changes in the compose files.** PostgreSQL now starts with `random_page_cost=1.1`, which tells it that the database lies on a solid-state disk. The upgrade commands below bring it: `up -d` makes the database container anew, and your data stays. If your disk turns, take the setting out of the `command` of the `postgres` service. If you keep your own compose file, add `-c random_page_cost=1.1` there.

## Upgrade from 0.1.17

Run the steps in your ErpCore folder.

1. Make a backup. Keep the folder name that the script prints.

   ```sh
   scripts/backup.sh
   ```

2. Get the new version, build it while the old one still runs, then switch. If you went back to an older version earlier, run `git checkout main` first.

   ```sh
   git pull        # installed from a tag: git fetch --tags && git checkout v0.1.18
   APP_BUILD_ID=$(git rev-parse --short HEAD) docker compose -f deploy/docker-compose.yml --env-file .env build --pull
   docker compose -f deploy/docker-compose.yml --env-file .env up -d
   ```

3. Check `curl http://localhost:8080/health` and sign in.

## Going back to 0.1.17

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

Put it in `FORWARDED_KNOWN_NETWORK` in `.env` (the one the restore brought back), run `docker compose -f deploy/docker-compose.yml --env-file .env up -d` and sign in.

- Everyone signs in again.
- `--set-aside` renames your `.env`, `certs`, `data/files` and `plugins` to `.before-restore-<time>` copies first, and nothing is deleted. The copies hold secrets and company files: do not commit them, and delete them when you no longer need them.
- The restore script stops before it changes anything if the folder is not at the backup's version, and it builds the app from the folder.
- More: [Restore](../../self-hosting.md#restore).

## New

- **Customers' advances from the old program can be written down.** An advance is money a customer had paid before ErpCore for goods they have not had yet. In **Cash and bank > Opening money and debts**, block **Customers' advances**, up to 100 are saved at once: all of them or none, with every wrong line named. A wrong one is taken back with **Reverse** and a reason. The money is already in the opening money, so no till, bank or day total changes. For a company in Azerbaijan or Ukraine that is not a VAT payer, after its start date is set; a Ukrainian company first has an account for customers' advances set, with its accountant. See [Old debts](old-debts.md).
- **An invoice can be paid from such an advance.** On a posted invoice of the same customer, **Pay from the old advance** takes all or part of what is left, and **Take back** puts the money on the advance again. Both need the right to reverse payments. No money moves. What is left is shown on the invoice, on the customer's debt, under the receivables report, on **Money on orders** and beside the advance. It is never taken off a debt by itself. A member limited to some warehouses does not see these advances and cannot use them.
- **Money of such an advance can be given back.** When the customer wants the money and not the goods, press **Give money back** beside the advance: what is left, or a part of it, goes back by cash, card or bank, with a reason. It leaves the till or the bank and counts in the day’s totals. You need the right to give money back. Cash also needs the right to reverse payments, because nobody knows how the old program was paid. A member limited to some warehouses cannot do it. Money written as given back by mistake is undone with **Reverse** beside **Given back**; an advance that was given back, even in part, cannot be reversed until then. The payments export has a new last column, **Opening advance id**. In a customers’ debt file, the message for an amount below zero now says to enter money paid in advance in **Customers’ advances**; if you do not see **What we owe suppliers**, it still says to ask your accountant. See [Old debts](old-debts.md).
- **Box and pack are units of measure.** **Box** and **Pack** are in the unit list of a product and show on invoices, stock sheets and reports. A product file that says `qutu`, `paket`, `box`, `pack`, `кор.` or `уп.` loads without your choosing the unit. See [Products](products.md).
- **Roll is a unit of measure too, and more words of other programs' files are read.** **Roll** is in the unit list of a product and shows on invoices, stock sheets and reports. A product file that says `rulon`, `roll`, `rolka`, `рул.` or `рулон` loads it without your choosing the unit, and `упаков` is read as Pack. In an opening stock file, a column headed `Партия` or `Серия` is read as series and `Себестоимость` as the unit cost, without asking. While the company does not keep series, filled rows under `Партия` or `Серия` are refused, as under `Seriya`: press **Change columns** and leave the column out. A purchase price column is still asked about. See [Products](products.md) and [Opening stock](opening-stock.md).
- **The product file can mark new goods as kept by series.** The template has a new last column, **Kept by series**: `yes` marks a new product as its card does; `no` or an empty cell does not. `yes` is for goods only, and only while **Stock by series** is on under **Settings > Warehouse settings**; otherwise the row is **Bad** and says what to do. **A product that is already there is not changed:** its row says so, and you mark it on its card. So switch series on and fill in the column before you load the products the first time. Your own yes-or-no fields in a product, customer or supplier file now also take `так`/`ні`, `tak`/`nie`, `ja`/`nein` and `да`/`нет`. See [Products](products.md).
- **An opening stock file warns about a series such as “?”.** When a series has no letter or digit, the check says how many rows have one and which rows they are; **Show only rows to look at** lists them too. The file still loads, but different batches then count as one series: if you know the series, write it in the file and choose the file again. See [Opening stock](opening-stock.md).

## Changed

- **Money on orders and check 7 of the month end count the advances from the old program too.** Check 7 now reads **Money customers paid in advance on …**. The receivables report's CSV and XLSX files have a new last column, **Old advance**. See [End of the month](month-end.md).
- **The search box, the invoice search and the reading of today's cash in the till are faster** in a company with much data. What a search finds does not change. How much faster depends on the server and its load.
- **A closed month says which drafts can no longer be posted.** On the **Month end** page, **Before closing** names them and says what to do: give a sales invoice a later date; for a credit note, create a new one with a later date and mark the old draft for deletion; a warehouse document or stock count posted now gets a date after the closed period. When an invoice is dated in the closed period, the question before posting (and the shop's payment window) says so before you confirm. A month that follows a closed one reads "This month is open. Earlier days, up to …, are closed." If it did happen in those days, ask the administrator to move the closing date back. See [End of the month](month-end.md).
- **The customers and suppliers of an old-debts file load from that same file.** **Load customers from a file** or **Load suppliers from a file**, opened from a debt file, reads it without your choosing it again. Rows with one tax ID, or without one with the same name and phone, make one card, and only the missing ones are added. Two names under one tax ID are still an error.
- **The debts file says more clearly what is wrong.** "Sənəd №" and "Qaimə №" are read as the document number. A row with a date and no number, or with no tax ID and no name column, names the columns that are not loaded. A wrong tax ID beside a right name says who has that name. `1.250,00` and `1,250.00` are read as money. A tax ID in a text cell with too few digits says to write the whole number. See [Old debts](old-debts.md).
- **Two windows are easier to read, above all on a phone.** When you press **Pick another row** in a file load, the instruction stays above the table while you swipe it sideways, and the choice buttons and row numbers stay in place. In **Choose the invoice to return**, the goods you searched for are named first on the invoice's row.
- **A debt file refused because of a closed period says how to go on.** Old debts are booked on the start date. When the books are closed up to it, the message says to open the period in **Settings > Company** (an administrator does this), and links there if you may open that page. Then try again: the same file need not be chosen anew. Close the period again after the load. See [Old debts](old-debts.md).
- **Loading opening stock from several files is easier to follow.** After **Load the next file** the screen lists the files loaded since you opened it, with their date, warehouses, documents and, if you may see costs, total cost. The list is gone once you close the screen or open a document from it. The date still starts empty: type it, or press **Use the last file’s date**. Once a file is chosen, the help and the template fold away, and the rows fold behind **Show the rows of the file** unless one needs a look. See [Opening stock](opening-stock.md).
- **A refused cancel of a paid goods receipt names the payments.** When the debt for the receipt is paid, at least in part, the message now gives the number and date of each payment to the supplier that you have to reverse first: the newest first, only as many as needed, at most 20, and then how many more there are. A click on one closes the window and opens **Payments to suppliers** on that day. No amounts are shown. The payments are named to someone who may see payments to suppliers; others are told to ask a colleague who handles them. Reversing also needs the right to reverse payments. See [Cancel a wrong goods receipt](cancel-goods-receipt.md).
- **A long price setting document is shown a page at a time,** 100 lines on a computer and 50 on a phone, so typing in a document of thousands of lines no longer lags. **‹** and **›** turn the page. The new box **Find in the document: name or code** finds lines, also when typed without Azerbaijani letters. A line keeps its number in the document, and **Save**, posting, **Fill** and **Change by %** still take the whole document. Pressing a fault or a warning opens the page of that line. On a phone the number of lines, **Post and close** and **Save** stay at the foot of the screen. See [Setting prices](set-prices.md#a-long-document).
- **A series in a file of a company without series: the message names the second way out.** When **Stock by series** is off and an opening stock file has a filled series cell, the row now says to leave the cell empty, or to press **Change columns** and choose **Not loaded** for that column and press **Check**, so the file need not be edited. See [Opening stock](opening-stock.md).
- **Loading a price file also needs the right to see products** (`catalog.read`), besides `catalog.write`, because a wrong row shows the product’s name. The ready-made roles that may load prices (Admin, Accountant, Warehouse) have both, so nothing changes for them. A role of your own with `catalog.write` but without `catalog.read` is now refused. See [Setting prices](set-prices.md#price-file).

## Fixed

- **A stock count names every faulty line at once.** Saving a count with several wrong lines is refused once and lists each: the row, the product, what is wrong and what to do. Before, it stopped at the first. The list follows the rows on screen, after a save and after a refused posting. See [Stock documents](stock-documents.md).
- **The search box of a stock count says what it searches.** It now reads **Find in the list: name or code**. Before, it said “article”, but it never searched the **Artikul** field. The search itself is unchanged. See [Stock counts](stocktaking.md).
- **A wrong row of an opening stock file names its missing cost at once.** A row with a wrong code or series, or with no series at all, **and** no cost now says both, where a cost is needed, also when the book already holds other series of the product. A row whose quantity cannot be read now names the missing series too. Before, you learned of the cost only after you corrected the rest and chose the file again. See [Opening stock](opening-stock.md).
- **A refused unit change says more.** A stock count, goods receipt or transfer draft, or an open sales order, that is **marked for deletion** is now named as marked; it still keeps the unit. If you are limited to some warehouses and see such a document while others are outside your warehouses, you are told at once to ask someone who can see them, not at your next try. You are told only that others exist, not their numbers, warehouses or count.
- **A search in sales orders or sales invoices takes at most 200 characters,** and so does the download of the found list. A longer text is refused with the limit and what to do. The search boxes of the journals and of the selection window stop at 200.
- **A short line no longer offers stock that another line takes.** On a sales invoice with the same goods on several lines, what the words under a short line say is left, and what **Make it …** offers, now leave out what the other lines take, above or below. When nothing is left for the line, only **Delete line** is offered. Before, **Make it …** could offer goods that another line already takes. See [Sales documents](sales-documents.md).
- **A credit note draft refused because its date is in a closed period now names itself:** the date and the buyer, until when the books are closed, and what to do.
- **A goods receipt saved as a draft keeps its date.** It opens on the date it was saved with, not on today, so a receipt of 31 December posted on 2 January stays in December. On another day the screen says "The draft is saved with the date …", and **Put today’s date** changes it. This also holds for a date nobody picked, and for receipt drafts saved before the upgrade: they open on the day they were last saved, so **check the date before you post.** A receipt draft dated in the future or before 1 January 2000 is not saved. A user limited to some warehouses still writes on today's date only. See [Stock documents](stock-documents.md).
- **Opening money and debts shows what you still owe each supplier:** **Debt**, **Paid** and **Left**, and the total at the top is what is left. Before, a debt kept showing the typed amount after part of it was paid. The books were right. A payment to the supplier closes this old debt before any goods receipt, and **Reverse** is off for a debt that has a payment.
- **A suppliers’ debt file no longer sends you to a block you do not see.** For a minus amount, a member who does not see **What customers owe us**, for example one whose role may not view payments, was told to enter the money there. The message now says that it cannot be entered on this screen. See [Old debts](old-debts.md).
- **A customers’ debt file no longer names a suppliers’ block you do not see.** For a minus amount, a member who does not see **What we owe suppliers**, because their role may not see costs or pay money out, was told to enter the money there. The message now says to ask your administrator to enter it by hand. See [Old debts](old-debts.md).
- **A customer's old debt without a due date is marked Overdue** from the day after its document date, on the list of old debts and on the customer's card, as the home page already counts it.
- **A debts file row with an unknown tax ID is named.** When nobody has the tax ID of a row, the message now says the row’s name too, as in **No supplier “Bahar MMC” with tax ID 300456789.** Before, it gave the tax ID alone. The same holds for customers. A row without a name still says only its tax ID. See [Old debts](old-debts.md).
- **The check of a customer or supplier file notices one phone written two ways.** For a row without a tax ID, `+994 50 …` and `050 …` count as one phone in the check's notices: it names the card with the same name, of the other role or of the file's own, and says how to keep one card. Nothing is merged by itself. The count of rows to look at now says “repeated tax ID or name”, not “repeated article”. See [Customers and suppliers](partners.md#load-customers-from-a-file).
- **The price setting list no longer opens on this quarter only.** It opens from the first day of the previous quarter with no end date, so a document dated next year stays on it after posting, and December's is still there in January. See [Set prices](set-prices.md).
- **On Month end, the link of a balance opens the account card for that month,** as the turnover links do, not the whole history up to the month's end. What came before shows as the opening balance. See [End of the month](month-end.md).
- **The audit log names more fields and actions in your language:** ended sessions, worker accounts, goods transfers and part invoices of orders, advances, and prices allowed below the lowest price. Ended sessions are no longer shown as **Invitation revoked**; in the action filter, **Revoked (invitation or sessions)** finds both.
- **“Change to today” on a price document now sets the new day after midnight.** When a price document is refused because its date is past, the company’s date is read again. Before, in a window left open over midnight, it could set yesterday. See [Set prices](set-prices.md).
- **After Log out, nothing of a sale or opening stock is kept on the device.**
- **After a lost answer, you are still asked about the till.** In **Payment to a supplier**, saving another sum reads the tills again and asks when the till does not hold it; the same payment again is sent without asking, and **Payment recorded** then shows no **Left in the till**. The tills are also read again after the **Owner’s money** window is closed. On a phone, Back on that window, opened from a till count, closes that window and leaves the count. See [Tills](tills.md).
- **A member who may not see costs can no longer make later price files leave the costs out.** Before, when the cost price type had a name of its own, such a member could set its column to something else, such as `Ad`, and later price files of the whole company left those costs out. A choice already saved this way stays. Someone who may see costs corrects it: choose the file, press **Change columns**, set the column to the cost price type and press **Load**. See [Set prices](set-prices.md#price-file).
- **A price file that is too large says how to split it.** One file still holds at most 20,000 prices and 20 price types with a price. The message now also says how many prices, rows and price columns your file has, and how to split it; if some rows are faulty too, it says so at the same time. For example, 5,000 products with 10 price types go into files of at most 2,000 rows, or of at most 4 price columns beside `Kod`. Each file makes its own draft. See [Set prices](set-prices.md#price-file).
- **The price template of a large catalogue loads back.** Where the products are more than one price document holds with every price filled (5,000 products; fewer with more than 4 price types), the **Load from file** window offers the template in parts, **Template, file 1 of 2** and so on. Fill in and load each part on its own: each makes its own draft. Before, one template with 6,000 products was refused when loaded. **Today's prices** still gives every product in one file. With more than 20 price types that all have prices, leave some price columns out of a part before you load it. See [Setting prices](set-prices.md#price-file).
- **A refused price file names the product and the column.** Each bad row shows the row number, the product's code and name, and for each fault the column by its header in your file. See [Setting prices](set-prices.md#price-file).
- **Opening stock of one warehouse can be loaded in several files without false questions.** Under **In the book, not in the file: count it**, the next file no longer lists goods that came only from opening stock of the same date. Goods from receipts, or from opening stock of another date, are still listed. Another series of a product no longer asks for **I counted again**: only stock of the same series does, or stock entered without a series. **A later file only adds.** If an earlier file of the same date had a wrong product or series, the next one neither lists it nor asks: cancel that earlier document before you load the corrected file, and before any of its goods are sold or counted. If the corrected file is already loaded with the same product, cancel its document first, then the wrong one. See [Opening stock](opening-stock.md).
- **A batch column is no longer lost when you switch series on.** While the company does not keep series, an opening stock file’s column that the program does not know, and that you leave out, is no longer remembered. Once **Stock by series** is on, the next file asks about it, and you can choose it as the series column. Before, such batches were left out with no message. **A choice saved before the upgrade stays:** press **Change columns** and set the column. The price of this: a company without series is asked about such a column on every file, a sale price column too. A column headed `Seriya`, `Серія` or `Характеристика` is read as series: while series are off its filled rows are refused, and you leave it out under **Change columns** each time. See [Opening stock](opening-stock.md).
- **The screen waits longer for a large opening stock file.** It now waits up to five minutes for the load, not 30 seconds, so a large file on a busy server is not given up while it is still loading. Checking the file and posting still wait 30 seconds. If nginx or another proxy stands in front of ErpCore, the upgrade does not change it: give the proxy a five-minute wait too (nginx: `proxy_read_timeout 300s;`), or it may still end the wait sooner. See [Opening stock](opening-stock.md).
- **The screen also waits longer for a large file of old debts.** The load of a customers’ or suppliers’ debt file now waits up to five minutes, not 30 seconds, so a load that is still working is not reported as unanswered. Checking the file still waits 30 seconds. A proxy in front of ErpCore needs the five-minute wait described above. See [Old debts](old-debts.md).
- **The series field of a document line is clearer to use.** The list says when it has nothing for what you typed, and spaces and dashes no longer matter: `2608 141` finds `P2608-141`. When what you type leaves one series, **Enter** or **Tab** takes it. The list opens upward when there is no room below, and on a phone it no longer covers the Save bar or lies under the keyboard. A series chosen on another line names that line; where goods go out, a series with less stock than the line asks for is dimmed and can still be chosen. What is left of the chosen series stays under the field (a stock count still shows no quantities), and with no warehouse chosen the list says to choose one. The windows that send goods for an order and invoice it number their rows.
- **A stock count waits much less in a large catalogue.** **Add everything in the warehouse** and the check before posting now read only what lies in the counted warehouse, not every product of the company. In our test with 9,003 products and a shop with 461 rows, adding everything went from 5.0–5.7 seconds to 0.16–0.23, and the check before posting from 4.5–6.5 seconds to 0.16–0.21. The printed count sheet reads the warehouse the same way.

## Not ready yet

- **Count a shop when it is closed or nothing moves in it.** A count typed while the shop sells can book differences that are not there. The program does not warn of it yet. See [Count stock](stocktaking.md#count-stock).
- **A saved count of several hundred lines, opened again, can stay on "Loading the lines…" in some browsers,** and you cannot post it there. Post it before you close it, or count shelf by shelf in smaller counts.
- **A count saved during the day is refused while its goods are sold.** The program asks you to count the marked products again.
- In a rare case one very large report can still stop the app. Docker then starts it again.
- ErpCore issues no fiscal receipt.
- The owner's money goes to account 002 in the Azerbaijani and Ukrainian charts until the accountant who ErpCore asks names the right one.
- The German and Polish charts are drafts.
- Debts to suppliers and paying a supplier are not there yet for a VAT payer. Customers' old debts are entered only by a company in Azerbaijan or Ukraine that pays no VAT, and opening stock only in Azerbaijan or Ukraine.
- The screens for old debts and advances from the old program, paying a supplier, moving money and cancelling a receipt, the file loads and the Month end page should be tried in a test company first.
- With a document in another currency, checks 1 to 4 of the month end can return an error instead of figures.
- The Azerbaijani, Ukrainian and Polish texts have not yet been checked by a native speaker.
- VAT rates exist for Azerbaijan, Poland, Ukraine and Germany only.
- Money is kept with two decimals in every currency.
