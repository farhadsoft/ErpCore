# What is new in 0.1.13

**Advances: the account that holds money taken in advance, 543, still waits for the accountant. Do not take real money in advance until the accountant says it is right.**

Version 0.1.13 was released on 28 December 2026. The full list is in the [changelog](../../../CHANGELOG.md). Upgrading from 0.1.12: see below and [self-hosting](../../self-hosting.md#upgrading).

## Read before you upgrade

- **The database changes.** The upgrade adds the day totals of the journal and one index, and applies the changes by itself. Make a backup first. There are no new `.env` settings.
- **The upgrade fills the day totals of the journal;** for 5 years of data about 10 seconds. Posting waits until that is done.
- **If you run ErpCore on your own computer** with `scripts/local-up.sh`: invoice PDFs and the company logo made before 0.1.13 are lost at this update. Downloading such an invoice then gives an error: the PDF is not drawn again. A server installation is not affected. See [On Windows](../../self-hosting.md#on-windows).
- **If you upgrade from 0.1.11 or older,** first read [What is new in 0.1.12](whats-new-0.1.12.md) and the pages it sends you to.
- **If a program of yours reads refusals:**
  - A refused unposting of a price document (`catalog.price_setting.in_use`) names up to 200 documents, before it was 10. It also has `total`, `rows` and `blockers`.
  - A stock refusal with several short products has `shortages`. A refused receipt with several covered lines has `covered`.
  - The messages of `inventory.product_not_found` and `inventory.warehouse_not_found` no longer hold the internal number. When a new stock count is saved with an unknown or switched-off warehouse, the refusal now points at `/warehouseId`, as a posting does.
  - A refused credit note, or a refused sale from an order, has `faults`: the code, the row and the facts of each wrong line.
  - The invoice download no longer answers `sales.invoice_export_too_large`. At 100,000 documents or more it answers `413` `reporting.export_too_large`, like the other downloads.

## Upgrade from 0.1.12

Run the steps in your ErpCore folder.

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

## Going back to 0.1.12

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

- **A template for the price upload.** The window **Load prices from a file** has **Template (XLSX)**. It holds today's prices: write the new ones over them. When the server cannot give it now, the window says why in the language of the app. The button needs `catalog.read` and `reporting.export`.
- **A first-day list on Home.** **Getting ready to sell** shows what a new company still has to do before it can sell: seven lines, each a link. A line is ticked by what the company's data says. The list goes when every line is done or when you close it. A member sees only the lines whose work they may do. A cashier and a member limited to some shops see no list.
- **Change to give back.** When a payment is taken in cash, the window has **Money received** and shows the change, or how much is short. The box may stay empty. Nothing typed there is saved or sent.
- **A local test copy says where the email link went.** A copy started with `scripts/local-up.sh`, without a mail server, now says after sign-up, after asking for the confirmation email again and after “forgot password” that it sends no email. It shows the command that prints the link from the log. An installation with a mail server shows nothing new.
- **A ready role for the cashier.** A company created from now on has a sixth role, **Cashier**: it sells, takes and gives back money, adds a customer, takes goods back and records what the shop's till paid. It sees no sales or money report and no cost, sends no documents, receives no transfers and cannot undo a payment. The stock reports stay in its menu, under **Warehouse > Reports**. Companies that already exist do not change. Each ready role now has one line that says what it may do.
- **Your name is asked at sign-up and with an invitation.** “Your first and last name” is on the sign-up page and in both places where an invitation is accepted. It is written on your documents, so the app no longer stops your first upload or sale to ask it. A name the company already gave you stays. The invitation page names the company, your e-mail address and the roles.
- **A goods receipt can be printed.** A posted goods receipt has **Print**: an A4 sheet with the supplier, the warehouse, the lines and a signature line for the supplier and for the warehouse. Price, amount and total are there only for a member who may see costs. A cancelled receipt says **Cancelled** and has no signature lines. The comment is not printed.
- **A receipt for a payment.** After you take money on an invoice, with a shop sale or for an old debt, the line **Payment recorded.** stays, with **Print receipt** beside it. In **Payment receipts**, choose a payment and print it again. One A4 holds two copies to cut apart, one for the buyer and one for the shop: who paid, how much, how, for which document, what is left to pay and who took it, with two signature lines. It says that it is not a cash register receipt. A member limited to some warehouses gets the receipt of an old debt without the debt’s date and what is left. Money given back, an undo and an undone payment have no receipt.
- **A count sheet on Stocktaking.** **Count sheet** asks for a warehouse and prints an A4 list of every product with stock there, by name, with an empty box for the counted quantity, a line for the date and time, and signature lines for who counted and who checked. The count is blind: the sheet shows neither the quantity in the books nor any cost. Nothing is saved. A product kept by series has a line for each series in stock. The button needs `catalog.read`.

## Changed

- **The printed invoice and credit note are a new sheet.** One row for each product, in 9 pt letters, with the unit price, the discount and the amounts beside the name; under the rows, how many there are and the quantity for each unit. Every document has two signature lines, “Handed over by” and “Received by”, for a VAT payer too; the last two rows stay on one page with the total and the signatures. Numbers and dates are written in the company's format. Until one is saved, they follow the document's language: a German document prints 1.234,56 EUR and 27.12.2026. The company's phone is printed when it is filled in; a document keeps the phone it was posted with, so one posted before this version prints none. A document whose PDF was already made keeps that PDF. See [what the printed document shows](sales-documents.md#what-the-printed-document-shows).
- **A refused stock document names every short product at once:** an issue, a transfer, a count, a posted invoice and the cancelling of opening stock. Each says what is there and what was asked. A count and the cancelling of opening stock name the products only; the others also give each product's row. On an invoice, and when you make one from an order, every short row is marked. Press a product in the list to go to its quantity.
- **A refused goods receipt names every row** that a later count or opening stock already covers, not only the first.
- **An unknown product points at its row, an unknown warehouse at its box.** A wrong warehouse code or name is said under its own box.
- **A refused unposting of a price document shows the rows sold at these prices,** then the posted invoices you may read, each with its rows, and how many more there are. Press a row to go to it.
- **The two uploads say what they need before you choose a file.** Opening stock: every row with a quantity needs a unit cost above zero; if you do not know it, agree a figure with your accountant. Prices, in a company that pays VAT: the file takes prices without VAT, with an example at the company's standard rate.
- **A new customer or supplier starts with the company's country.** You can change it. If the company's country is not on the list, the box stays empty.
- **The question before posting a goods receipt,** for a member who may cancel receipts, now says: the document cannot be changed; if it is wrong, cancel it and enter a new one.
- **A receipt that cannot be cancelled because the goods have left** names the warehouse and says to return them there first.
- **A posted price document names the product** that the next price document prices again.
- **The button that makes a shop's retail buyer** is called **Create buyer**.
- **Sign-up asks whether the company pays VAT,** with nothing chosen beforehand. A company that pays must give its tax ID, and an Azerbaijani one starts with 18 % as its default VAT rate. A company that does not pay gets VAT on no document. Country and currency are lists of every country and currency; on the Azerbaijani page they are named in Latin-script Azerbaijani where the server has the name. Products can be added only in a company of Azerbaijan, Poland, Ukraine or Germany. Existing companies do not change.
- **A refused credit note, or a refused sale from an order, names every wrong line at once,** with the goods and the typed and allowed values. A draft credit note overtaken by another one says which note changed which line. A credit note dated too early names the latest posted one. A refused deletion mark on an order names only the transfers still on the way.
- **The journal keeps totals per day.** Nothing changes on screen, and no report reads them yet. The app compares them with the journal two minutes after a start and every night; a difference shows in `/health` as `ledger_totals`. See [journal day totals](../../self-hosting.md#journal-day-totals).
- **`scripts/local-up.sh` takes `-s`, `-l` and `-r`** for `--seed`, `--locale` and `--reset`. At a terminal, `--reset` asks first when a local database exists; `--yes` does not ask.
- **On a phone, the worker on a new sale takes one line:** the chosen name stands beside the post button and opens the full list.
- **The download of customer payments needs far less memory.** Its rows and columns are the same.
- **A shop sells from its first day.** Choose the kind **Shop** for a warehouse and save: its retail buyer is made, with no tick. A buyer that was switched off stays off. A warehouse that was already a shop and has no buyer gets none by itself: tick the box on it, or press **Create buyer**.
- **A shop's sale on debt is asked as one.** When you post a shop's invoice to a named customer, not its retail buyer, and something is left to pay, the question is **Post a sale on credit?** and says who will owe how much. **Post and take payment** posts the invoice and opens the payment window; **Leave it owed** closes that window without money. A member who may not record payments is offered **Post on credit** only.

## Fixed

- **A printed transfer no longer shows cost prices.** Every posted transfer has a **Print** button: an A4 sheet with the quantities sent and two signature lines. Before, Ctrl+P on an open transfer printed a picture of the screen, with unit and total cost.
- **The invoice download holds every invoice again,** up to 99,999 documents. The limit of 20,000 is gone.
- **A new warehouse may leave the code empty:** the program gives it. If the company's code rule for warehouses is off, the code is required and the screen says so.
- **A new invoice offers to create a retail buyer for shops only.** Before, one press made any warehouse a shop, also the main one. To sell at the counter from another warehouse, set its kind to **Shop**, or create the buyer on **Warehouse > Warehouses**.
- **On a first visit,** the first press on the menu opens the page. Before, it could only reload the program to the start page.
- **On a phone:** a new invoice gives **Warehouse** a row of its own; quantities in other warehouses name their unit; a price history card says **Valid from**; a list of documents says to tap the number; the two buttons of the payment window stay side by side.
- **A stock report that cannot be loaded or compared,** with no word from the server, says the server did not answer instead of "HTTP 500". The code stays under **Technical details**.
- **A local installation keeps its invoice PDFs and logo at later updates.** `scripts/local-down.sh -v` and `scripts/local-up.sh --reset` still delete them, with the database.
- **Cancelling a receipt no longer slows down as the journal grows.**
- **A printed report shows its grand total once, at the end.** Before, it stood at the foot of every page and read as that page's total. Totals have no black band on paper.
- **The shop's expense window says why nothing can be chosen.** With no expense article open to shops, it says that an administrator has to open one, and **Save** is switched off.
- **An invitation limited to chosen warehouses with none ticked is not sent** from the screen. Before, such a member found every warehouse list empty.
- **A new stock count with an unknown or switched-off warehouse** is refused at the warehouse, without its internal number. The words on screen are the same.

## Guides

- New page: [the shop owner's week](../az/owner-week.md), one page to print, in Azerbaijani.
- [First day with ErpCore](first-day.md) warns about four things before they stop a new shop owner: whether the company pays VAT, a shop's retail buyer, prices without VAT, and the cost that opening stock needs.
- [Month end](month-end.md#4-close-the-month) says how to close the month and lists what a closing date stops.
- [On Windows](../../self-hosting.md#on-windows) says how to get a new version, and that a local copy sends no email: the link is in the log.
- [Stock documents](stock-documents.md) and [sales documents](sales-documents.md) describe the printed transfer and the printed invoice.

## Not ready yet

- In a rare case one very large report can still stop the app. Docker then starts it again.
- ErpCore issues no fiscal receipt.
- Account 543 waits for the accountant. The owner's money goes to account 002 in the Azerbaijani and Ukrainian charts until the accountant names the right one.
- The German and Polish charts are drafts: an accountant of the country still has to confirm their accounts.
- Old debts cannot be loaded from a file.
- Debts to suppliers and paying a supplier are not there yet for a VAT payer.
- The screens for old debts, paying a supplier, moving money and cancelling a receipt were not fully tried by hand against a real server. Try them in a test company first.
- The Azerbaijani, Ukrainian and Polish texts have no native read.
- VAT rates exist for Azerbaijan, Poland, Ukraine and Germany only. A company of another country can sign up but cannot add a product yet.
- Money is kept with two decimals in every currency.
