# What is new in 0.1.10

Version 0.1.10 was released on 26 December 2026. The full list is in the [changelog](../../../CHANGELOG.md). Upgrading from 0.1.9: [self-hosting](../../self-hosting.md).

## Read before you upgrade

- **The database changes.** The upgrade applies the change by itself. Make a backup first.
- **If you upgrade from 0.1.8 or older,** first read [What is new in 0.1.9](whats-new-0.1.9.md) and do its steps before the backup.
- **If a program of yours reads payments** (the API or the CSV and XLSX files): an undo is now of kind `payment_undo` or `refund_undo`. For the net money add all four kinds. Amounts and signs are as before.
- **Cash given back is limited.** On an invoice, cash is given back up to the cash taken on it. More cash also needs the right to reverse payments (Admin, Accountant). Money paid by card or by bank is given back the same way. A program that records refunds through the API can now get `409` `payments.cash_above_taken`. See [give money back](sales-documents.md#give-money-back).
- **Two-step transfers are off.** A warehouse transfer works as before until someone ticks **Receiving must be confirmed**.
- **Advances are not open yet.** Taking money in advance on a customer order is switched off on the server. Leave it off for now: see [self-hosting](../../self-hosting.md#money-in-advance-on-customer-orders).

## New

- **Tills and opening money.** **Cash and bank > Tills** shows the cash in each shop's till and in all of them, and what happened today. Under **Cash and bank > Opening money** the Admin sets the company's start date and enters once what the tills and the bank held. Once the date is set, earlier bank and card money and goods receipts are refused. Cash of a till dated before the day that till starts is refused too. See [tills](tills.md).
- **Stock by series.** A company can keep the stock of a product apart by series (a batch, shade or lot). Tick **Stock by series** under **Settings > Company > Warehouse settings**, then **Kept by series** on the product card. Document lines of that product then take a series. It is off until you tick it. See [stock by series](series.md).
- **Goods on the way.** A company can require that the other warehouse receives a transfer. Tick **Receiving must be confirmed** under **Settings > Company > Warehouse settings**. Until the goods are received they are in no warehouse. The other steps (receive, return, write off, print) are in [goods on the way](goods-on-the-way.md).
- **The VAT status on screen.** **Settings > Company > Tax** shows whether the company is a VAT payer, and who manages the company can change it. See [VAT registration](settings.md#vat-registration).
- **Transfer differences and losses.** **Warehouse > Transfer differences and losses** lists goods that arrived short or damaged, were sent back or were written off, and goods noted as extra. It is empty until two-step transfers are on. See [transfer differences and losses](goods-on-the-way.md#transfer-differences-and-losses).
- **Invoice paper with or without tax numbers.** A company of Azerbaijan that was not a VAT payer is asked which one when it prints or previews such an invoice or credit note. See [print with or without tax numbers](sales-documents.md#print-with-or-without-tax-numbers).
- **A company that is not a VAT payer** sees no VAT on a draft invoice and an order. See [sales documents](sales-documents.md#a-company-that-is-not-a-vat-payer).
- **Prices from a file.** Download today's prices as XLSX or CSV, fill in new ones and load the file as a draft price document. See [price file](set-prices.md#price-file).
- **Product groups in the file load** (column `Qrup`). See [products](products.md#load-products-from-a-file).
- **A Selling limit column** on **Settings > Users and roles**. See [selling limit](invitations.md#selling-limit-of-a-member).

## Advances (on screen, not open yet)

- **Money on a customer order:** take it, give it back and undo a wrong entry. Posting the order's invoice uses the money. It needs a company that is not a VAT payer, and a server setting that is off by default. See [money on a customer order](sales-documents.md#money-on-a-customer-order).

## New (API only, no screen)

- **Goods for a customer order** can be sent from a warehouse to the order's warehouse, and there is a list of the orders that wait. In a company that already existed, only **Admin** has the new right `sales.order_transfer`.
- **An invoice of an order with money taken on it keeps the order's prices** when its date changes. The customer may take today's price when it is lower. The lines sold at old prices can be listed.
- **An order says what is paid, moved and sold:** none, part or full. One order also says what is left to send. The paid state needs the right to read payments. Goods returned at a raised price take only the order's price off what counts as paid.
- **Stock by series:** `GET /api/reporting/stock` and its export split a row by series with `split=true`, and `GET /api/inventory/stock` splits it too.
- **Only a company of Azerbaijan has the print form without tax numbers.** A company of another country is now refused.

Routes: [API appendix](api-appendix.md).

## Fixed

- **Times are shown on the company's clock,** not on the clock of the computer. Set the zone on **Settings > Company**.
- **A price list** can no longer be named `Kod` or `Ad`, or like another list.
- **The stock report** reads "Posting in progress" while a sale or return is still being written to the journal.
- **A connection lost before a file load was sent** no longer says that rows may be written.
- **On a phone,** each VAT rate is a card, and the default choice stays on the screen.
- **On a phone,** "Choose file" is as tall as the other buttons, and "Choose another file" is greyed while a load runs.

## Guides

- The [month-end](month-end.md) checks of cash and bank now count the opening money.
- The [feature status pages](../../user-guide/feature-status.md) cover tills, opening money and expenses.

## Not ready yet

- Advances are not open yet.
- No report on screen shows stock by series. The product card adds up each series over the warehouses, and a document line shows what its warehouse has.
- Sending goods for a customer order, what an order says is paid, moved and sold, and the list of sales at old prices have no screen.
- Money on a customer order has no printed receipt, and taking it back from an invoice has no screen. It is in no payment list or day total. The order window does not yet show which invoice used the money.
- A customer's old debt, from before you started, cannot be entered yet.
- Moving money between tills, the owner's own money and paying a supplier are not there yet.
- Goods counted on paper and typed in after a sale are not noticed by the stock count check. Save right after counting.
- A goods issue and a transfer are still dated today.
- The Azerbaijani, Ukrainian and Polish texts of this release have no native read.
