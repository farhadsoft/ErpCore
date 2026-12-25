# What is new in 0.1.7

Version 0.1.7 is released on 25 December 2026. The full list is in the [changelog](../../../CHANGELOG.md). Upgrading from 0.1.6: [self-hosting](../../self-hosting.md).

## First: before you upgrade

In every version from 0.1.0 to 0.1.6, a journal entry can stay out of the journal after the app is stopped. A backup, an upgrade and a restart stop it. A very large load can meet it without a restart. The document itself stays correct.

The app writes the journal a moment after you post, and a stop in that moment leaves the entry out.

Tell your administrator before the upgrade:

1. Stop posting documents and recording payments.
2. **Before the backup**, wait until no report says **Posting in progress**. The backup stops the old version and starts it again, and that loses the waiting postings.
3. Only then back up and upgrade.
4. After the upgrade, retry the refused postings (API only), an original before its undo. They are on **Reports > Posting failures**, most with the code `ledger.currency_mismatch`.

The full steps for the administrator are in the release notes.

## Read before you upgrade

- **New database migrations, applied by the upgrade itself.** Make a backup first.
- **The upgrade numbers your existing customer orders.** You have nothing to do.
- **A stock count saved before the upgrade must be counted again.** Press **Counted again** on each line, then save and post.
- **The CSV and XLSX lists of customer orders and invoices have a new column** for the order number.
- **New right `inventory.transfer.receive`.** The upgrade gives it to the roles named **Sales** and **Warehouse**. Nothing changes on screen yet.
- **The app gets 45 seconds to stop** with the compose file of this version.

## Fixed

- **Posting an invoice or cancelling opening stock** now works when no employee is chosen.
- **Journal entries** are no longer refused after a stop. See the first section.
- **A short database interruption no longer leaves a document out of the journal.** The posting is tried again by itself.
- **Stock count:** if the stock of a counted product changed after you saved it on the count, posting is refused and the lines are marked. Count those products again, enter the quantity, press **Counted again**, then **Post**. Save right after counting: a sale made before you save is not noticed. See [stocktaking](stocktaking.md).
- **A changed customer order** is checked like a new one: quantity above 0, price not below 0, discount 0 to 100.
- **A date that is too early** on an invoice or a credit note is now said to be earlier than the latest posted one, not "after today". The message gives that date. A saved credit note cannot be changed: create a new one.
- **A seller is told who can help:** who can receive missing goods into stock, and who can reverse a wrong payment.

## New

- **Income by product** is a new report, under **Sales > Reports** and **Reports > Sales**. For each product it shows the sales amount less the cost, or less the prices of a price list. Choose a period and a warehouse, search for a product, and download CSV or XLSX. You need the right to sales reports and the right to see costs (of the starter roles: **Admin** and **Accountant**).
- **Sales by product** is a new report, under **Sales > Reports** and **Reports > Sales**. It shows what each product sold in a period, with returns and credit notes taken off. Choose a warehouse, search for a product, and download CSV or XLSX. You need the right to sales reports (of the starter roles: **Admin**, **Accountant** and **Sales**). Downloading needs the right to export reports.
- **Customer orders have numbers**, for example `SF/2026/0007`. The search on the customer orders list finds an order by its number. The screens do not show the number yet; the downloads do.

## New (API only)

- **A lowest selling price per member** can be stored. No sale is checked against it yet.
- **A program that posts an invoice or a price document, or invoices an order,** can name the version it saw. A document changed since then is refused. Routes: [API appendix](api-appendix.md).

## Not ready yet

- Retrying a failed journal entry has no screen.
- On screen, posting does not yet check for a change made in another window. If an invoice, an order or a price document may have been changed elsewhere, reload the page and check it before you post it or make the invoice.
- Transfers are not sent and received in two steps yet: no setting switches it on.
- The Azerbaijani, Ukrainian and Polish texts of this release have no native read.
