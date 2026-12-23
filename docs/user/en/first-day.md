# First day with ErpCore

One page for a new shop owner: from sign-up to the first posted invoice, the payment and the debt. Every step was tried in a browser on a demo installation built from the current code on 22 December 2026. The screenshots show the Azerbaijani interface. The shop and the people are invented.

**Who can do it:** the person who creates the company. That person gets the **Admin** role.

**What you end with:** 100 packs of tea in stock, one invoice for 29.50 AZN, 20.00 AZN paid in cash, 9.50 AZN still owed.

## 1. Sign up and sign in

1. Open `/Account/SignUp`.
2. Fill in **Company name**, **Country** (`AZ`), **Base currency** (`AZN`), **Tax ID** (optional), your email and a password of 12 to 128 characters with an upper-case and a lower-case Latin letter, a digit and a symbol.

   > **The app does not help yet:** the password field says only "at least 12 characters". The other rules appear after a weak password is refused.

3. Press **Create account**.

   ![Sign-up form](../img/first-day/01-signup.png)

4. You see "Check your email". The link in the email works for 24 hours.

   ![Check your email](../img/first-day/02-check-email.png)

5. Open the link, then press **Sign in**.

> **The app does not help yet:** after the first sign-in it opens in the language you have just picked at the foot of the account pages (same browser, within a day); if you picked none, in your browser's language (Azerbaijani or English, otherwise English). For Azerbaijani, press **AZ** at the top right.

If you run ErpCore yourself and no email arrives, see [self-hosting](../../self-hosting.md): the server needs a mail server.

## 2. Company data

1. Press **Settings**, then **Company** in the left menu. Settings opens on Studio first.
2. Fill in **Name**, **Tax ID**, **Phone**, **Address** and **City**. Fill in both **Address** and **City**.
3. Press **Save**. These are the seller details printed on documents.

   ![Company data](../img/first-day/03-company.png)

## 3. VAT rate

1. On the same screen open the **Tax** tab.
2. All rates are ticked as **Offered**. A new company has no default. Choose **VAT 18%** as **Default** (or the rate you use).
3. Press **Save**.

   ![VAT rates](../img/first-day/04-vat.png)

## 4. Warehouse

1. Open **Warehouse > Warehouses** and create a new one with the **Insert** key.
2. Enter **Code** (`MAG`) and **Name**.
3. Press **Save**.

   ![Warehouse](../img/first-day/05-warehouse.png)

## 5. First product and its price

1. Open **Warehouse > Products** and press **Create** (**Insert** key).
2. Enter **Name** and **Code**. Choose **Kind** (Goods), **Unit** and **VAT rate**.
3. Press **Save**.

   ![Product](../img/first-day/06-product.png)

4. To store the selling price, create a price list first: open **Sales > Price lists** and press **Create the standard price lists**. It creates **Satış** (the default) and **Topdan**.
5. Open the product again. In the **Prices** block press **Add price**, type the price without VAT and press **Save**. Details: [set prices](set-prices.md).

> **The app does not help yet:** a sale does not take the price from the list. You type the price on the invoice too (step 8).

## 6. Opening stock: goods receipt

**Before this step: do not add any account in the chart of accounts.** See [the warning below](#before-the-first-posting-do-not-add-accounts).

1. Open **Warehouse > Goods receipt** and press **Create**. An empty receipt opens.
2. Choose the **Warehouse**: type part of its name and click it in the list.
3. On the line choose the **Product**. Enter **Quantity** (100) and **Unit cost without VAT** (3).

4. Press **Post**. Answer **Yes** to "Post the document?".

   ![Confirmation](../img/first-day/09-post-confirm.png)

   After posting the form looks like this:

   ![Goods receipt](../img/first-day/08-receipt.png)

The receipt has no draft. After posting it cannot be changed.

> **The app does not help yet:** there is no opening-balance document. A goods receipt books the value as money you owe suppliers: here 300.00 AZN on account 531. No screen clears it, because purchase invoices and supplier payments are not built. A stock count changes stock but writes nothing to the accounts. Tell your accountant before you enter real opening stock.

## 7. Customer

1. Open **Sales > Customers** and press **Create**.
2. Enter **Name**. Choose **Kind** (Individual) and **Country**.
3. Press **Save**.

   ![Customer](../img/first-day/10-customer.png)

## 8. Invoice

1. Open **Sales > Sales documents** and press **Create**.
2. Choose the **Customer** and the **Warehouse**.
3. On the line choose the **Product**. Enter **Quantity** (5) and **Price** (5, without VAT).
4. Check the totals: 25.00 + VAT 4.50 = 29.50.

   ![Draft invoice](../img/first-day/11-invoice.png)

5. Press **Post** and answer **Yes**. The invoice gets a number. Correct a mistake with a credit note.

   ![Posted invoice](../img/first-day/12-posted.png)

## 9. Payment

1. On the posted invoice press **Create based on**, then **Payment receipt**.
2. Choose **Method** (**Cash** or **Bank**) and enter the amount (20).
3. Press **Save**.

   ![Payment](../img/first-day/13-payment.png)

> **The app does not help yet:** a saved payment cannot be edited or cancelled. Check the amount first.

## 10. Where to see the debt

1. Open **Reports > Receivables**.
2. The customer owes 9.50 AZN.

   ![Receivables](../img/first-day/14-debt.png)

> **The app does not help yet:** the customer card does not show the debt. Use this report.

## 11. Check the accounts

1. Open **Reports > Posting failures**. It should be empty. There is no retry screen for an entry listed there.
2. Open **Reports > Trial balance** and press **Generate**. **Debit** and **Credit** totals must be equal. In this example both are 364.50.

> **The app does not help yet:** the account names in the reports are in English, also in the Azerbaijani interface.

## Before the first posting: do not add accounts

A new company has an empty chart of accounts. The standard chart for your country is loaded by the first posting (step 6). If you add an account before that, the standard chart is not loaded and journal entries are not made. This is a known bug. See [chart of accounts](chart-of-accounts.md).

## More

- [Settings](settings.md), [products](products.md), [partners](partners.md), [warehouses](stocktaking.md), [sales documents](sales-documents.md), [reports](reports.md)
- [Not yet on screen](not-yet-on-screen.md)
