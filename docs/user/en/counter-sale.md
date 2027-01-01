# Counter sale: sell and take the money in one step

## Purpose

In a shop the shopper pays at once and leaves no name. ErpCore keeps one customer for each shop for such sales, the shop's **retail buyer**. Posting an invoice to the retail buyer also records the payment. The invoice, the stock movement and the payment are saved together, or none of them is.

A **shop** here is a warehouse that has a retail buyer. A warehouse whose **Kind** is **Shop** gets one by itself. A warehouse of Kind **Warehouse** can be given one too.

ErpCore issues no fiscal receipt.

## Who can do what

| To | You need |
|---|---|
| make, stop or bring back a shop's retail buyer | `identity.company.manage` (starter role Admin) |
| sell at the counter | `sales.write`, `sales.post` and `payments.write` (starter roles Admin, Accountant, Cashier, Sales and Shop manager) |
| take goods back | `sales.credit` and `sales.post` (the same five starter roles) |
| give money back | `payments.refund` (the same five starter roles) |

## Make the shop's retail buyer (once for each shop)

**A new shop needs nothing from you.** When you save a new warehouse with **Kind**: **Shop**, or change the Kind of a warehouse to **Shop**, ErpCore makes its retail buyer a moment after the save (`WarehouseForm.tsx`, `WarehouseHandlers.cs`, `RetailBuyerTests.cs`). This needs no more than the right to save the warehouse. A shop saved switched off gets its buyer when you switch it on. A buyer that already exists, also a switched-off one, is left as it is.

A warehouse that was a shop before, and has no buyer, gets none by being saved again. Make it in one of three ways. Do this for shops only.

**From the warehouse list**

1. Open **Warehouse > Warehouses**.
2. In the **Retail buyer** column press **Create buyer** on the shop's row. You see "Created: Retail buyer, <shop>". An inactive warehouse has no button.

**From the warehouse form**

1. Open the warehouse.
2. Tick **This is a shop: give it a retail buyer**. The form says which name will be created. While you are changing the **Kind** to **Shop**, there is no tick: the buyer comes with the Kind.
3. Press **Save**.

If the form says that the warehouse was saved but its retail buyer was not, the warehouse is there. Read the reason, then press **Create buyer** on its row in the list.

**From a new invoice**

1. Open a new invoice and choose the **Warehouse**. Leave **Customer** empty. The button shows only for a warehouse whose **Kind** is **Shop**; for another one use one of the two ways above.
2. Press **+ Create “Retail buyer, <shop>”**. The buyer is created and put on the invoice.

The buyer's name follows the company's country: "Pərakəndə alıcı, <shop>" for Azerbaijan, Ukrainian for Ukraine, Polish for Poland, and "Retail buyer, <shop>" in English for any other country, Germany included. It changes when you rename the warehouse. Its card cannot be changed: no address, contact or tax ID is kept.

**Stop selling to it.** Open the warehouse, clear the tick and press **Save**. The customer card stays. Saving the shop again does not bring the buyer back; tick the box again for that. Changing the **Kind** to **Warehouse** does not stop the buyer: clear the tick.

## Sell at the counter

The stock warning that appears under the line at once, and **New sale**, are in the version after 0.1.16. On 0.1.16 short goods are reported in a window after you press **Post**, and there is no **New sale**.

1. Open **Sales > Sales documents** and press **Create** (Ins).
2. Choose the **Warehouse**, your shop. Its retail buyer fills in **Customer** by itself. If the company has only one active warehouse, or you are limited to one, both may already be filled in.
3. Add the goods on the **Goods** tab. Where you choose a product, the list shows its price and what is in the shop (the stock needs `inventory.read`). When goods are short, the line says so at once, for example **8 Piece left, 20 Piece asked.**, with **Make it …** and **Delete line** (`useLiveShortage.ts`, `shortLines.test.tsx`).
4. Press **Post** or **Post and close** (Ctrl+Enter). Instead of the usual question, the **Payment receipt** window opens. When goods are short, no window opens: the cursor goes to the first short line.
5. Check the window:
   - **Customer**, **Till** (the shop; not shown for **Bank**) and **Invoice total**;
   - **Date**: today. You can choose a day from the invoice's date to today. A member limited to some warehouses can use today only.
   - **Method**: **Cash**, **Card** or **Bank**. It starts at **Cash**;
   - **Amount**: already filled in with what is to be paid;
   - **Money received** (**Cash** only, optional): what the shopper hands over. Under it the window shows the **Change**, or **Short by** when it is too little. This figure is neither sent nor saved (`CashChange.tsx`);
   - **Money taken by**: the employee who takes the money (shown when there is an employee to name).
6. Press **Post and record payment**, or Ctrl+Enter. Enter alone does nothing, so that a sale is not posted by accident.

Result: the invoice is posted and paid in full, the goods leave the shop's stock, and the money is in the shop's till (cash and card) or in the bank. **Cancel** (Esc) posts nothing and records no money.

**After the sale.** After a sale paid in cash, by card or by bank the **Payment recorded.** strip stays and **Print receipt** is offered right away: after **Post** and after **Post and close**. After **Post and close** the invoice stays open until you press **Close**. After a shop's sale that took no money (on credit, **Post on credit**) the strip reads **The sale is confirmed.** and has **Print: Invoice** (on a phone **Show: Invoice**) in the receipt's place. After a post from the invoice list the receipt is offered for a cash sale only; otherwise print it from **Sales > Payment receipts** ([print a payment receipt](sales-documents.md#print-a-payment-receipt)).

**The next shopper.** In that strip on the invoice, press **New sale**: a new empty sale opens (`PaidNotice.tsx`).

**How the customer box follows the warehouse on an invoice**

- When you change the warehouse, a retail buyer or an empty box follows the new shop. A warehouse that is not a shop empties a box that held a retail buyer. When one shop's buyer replaces another's, the screen says "The buyer changed with the warehouse."
- A named customer you chose stays.
- The customer list shows this shop's retail buyer first. Other shops' buyers are not in it.
- A customer who wants a debt or an invoice in their own name: choose that customer. The payment window does not open. In a shop, **Post** then asks about the debt ([sell on debt from a shop](#sell-on-debt-from-a-shop)).

**The shopper pays only a part.** A retail buyer cannot owe, so the sale needs a named customer. You can name one without leaving the payment window:

1. Type the sum the shopper pays in **Amount**. Under the refusal press **Choose the customer**.
2. Choose the customer in the list. For a new one press **Create** (Ins): the text you searched for is already in the name. Creating needs the right to add customers; without it the list only searches.
3. The amount stays as you typed it. The window shows the customer, with **Change** beside the name, and **Will stay owed**.
4. Press **Post and record payment**.

The customer is saved on the invoice, the invoice is posted and then the payment is recorded. If the payment cannot be recorded, the invoice is already posted: the window says why and offers the payment again. **Choose the customer** is not offered without `sales.write`, or on an invoice made from a customer order.

**From the invoice list.** Select a draft for the shop's retail buyer and press **Post**. The same payment window opens.

**From a customer order.** A new order does not fill in the retail buyer: choose it in the customer list. The invoice made from the order keeps the order's customer. If money is held on the order, the window also shows **From money held on the order** and **To pay** when you post it, and you take only the rest. If nothing is left to pay, you get the usual question instead.

## Sell on debt from a shop

A named customer can owe for goods from a shop. ErpCore says so before it posts (`PostConfirm.tsx`, `retailPost.ts`, `RetailSale.test.tsx`).

1. On a new invoice choose the shop and the customer, add the goods and press **Post**. You can also select a draft in the invoice list and press **Post**.
2. The question is **Post a sale on credit?**. It says: "No payment taken. <customer> will owe <amount>." If the customer already owes (and you may read payments), it says: "No payment taken. <customer> will owe <sum>, of it <before> from before." Until the earlier debt is read, **Post on credit** is off; if it cannot be read, press **Try again**.
3. Choose one answer:
   - **Post and take payment**: the invoice is posted and the **Payment receipt** window opens. Press **Save** to record the money, or **Leave it owed**. The invoice is already posted when the window opens.
   - **Post on credit**: the invoice is posted and the customer owes the amount.
   - **No**: nothing is posted.

Without `payments.write` there is no **Post and take payment**, and the question says why. With money held on a customer order, the question names only what stays to pay. If nothing stays to pay, you get the usual question. A warehouse that has no retail buyer, and a credit note, also get the usual question.

## What is refused, and what to do

Nothing is posted and no money is recorded when a sale is refused.

| What happened | What to do |
|---|---|
| The amount is less than what is to be paid | Take the whole amount. A retail buyer cannot buy on credit: for a debt, press **Choose the customer** ([how](#sell-at-the-counter)) |
| The amount is more than what is to be paid | Type exactly the amount to pay. With **Cash**, type what was handed over in **Money received** to see the change. Give the change by hand; it is not recorded |
| The amount to pay changed while the window was open | The window shows the new amount. Check it and post again |
| The payment date is before the invoice's date or after today | Choose a day in that range |
| The payment date is in a closed period | Choose a date in an open period |
| You may post invoices but not record payments | Ask someone who may, or choose a named customer |
| The retail buyer belongs to another shop | Press **Use “…”** if it is offered, to take this shop's buyer. Otherwise choose the buyer's warehouse, or another customer on an invoice not made from an order |
| The retail buyer or its warehouse is switched off | An administrator turns it on again, or choose another customer |
| Not enough stock | In the version after 0.1.16, no window opens on the invoice (on 0.1.16 the message is in a window): each short line says what is left. Press **Make it …** or **Delete line**, then post again. If the goods are in the shop but not in stock, ask the warehouse keeper or an administrator to receive them into the shop: a Cashier cannot receive goods |
| No answer came from the server | Check the invoice list before you try again. Pressing the button again with nothing changed does not record it twice |

Elsewhere in the program:

- An order for one shop's retail buyer can be saved for that shop's warehouse only, and money is taken on it only there.
- A retail buyer never owes, so an [old debt](old-debts.md) cannot be written on it.
- If a payment on a retail invoice was [reversed](sales-documents.md#reverse-a-record-entered-by-mistake), the invoice owes again. Record the new payment with **Create based on > Payment receipt**, for the whole amount still owed; a part is refused.
- While such a sale is unpaid, **Reports > Receivables** and the **Day total** tab of **Payment receipts** say how many there are, their amount and their numbers, whatever date is picked. A till picked in the day total keeps the sales of that shop. Members limited to some shops do not see the line.

## A return: take the goods back and give the money back

**1. Take the goods back**

1. Open **Sales > Sales documents** and open the shopper's invoice. Find it by its number, date and warehouse.
2. Press **Create based on** and choose **Return (credit note)**.
3. Type the quantity returned on each line. The **Type** choice shows only with `sales.credit_price` (Admin and Accountant); if you have it, choose **Goods return**.
4. Press **Post** and confirm. The return is saved and posted. If money is owed to the shopper and you may read payments and give money back, the **Give money back** window opens by itself. Without `sales.post` the form has only **Save**; somebody with that right posts the draft.

**2. Give the money back**

1. The **Give money back** window is already open: go to step 3.
2. If the window was closed, press **Give money back** on the return. Or open the invoice: it shows **To give back to the buyer:** and the amount, and has the same button.
3. **Method** starts on the way the shopper paid; change it if needed. When the invoice has both cash and card or bank money, it starts on **Cash** if the cash covers what is given back, otherwise on **Card** or **Bank**, whichever took the most (`refundMethod.ts`).
4. Choose the **Till** if the screen asks, and check the **Amount**. The box already holds what can be given back.
5. Press **Give money back** (here Enter works too). You see "The money returned is recorded."

**Post** on the return form and the window that opens by itself are in the version after 0.1.16. On 0.1.16 press **Save**, then **Post**, and then **Give money back** on the return or on the invoice. On 0.1.16 **Method** starts at **Cash**, also when the shopper paid by card: choose the way the shopper paid.

Money paid by card or bank goes back the same way. Giving back more in cash than was taken in cash needs `payments.reverse` (Admin and Accountant). The other rules are under [Give money back](sales-documents.md#give-money-back).

## Related pages

- [sales-documents.md](sales-documents.md), [several-shops.md](several-shops.md), [tills.md](tills.md)
