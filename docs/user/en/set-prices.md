# Set prices

## Purpose

Where a product's price is entered, and which price a sale takes.

## The short answer

- Prices are entered on the **product card**, in the **Prices** block, once for each price list.
- A sales order or invoice takes the price from the chosen price list when you choose a product ([price list on an order or invoice](sales-documents.md#price-list-on-an-order-or-invoice)). You can type over it.

## Prerequisites

- A saved product ([products](products.md)).
- To save a price you need `catalog.prices.post` (starter role Admin only). The Accountant, Warehouse and Sales roles can read prices but the server refuses their changes. A price cannot start before today (UTC) unless the company allows past dates.

## Price lists

1. Open **Sales > Price lists**.
2. The list shows each price list's **Name** and **Currency**.

   ![](../img/set-prices/03-price-lists.png)

A price list is in the company's base currency, and its prices are without VAT.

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
- There is no button to delete a price.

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
