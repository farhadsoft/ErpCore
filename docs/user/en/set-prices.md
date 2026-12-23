# Set prices

## Purpose

Where a product's price is entered, and which price a sale takes.

## The short answer

- Prices are entered on the **product card**, in the **Prices** block, once for each price list.
- A sale does **not** take its price from a price list. You type the price on each line of the order or invoice.

## Prerequisites

- A saved product ([products](products.md)).
- At least one price list ([Price lists](#price-lists) below).
- To save a price you need `catalog.write` (starter roles Admin, Accountant, Warehouse). The Sales role can read prices but the server refuses its changes.

## Price lists

1. Open **Sales > Price lists**.
2. The list shows each price list's **Name** and **Currency**. One may carry the tag **Default**: **Add price** selects it first.

   ![](../img/set-prices/03-price-lists.png)

A price list is in the company's base currency, and its prices are without VAT.

### Create a price list

Needs `catalog.write`; without it the screen only shows the lists.

- **No list yet:** press **Create the standard price lists**. It creates **Satış** (the default) and **Topdan**. The names are the same in every language. If only the first one gets created, the button stays and creates the missing one.
- **Any other list:** press **Create** (Ins), type the name (up to 100 characters), tick **Default list** if **Add price** should select it first, then **Save**. A company's first list is always the default.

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
| Customer order | The price you type on the line |
| Sales invoice entered by hand | The price you type on the line |
| Invoice created from an order | The order's prices |
| Credit note | The invoiced price, or the new price you type for a price reduction |

Prices on the lines are without VAT. A discount in % is entered separately on the line.

## Common messages

| Message | What to do |
|---|---|
| "There is no price list. Create one under Price lists first." | [Create a price list](#create-a-price-list), or ask someone with `catalog.write`. |
| "No price is in force today." | Add a price dated today or earlier. |

## Related pages

- [products.md](products.md), [sales-documents.md](sales-documents.md), [not-yet-on-screen.md](not-yet-on-screen.md)
