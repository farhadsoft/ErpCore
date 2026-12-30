# Several shops and warehouses

## Purpose

Run one company with a central warehouse and several shops: keep stock for each place, move goods, sell and count in each shop.

In ErpCore a shop is a **warehouse**. There is no separate "shop" record. Products, price lists, customers and accounts are shared by the whole company.

## Prerequisites

- To create places, move goods and count: the **Admin** or **Warehouse** role.
- To sell: the **Admin**, **Accountant**, **Cashier**, **Sales** or **Shop manager** role.
- At least one product of the goods kind ([products](products.md)).

## 1. Create the places

1. Open **Warehouse > Warehouses** and press **Create**.
2. Enter **Code** and **Name**, for example `MAIN` "Central warehouse", `SHOP1` "Shop on Nizami street".
3. Choose **Kind**: **Warehouse** or **Shop**. The list shows it. Stock and rights do not depend on it. A **Shop** gets its retail buyer by itself when you save it ([counter sale](counter-sale.md)).
4. Press **Save**.
5. Repeat for every shop.

A place that closes is not deleted: clear **Active**.

Shoppers who pay at once and leave no name are sold to the shop's retail buyer. A shop saved as above has one. For an older shop without it, see [counter sale](counter-sale.md).

## 2. Bring goods in

Post a **Goods receipt** into the warehouse where the goods arrive ([stock documents](stock-documents.md)).

## 3. Move goods to a shop

1. Open **Warehouse > Warehouse transfer** and press **Create**.
2. Choose **From warehouse** and **To warehouse**.
3. Add the products and quantities.
4. Press **Post and close** and answer **Yes**.

The goods move at once, and the shop does not have to confirm anything. If the company ticked **Receiving must be confirmed**, the goods are on the way until the shop receives them ([two-step transfers](stock-documents.md#transfers-in-two-steps-send-then-receive)). A posted transfer cannot be changed or cancelled. Goods still on the way go back with **Return to sender** ([return goods that never arrived](goods-on-the-way.md#return-goods-that-never-arrived)). Goods that have arrived go back with a new transfer the other way. A transfer writes no journal entry. The one exception is a write-off of goods on the way ([goods on the way](goods-on-the-way.md#write-off-a-loss)).

## 4. See the stock of each place

**Admin and Accountant:**

1. Open **Warehouse > Stock balances**.
2. The report lists each warehouse with its products: **Quantity**, **Reserved**, **Free** and **Value**.
3. To see one place, press **Settings…**, choose the **Warehouse** and press **Generate** ([reports](reports.md)).

**Sales**, **Shop manager**, **Cashier** and **Warehouse** roles cannot open this report. For them **Warehouse > Stock balances** (the item is also under **Sales**) opens a product search: it shows the quantity of each product found in each warehouse, without cost or price.

## 5. Sell from a shop

1. Open **Sales > Sales documents** and press **Create**.
2. Choose the **Customer** and the shop in **Warehouse**. Choose the warehouse on a new invoice, unless you are limited to one warehouse or the company has only one active warehouse: then it is filled in. You can also type: **Enter** takes the highlighted row of the list under the field. If you leave the box instead, write the whole name or code: a part of it leaves the box "Not chosen".
3. Add the products and press **Post** ([sales documents](sales-documents.md)). For a named customer in a shop the question is **Post a sale on credit?** ([sell on debt from a shop](counter-sale.md#sell-on-debt-from-a-shop)).

The goods leave the warehouse on the invoice. If that warehouse does not have enough, posting is refused, even when another shop has the goods. A company that allows negative stock is the exception ([settings](settings.md)).

An **Admin**, **Accountant**, **Cashier**, **Sales** or **Shop manager** member records the payment. For cash and card choose the **Till** of the shop that took the money ([record a payment](sales-documents.md#record-a-payment)).

To list one shop's invoices, use the **Warehouse** filter in **Sales documents**.

## 6. Count each shop

1. Open **Warehouse > Stocktaking** and press **Create**.
2. Choose the shop. It cannot be changed later.
3. Add a line for each product and enter the **Counted quantity**.
4. Press **Post** and confirm.

Count one warehouse per document. Only the products on the lines are adjusted; the others stay as they are. After posting you see **Expected** and **Difference** ([stocktaking](stocktaking.md#count-stock)). Each difference is written to the journal ([posting reference](posting-reference.md#stock-count)).

## 7. Give people access

An **Admin** opens **Settings > Users and roles**, types the email, ticks the role and presses **Invite** ([invitations](invitations.md)).

| What | Admin | Accountant | Sales | Warehouse |
|---|---|---|---|---|
| Add or change warehouses | yes | no | no | yes |
| Receipt, issue, transfer | yes | no | no | yes |
| Save and post a count | yes | no | no | yes |
| Stock movements, list of counts and warehouses | yes | yes | yes | yes |
| Stock balances report | yes | yes | no | no |
| See the cost of goods on stock screens | yes | yes | no | yes |
| Create and post sales invoices | yes | yes | yes | no |
| Record a payment | yes | yes | yes | no |
| Credit note (return) | yes | yes | yes | no |

The fifth ready-made role, **Shop manager**, may do everything **Sales** may, and may also record what the own shop spent today ([expenses](expenses.md#expenses-of-a-shop)). The sixth, **Cashier**, is for the counter only: it sells, takes and gives back money, adds a new customer (and changes no existing one), and takes goods back, but records no expense, has no sales or money reports and does not send documents or receive transfers. The seventh, **Shop expenses**, holds one right only, to write what the own shop's till paid: tick it beside **Cashier** for whom you want. A company that already existed does not get it, and its **Cashier** keeps what it had. The eighth, **Price editor**, lets a member type prices and discounts on orders and invoices: tick it beside **Sales**, **Cashier**, **Shop manager** or **Accountant**. Without it they sell at the price of the [price list](sales-documents.md#price-list-on-an-order-or-invoice), without a discount. A member with a selling limit is different: they may type a price down to their lowest price, with or without this role. Every company gets this role, but nobody holds it until you tick it.

## 8. Limit a member to their own warehouses

Without a limit, a role applies to the whole company: a seller sees every shop. To limit one member, an **Admin** opens **Settings > Users and roles** and either

- presses **Warehouses** on the member's row, or
- chooses in the invitation form, under the roles.

Choose **Only chosen warehouses**, tick them and save. **All warehouses** lifts the limit. A warehouse created later is not added by itself. An invited person can be limited before accepting. An Admin cannot be limited, and nobody can change their own warehouses.

The server applies the limit from the member's next action. Their menu changes after they reload the page.

| A limited member | |
|---|---|
| Invoices, orders, returns, payments, stock documents, movements, counts | only of their own warehouses; a new one must name an own warehouse |
| With exactly one warehouse | it is filled in on a new document |
| Warehouse transfer | seen from both ends; sent only from an own warehouse, to any warehouse |
| Cash and card | only into the till of an own warehouse |
| Date of a sale, return, payment, refund, expense or goods receipt | today only (the company's time zone); see below |
| Products, customers, prices | all, as before |
| Quantity of a product in other warehouses (the product search) | shown, without cost |
| Reports, key figures, accounting, audit log, users, AI assistant, opening stock | closed |
| Day total (**Sales > Payment receipts**) | one own warehouse at a time, never all together: its money, what should be in its till today, and what it sold on the date and is not paid ([day total](sales-documents.md#day-total)) |
| Adding or changing warehouses and employees | closed |

**Dates.** A limited member writes with today's date only. The screens offer no other day, and the server refuses one with **Your shop writes today's date only. Change the date to today and try again; for another date, ask the office.** This holds for a new or changed invoice (issue and sale date), a credit note, posting a draft, a payment, a refund, a shop expense, an undo and a goods receipt. So a draft of an earlier day is posted by the office, or re-dated to today first (a credit note draft cannot be changed: create a new one). Customer orders are not limited this way. Members without a limit choose the date as before.

**Cash from the till.** A limited member cannot pay out more cash than the program says is in that till: a shop expense, money given back to a buyer, or money moved out of the till. The message names the till, what it holds and what was asked. The **Admin** and the **Accountant** are not stopped.

A member limited to **no** warehouse sees no sales, payment or stock documents and cannot create them. Document numbers stay one series for the company, so a limited member sees gaps in them.

## Related pages

- [stocktaking.md](stocktaking.md), [stock-documents.md](stock-documents.md), [sales-documents.md](sales-documents.md), [reports.md](reports.md)
