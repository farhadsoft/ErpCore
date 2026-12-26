# Set prices

## Purpose

Where a product's price is entered, and which price a sale takes.

## The short answer

- One price for one product: enter it on the **product card**, in the **Prices** block.
- Many products or price lists at once: use a [Price setting](#price-setting) document.
- A sales order or invoice takes the price from the chosen price list when you choose a product ([price list on an order or invoice](sales-documents.md#price-list-on-an-order-or-invoice)). You can type over it.

## Prerequisites

- A saved product ([products](products.md)).
- To save a price on the card, or to post a price document, you need `catalog.prices.post` (starter role Admin only). The Accountant, Warehouse and Sales roles can read prices but the server refuses their changes. A price cannot start before today (UTC) unless the company allows past dates.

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

If your company had a default list named **Maya** before this version, it stays an ordinary list that everyone sees, and a second **Maya** for cost is added. Ask your Admin to move cost prices to the new one.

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
- Saving again for the same list and the same date replaces that price.
- There is no button to delete a price. Unposting a [Price setting](#price-setting) document removes the prices it wrote.

## Price setting

A Price setting document sets new prices for many products and price lists in one go. Nothing changes until you post it. The menu item needs `catalog.write` (starter roles Admin, Accountant, Warehouse). Posting and unposting need `catalog.prices.post` (starter role Admin).

### The list of documents

Open **Sales > Price setting**. The list shows **Number**, **Date**, **Price lists** (how many), **Products** (how many), **Entered by** and **Comment**. It opens on **This quarter**; change the period or the **Status** to see other documents. A draft has no number yet.

### Make a document

1. Press **Create**. The date is today. Your price lists are already there as columns (at most 20). There is one empty line.
2. Set the **Date**. The new prices count from this day.
3. Choose the columns. The **×** button on a price list removes its column and the prices typed in it. **Add price list** puts one back, and with `catalog.prices.post` you can also make a **New price list…**.
4. Choose a product on each line. For each price list you see **Current** (the price in force on the document date) and **New**.
5. Type the new prices, without VAT, up to 4 decimals. An empty cell changes nothing. A product can be on one line only.
6. **Do not write zero prices** is ticked at first: a typed 0 is then not written. Untick it to set a price of 0.
7. Press **Save** to keep a draft, or **Post** / **Post and close**. Posting asks you to confirm. It saves what you typed first, then writes the prices and gives the document its number.

### Fill the lines

**Fill** adds products for you. It never adds a product that is already on a line.

| Choice | What it does |
|---|---|
| **By product group** | Adds the products of the group and its subgroups |
| **All products** | Adds every product |
| **Products without a price** | Adds products with no price in the price list you choose, on the document date |
| **Copy from another price list** | Writes another list's prices, as of the date you choose, into one column. **Keep the prices already typed** is ticked at first |

Products marked for deletion are left out.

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

Unposting is refused, and nothing changes, when:

- one of its prices was written over later for the same product, list and date, by another document or on the product card. The screen names the prices;
- a posted sales invoice took a price from this document. The screen names up to ten of the invoices that you are allowed to see.

### Past dates

By default a price cannot start before today (the day is counted in UTC). You can save a draft with a past date, but you cannot post it. **Change to today** sets today's date. An Admin can switch on **Allow prices with a past date** under **Settings > Company**, tab **Prices**.

### Good to know

- A price document writes nothing to the journal, so **Books closed until** does not stop it: with past dates allowed it can be dated in a closed month, and **Income by product** compared with that price list then changes for the sales from that date until the next price.
- A member who may not read costs does not see the **Maya** column. Saving keeps what is in it. Such a member cannot post or unpost a document that holds it. A copy that such a member makes has no **Maya** column.
- If someone else changed the draft while you had it open, it is not posted. Check the latest state and post again.

## Price file

Today's prices can be taken out as a file, filled in with new ones and loaded back as one draft [Price setting](#price-setting) document. Both are on the list of Price setting documents:

1. Next to **Today's prices**, press **XLSX** or **CSV** to download the file.
2. Fill in the new prices in the file.
3. Press **Load from file**, choose the file and press **Load**.
4. The draft opens. Check it, then post it.

The same works through the API ([API appendix](api-appendix.md#price-file)).

- **Who:** downloading needs `catalog.read` and `reporting.export` (starter roles Admin and Accountant). Loading needs `catalog.write` (Admin, Accountant, Warehouse).
- **Columns:** `Kod` (the product code), an optional `Ad` that is not read, and one column per price type, with the name of the type. Any other column refuses the whole file.
- **The download** has every product that is not marked for deletion, with the price in force today. An empty cell means the product has no price of that type. The **Maya** column is there only for members with `inventory.cost.read`.
- **New prices** are without VAT, with up to 4 decimals, written with a point or a comma. More decimals are refused, never rounded. A value such as `1,200` is refused too, because it can mean 1200 or 1.2: write `1200` or `1,20`. A number cell in XLSX is read as the number it holds. An empty cell changes nothing, and a row without a price is left out.
- **All or nothing:** an unknown code, a product marked for deletion, a product on two rows or a wrong price saves nothing. The screen lists the bad rows with the reason for each (the first 100).
- **The draft** is dated today. No price changes until a member with `catalog.prices.post` posts it. While **Do not write zero prices** is ticked (it is at first), a 0 from the file is not written.
- **Loading the same file twice makes two drafts.** Delete the one you do not need. If the server does not answer a load, look in the list before loading again: the draft may already be there.
- **In a spreadsheet, work with the XLSX file.** A CSV opened and saved there can lose the leading zeros of a code.
- **Limits:** 2 MB, 5,000 products, 20,000 prices and 20 price types with a price in one file.
- Another company can load the file if it has the same product codes and price type names.
- **Price type names:** two price types with the same name cannot be loaded from a file. Delete their columns from the downloaded file and set those prices on the screen. A price type named exactly `Kod` makes every file refused, and one named exactly `Ad` does too while the file has an `Ad` column.

## Which price a sale takes

| Document | Where its price comes from |
|---|---|
| Customer order | The chosen price list, when you choose a product; you can type over it |
| Sales invoice entered by hand | The chosen price list, when you choose a product; you can type over it |
| Invoice created from an order | The order's prices |
| Credit note | The invoiced price, or the new price you type for a price reduction |

Prices on the lines are without VAT. A discount in % is entered separately on the line.

## Common messages

| Message | What to do |
|---|---|
| "There is no price list. Create one under Price lists first." | The standard lists could not be made for your company. The next start of the server makes them; or ask your Admin to [create one](#create-a-price-list). |
| "No price is in force today." | Add a price dated today or earlier. |

## Related pages

- [products.md](products.md), [sales-documents.md](sales-documents.md), [not-yet-on-screen.md](not-yet-on-screen.md)
