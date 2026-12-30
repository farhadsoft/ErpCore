# First day with ErpCore

One page for a new shop owner: from sign-up to the first posted invoice, the payment and the debt. Every step was tried in a browser on a demo installation built from the current code on 22 December 2026. The shop and the people are invented.

The **Where people stop** notes were added on 27 December from the code.

**A new shop mostly stops in four places.** Decide and prepare before you start:

1. Do you pay VAT? (step 3)
2. Your first warehouse is offered as a **Shop**. For a store room, choose **Kind**: **Warehouse**. (step 4)
3. A VAT payer's prices are entered without VAT. (step 5)
4. Opening stock is not accepted without a cost. (step 6)

**Before you start:** ErpCore must be running on your computer. On Windows, start Docker Desktop first and follow [On Windows](../../self-hosting.md#on-windows).

**Who can do it:** the person who creates the company. That person gets the **Admin** role.

**What you end with:** 100 packs of tea in stock, one invoice for 29.50 AZN, 20.00 AZN paid in cash, 9.50 AZN still owed.

## 1. Sign up and sign in

1. Open `/Account/SignUp`.
2. Fill in **Company name**, **Country** (Azerbaijan) and **Base currency** (`AZN`) from the lists, answer **Does the company pay VAT?**, then fill **Tax ID** (required if it pays), your first and last name, your email and a password of 12 to 128 characters with an upper-case and a lower-case Latin letter, a digit and a symbol.

3. Press **Create account**.

   ![Sign-up form](../img/en/first-day/01-signup.png)

4. You see "Check your email". The link in the email works for 24 hours.

   ![Check your email](../img/en/first-day/02-check-email.png)

5. Open the link, then press **Sign in**.

> **The app does not help yet:** after the first sign-in it opens in the language you have just picked at the foot of the account pages (same browser, within a day); if you picked none, in your browser's language (Azerbaijani or English, otherwise English). For Azerbaijani, press **AZ** at the top right.

If you run ErpCore yourself and no email arrives, see [self-hosting](../../self-hosting.md): the server needs a mail server. Before you enter real data, read [this page](before-real-data.md).

## 2. Company data

1. Press **Settings**, then **Company** in the left menu. Settings opens on Studio first.
2. Fill in **Name**, **Tax ID**, **Phone**, **Address** and **City**. Fill in both **Address** and **City**.
3. Press **Save**. These are the seller details printed on documents.

   ![Company data](../img/en/first-day/03-company.png)

## 3. Do you pay VAT, and the rate

You answered **Does the company pay VAT?** at sign-up. Check it **before** the product file and the first sale: product rates do not change by themselves later.

1. On the same screen open the **Tax** tab.
2. **If you answered No:** the company is recorded as not a VAT payer from the beginning. The default rate is "not subject to VAT", the price is what the buyer pays, and a sale posts without a Tax ID. Go to step 4 (Warehouse).
3. **If you answered Yes:** the **Tax ID** must not be empty (sign-up asks for it). Without it an invoice cannot be posted, and a cashier cannot fix that.
4. All rates are ticked as **Offered**. An Azerbaijani company already has **ƏDV 18%** (VAT 18%) as **Default**: keep it, or choose the rate you use. A company in Poland, Ukraine or Germany has no default yet: choose one. The rate names are Azerbaijani data, also in the English interface. With no default, the rows of a product file that name no rate are refused. Other countries have no VAT rates yet, so their companies cannot add products.
5. Press **Save**.

   ![VAT rates](../img/en/first-day/04-vat.png)

## 4. Warehouse

1. Open **Warehouse > Warehouses** and create a new one with the **Insert** key.
2. Enter **Code** (`MAG`) and **Name** (`Shop warehouse` in the picture).
3. While the company has no shop, **Kind** is already **Shop**. For a store room, choose **Warehouse**.
4. Press **Save**.

> A shop gets its **retail buyer** by itself when you save it. **Post** on an invoice to that buyer opens the payment window. In that shop, **Post** on an invoice to a customer you made by hand asks **Post a sale on credit?** ([counter sale](counter-sale.md)).

   ![Warehouse](../img/en/first-day/05-warehouse.png)

## 5. First product and its price

1. Open **Warehouse > Products** and press **Create** (**Insert** key).
2. Enter **Name** (`Green tea 100 g`) and **Code** (`TEA-001`). Choose **Kind** (Goods), **Unit** (Piece) and **VAT rate** (ƏDV 18%).
3. Press **Save**.

   ![Product](../img/en/first-day/06-product.png)

4. To store the selling price, open the saved product and in the **Prices** block press **Add price**.
5. Choose the price list **Satış**, type **5** as the price (without VAT) and press **Save**. The lists **Maya** (cost), **Satış** and **Topdan** are there from the start. Details: [set prices](set-prices.md).

> **Where people stop:** a VAT payer's prices are stored **without VAT**, also when you load them from a file. If you type the shelf price 1.40, the buyer pays 1.65. Divide the shelf price by 1.18 (for 18%, up to 4 decimals): 1.40 → 1.1864. Because of rounding, an invoice total can differ by small change. If you do not pay VAT, type the shelf price as it is.

The invoice in step 8 takes this price from the list **Satış** when you choose the product.

## 6. Opening stock: goods receipt

> **Where people stop:** opening stock (typed or from a file) needs a **unit cost** greater than zero, without VAT, for every item. Rows without a cost are refused. Collect your purchase prices before you load it; if you do not know one, agree it with your accountant. If you pay no VAT, the screen and the template ask for **Unit price (what you paid)**: enter the price you paid.

> **Goods you already had before ErpCore:** enter them with the **opening stock** document, or load them from a file, on the warehouse's first day and before selling. A typed document must come **before** the first receipt, issue or count of its products there. See [opening stock](opening-stock.md). This step uses a goods receipt only to show the screens.

1. A receipt asks who the goods came from, so create a supplier first. Open **Purchases > Suppliers**, press **Create**, enter **Name** (`Tea Trade LLC`), choose **Country** and press **Save**.
2. Open **Warehouse > Goods receipt** and press **Create**. An empty receipt opens.

   The app uses the name you gave at sign-up. If your account has none, it may ask **Your name** at your first document: enter your first and last name and press **Save**, or press **Later**, and the part of your email before `@` is then used. The pictures were taken after **Later**, so **Employee** reads `owner`.

3. Choose the **Warehouse**: type part of its name and click it in the list. Choose the **Supplier** the same way.
4. On the line choose the **Product**. Enter **Quantity** (100) and **Unit cost without VAT** (3).

5. Press **Post**. Answer **Yes** to "Post the document?".

   ![Confirmation](../img/en/first-day/09-post-confirm.png)

   After posting the form looks like this (the picture is from before the **Supplier** box was added):

   ![Goods receipt](../img/en/first-day/08-receipt.png)

You can press **Save** and post the receipt later. After posting it cannot be changed.

> **Use the opening stock document, not a receipt:** a goods receipt books the value as money you owe suppliers: here 300.00 AZN on account 531. If your company pays no VAT, it shows in **Whom we owe** until you pay it ([paying a supplier](supplier-payments.md)); a VAT payer cannot use **Whom we owe** yet. The opening stock document ([opening stock](opening-stock.md)) books the value against account 000 instead. A stock count is no way round: it books the surplus as income. Tell your accountant before you enter real opening stock.

## 7. Customer

1. Open **Sales > Customers** and press **Create**.
2. Enter **Name** (`Kamran Aliyev` in the picture). Choose **Kind** (Individual) and **Country**.
3. Press **Save**.

   ![Customer](../img/en/first-day/10-customer.png)

## 8. Invoice

1. Open **Sales > Sales documents** and press **Create**.
2. Choose the **Customer** and the **Warehouse**. If you chose **Kind**: **Shop**, the **Customer** box may already hold the retail buyer; this example is a sale on debt, so choose the customer from step 7.
3. On the line choose the **Product**. Enter **Quantity** (5). **Price** fills in from the list **Satış** (5, without VAT).
4. Check the totals: 25.00 + VAT 4.50 = 29.50.

   ![Draft invoice](../img/en/first-day/11-invoice.png)

5. Press **Post**. In a shop the question is **Post a sale on credit?**: press **Post on credit**, because step 9 records the payment. In another warehouse answer **Yes**. The invoice gets a number. Correct a mistake with a credit note.

   ![Posted invoice](../img/en/first-day/12-posted.png)

## 9. Payment

1. On the posted invoice press **Create based on**, then **Payment receipt**.
2. Choose **Method** (**Cash**, **Card** or **Bank**) and enter the amount (20).
3. Press **Save**.

   ![Payment](../img/en/first-day/13-payment.png)

> **Check the amount first:** a saved payment cannot be edited. Admin and Accountant can take a wrong one back with **Reverse** ([Reverse a record entered by mistake](sales-documents.md#reverse-a-record-entered-by-mistake)). Do not correct it with **Give money back**: that records money really given to the buyer.

## 10. Where to see the debt

1. Open **Reports > Receivables**.
2. The customer owes 9.50 AZN.

   ![Receivables](../img/en/first-day/14-debt.png)

> The customer card shows the debt too, as **The customer owes**, to a member who may see payments.

## 11. Check the accounts

1. Open **Reports > Posting failures**. It should be empty. For an entry listed there, fix the cause and choose **Retry all**.
2. Open **Reports > Trial balance** and press **Generate**. **Debit** and **Credit** totals must be equal. In this example both are 364.50.

The account names are those of the [chart of accounts](chart-of-accounts.md): for a company in Azerbaijan they are in Azerbaijani, also in the English interface.

## More

- [Settings](settings.md), [products](products.md), [partners](partners.md), [warehouses](stocktaking.md), [sales documents](sales-documents.md), [reports](reports.md)
- [Not yet on screen](not-yet-on-screen.md)
