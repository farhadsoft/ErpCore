# What is new in 0.1.11

**Advances: every company that pays no VAT can now take money in advance on a customer order. This needs an account for customer advances in the chart; today only the Azerbaijani chart has one. The account that holds this money, 543, still waits for the accountant. Do not take real money in advance until the accountant says it is right.**

Version 0.1.11 was released on 27 December 2026. The full list is in the [changelog](../../../CHANGELOG.md). Upgrading from 0.1.10: see below and [self-hosting](../../self-hosting.md#upgrading).

## Read before you upgrade

- **The database changes.** The upgrade applies the change by itself. Make a backup first.
- **If you upgrade from 0.1.9 or older,** first read [What is new in 0.1.10](whats-new-0.1.10.md) and do its steps before the backup.
- **The server setting `Payments:Advances:Enabled` is gone** and does nothing. Remove it if you set it.
- **Advances are open.** Every company that pays no VAT, and whose chart has an account for `customer_advances`, takes money in advance. A VAT payer is not offered it.
- **If a program of yours reads payments** (the API or the CSV and XLSX files): the file has five new columns at the end: `Order id`, `Order number`, `Opening debt id`, `Old document number`, `Customer`. A payment of an old debt has no invoice (`invoiceId` is `null`, `openingDebtId` is set). On a row of money on an order `invoiceId` is also `null` and `kind` is `advance`, `advance_refund`, `advance_undo` or `advance_refund_undo`. Add these to the net money.
- **Cash given back on an order is limited** to what is left of the cash taken on it. More needs the right to reverse payments.
- **The journal no longer reverses the entry of a stock document.** It used to change the books and leave the stock and the debt to the supplier as they were.

## Upgrade from 0.1.10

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

## Going back to 0.1.10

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

Tested for 0.1.11: upgrade from 0.1.10 to 0.1.11 and the way back to 0.1.10.

## New

- **Cancel a wrong goods receipt.** An Admin presses **Cancel document** on a posted goods receipt and types a **Reason**. The goods leave stock again and what you owe the supplier goes down. The receipt stays in the list, marked **Cancelled**, with who, when and why. It is refused, with the reason on screen, when the books or the stock can no longer take it, for example when stock was counted afterwards or the debt is already paid. A cancel cannot be undone. See [cancel a goods receipt](cancel-goods-receipt.md).
- **Old debts.** On **Cash and bank > Opening money and debts** (before: **Opening money**) you write what customers already owed on the company's start date. Each unpaid debt has **Take payment**, there and on the customer's card. For a company in Azerbaijan or Ukraine that is not a VAT payer. See [old debts](old-debts.md).
- **Whom we owe, and paying a supplier.** **Purchases > Reports > Whom we owe** lists each supplier you owe. **Pay** is there and after you post a goods receipt; the window shows which debts the sum closes, oldest first. **Cash and bank > Payments to suppliers** lists the payments. For a company that is not a VAT payer. See [whom we owe](supplier-payments.md).
- **Moving money.** **Cash and bank > Tills > Move money** moves money between two tills, or between a till and the bank. See [tills](tills.md).
- **The owner's money.** **Owner's money** on the same page records what the owner put in or took out.
- **Money on customer orders in the lists.** **Payment receipts** and the day total show the money taken and given back on orders. A new tab, **Money on orders**, lists the orders that hold money at the end of a day.
- **An order's money on its invoice.** **Money on this order** shows each use. **Take back** holds the money on the order again. A draft invoice made from the order shows **From money held on the order** and **To pay**.
- **Paid, Moved and Sold.** The **Customer orders** list and an open order show how much of the order is paid, moved and sold.
- **Sell at today's lower price.** On an order with money taken on it, a line whose price went down offers the order's price or today's. **Sales > Sales at an old price** lists the lines sold at the older price below the lowest price.
- **Send the goods of an order to its shop.** **Warehouse > Send for orders** lists the orders that wait for goods; **Send** makes the warehouse transfer. See [several shops](several-shops.md).
- **Stock by series on screen.** **Reports > Stock balances** and the product search show each series. A product with nothing that may be sold is marked **Nothing to sell**. See [stock by series](series.md).
- **New series are shown before an opening stock file is loaded,** so a mistyped series is seen in time.

## New (API only, no screen)

- **A retail buyer for each shop.** You can create one "retail buyer" customer for each warehouse, for counter sales: `PUT /api/parties/retail-buyers/{warehouseId}`. Its orders are accepted for its own shop only. See the [API appendix](api-appendix.md).

## Changed

- **The demo company is German and keeps its books in EUR.** `scripts/local-up.sh --seed --locale az` still makes the Azerbaijani one. A database that already has a demo company keeps it.

## Fixed

- **`scripts/local-up.sh` says in one sentence why it cannot start:** Docker missing or not running, or port 8080 taken.
- **Money on customer orders:** the first money on an order priced below the lowest price leaves an audit entry, and money on an order that moves to another shop goes through the new shop's till.
- **The message after Take back** now says that money was taken back from the invoice.
- **A reversal with no answer from the server** says that it is not known whether it was recorded.
- **On a phone,** the windows for paying a supplier, old debts, expenses and the owner's money have better buttons.
- **The customer order windows and lists** read better, and the order list no longer scrolls the whole page sideways.
- **Series:** long names no longer push buttons off a phone's screen.
- **German and Polish companies:** opening money, the owner's money and expenses now post to the journal. If failures are already listed under **Reports > Posting failures**, retry them. If your company already has its own account under the new code, set the role through the API only (`PUT /api/ledger/roles/{role}`). See the [posting reference](posting-reference.md).

## Guides

- New pages: [old debts](old-debts.md), [whom we owe](supplier-payments.md), [cancel a goods receipt](cancel-goods-receipt.md).
- The first-day pages and [self-hosting](../../self-hosting.md) have a short **On Windows** part. The steps were not tried on a clean Windows computer.
- The [first week](first-week.md) page ends with a checklist to print.

## Not ready yet

- Account 543 waits for the accountant. The owner's money goes to account 002 in the Azerbaijani and Ukrainian charts until the accountant names the right one.
- The German and Polish charts are drafts: an accountant of the country still has to confirm their accounts.
- Old debts cannot be loaded from a file.
- Debts to suppliers and paying a supplier are not there yet for a VAT payer.
- The one-step counter sale comes in a later release.
- The screens for old debts, paying a supplier, moving money and cancelling a receipt were not tried by hand in a browser. Try them in a test company first.
- The Azerbaijani, Ukrainian and Polish texts have no native read.
