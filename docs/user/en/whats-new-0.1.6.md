# What is new in 0.1.6

Version 0.1.6 is released on 24 December 2026. The full list is in the [changelog](../../../CHANGELOG.md). Upgrading from 0.1.5: [self-hosting](../../self-hosting.md).

## Read before you upgrade

- **New database migrations, applied by the upgrade itself:** tables and columns for goods states and for the supplier on a goods receipt (Inventory), and for the price document an invoice line priced from (Sales). They only add; no data is moved. Make a backup first.
- **No role or right changes.**
- **Price lists of a new company are named by its country.** A new company in Azerbaijan gets **Maya**, **Satış** and **Topdan**, any other country gets **Cost**, **Sales** and **Wholesale**. Companies that exist keep their names.

## New

- **Price setting on screen.** **Sales > Price setting** (under **Catalogs**; shown with the right `catalog.write`) lists price-setting documents and opens one as a table of products by price list, with the current and the new price. Fill it from a product group, all products, the products without a price or another price list; change prices by percent; save, post, unpost, copy into a new draft or delete a draft. Posting and unposting need `catalog.prices.post` (Admin only by default). **Settings > Prices** holds the switch that lets a document carry a past date. In Azerbaijani a price list is now called **Qiymət növü**.
- **A posted invoice holds the price document it priced from.** While a posted invoice took its price from a price-setting document, that document cannot be unposted. The refusal names up to 10 of those invoices to a member who may read sales (under a shop limit, only those of the member's shops). Drafts, orders and credit notes never block; a credit note does not release the document, so set a new price with a new price document. Invoices posted before the upgrade do not block an unposting.
- **A goods receipt names its supplier.** A new receipt takes the **Supplier**, the **Supplier's document number** (up to 64 characters) and a **Comment** (up to 500); a goods issue takes a **Comment**. The form asks for the supplier; a member who cannot read partners has no such box. The supplier's name is copied onto the receipt when it is posted. For market purchases create one supplier named "Bazar". The comment of a posted stock document cannot be changed. See [Stock documents](stock-documents.md).
- **Opening stock from a file, on screen.** **Warehouse > Documents > Opening stock > Load from file** (right `inventory.opening`). Download the template, choose an `.xlsx` or `.csv` file (at most 2,000 rows and 2 MB) and a date. The file is checked at once and nothing is written. **Load** asks first, then posts all or nothing, one document per warehouse. See [Opening stock](opening-stock.md).

## Better

- **A closed period is said under the date** when **Give money back** or **Reverse** is refused, with the day the books are closed to.
- **A member limited to some shops cannot undo money of another shop's till.** A limit still cannot be saved, so nobody can meet this yet.

## Not ready yet

- Price setting: an unpost refusal does not link to the invoices; there is no "From goods receipt" fill; a member without the cost right who copies a document loses the hidden cost column.
- Money out is only the supplier on a goods receipt: there is no supplier debt and no payment to a supplier yet.
- There is no cash desk screen yet. The day total is not the cash in the drawer.
- A member cannot be limited to some shops yet.
- An issue or a transfer is still dated today.
- A company cannot record that it is not a VAT payer.
- Account `000` waits for the accountant's confirmation: do not enter real company data with opening stock before.
- The Azerbaijani guide still says **qiymət siyahısı**, also in menu paths, where the screen now says **qiymət növü**.
- The Azerbaijani, Ukrainian and Polish texts of this release have no native read.
