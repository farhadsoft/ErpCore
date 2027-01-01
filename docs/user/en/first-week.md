# First week in the shop: 8–14 February

A one-week trial script for a small shop owner: goods receipt, sale, payment, return, stock count. Every step was tried on a test installation on 23 December 2026, on `main` (71eedd15f). The pictures show the Azerbaijani screens, signed in as Administrator. All names and figures are made up.

> **Draft.** The Azerbaijani page has not been read by a native speaker. The dates in the pictures (23.12.2026 and 24.12.2026) are test data.

**Work in a trial company, not a real one.** This page promises nothing about legality: tax and accounting duties stay with the company, so ask your accountant if in doubt.

**Before you update to 0.1.14, enter the opening cash of each till** (Admin): **Cash and bank > Opening money and debts** ([how](tills.md#enter-the-opening-money)). From 0.1.14 a seller limited to shops cannot pay more cash out of a till than the program holds in it. In a real company, the accountant has to confirm account `000` before opening money is entered.

## 8 February, Monday: setup and goods receipt

### Once, before Monday

1. **Settings > Company**, **Tax**: this week is for a company that is not a VAT payer. Under **VAT registration**, **VAT payer** must be **No** (sign-up asks this). Then the default rate is **Not subject to VAT** (the Azerbaijani screen says **ƏDV-yə cəlb olunmayan**). In the **Company** part, enter the company's tax number (VÖEN) and save. A company that is not a VAT payer can post a sale without it.

   ![step 1](../img/first-week/0208-01-vergi.png)

   ![step 1](../img/first-week/0208-02-sirket-voen.png)

2. **Warehouse > Warehouses**: create **Mağaza 1** and **Mağaza 2** (two shops). **Code** may be left empty: the program gives it. A code you type, such as M1 or M2, is kept.

   ![step 2](../img/first-week/0208-03-anbar.png)

   ![step 2](../img/first-week/0208-04-anbarlar.png)

3. **Sales > Price lists**: nothing to create. The lists **Maya** (cost), **Satış** (the default) and **Topdan** are there from the start. Check that you see them. Only a member with `inventory.cost.read` (Admin, Accountant, Warehouse) sees **Maya**. The picture shows sample data.

   ![step 3](../img/first-week/0208-05-qiymet-siyahilari.png)

4. **Warehouse > Products**: create the product, type its **Selling price** and save. A price can also be added later with **Add price**. Tea 250 g = 10, Coffee 200 g = 15, Sugar 1 kg = 8.

   ![step 4](../img/first-week/0208-06-mehsul.png)

   ![step 4](../img/first-week/0208-07-qiymet.png)

5. **Purchases > Suppliers**: Nümunə Təchizatçı MMC. **Country** is required. If you also buy at the market, create one more supplier named "Bazar" and choose it on those receipts.

   ![step 5](../img/first-week/0208-08-techizatci.png)

6. **Sales > Customers**: a walk-in customer (Pərakəndə alıcı). **Country** is required. This plan uses a customer made by hand. To take the money as you post, use the shop's own retail buyer instead ([counter sale](counter-sale.md)).

   ![step 6](../img/first-week/0208-09-alici.png)

7. **Settings > Users and roles**: invite the seller with the **Sales** role. The seller must accept the invitation. The seller's **Sales** role can record a payment receipt and create a return. Lowering a price with no goods back, and reversing a payment, are for the Administrator or Accountant.

   ![step 7](../img/first-week/0208-10-devet.png)

### The receipt

1. **Warehouse > Goods receipt > Create**. **Warehouse**: Mağaza 1. **Supplier**: Nümunə Təchizatçı MMC. Lines (quantity × cost): Tea 20 × 6, Coffee 10 × 9, Sugar 20 × 5. Pick each product from the list.

   ![step 1](../img/first-week/0208-11-medaxil.png)

2. **A deliberate mistake:** set the quantity of tea to 0 and press **Post and close**. The document is refused.

   ![step 2](../img/first-week/0208-12-medaxil-sehv.png)

3. Set the quantity to 20 and press **Post and close**. The dialog must show **Total cost** 310.00 ₼. Press **Yes**. The document gets an MD number.

   ![step 3](../img/first-week/0208-13-medaxil-tesdiq.png)

   ![step 3](../img/first-week/0208-14-medaxil-kecirildi.png)

4. **Warehouse > Stock balances**, **Generate**. Mağaza 1: Tea 20, Coffee 10, Sugar 20.

   ![step 4](../img/first-week/0208-15-qaliqlar.png)

## 9 February, Tuesday: sale

> If you created Mağaza 1 with **Kind**: **Shop**, **Post** on a sale to this customer asks **Post a sale on credit?** instead of **Yes**. Press **Post on credit** and go on as written. This applies to every sale below. This note is taken from the code; the week was not tried again.

1. **Sales > Sales documents > Create**. Walk-in customer, Mağaza 1. Tea 4 × 10, Coffee 2 × 15. **Price** fills in from the price list **Satış**. Total 70.

   ![step 1](../img/first-week/0209-01-satis.png)

2. **Post**, **Yes**. Then **Create based on > Payment receipt**. **Method**: **Cash** is preset. With more than one active warehouse the window also asks for the **Till**: keep the shop's own. **Amount** 70. **Save**.

   ![step 2](../img/first-week/0209-02-odenis.png)

   ![step 2](../img/first-week/0209-03-odenis-alindi.png)

Post a second sale too, so the stock figures match: Sugar 5 × 8 (no picture). Leave it unpaid. (How to take a card payment: [Record a payment](sales-documents.md#record-a-payment).)

3. **A deliberate mistake:** a new sale, Coffee 20 pieces, price 15. There are only 8 in stock. As soon as you type the quantity, the line says **8 Piece left, 20 Piece asked.** Press **Post**: no window opens and the sale is not posted. This is the version after 0.1.16. The picture below shows the earlier screen, where the refusal appears in a window.

   ![step 3](../img/first-week/0209-04-anbarda-catmir.png)

4. Close the document without saving it. **Stock balances**: Tea 16, Coffee 8, Sugar 15.

   ![step 4](../img/first-week/0209-05-qaliqlar.png)

## 10 February, Wednesday: sale and return

1. Sale: Tea 2 × 10, post it, payment **Cash** 20. Under the document it says **Paid in full**.

   ![step 1](../img/first-week/0210-01-tam-odenilib.png)

2. Open the 70 AZN sales invoice of 9 February: **Create based on > Return (credit note)**. Tea, **Quantity returned** 1. **Save**, **Post**, **Yes**. The return gets a KOR number.

   ![step 2](../img/first-week/0210-02-qaytarma.png)

   ![step 2](../img/first-week/0210-03-kredit-qaimesi.png)

3. On the 70 AZN invoice you now see **To give back to the buyer: 10.00 ₼**.

   ![step 3](../img/first-week/0210-04-qaytarilmali.png)

4. **Stock balances**: Tea 15.

   ![step 4](../img/first-week/0210-05-qaliqlar.png)

The steps here do not give the 10.00 back. How to do it: [Give money back](sales-documents.md#give-money-back). The money of one day: [Day total](sales-documents.md#day-total).

## 13 February, Saturday: last sale and stock count

1. Sale: Coffee 1 × 15, post it, payment **Cash** 15. **Paid in full**.

   ![step 1](../img/first-week/0213-01-satis.png)

2. **Warehouse > Stocktaking > Create**, Mağaza 1. **Counted quantity**: Tea 15, Coffee 7, Sugar 14. **A deliberate mistake:** type -1 for sugar and press **Post**. The document is refused.

   ![step 2](../img/first-week/0213-02-say-sehv.png)

3. Type 14, **Post**, **Yes**. Sugar: **Expected** 15, **Difference** −1. Tea and Coffee: **Difference** 0.

   ![step 3](../img/first-week/0213-03-say.png)

4. **Stock balances**: Sugar 14. The journal records this shortage too: debit 731, credit 205.

   ![step 4](../img/first-week/0213-04-qaliqlar.png)

The money of one day is under [Day total](sales-documents.md#day-total). What is in each till: [tills](tills.md).

## Checklist to print

Tick each line on paper. "Screen" says whether the step can be done by clicking. Read from the menus in `main` (585ce17ba); not clicked in a browser. The 11 February line was read from `main` after PR #1354 (b9638c76). Stock at a chosen price (14 February) has no screen: skip that line.

| Done | Day | Step | Screen | Where |
|---|---|---|---|---|
| ☐ | 8 Feb | VAT status, company and tax number | Yes | Settings > Company, Tax |
| ☐ | 8 Feb | Two warehouses | Yes | Warehouse > Warehouses |
| ☐ | 8 Feb | Opening cash of each till (before you update to 0.1.14) | Yes | Cash and bank > Opening money and debts |
| ☐ | 8 Feb | Check the price lists | Yes | Sales > Price lists |
| ☐ | 8 Feb | Product with its price | Yes | Warehouse > Products |
| ☐ | 8 Feb | Supplier, customer | Yes | Purchases > Suppliers, Sales > Customers |
| ☐ | 8 Feb | Invite the seller | Yes | Settings > Users and roles |
| ☐ | 8 Feb | Goods receipt, stock balances | Yes | Warehouse > Goods receipt, Stock balances |
| ☐ | 9 Feb | Sale, post it, payment receipt | Yes | Sales > Sales documents, Create based on |
| ☐ | 9 Feb | Refused sale (not enough stock) | Yes | Sales > Sales documents |
| ☐ | 10 Feb | Sale and return (credit note) | Yes | Sales > Sales documents, Create based on |
| ☐ | 10 Feb | Extra, not a step of the script: give the 10.00 back to the buyer | Yes | Sales > Sales documents ([give money back](sales-documents.md#give-money-back)) |
| ☐ | 11 Feb | What we owe, paying the supplier | Yes | Purchases > Reports > Whom we owe ([paying a supplier](supplier-payments.md)); not for a VAT payer |
| ☐ | 12 Feb | Expense | Yes | Cash and bank > Expenses |
| ☐ | 12 Feb | What is in each till | Yes | Cash and bank > Tills |
| ☐ | 13 Feb | Last sale | Yes | Sales > Sales documents |
| ☐ | 13 Feb | Stock count | Yes | Warehouse > Stocktaking |
| ☐ | 14 Feb | Stock at a chosen price | **No** | the stock report shows cost only |
| ☐ | 14 Feb | Other reports (sales by product, trial balance, day total) | Yes | Reports; Sales > Payment receipts, Day total |

Not in the script but on screen now: money taken on a customer order, and Paid / Moved / Sold on the order list ([sales documents](sales-documents.md)); sales at an old price; opening money; send goods of an order to its shop. Moving money between tills and the bank, and the owner's money, are under **Cash and bank > Tills** ([tills](tills.md#move-money)).

## Steps without a screen yet

This step has no screen yet, so skip it in the trial:

- **14 February, reports:** stock at a chosen price.

The list of functions without a screen: [Not yet on screen](not-yet-on-screen.md).

## Good to know

- The pictures are Administrator screens.
