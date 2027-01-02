# Set prices

## Purpose

Where a product's price is entered, and which price a sale takes.

## The short answer

- One price for one product: enter it on the **product card**, in the **Prices** block.
- Many products or price lists at once: use a [Price setting](#price-setting) document.
- A sales order or invoice takes the price from the chosen price list when you choose a product ([price list on an order or invoice](sales-documents.md#price-list-on-an-order-or-invoice)). Only an Admin, a member with the **Price editor** role or a member with a selling limit can type over it.

## Prerequisites

- A saved product ([products](products.md)).
- To save a price on the card, or to post a price document, you need `catalog.prices.post` (starter role Admin only). The Accountant, Warehouse and Sales roles can read prices but the server refuses their changes. A price cannot start before today (the company's date) unless the company allows past dates.

## Price lists

1. Open **Sales > Price lists**.
2. The list shows each price list's **Name** and **Currency**.

   ![](../img/set-prices/03-price-lists.png)

A price list is in the company's base currency, and its prices are without VAT. In a company that is not a VAT payer no VAT is added: a price is what the buyer pays.

Every company has three standard lists. Their names do not change with the language of the screen. A company in Azerbaijan gets the names below. A company in any other country gets **Cost**, **Sales** and **Wholesale**; if it was created before this change, it keeps the names it has.

| List | For | Who sees it |
|---|---|---|
| **Maya** | Cost prices | Only members with `inventory.cost.read` (starter roles Admin, Accountant, Warehouse). It can never be used on a sales order or invoice |
| **Satış** | Selling prices | Everyone who sees prices |
| **Topdan** | Wholesale prices | Everyone who sees prices |

**Add price** selects the default list first. That is **Satış**, unless your company already had a default list of its own.

If your company is in Azerbaijan and had a default list named **Maya** before this version, it stays an ordinary list that everyone sees, and a separate list for cost is added as **Maya 2** (one added by an earlier version may also be named **Maya**). Ask your Admin to move cost prices to the new one.

### Create a price list

Needs `catalog.prices.post` (starter role Admin); without it the screen only shows the lists.

Press **Create** (Ins), type the name (up to 100 characters), tick **Default list** if **Add price** should select it first, then **Save**.

Each list needs its own name; a difference of capital letters only is not enough. **Kod** and **Ad** are not allowed, because the price file has columns with these names.

A list cannot be renamed or deleted.

## Add a price

1. Open **Sales > Products** (also under **Purchases** and **Warehouse**).
2. Open the product (double-click it, or select it and press F2). A new product must be saved first: "Save the product first to add a price."
3. In the **Prices** block press **Add price** (Ins).

   ![](../img/set-prices/01-product-prices.png)
4. Choose the **Price list**.
5. Type the **Price**, without VAT. It can have up to 4 decimals and cannot be negative.
6. Set **Valid from**. Today's date by your company's time zone is filled in.
7. Press **Save**.

   ![](../img/set-prices/02-add-price.png)

## What the card shows

- For each price list, the one price in force **today**: price, currency and start date.
- A price with a later start date is saved, but the card shows it only from that date.
- To change a price, add a new one with a new date. The price with the latest start date that is not after today counts.
- Saving again for the same list and the same date replaces a price that was set on the card. A price that a posted [Price setting](#price-setting) document set is not replaced: the message names the document, and you unpost it first.
- There is no button to delete a price. Unposting a [Price setting](#price-setting) document removes the prices it wrote.

### Price history

Under the prices, **Price history** lists every price the product was given, the newest start date first: the start date, **Posted at**, the document (press its number to open it) or **Product card**, the price in each price list, and **Posted by**.

- **in force** stands under the price that counts today.
- An unposted document stays in the list, greyed and marked **Cancelled**.
- A card price set before this version has no time and no person, and only the last price of each start date is known. The history of cost prices needs `inventory.cost.read`.

## Price setting

A Price setting document sets new prices for many products and price lists in one go. Nothing changes until you post it. The menu item needs `catalog.write` (starter roles Admin, Accountant, Warehouse). Posting and unposting need `catalog.prices.post` (starter role Admin).

### The list of documents

Open **Sales > Price setting**. The list shows **Number**, **Date**, **Price lists** (how many), **Products** (how many), **Entered by** and **Comment**. It opens from the first day of the previous quarter with no end date, so a document dated ahead is in it too; change the period or the **Status** to see other documents. A draft has no number yet. A document opens in a window of its own: from the list, when new, copied or loaded from a file, and from a link in another document or a product card (see [navigation](navigation.md#steps); `PriceSetting.tsx`, `PriceSetting.test.tsx`).

### Make a document

1. Press **Create**. The date is today. Your price lists are already there as columns (at most 20), except the cost list (**Maya**). There is one empty line.
2. Set the **Date**. The new prices count from this day.
3. Choose the columns. The **×** button on a price list removes its column and the prices typed in it. **Add price list** puts one back (the cost list too, when you want to set cost prices here), and with `catalog.prices.post` you can also make a **New price list…**.
4. Choose a product on each line. For each price list you see **Current** (the price in force on the document date) and **New**.
5. Type the new prices, without VAT, up to 4 decimals. An empty cell changes nothing. **Enter** or **↓** goes to the same price list on the next line, and **↑** to the line before. A product can be on one line only.
6. **Do not write zero prices** is ticked at first: a typed 0 is then not written. Untick it to set a price of 0.
7. Press **Save** to keep a draft, or **Post** / **Post and close**. It saves what you typed, checks the prices and then asks you to confirm. After **Yes** it writes the prices and gives the document its number. If you answer **No**, the saved draft stays.

#### When the document is not posted

If something is wrong, nothing is written and a list above the document names every fault at once: the line, the product, the price list and what to do. Press the line to go to its box. A fault leaves the list when you put it right; then post again.

| Fault | What to do |
|---|---|
| Another posted document has already set the price of the same product, price list and date | Clear the box or remove the line, or open the named document and unpost it |
| The product is marked for deletion | Remove the line, or take the mark off the product |
| The price is not valid | Type a price from 0, with at most 4 decimals |
| The price list is not in the company's currency | Take the price list out of the document |
| The date is before today | Choose today or a later date ([past dates](#past-dates)) |

#### Warnings before posting

The question can show two warnings. They do not stop you: press a line to correct it, or **Yes** to post the prices as they are.

- **Price below cost**: a price in **Satış** or **Topdan** is lower than the one in **Maya**. Only members with `inventory.cost.read` see it.
- **Wholesale price above the sales price**: **Topdan** is higher than **Satış**.

A price that the document does not set is taken from the price lists on the document date and marked **in force**. If the prices could not be checked, the question says so; press **Check again**, or post without the warnings.

### Fill the lines

**Fill** adds products for you. It never adds a product that is already on a line.

| Choice | What it does |
|---|---|
| **By product group** | Adds the products of the group and its subgroups |
| **All products** | Adds every product |
| **Products without a price** | Adds products with no price in the price list you choose, on the document date |
| **Copy from another price list** | Writes another list's prices, as of the date you choose, into one column. **Keep the prices already typed** is ticked at first |

Products marked for deletion are left out.

### A long document

- The lines are shown 100 at a time, 50 on a phone. **‹** and **›** with "1–100 / 5,000" turn the page, under the table and, on a computer, over it too. Enter and the arrow keys go on to the next or previous page; **Ins** adds a line and opens the last one.
- **Find in the document: name or code** leaves the matching lines, also when typed without Azerbaijani letters. A line without a product stays. Escape empties the box.
- A line keeps its number in the document on every page and in a search. **Save**, posting, **Fill** and **Change by %** always take the whole document, not only what is on screen. The browser's own find sees only the page shown.
- Pressing a fault or a warning empties the search, opens the page of that line and puts the cursor in the box.
- On a phone the number of lines, **Post and close** and **Save** stay at the foot of the screen.

### Change prices by %

1. Press **Change by %…**.
2. Tick the price lists.
3. Type **Change, %** (a minus sign lowers the price).
4. Choose the **Rounding step** (0.01, 0.05, 0.10 or 1) and the **Rounding** (**Arithmetic**, **Up** or **Down**).
5. Check the example, then press **Apply**.

It works on the typed price, or on the current price where the cell is empty. If any result would be below zero or too large, nothing is changed.

### Change, delete or copy a document

- A draft can be changed and saved again, or removed with **Delete draft**. This cannot be undone.
- A posted or unposted document cannot be edited. **Copy into a new draft** makes a new draft with the same lines and today's date.

### Unpost

1. Open the posted document.
2. Press **Unpost** and confirm.

The prices it wrote are removed and the earlier prices return. Prices on posted sales documents do not change. The document cannot be posted again. The list shows it as **Cancelled**.

A posted document shows **Next price for** the product, with a number: it is the first document posted after it with a price for one of the same products in the same price list. Press the number to open it.

Unposting is refused, and nothing changes, when:

- one of its prices was written over later for the same product, list and date, by another document or on the product card. The screen names the prices;
- a posted sales invoice took a price from this document. The screen names the invoices that you are allowed to see (up to 200) and how many more there are.

### Past dates

By default a price cannot start before today (the day is counted in the company's time zone). You can save a draft with a past date, but you cannot post it. **Change to today** sets today's date. An Admin can switch on **Allow prices with a past date** under **Settings > Company**, tab **Prices**.

### Good to know

- A price document writes nothing to the journal, so **Books closed until** does not stop it: with past dates allowed it can be dated in a closed month, and **Income by product** compared with that price list then changes for the sales from that date until the next price.
- A member who may not read costs does not see the **Maya** column. Saving keeps what is in it. Such a member cannot post or unpost a document that holds it. A copy that such a member makes has no **Maya** column.
- If someone else changed the draft while you had it open, it is not posted. Check the latest state and post again.

## How to test it in the UI

These steps follow the code and its tests (`ProductPrices.test.tsx`, `PriceSetting.test.tsx`). They were not run in a browser. Use an Admin, who has `catalog.prices.post` and `inventory.cost.read`.

**Price history**

1. Open **Sales > Products** and a product that has a price. Under **Prices**, **Price history (n)** lists the prices it has. A product with no price shows no history.
2. Open **Sales > Price setting**, press **Create**, keep today's date, choose that product and type a new **Satış** price. Press **Post**, then **Yes**.
3. Open the product again. **Expected:** the first row is the new document: its start date, **Posted at**, the document's number as a button, the price in each price list, and your name under **Posted by**. **in force** stands under the price that counts today.
4. Press the number. **Expected:** the document opens in its own window.
5. Unpost the document. **Expected:** its row stays, greyed and marked **Cancelled**; the earlier price is **in force** again.

**A refused price document**

1. Make a draft with the same product, the same price list and the same date as a document that is already posted, and type a price in that box. Also add a second product that has no price on that date, and type its price. Press **Post**.
2. **Expected:** no question is asked. Above the document: "The document was not posted. Nothing was written. Faults: 1", then the line, the product, the price list and "the Satış price for … is already set, … (number)", with what to do.
3. Press the fault. **Expected:** the cursor goes to that box. Clear the box and press **Post** again: the question comes.

**A warning**

1. In a draft, type a **Satış** price below the **Maya** price and press **Post**.
2. **Expected:** the question shows **Price below cost** with the line. Press the line to correct it, or **Yes** to post as it is. A member without `inventory.cost.read` sees no such warning.

## Price file

Today's prices can be taken out as a file, filled in with new ones and loaded back as one draft [Price setting](#price-setting) document. Both are on the list of Price setting documents:

1. Next to **Today's prices**, press **XLSX** or **CSV** to download the file.
2. Fill in the new prices in the file.
3. Press **Load from file**, choose the file and press **Load**.
4. The draft opens. Check it, then post it.

The same works through the API ([API appendix](api-appendix.md#price-file)).

- **Who:** downloading needs `catalog.read` and `reporting.export` (starter roles Admin and Accountant). Loading needs `catalog.read` and `catalog.write` (Admin, Accountant, Warehouse).
- **Columns:** `Kod` (the product code), an optional `Ad` that is not read, and one column per price type, with the name of the type. The first two are also read under usual names such as "Product code" and "Product name", unless a price type is called that. If the file has another column name, the window asks [which column is which](products.md#which-column-is-which): choose the code, the price type or **Not loaded** for each column, with at least one price type, and press **Load** again. A title above the column names and a total row are not loaded; the same section says how to change that. What you chose is remembered when the file is loaded. A price file has no check, so if a remembered choice is wrong, press **Change columns** before **Load**.
- **The download** has every product that is not marked for deletion, with the price in force today. An empty cell means the product has no price of that type. The **Maya** column is there only for members with `inventory.cost.read`.
- **New prices** are without VAT, with up to 4 decimals, written with a point or a comma. More decimals are refused, never rounded. A value such as `1,200` or `1.200` is refused too, because it can mean 1200 or 1.2: write `1200` or `1,20`. A number cell in XLSX is read as the number it holds. An empty cell changes nothing, and a row without a price is left out.
- **All or nothing:** an unknown code, a product marked for deletion, a product on two rows or a wrong price saves nothing. The screen lists the bad rows (the first 100): the row number, the product's code and name, and for each fault the column, by its header in your file, and the reason.
- **The draft** is dated today. No price changes until a member with `catalog.prices.post` posts it. While **Do not write zero prices** is ticked (it is at first), a 0 from the file is not written.
- **The template of a large catalogue comes in parts.** Where the products are more than one document holds with every price filled (5,000 products; fewer with more than 4 price types), the **Load from file** window offers **Template, file 1 of 2** and so on instead of one template. Each part loads back as it is and makes its own draft. **Today's prices** still gives every product in one file.
- **Loading the same file twice makes two drafts.** Delete the one you do not need. If the server does not answer a load, look in the list before loading again: the draft may already be there.
- **In a spreadsheet, work with the XLSX file.** A CSV opened and saved there can lose the leading zeros of a code. Such a row is refused, and the reason names the code it may be: "It may be this code: 00001."
- **Limits:** 2 MB, 5,000 products, 20,000 prices and 20 price types with a price in one file.
- **A larger file:** nothing is loaded, and the message says how many prices, rows and price columns the file has and how much one file may hold. For example, 5,000 products with 10 price types is 50,000 prices: split it into files of at most 2,000 rows, or of at most 4 price columns beside `Kod`. Load them one after another; each file makes its own draft.
- Another company can load the file if it has the same product codes and price type names.
- **Price type names:** two price types with the same name cannot be loaded from a file. Delete their columns from the downloaded file and set those prices on the screen. A price type named exactly `Kod` makes every file refused, and one named exactly `Ad` does too while the file has an `Ad` column.

## Which price a sale takes

| Document | Where its price comes from |
|---|---|
| Customer order | The chosen price list, when you choose a product; Admin, **Price editor** or a member with a selling limit can type over it |
| Sales invoice entered by hand | The chosen price list, when you choose a product; Admin, **Price editor** or a member with a selling limit can type over it |
| Invoice created from an order | The order's prices |
| Credit note | The invoiced price, or the new price you type for a price reduction |

Prices on the lines are without VAT. A discount in % is entered separately on the line.

## Common messages

| Message | What to do |
|---|---|
| "There is no price list. Create one under Price lists first." | The standard lists could not be made for your company. The next start of the server makes them; or ask your Admin to [create one](#create-a-price-list). |
| "No price is in force today." | Add a price dated today or earlier. |
| "… the Satış price for … is already set, …" | A posted document set a price for the same product, price list and date. Open the document by its number and [unpost it](#unpost), or choose another date. |

## Related pages

- [products.md](products.md), [sales-documents.md](sales-documents.md), [not-yet-on-screen.md](not-yet-on-screen.md)
