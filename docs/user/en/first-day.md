# First day: from company settings to the trial balance

One pass through the basic flow, in order, all on screen. Screen names are the English ones; the [language switch](navigation.md) shows them in Azerbaijani. This page was written from the code. Nobody has clicked through it in a browser yet. There are no screenshots of these steps yet.

**Who can do it:** the person who created the company (role **Admin**) can do every step. Start with [sign-up and sign-in](getting-started.md).

## 1. Company details and VAT

1. Open **Settings > Company**. Fill in **Name**, **Tax ID**, **Address** and **City**, and press **Save**. These are the seller details printed on documents. A logo is optional.
2. On the same page open the **Tax** tab. Tick the VAT rates the company offers, choose the default, and press **Save**.

Details: [settings](settings.md).

## 2. Chart of accounts

1. Open **Settings > Chart of accounts**.
2. In a new company the list is **empty**. The standard chart for the company's country is loaded by the first posting (on this page, the receipt in step 4).

**Do not add an account before the first posting.** Once the company has any account, the standard chart is not loaded. The accounts that postings use are then not set, and journal entries are not made. Setting them is **API only** (`PUT /api/ledger/roles/{role}`), and the missing accounts must be added by hand first. This is a known bug: GH #65.

Details: [chart of accounts](chart-of-accounts.md).

## 3. Products and partners

1. Open **Sales > Products**, press **Create**, fill in **Code**, **Name**, **Kind** (Goods), **Unit** and **VAT rate**, and press **Save**.
2. Open **Sales > Customers**, press **Create**, fill in **Name**, **Kind**, **Tax ID** (10 digits for an Azerbaijani VÖEN) and **Country**, and press **Save**.
3. If you buy from suppliers, add them under **Purchases > Suppliers**. The receipt in step 4 does not ask for a supplier.

Details: [products](products.md), [partners](partners.md).

## 4. Warehouse and stock receipt

1. Open **Warehouse > Warehouses**, press **Create**, enter **Code** and **Name**, and save.
2. Open **Warehouse > Goods receipt**. Choose the **Warehouse**.
3. On the line choose the **Product**, enter **Quantity** and **Unit cost without VAT**.
4. Press **Post** and confirm. There is no draft, and a posted receipt cannot be changed or cancelled.
5. Check **Warehouse > Stock movements**, or **Reports > Stock balances** (press **Generate**).

Details: [warehouses and stocktaking](stocktaking.md).

## 5. Sales invoice

1. Open **Sales > Sales documents** and press **Create**.
2. Choose the **Customer** and the **Warehouse**.
3. On the **Goods** tab choose the **Product**, enter **Quantity** and **Price** (without VAT: VAT is added on top).
4. Press **Save**. The invoice is a draft.

Details: [sales documents](sales-documents.md).

## 6. Post the invoice

1. Press **Post**. The question "Post the document?" appears; answer **Yes**. The invoice gets its number and can no longer be changed. Mistakes are corrected with a credit note.
2. **Print: Invoice** downloads the PDF.
3. Open **Reports > Posting failures**. It should be empty. An entry there means a document was posted but its journal entry was not made. Retrying is **API only**.

## 7. Payment

1. Open the posted invoice.
2. Press **Create based on** and choose **Payment receipt**.
3. Check the date, the method (**Bank** or **Cash**) and the amount, and press **Save**. You see "Payment recorded."
4. **Sales > Payment receipts** lists the payment. **Reports > Receivables** shows what customers still owe.

## 8. Trial balance

1. Open **Reports > Trial balance**.
2. Expected: the accounts used by the receipt, the invoice and the payment, and equal **Debit** and **Credit** totals. Entries are made shortly after posting; if they are missing, press **Generate**.

Details: [reports](reports.md#trial-balance).

## Related pages

- [not-yet-on-screen.md](not-yet-on-screen.md): what has no screen yet
