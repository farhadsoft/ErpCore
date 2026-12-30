# What is new in 0.1.15

**If you already run a shop, read this first: after this update a seller without the role "Price editor" and without a selling limit can no longer type a price or a discount.** This holds for sellers, cashiers, shop managers and accountants. To let somebody type them again, an Admin gives that member the role **Price editor** under **Users and roles**.

**What to do first (Admin):** enter the prices of what you sell in the default price list, or give the role **Price editor** to whoever types prices. Until then sellers, cashiers, shop managers **and accountants** can sell only what the list prices, and they add or change a line only on a document dated today. See [price list on an order or invoice](sales-documents.md#price-list-on-an-order-or-invoice).

**Advances: account 543 still waits for the accountant. Do not take real money in advance until the accountant says it is right.**

Version 0.1.15 was released on 30 December 2026. The full list is in the [changelog](../../../CHANGELOG.md). Upgrading from 0.1.14: see below and [self-hosting](../../self-hosting.md#upgrading).

## Read before you upgrade

- **Make a backup first.** There are no new `.env` settings.
- **The database changes.** The upgrade does it by itself: every company gets the role **Price editor**, with no member in it, and a payment term, empty, so it stays 14 days.
- **After the update every browser asks once for the password,** at its next sign-in.
- **If you upgrade from 0.1.13 or older,** read [What is new in 0.1.14](whats-new-0.1.14.md) too, above all about the opening cash of each till.
- **If you use the API:** for a member without the right to change prices and without a selling limit, an order or invoice answers `409` when a line is not at its list price or has a discount, or when it names another price list (`sales.price_change_not_allowed`, `sales.discount_change_not_allowed`, `sales.price_list_change_not_allowed`, `sales.price_list_missing`, `sales.price_not_in_list`). A new or changed line on a document not dated today is refused too (`sales.price_date_not_allowed`). `GET /api/sales/price-rule` says at which prices the caller may sell. A draft preview or a copy without tax numbers over its limit answers `429` (`sales.print_rate_limited`, `sales.print_busy`) with `Retry-After`.
- **While the update runs,** a page that is already open may say for that short time "The server could not complete this. Try again; if it keeps happening, contact support." Try again when the update is over.

## Upgrade from 0.1.14

Run the steps in your ErpCore folder.

1. Make a backup. Keep the folder name that the script prints.

   ```sh
   scripts/backup.sh
   ```

2. Get the new version, build it while the old one still runs, then switch. If you went back to an older version earlier, run `git checkout main` first.

   ```sh
   git pull        # installed from a tag: git fetch --tags && git checkout v0.1.15
   APP_BUILD_ID=$(git rev-parse --short HEAD) docker compose -f deploy/docker-compose.yml --env-file .env build --pull
   docker compose -f deploy/docker-compose.yml --env-file .env up -d
   ```

3. Check `curl http://localhost:8080/health` and sign in.

## Going back to 0.1.14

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

- **The role "Price editor":** the right to change the price, the discount and the price list of a sale. It is ticked beside another role: writing the document needs that role too.
- **A payment term for the company:** **Settings > Company > Payment term, days** decides the due date of an invoice when no due date is typed: the issue date plus 0 to 365 days. Before, it was always 14 days; a company that sets nothing keeps 14. The date can still be changed on each document. Saved drafts and issued invoices keep theirs.
- **A new product is ready to sell from one form.** A box **For selling** takes the selling price, how many you have and what you paid for one. One **Save** writes the product, its price in the default price list and its opening stock, after asking before the stock is recorded. If something stops in the middle, it says what is saved, and **Try again** writes only the rest. A new product starts as **Goods** in **Piece**. Each part needs its own right (of the ready-made roles only the Admin has them), and the stock is for companies in Azerbaijan or Ukraine. In a real company the accountant has to confirm account `000` before you record opening stock.
- **A goods receipt warns of a price far from the average cost.** Under the price of a line whose product is in stock in that warehouse, a member who may see costs has its average cost there. A price more than twice it, or under half of it, turns red, says how many times, and is repeated in the question before posting. Nothing is blocked or filled in.
- **A stock count has a search box for its list.** Once the list has two or more products, type a part of the name or of the article, with or without the letters of Azerbaijani: only the matching lines stay, and the screen says how many are shown. The quantities you typed stay. On a phone, **+ Add goods** stands under the list.
- **The stock documents can be read by everyone who may read stock,** the Accountant included: **Warehouse > Goods receipt**, **Goods issue** and **Warehouse transfer** are now in their menu. Creating and posting these documents needs `inventory.write`; receiving a transfer and confirming returned goods need `inventory.transfer.receive` instead, and costs still need `inventory.cost.read`. **Warehouse > Stock movements** has a new **Document** column with the number of what moved the goods, linked where you may open it; the number of a sales document or credit note shows only with `sales.read`. API: each item of `GET /api/inventory/movements` can carry `document`.
- **Getting ready to sell has optional lines for a company that comes from an old program or a notebook:** **Add your customers**, **Enter the old debts** and **Enter the opening money**. They are not counted and do not keep the list open. Which of them you see depends on your rights, the country and the VAT status.

## Changed

- **Typing a price or a discount on a sale needs a right** (see above). Without it the form shows price, discount and price list read-only and says why; a line whose product has no price is named, with what to do. Nothing changes for an Admin, for a member with a selling limit, for prices already saved on a document, for posting or for credit notes.
- **A member with a selling limit chooses only their own price list, the default one, or the one already on the document** while its customer stays the same. A member who is also a **Price editor** chooses any.
- **A new company starts on Getting ready to sell.** Until the first invoice is posted, sign-in opens **Home**, where the list is, for a member who sets the company up and may read sales, while a step is still open and the list is not closed. A screen opened from the list has a row at the top that leads back to it, and a save that finishes a step says so.
- **The shop step of Getting ready to sell makes a shop.** While the company has no active shop, a new warehouse starts with **Kind**: **Shop**, from the menu too; for a store room, choose **Warehouse**. With no warehouse at all, the step opens the new form at once. For a member who may add one, an empty warehouse list says that a shop is needed to sell.
- **A new account is confirmed with its password.** The link in the confirmation email opens a page that asks for the password chosen at sign-up, also for links already sent; whoever does not know it can reset it, which confirms the address too. A program that confirmed accounts by only opening the link must now post the password as well.
- **A goods issue and a warehouse transfer always show the stock of the warehouse the goods leave,** in the product choice and under each line's quantity, with a warning when there is none or not enough. No **Show stock** tick is needed, and nothing is blocked. For a member who may see stock. Two lines of one product are counted together under the quantity.
- **Users and roles** shows "No lowest price: can sell at any price." only at a member who really can.
- **Azerbaijani wording** of the cash, debt, report and export screens. For example, the button that takes back a payment recorded by mistake reads **Ödənişi ləğv et** (it was "Əks yazılış et").
- **Azerbaijani wording on print:** the goods return, the price reduction and the draft preview. A document whose PDF was made before keeps its stored copy.
- **The Actions button on a document reads Entries and movements** (also renamed in Polish and Ukrainian).
- **Catalog cards, settings and the other forms that share their check show one box at the top** when they will not save: how many places to fix, and one line for each, which leads to its field. On cards such as customer, supplier and product every fault comes at once. The money windows (payment, supplier payment, money move, owner money, debt payment, expense) are not changed by this.
- **The sales invoice and the customer order show the same box** when they will not save or post, with the row and the product on each line. Short stock, refusals that point at no field and credit notes are shown as before.
- **A document list on a phone starts with its rows.** **Filter** opens a full screen with the filters, the CSV and XLSX downloads and the column chooser. At the foot **Create** stands alone until you tap a card; then **Post** or **Print** and **More** appear. A wider screen is unchanged.
- **On a phone, goods are added to a goods receipt, goods issue or warehouse transfer with one button.** A new document has no empty line: **+ Add goods** opens the product list, and after the choice the cursor is in the quantity; **✕** takes a line out. A new receipt or issue starts with the warehouse last chosen on that phone.
- **The day total opens on the drawer.** With one warehouse it is that warehouse's. With several it opens on the till last chosen on the device, or on **All** if none was chosen; under **All**, a member with `payments.out` also sees what each till holds today. On a phone the cash that should be in the till is one large figure. **Came in from sales** is now **Came in from sales and debts**, on the screen and on the printed day sheet: the figure already counted old debts paid.

## Fixed

- **Saving a sale names every wrong line at once** (quantity, price, discount), each with its product and what was typed. Before, only the first was said.
- **A cash refund that is too large says how much can still be given back in cash,** on an invoice or a customer order. The sum is shown only to a member who may see payments.
- **In the pay window of a retail sale** an amount such as "1 000" is refused on screen, in your language, with how to write it.
- **The "today only" refusal** now says what to do: change the date to today. A credit note draft of an earlier day cannot be re-dated: the program says to create a new one.
- **Stock count and money move:** a product without series written on two lines is named with both line numbers before saving; the product choice offers only goods; a refused cancellation of a receipt names each product with its code; moving money says whether the amount or the date is missing.
- **A printed trial balance and account card** with no period chosen say "Period: All".
- **A printed invoice and credit note show each VAT rate in the VAT rate column** of the totals. It stood under the discount column, where "18%" could be read as a discount. Invoices already issued keep the PDF they were stored with.
- **A missing or inactive account is named,** in your language, with who can fix it.
- **Screen readers** no longer hear the English "Dismiss" in an Azerbaijani, Polish or Ukrainian screen.
- **Adding the standard price lists no longer repeats a list's name.** A list the company already has under the standard name usually becomes the standard one. Where it cannot (a default list named as the cost list, or the same name in other letters), the standard list gets a number, such as **Maya 2** in Azerbaijan. Lists that already exist keep their names.
- **Headings and buttons:** the customer, supplier and product lists are headed as their menu items are; in the box that asks before a receipt is cancelled, the second button now says **Close**; in Azerbaijani both buttons read "cancel" before.
- **The payment term and the closing date:** in **Settings > Company** the **Payment term, days** and **Books closed until** boxes no longer touch their buttons, on a phone both are tall enough for a finger, and after saving either of them **Saved.** appears.
- **Sign-up: a new company and its answer about VAT are saved together.**
- **Sign-out ends the session also when the token server does not answer.** Before, you got an error and stayed signed in.

## Security

- **Sign-in: the session limit counts from the password.**
- **The audit log hides costs from a member who may not see them.** What goods cost, on receipts, stock, transfers, sales and opening debts to suppliers, shows as `***`, on screen and in the download. Amounts of journal entries show only to a member who may read the journal.
- **The audit log hides money paid out from a member who may not see it,** such as what a supplier was paid and expenses like salaries. Of the ready-made roles, the Admin sees all of these. So does the Accountant, except in a company created before 0.1.8: there the Accountant sees `***` on amounts of money paid out.
- **Draft previews and copies without tax numbers have a limit.** Both are drawn anew each time, so the app draws one at a time and one company may ask for at most 60 a minute. The PDF of an issued invoice has no limit. To change the limits: [self-hosting](../../self-hosting.md#invoice-previews-and-copies-without-tax-numbers).

## Guides

- [Price list on an order or invoice](sales-documents.md#price-list-on-an-order-or-invoice).
- [Settings: the company's payment term](settings.md#company).
- [Where a new company lands](navigation.md#steps) and [the first day](first-day.md).
- [Stock documents](stock-documents.md#receipt-issue-and-transfer).
- [Self-hosting: limits of invoice previews and copies](../../self-hosting.md#invoice-previews-and-copies-without-tax-numbers).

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
