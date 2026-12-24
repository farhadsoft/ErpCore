# What is new in 0.1.4

Version 0.1.4 is released on 24 December 2026. The full list is in the [changelog](../../../CHANGELOG.md). Upgrading from 0.1.3: [self-hosting](../../self-hosting.md).

## Read before you upgrade

- **Setting a price needs `catalog.prices.post`.** Setting one price with `PUT /api/catalog/price-lists/{id}/items` now needs this permission, which only the Admin role holds. The starter roles Accountant and Warehouse could set prices before and cannot after the upgrade. No screen or API changes what a role holds, so ask an Administrator to set the prices. The product card shows **Add price** only with the permission. A price is at most 99999999999999.9999, with four decimals. A `validFrom` before today (UTC) is refused with `422 catalog.price_date_past`, unless someone with `catalog.settings.manage` switches `allowPastDates` on (it is off by default). An omitted date means today. See [Set prices](set-prices.md).
- **Books can be closed through a date.** **Settings > Company > Books closed until** (needs `identity.company.manage`) sets the last closed day. After that, a goods receipt, stock posting, invoice, credit note (also when a draft is posted), payment or ledger reversal dated on that day or earlier is refused (`400 identity.period_closed`; posting a credit note draft answers `400 sales.credit_note_period_closed`). Nothing changes until someone sets a date. An integration that posts with old dates must be ready for this answer. See [Settings](settings.md) and the [API appendix](api-appendix.md).
- **New migrations, applied by the upgrade itself:** `AddPriceSetting` (five tables for price-setting drafts; its rollback refuses once a numbered document exists), `AddTenantClosedUntil` (one nullable column), `AddEmployeeToInvoice` and `AddEmployeeToStockDocument` (the employee on documents, with database guards that refuse a change after posting), and `AddOpeningStock` (the cancel columns and their guard on stock documents). Make a backup first.
- **Opening stock has its own permission, `inventory.opening`** (Admin only), and uses a new equity account `000`, which an existing chart gets once at the first opening document. Do not enter real company data with it until your accountant has confirmed account `000`. See [Opening stock](opening-stock.md).

## New

- **Opening stock.** **Warehouse > Documents > Opening stock** takes in the goods the company already had, as quantity and unit cost per warehouse, on a date you choose. It is refused for a product that already moved in that warehouse, so enter it before any receipt, issue or count. It creates no supplier debt, and can be cancelled while no product has moved since. API: `POST /api/inventory/opening-stock` and `POST /api/inventory/opening-stock/{id}/cancel`. Only Azerbaijan and Ukraine. See [Opening stock](opening-stock.md).
- **The employee on documents.** A posted sales invoice, credit note, goods receipt, issue, transfer, stock count and opening stock (and its cancel) keeps the employee who did it, by id and name. The screens do not ask; the server uses the signed-in person's own employee, or the one named by `employeeId` in the API. An unknown employee is refused (`400 identity.employee_unknown`), a deactivated one too (`409 identity.employee_inactive`). A later rename does not change a posted document. See [Settings](settings.md#employees).
- **Price list on sales orders and invoices, on screen.** A new order or invoice starts with the company's default price list. Choosing a product fills its price for the document's date; you can type over it. A product with no price in the list leaves the field empty with a note. After you change the list or the date, the prices stay until you press **Update prices from the list**. A credit note has no price list. See [Sales documents](sales-documents.md).
- **A goods receipt has a date.** The form starts at today and takes an earlier day, which becomes the date of the document, of its movements and of its journal entry, and gives the year of the number. Refused: after today, before 1 January 2000, or on or before a posted count of one of its products in that warehouse. See [Stock documents](stock-documents.md).
- **Price-setting drafts, API only.** `GET`, `POST`, `PUT` and `DELETE /api/catalog/price-setting/documents` keep a draft of new prices for up to 20 price lists, 5000 products and 20000 prices (read: `catalog.read`; write: `catalog.write`). The cost list is never shown to, or touched by, a user without `inventory.cost.read`. `GET` and `PUT /api/catalog/price-settings` hold one switch, `allowPastDates`. A draft cannot be posted yet, and no screen uses it.

## Changed

- **An invoice for a company that is not a VAT payer prints one amount per line and one total**, with no net, VAT rate, VAT column or VAT words, in the PDF of the invoice, the return credit note, the price credit note and the draft preview. The status is the one stored on the document. A VAT payer's documents print as before. The preview of an invoice draft whose stored status differs from the one on its issue date answers `409 sales.vat_status_changed`, as posting does; a credit note draft is never refused. No company can record a status yet, so nothing changes for anyone today.
- **The movement list and its export have a Date column** (goods receipt date).

## Not ready yet

- Price-setting documents cannot be posted yet; only drafts exist.
- Employees are not chosen on screen.
- An issue or a transfer is still dated today.
- A company cannot record that it is not a VAT payer.
- The Azerbaijani, Ukrainian and Polish texts of this release have no native read.
