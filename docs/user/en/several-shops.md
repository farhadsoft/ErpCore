# Several shops and warehouses

## Purpose

Run one company with a central warehouse and several shops: keep stock for each place, move goods, sell and count in each shop.

In ErpCore a shop is a **warehouse**. There is no separate "shop" record. Products, price lists, customers and accounts are shared by the whole company.

## Prerequisites

- To create places, move goods and count: the **Admin** or **Warehouse** role.
- To sell: the **Admin**, **Accountant** or **Sales** role.
- At least one product of the goods kind ([products](products.md)).

## 1. Create the places

1. Open **Warehouse > Warehouses** and press **Create**.
2. Enter **Code** and **Name**, for example `MAIN` "Central warehouse", `SHOP1` "Shop on Nizami street".
3. Press **Save**.
4. Repeat for every shop.

A place that closes is not deleted: tick **Inactive**.

## 2. Bring goods in

Post a **Goods receipt** into the warehouse where the goods arrive ([stock documents](stock-documents.md)).

## 3. Move goods to a shop

1. Open **Warehouse > Warehouse transfer** and press **Create**.
2. Choose **From warehouse** and **To warehouse**.
3. Add the products and quantities.
4. Press **Post and close** and answer **Yes**.

The goods move at once. The shop does not have to confirm that they arrived. A posted transfer cannot be changed or cancelled: to send goods back, post a new transfer the other way. A transfer writes no journal entry.

## 4. See the stock of each place

**Admin and Accountant:**

1. Open **Warehouse > Stock balances**.
2. The report lists each warehouse with its products: **Quantity**, **Reserved**, **Free** and **Value**.
3. To see one place, press **Settings…**, choose the **Warehouse** and press **Generate** ([reports](reports.md)).

**Sales and Warehouse** roles cannot open this report. For them **Warehouse > Stock balances** (the item is also under **Sales**) opens a product search: it shows the quantity of each product found in each warehouse, without cost or price.

## 5. Sell from a shop

1. Open **Sales > Sales documents** and press **Create**.
2. Choose the **Customer** and the shop in **Warehouse**. A new invoice has no warehouse filled in: choose it every time. If you type instead, write the whole name or code: a part of it leaves the box "Not chosen".
3. Add the products and press **Post** ([sales documents](sales-documents.md)).

The goods leave the warehouse on the invoice. If that warehouse does not have enough, posting is refused, even when another shop has the goods. A company that allows negative stock is the exception ([settings](settings.md)).

An **Admin**, **Accountant** or **Sales** member records the payment. For cash and card choose the **Till** of the shop that took the money ([record a payment](sales-documents.md#record-a-payment)).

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

The table shows the four ready-made roles.

## What is not limited yet

A role applies to the whole company, not to one shop. **Every seller sees every shop** and can choose any warehouse on an invoice. A Warehouse member can move and count goods in any place.

Planned for later, not in the app yet: limiting a member to their own shop, and a sales report by shop.

## Related pages

- [stocktaking.md](stocktaking.md), [stock-documents.md](stock-documents.md), [sales-documents.md](sales-documents.md), [reports.md](reports.md)
