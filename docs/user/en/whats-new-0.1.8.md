# What is new in 0.1.8

Version 0.1.8 is released on 25 December 2026. The full list is in the [changelog](../../../CHANGELOG.md). Upgrading from 0.1.7: [self-hosting](../../self-hosting.md).

## Read before you upgrade

- **The database changes.** The upgrade applies the changes by itself. Make a backup first.
- **If you upgrade from 0.1.6 or older,** first read [What is new in 0.1.7](whats-new-0.1.7.md) and do its steps before the backup. After the upgrade, press **Retry all** in every company (below) instead of retrying through the API. A retry keeps the date of the document, also in a period you have closed: check the totals of closed months afterwards.
- **Some customer orders open again.** An order that was **Invoiced** on 0.1.7, but whose invoice was lowered or marked for deletion, is open again after the upgrade and reserves its unsold goods. **Look through the customer orders list.** To close such an order, mark it for deletion. If it still has a draft invoice, first post that invoice or mark it for deletion.
- **A draft invoice made from an order before this version for another customer than the order's** is refused on save: mark it for deletion and sell the order again. Posting it unchanged is not refused, so do not post it.
- **A selling limit is now enforced.** A limit set through the API in 0.1.7 now applies to that member's sales. The member first sees it when a sale is refused: *Your lowest price for “product” is …*
- **Prices and discounts are rounded before totals are counted** (prices to 4 decimals, discounts to 2). This applies to everyone.
- **An opening stock file now means the start of its date.** The date field starts empty: type it.
- **New role: Shop manager.** Existing companies get it with nobody in it.
- **New rights to record expenses and to sell below the limit** are held by **Admin** in existing companies. The Shop manager role has only the own shop's expenses. No other existing role gets them.
- **The warehouse CSV and XLSX list** has a new last column: the kind of the warehouse.

## New

- **Part of a customer order can be sold.** Under **Sales > Customer orders** open the order, then **Create based on > Sales invoice**. Everything still open is ticked and filled in: change a quantity or clear a line. The order shows what is sold and what is open, lists all its invoices and is **Partly sold** until everything is sold. An order with an invoice not marked for deletion cannot be edited. See [customer orders](sales-documents.md#customer-orders).
- **Retry all** on **Reports > Posting failures** posts every open failed journal entry again (right `ledger.manage`). Fix the cause first. See [posting failures](reports.md#posting-failures).
- **A member can be limited to some warehouses.** Under **Settings > Users and roles** press **Warehouses** on the member's row, then choose **Only chosen warehouses**. See [several shops](several-shops.md#8-limit-a-member-to-their-own-warehouses).
- **Each shop and warehouse can start its stock on its own day.** A file loads on any day, and only what the file holds and the books do not is added. To add to opening stock that is already there, tick **I counted again**. See [opening stock](opening-stock.md#the-shops-first-day).

## New (API only, no screen)

- **Expenses:** record, undo and list them. An administrator adds the company's own expense articles. A shop manager records what the own shop spent today in cash, on the articles an administrator opened for the shops.
- **Selling limit:** a limited member sells no lower than their price list less their discount, and only with today's date. An **Admin** may sell below a limit, and that is written to the audit log.
- **Kind of a warehouse:** warehouse or shop. It is only a label.

Routes: [API appendix](api-appendix.md).

## Fixed

- **A member without the right** is no longer offered Create, edit or **Post** buttons the server would refuse. Forms open read-only.
- **A document changed in another window** (invoice, price document, invoice made from an order) is no longer posted unseen. The program says so.
- **Income by product** offers only price lists in the company currency for comparison.
- **Reports by product** show a negative quantity in red, also in the total rows.

## Security

- **A remembered `Idempotency-Key` belongs to the user who first sent it.** Another user's repeat is `409` `idempotency.key_used`, and nothing runs.

## Not ready yet

- Expenses, the selling limit and the warehouse kind have no screen.
- Product series, journal entries for customer advances and two-step transfers are being built. No setting switches them on.
- Goods counted on paper and typed in after a sale are not noticed by the stock count check. Save right after counting.
- A goods issue and a transfer are still dated today.
- A company cannot record yet that it is not a VAT payer.
- Customer order numbers are not shown on screen yet.
- The Azerbaijani, Ukrainian and Polish texts of this release have no native read.
