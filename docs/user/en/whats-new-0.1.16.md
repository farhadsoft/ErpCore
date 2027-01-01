# What is new in 0.1.16

**Advances: account 543 still waits for the accountant. Do not take real money in advance until the accountant says it is right.**

**Old debts and opening stock are booked against account 000, which also waits for the accountant. Do not load real company figures until the accountant has confirmed it.**

Version 0.1.16 was released on 31 December 2026. The full list is in the [changelog](../../../CHANGELOG.md). Upgrading from 0.1.15: see below and [self-hosting](../../self-hosting.md#upgrading).

## Read before you upgrade

- **Make a backup first.** There are no new `.env` settings.
- **The database changes.** The upgrade does it by itself: it adds tables for till counts.
- **If you upgrade from 0.1.14 or older,** read [What is new in 0.1.15](whats-new-0.1.15.md) too, above all about the role **Price editor**.
- **While the update runs,** a page that is already open may say for that short time "The server could not complete this. Try again; if it keeps happening, contact support." Try again when the update is over.

## Upgrade from 0.1.15

Run the steps in your ErpCore folder.

1. Make a backup. Keep the folder name that the script prints.

   ```sh
   scripts/backup.sh
   ```

2. Get the new version, build it while the old one still runs, then switch. If you went back to an older version earlier, run `git checkout main` first.

   ```sh
   git pull        # installed from a tag: git fetch --tags && git checkout v0.1.16
   APP_BUILD_ID=$(git rev-parse --short HEAD) docker compose -f deploy/docker-compose.yml --env-file .env build --pull
   docker compose -f deploy/docker-compose.yml --env-file .env up -d
   ```

3. Check `curl http://localhost:8080/health` and sign in.

## Going back to 0.1.15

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

- **Count the cash of a till.** **Count the drawer** is in **Day total** (**Sales > Day total**, choose a shop, for today) for anyone who may take payments (`payments.write`). Who may also see money paid out (`payments.out`: of the ready-made roles, Admin and Accountant) finds it on **Cash and bank > Tills** too. Type the counted sum and press **Compare**: you see **Short**, **Over** or **Matched**. The count window does not show the program's figure before that. No money moves and nothing is written in the journal. Whoever counted can write the reason of a difference, once. **Counts** lists earlier counts.
- **Old debts from a file.** **Cash and bank > Opening money and debts** loads what customers already owed, and what you owed your suppliers, from an Excel or CSV file of up to 2,000 rows. The file is checked at once and every wrong row says what to do. **Load** writes all the debts or none, then shows their number and total: compare the total with your old program. A customer row without a document number and date is the customer's whole debt. A supplier gets one debt: that supplier's rows are added up, and document numbers and dates are not saved.
- **A filled template for opening stock.** Under **Warehouse > Documents > Opening stock > Load from file**, **Download the filled template** gives a file with a row for every active product of the kind Goods (services and products marked for deletion are left out), with the warehouse code, product code, name and unit written, and the unit cost where it is known and you may see costs. Type the quantities and any cost left empty. More than 2,000 products come in several files. With no active warehouse, the page creates **Main warehouse** (a shop) in one press.
- **A file from another program is loaded without changing it.** For products, customers, prices and opening stock: when a column name is not known, a table asks which field each column is, or **Not loaded**. For products and customers you can also say what an unknown word means, such as a unit. An opening stock file without a warehouse column takes one warehouse chosen on screen.
- **A shopper pays only a part: choose the customer in the payment window.** Press **Choose the customer** under the refusal, choose or **Create** the customer, check **Will stay owed**, and press **Post and record payment**.

## Changed

- **Other programs' column names and short units are read** ("Malın kodu", "Adı", "Ölçü vahidi", "Alıcı", "Qalıq"; "əd", "kq", "lt", "m2"). An unknown unit is refused with what the cell holds and what you can write. A price, a debt or a barcode column is not guessed.
- **Numbers in Excel files are read as codes and tax IDs** in files of old debts, prices and opening stock. A tax ID that lost its leading zeros is still found. Where a product code lost its zeros, the price or opening stock row is not loaded and the reason names the code it may be. New products and customers with such a code or tax ID are still refused.
- **On a phone, a customer who owes opens on the debt,** with **Take payment** and **Close** at the foot and **Call** beside the name when there is a number.
- **On a phone, a finished sale line is one row.** A tap opens it, **✕** removes it, **Undo** puts it back, **+ Add goods** adds the next one.
- **A sale short of stock says so under each short line,** with **Make it …** and **Delete line**.
- **A money window names only what is missing** and puts the cursor there. A sales invoice from an order asks only for the warehouse or date that is missing. A receipt, issue, transfer or count lists each line with an empty box, with its product.
- **The trial balance and the books figures in the till list and reports are read from day totals,** so they stay fast as the years add up. Where the last check did not find the totals equal to the journal, and just after a start, the journal is read as before.
- **Confirmation and password reset messages are sent after the page has answered.** A slow mail server no longer delays the page or breaks sign-up; if a message does not arrive, ask for it again. The application log says which message was not sent.
- **An invitation's roles are checked when it is saved,** and a company name with a line break or another hidden character is refused when the company is edited.

## Fixed

- **A debt to a supplier is no longer refused for a moment in a new company** while the first journal entry is being booked. Nothing was written wrongly.

## Security

- **On a shared computer, a new sign-in replaces the previous one:** signing in, or accepting an invitation, signs out the other account in that browser.
- **A company switch at the same moment as a password reset is refused.** Before, it could leave a session that lasted up to 15 minutes. The screen says to reload the page.

## Guides

- [Count the cash of a till](tills.md#count-the-cash).
- [Load old debts from a file](old-debts.md#load-debts-from-a-file) and [opening debts to suppliers](supplier-payments.md#opening-debts-to-suppliers).
- [Load opening stock from a file](opening-stock.md#load-from-a-file).
- [Which column is which](products.md#which-column-is-which).
- [Counter sale](counter-sale.md).

## Not ready yet

- In a rare case one very large report can still stop the app. Docker then starts it again.
- ErpCore issues no fiscal receipt.
- The owner's money goes to account 002 in the Azerbaijani and Ukrainian charts until the accountant names the right one.
- The German and Polish charts are drafts.
- Debts to suppliers and paying a supplier are not there yet for a VAT payer. Customers' old debts are entered only by a company in Azerbaijan or Ukraine that pays no VAT, and opening stock only in Azerbaijan or Ukraine.
- The screens for old debts, paying a supplier, moving money and cancelling a receipt, and the new file loads, should be tried in a test company first.
- An amount written as text with one point or comma and three digits after it is refused in the old-debts file. In an opening stock file such a cost is not refused yet: "1,250" is read as 1.25, and so is "1.250" in a price file. Write 1250, and compare the costs and prices on the check before you press Load.
- The Azerbaijani, Ukrainian and Polish texts have no native read.
- VAT rates exist for Azerbaijan, Poland, Ukraine and Germany only.
- Money is kept with two decimals in every currency.
