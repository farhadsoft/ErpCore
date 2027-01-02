# Moving from an old program

For a shop that already trades and keeps its records in another program or in a spreadsheet. One order, from the first file to the first sale at the counter. For version 0.1.17 or newer.

> The whole path was walked once on a running screen, from sign-up to the first sale: in Azerbaijani, on a computer, for an Azerbaijani company that pays no VAT and has one shop, with made-up files. Not walked: a phone, a VAT payer, another country, several shops, CSV files, a large file, the supplier file, printing, the filled stock template and a real export from an old program.

## What moves

| What | How it gets into ErpCore | Step |
|---|---|---|
| Products | a file | 3 |
| Selling and cost prices | a file | 4 |
| Customers | a file | 5 |
| Suppliers | a file | 6 |
| Stock and its cost | a file | 9 |
| What customers and suppliers owe or are owed | a file | 10 |
| Cash in the tills and money in the bank | typed by hand | 11 |

Past invoices, receipts and payments do not move. Keep the old program, or a copy of its records, to look them up. Barcodes have no screen yet ([not yet on screen](not-yet-on-screen.md)).

## Read this before you start

- **Who:** the person who creates the company. That person is the **Admin** and can do every step here.
- **Countries:** opening stock works only for a company in Azerbaijan or Ukraine. A company in Poland or Germany can add products, but cannot load its stock yet, so this path is not complete for it. A company in any other country cannot add products yet, so this path is not for it.
- **Debts:** customers' old debts work only for a company in Azerbaijan or Ukraine that does not pay VAT. A VAT payer cannot enter debts to suppliers either. See [step 10](#10-old-debts).
- **Customers' advances:** money that a customer paid in advance, in your old program, for goods still to come is entered in the block **Customers' advances** ([how](old-debts.md#advances-customers-paid-before-you-started)). Your accountant has to confirm its accounts first, so if you have such advances, do not start on real figures before that.
- **Accountant:** opening stock, old debts and opening money are booked against account `000`, which still waits for the accountant's confirmation. Do not enter real company data with them before that.
- **Real data:** read [before you enter real data](before-real-data.md) first: your own server, who has access, backups and registration.
- **Files:** `.xlsx` (the first sheet) or UTF-8 `.csv`, at most 2 MB. Products, customers, suppliers, stock and debt files hold up to 2,000 rows each. A price file holds up to 5,000 products and 20,000 prices. In a spreadsheet, format codes and tax IDs as text, so that leading zeros stay. Write amounts without a thousands mark: `1250` or `1250,40`.
- **Look at your export in the check:** the column names are looked for in the first 10 rows, a title above them and a total row are not loaded, and the check shows which rows were left out. A subtotal with the name of a group is not recognised: delete it from the file.
- **Your old program's columns:** you often do not have to rename them. Where ErpCore does not know a column, it asks [which column is which](products.md#which-column-is-which). Choose **Not loaded** for a column you do not need. So one export from the old program can serve steps 3 and 4. What you choose is [remembered for the company](products.md#which-column-is-which): the next file of the same kind with the same column names is read the same way.
- **The debt files** ask the same question. The amount and a name or tax ID are needed. A balance column (**Saldo**) is read as the debt only when you choose it.
- Every file is checked first. Nothing is written until you press **Load**.

**Do not record receipts, sales or payments in ErpCore before your first day.** A record dated earlier can block the start date (step 8).

## A. Some days before: the lists

### 1. Sign up and set the VAT

1. Sign up and sign in: [getting started](getting-started.md). Choose your **Country** and **Base currency**, and answer **Does the company pay VAT?**
2. Open **Settings > Company**, the **Tax** tab. If the company pays VAT, check the default VAT rate and press **Save**. An Azerbaijani company already has 18% as the default. In Ukraine, Poland or Germany there is none yet: choose one, or product rows that name no rate are refused.

Do this before the product file. Product rates do not change by themselves later.

### 2. Make your shop

1. Open **Warehouse > Warehouses** and create a warehouse with **Kind**: **Shop**.
2. Press **Save**.

**Expected:** the shop gets its **Retail buyer** by itself. The counter sale uses it.

With several shops, each has its own first day and its own opening stock. See [several shops and warehouses](several-shops.md).

### 3. Load the products

1. Open **Sales > Products** and press **Load from file**.
2. Use your export, or press **Template (XLSX)** and fill it. Every row needs a **Code**. Goods kept by series: switch **Stock by series** on first (see [Stock by series](series.md#switch-it-on-for-the-company)) and fill in the column **Kept by series** now, because a later file does not change a product that is there.
3. Press **Choose file**. Answer the column questions if they open.
4. Correct every **Bad** row in the file and choose it again.
5. Press **Load** and confirm.

**Expected:** each row shows **Created**, **Skipped** or **Failed**. Groups named in the file are created. An existing product is never changed. Prices are not loaded here. Details: [load products from a file](products.md#load-products-from-a-file).

### 4. Load the prices

1. Open **Sales > Price setting** and press **Load from file**.
2. The file needs `Kod` (the product code) and one column for each price type. In Azerbaijan the types are **Maya** (cost), **Satış** (selling) and **Topdan** (wholesale). In other countries they are **Cost**, **Sales** and **Wholesale**. Other column names are fine: the window asks which is which.
3. Press **Load**. A draft document opens.
4. Check the draft, then **post** it.

**Expected:** the prices count from today. **No price changes until you post.** Load the selling price and the cost price: the cost price then fills in your stock file in step 9.

- **If you pay VAT,** prices are without VAT. Divide a shelf price with 18% VAT by 1.18 (up to 4 decimals): 1.40 becomes 1.1864. Do not write a price with exactly 3 decimals, it can be refused: write 1.1860, not 1.186. If you do not pay VAT, load the shelf price as it is.
- Write `1200` or `1,20`, not `1,200` or `1.200`.
- Loading the same file twice makes two drafts. Delete one.

Details: [price file](set-prices.md#price-file).

### 5. Load the customers

1. Open **Sales > Customers** and press **Load from file**.
2. Use your export or the **Template (XLSX)**.
3. Press **Choose file**. An address or a debt column is already set to **Not loaded**: this file does not load them.
4. Press **Load** and confirm.

**Expected:** each row shows **Created**, **Role added**, **Skipped** or **Failed**. Load every customer who owes you money: step 10 needs them. Details: [load customers from a file](partners.md#load-customers-from-a-file).

### 6. Load the suppliers

1. Open **Purchases > Suppliers** and press **Load from file**.
2. Use your export or the **Template (XLSX)**.
3. Press **Choose file**. What you owe them is not loaded here (step 10): choose **Not loaded** for a debt column.
4. Press **Load** and confirm.

**Expected:** each row shows **Created**, **Role added**, **Skipped** or **Failed**. Load every supplier you owe money: step 10 needs them. If two suppliers share a name, the debt file needs their tax IDs. A few suppliers can also be typed with **Create**. Details: [load suppliers from a file](partners.md#load-suppliers-from-a-file).

## B. The first day: money and stock

Pick your first day in ErpCore. **The evening before,** close the old program and:

### 7. Count and collect

1. Count the stock in the shop.
2. Count the cash in each till.
3. Get the bank balance at the start of the first day, from the bank statement.
4. Write down who owes you, and whom you owe, with the amounts.

Do the next steps on the first day, **before the first sale**.

### 8. Set the start date

1. Open **Cash and bank > Opening money and debts**.
2. Choose your first day as the **Start date** and press **Save**.

**Expected:** the date is saved. It cannot be in the future: enter a later day on that day, or choose a day up to today. The blocks for old debts appear after this.

### 9. Load the opening stock

A company in Poland or Germany cannot do this step yet.

1. Open **Warehouse > Documents > Opening stock** and press **Load from file**.
2. With more than one warehouse, choose the warehouse first. Press **Download the filled template (products: n)**. It has a row for every active product of the kind Goods (services are left out), with the cost from your cost prices. With more than 2,000 products there is one button for each file, and each file is loaded on its own.
3. Type the counted quantities, and any cost that is empty. Every row you load needs a cost above zero, without VAT. If you pay no VAT, type the price you paid.
4. Type the **Date**: your first day.
5. Press **Choose file** and read the check. Compare the quantities and the total cost with your old records.
6. Press **Load** and confirm.

**Expected:** the screen lists the documents made, with their numbers. Details: [load from a file](opening-stock.md#load-from-a-file).

**Your old stock report instead of the template.** It can be loaded too, if it has the product code, the quantity and the cost of one unit: without VAT, or, if you pay no VAT, the price you paid.

1. Type the **Date**, press **Choose file**, and in the column question say which column is which.
2. A warehouse column must hold the warehouse **code** or **name** from ErpCore (a code wins over a name). If your report names the shop another way, set that column to **Not loaded** and choose the warehouse under the table. This fits a report about one warehouse.
3. Press **Check (rows: n)**.

If the rows say “No active warehouse has this code or name.”:

- Write one of the codes the message lists in the file and choose the file again.
- Or press **Change columns** and choose **Not loaded** as in step 2.
- If the file writes one unknown warehouse word and the company has one active warehouse, the screen offers **Use … for all rows**. Press it.

If two warehouses have the same name, write the code instead.

### 10. Old debts

Who can record them:

- **Customers' debts:** a company in Azerbaijan or Ukraine that does not pay VAT.
- **Debts to suppliers:** a company that does not pay VAT, also in Poland or Germany.

If your company cannot, skip that part. Follow those debts outside ErpCore and ask your accountant. Do not enter an old unpaid invoice as a new invoice: that records a new sale.

**What customers owe you**

1. Open **Cash and bank > Opening money and debts**, block **What customers owe us**.
2. Press **Load customers' debts from a file**, then **Download the template**.
3. Fill one row for each debt: the customer's name or tax ID and the amount. Write the old document's number and date together, or leave both empty. The date is before your first day, and not before 2000. A row without both is the customer's whole debt. Your own list loads too: the program asks about a column it does not know, and leaves out the total row and says so.
4. Press **Choose file**, correct any faults, then press **Load** and confirm.
5. Compare the total with the old program.

Details: [load debts from a file](old-debts.md#load-debts-from-a-file).

**What you owe suppliers**

1. In the block **What we owe suppliers** press **Load debts to suppliers from a file**.
2. Fill the supplier's name or tax ID and the amount. Your own list loads too: the program asks about a column it does not know, and leaves out the total row and says so. Keep all rows of one supplier in one file: they are added up into one debt.
3. Choose the file, then load it.

Details: [opening debts to suppliers](supplier-payments.md#opening-debts-to-suppliers).

### 11. Enter the money

1. On **Cash and bank > Opening money and debts**, type the cash for each till. Under **Counts from** choose your first day. The figure is the cash before the first sale.
2. For the **Bank** type the bank balance.
3. Press **Save** next to each figure, check what the program shows back and press **Save** again.

Details: [enter the opening money](tills.md#enter-the-opening-money).

### 12. Check before you sell

1. Open **Reports > Posting failures**. It should be empty.
2. Open **Reports > Trial balance** and press **Generate**. **Debit** and **Credit** totals must be equal.
3. Compare the stock and the debt totals once more with the old program.

### 13. Make the first sale

1. Open **Sales > Sales documents** and press **Create**.
2. Choose the **Warehouse**, your shop. The **Customer** fills in with the retail buyer.
3. Add the goods. Each shows its price and the stock in the shop.
4. Press **Post**. The **Payment receipt** window opens.
5. Choose **Method** (**Cash**, **Card** or **Bank**) and press **Post and record payment**.

**Expected:** the invoice is posted and paid, the goods leave the shop's stock, and the money is in the till or the bank. Details: [counter sale](counter-sale.md#sell-at-the-counter).

From now on, record everything in ErpCore only.

## Sources

- File loads: `src/Modules/Metadata/ErpCore.Modules.Metadata/Application/Import/ImportProfile.cs` (products, customers and suppliers), `.../Endpoints/RecordImportEndpoints.cs`, `src/Modules/Catalog/ErpCore.Modules.Catalog/Endpoints/PriceFileEndpoints.cs`, `.../Application/PriceFileReader.cs`, `src/Modules/Inventory/ErpCore.Modules.Inventory/Endpoints/OpeningStockImportEndpoints.cs`, `.../Infrastructure/OpeningStockRules.cs`, `src/Modules/Payments/ErpCore.Modules.Payments/Application/DebtFile/`
- Start date, debts and money: `src/Web/erpcore-web/src/tills/OpeningMoney.tsx`; `src/Modules/Inventory/ErpCore.Modules.Inventory/Infrastructure/StockPostingService.cs` (no goods receipt before the start date)
- Title and total rows: `src/Kernel/ErpCore.Infrastructure/Import/ImportTable.cs`, `ImportTotals.cs`. Columns set to Not loaded and choices asked again: `src/Web/erpcore-web/src/import/match.ts`. Warehouse for all rows: `src/Web/erpcore-web/src/inventory/OpeningFile.tsx`. Debt file column names: `src/Modules/Payments/ErpCore.Modules.Payments/Application/DebtFile/DebtFileReader.cs`
- Warehouse code or name in the file: `src/Modules/Inventory/ErpCore.Modules.Inventory/Application/OpeningFile/OpeningFileReader.cs` (`ResolveWarehouse`), `src/Web/erpcore-web/src/inventory/OpeningFile.tsx`. This part is written from the code, not checked on screen.
- Screen walk: `main` 27be7922f
- Screen names: `src/Web/erpcore-web/src/locales/en.json`
