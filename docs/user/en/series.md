# Stock by series

## Purpose

Keep the stock of one product apart for each series (a batch, shade or lot): choose or type the series on a document, and see what each series has. The price stays one for the product.

## Prerequisites

- The company switch is on (below). Changing it needs `inventory.settings.manage` (Admin).
- The product is of the goods kind and is marked **Kept by series**. Marking it, and adding or changing series, needs `catalog.write`.
- Quantities per series are shown to a member with `inventory.read`.

## Switch it on for the company

1. Open **Settings**, then the **Warehouse settings** tab.
2. Under **Series** tick **Stock by series** and press **Save**.

The switch cannot be turned off while a series is in stock or on the way, or while an unfinished order names a series with goods still to sell. The message says how many products or which orders hold it.

## Mark a product

1. Open the product card and tick **Kept by series**. The mark is saved at once, on its own. Save other changes to the card first.
2. Stock that was there before has no series. The card shows "Stock without a series" with the quantity: count it by series in a [stock count](#count-by-series). While the company keeps stock states other than New, this quantity counts New goods only.
3. Many new products at once: fill in the column **Kept by series** of the [product file](products.md#load-products-from-a-file). Products that are already there are marked on their cards.

The mark cannot be removed while the product's series are in stock or on unfinished orders. The message names them. A member without `sales.read` sees only the number of orders.

## The series list on the card

Under the card's fields, **Series** lists every series of the product with its quantity and status.

- **Add series** adds a name (1 to 100 characters). Upper and lower case are the same name.
- **Rename** changes the name. There is no delete.
- **Switch off** stops the series taking goods. It is refused while the series has stock. **Switch on** brings it back.
- A member limited to some warehouses sees the quantities of those warehouses only.
- If the company also keeps goods in several states, only goods in the New state are counted here.

## On documents

A line of a product kept by series has a **Series** field under the product. It cannot be posted without one.

| Document | What the field takes |
|---|---|
| Goods receipt, opening stock | A series from the list, or a new name typed into the field |
| Goods issue, warehouse transfer | A series that has stock in the source warehouse |
| Customer order, sales invoice | A series that has stock in the warehouse of the document |
| Stock count | A series, a new name, or **No series** |
| Credit note (return) | Nothing: the series is the one on the invoice line |

One series takes one line. For two series of a product, add two lines. A series that was switched off and still has stock can still be sold and moved out.

The list searches what is typed into the field; spaces and dashes do not matter. When one series is left, Enter or Tab takes it. A series already chosen on another line names that line. A series with less stock than the line asks for is shown dimmed and can still be chosen. What is left of the chosen series stays under the field.

Posted documents name the series. The lines of the journal entry do not. A transfer sent in two steps names it when it is received, returned or written off, and on its printed sheet. The invoice PDF prints it under the product's name.

## Stock report by series

**Reports > Stock balances** can show each series of a product in each warehouse: see [reports](reports.md), **Series and states**.

## Count by series

A count line of a product kept by series names a series and the quantity counted of it. While the product still has stock without a series, the field also offers **No series**. That stock can only be counted down: to move it into series, count it lower under **No series** and add a line for each series with its quantity.

## Opening stock from a file

While the switch is on, the template has one more column for the series (headed **Series** in the English template). Fill it for products kept by series and leave it empty for the others. Each product is written once for each warehouse and series.

## Common errors

| Message | What to do |
|---|---|
| "Choose a series" | The line's product is kept by series. Choose or type one. |
| "Series “…” is switched off and takes no goods. Switch it on in the product card." | Switch it on, or choose another series. |
| "Stock without a series can only be counted down. Choose a series for extra goods." | Enter the extra goods on a line with a series. |
| "This series is already on line …" | Put the whole quantity on that line. |

## Language note

The quoted texts are the English screen.

## Related pages

- [products.md](products.md), [stock-documents.md](stock-documents.md), [sales-documents.md](sales-documents.md), [opening-stock.md](opening-stock.md), [settings.md](settings.md), [goods-on-the-way.md](goods-on-the-way.md)
