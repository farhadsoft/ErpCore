# Old debts: what customers owed before you started

> Not checked in a browser. The Azerbaijani page has no native read.

## Purpose

Write once what customers already owed on the day your company started to keep its money in ErpCore. Each debt is booked on the start date. Sales figures do not change.

Write only debts for documents from before ErpCore. Do not write again a debt entered as an invoice in ErpCore (the app calls it **qaimə** in Azerbaijani). The screen says the same.

## Who can use it

- The company must be in Azerbaijan or Ukraine. In another country the block is not shown.
- The company must not be a VAT payer. A VAT payer reads one sentence instead of the lines: "For now, old debts are only for companies that are not VAT payers." The server checks the start date and today.
- The company must have a start date (see [Tills](tills.md#enter-the-opening-money)).
- Admin enters and takes back debts (right `payments.opening`). The screen needs the right to pay money out, and its list the right to read payments: Admin, and Accountant in a company created after the pay-money-out right came. Sales and Shop manager cannot open it.
- A member limited to some shops sees no block.

## Enter old debts

1. Open **Cash and bank > Opening money and debts**. This is the screen that was called **Opening money**.
2. Under the money figures find the block **What customers owe us**. If nothing is saved yet, one empty line is open. Otherwise press **+ Add debt**.
3. Fill the line:
   - **Customer**: choose an active customer.
   - **Old document number**: up to 64 characters. The same number cannot be written twice for one customer.
   - **Document date**: before the start date, and not before 2000-01-01.
   - **Due date**: optional, not before the document date.
   - **Unpaid amount**: above zero, at most two decimals.
4. Press **+ Add debt** or press Enter in the last amount to add a line. **×** removes a line. You can save up to 100 lines at once.
5. Press **Save**. The button shows the sum, for example **Save: 1,250.00**. Ctrl+Enter does the same.

**Expected:** all lines are saved, or none. A box says "Nothing was saved. Correct the lines listed below." and lists every wrong field under its line, with the customer and the old number. Press an entry to go to its field. Fix them and press **Save** again. After a save the list shows the debts and the lines are empty again.

If the answer is lost, a repeat uses the same key and does not write the debts twice, and the list is read again.

## Load debts from a file

When there are many debts, load them from an Excel (xlsx) or CSV file: up to 2,000 rows and 2 MB. You need the right `payments.opening`; a member limited to some shops cannot load.

1. Open **Cash and bank > Opening money and debts**. In the block **What customers owe us** press **Load customers' debts from a file**.
2. Press **Download the template** and fill it, or use your own file from the old program (where a column name is not known, the program asks which is which, see step 3). One row is one debt: the customer's name or tax ID, and the amount. With the old document's number and date, each document is written separately; the due date is optional. Write an amount as 1250 or 1250,40. With both marks it is read as money too, when exactly two digits follow the last one: 1.250,00. A single point or comma with three digits after it, such as 1.250, is refused. Without both number and date, the row is the customer's whole debt: it gets the number "Köhnə borc" (in Ukraine "Старий борг") and the date of the day before the start date. The screen says so before anything is written.
3. Press **Choose file**. The file is checked at once and nothing is written. The table shows every row with all its faults. A row with an empty amount or 0 is skipped, and the question before loading counts it among the rows left out. An amount below zero is not a debt the customer owes: take the row out. If you will pay this money back, enter it by hand in the block **What we owe suppliers** of the same page (the party's card needs the supplier role). If the customer paid in advance for goods still to come, enter it in the block **Customers' advances** instead ([how](#advances-customers-paid-before-you-started)).
   - If the program does not know a column name, it asks [which column is which](products.md#which-column-is-which); **Change columns** beside the file name opens the same table. A name or tax ID column and the amount are needed; the others may be **Not loaded**. If only the tax ID column is chosen, the screen says that no column is chosen for the name; a row without a tax ID then names the columns that are not loaded, and so does a row with a date and no number. Then press **Check (rows: n)**. What you choose is remembered for the next file of customers' debts.
   - A "Saldo" (balance) column may hold what the customer owes you and what you owe the customer, so the program does not take it for the amount by itself: if it is the amount, choose **Amount**. Debit and credit columns are not subtracted from each other.
   - A title above the column names and a total row are not loaded. The check says which rows were left out, and the question before loading says it again.
4. If something is wrong, correct the file and choose it again. **Load** works only for a file without errors. When customers of the file are not in the program, a line says how many; **Load customers from a file** beside it (right `parties.write`) adds them, and the debt file is checked again. It reads this same file, so you do not choose it again. Rows with one tax ID, or without one with the same name and phone, make one card, and only customers that are missing are added. Two different names under one tax ID are an error.
   - When nobody has the tax ID of a row but somebody has its name, the row says whose name it is and, if you may see customers (`parties.read`), the tax ID on the card. Correct the tax ID in the file.
5. Press **Load** and confirm.

**Expected:** all debts are written, or none. The screen says how many debts were written and their total: compare it with the total in the old program. A large file can take some time to load; the screen waits up to five minutes. If the answer is lost, press **Load** again without changing the file: the debts are not written twice.

Debts to suppliers are loaded the same way: [Opening debts to suppliers](supplier-payments.md#opening-debts-to-suppliers).

## The list

Each saved debt shows the customer, old document number, document date, due date, **Debt**, **Paid** and **Left**. The total of what is left is at the top.

- **Overdue** appears next to the due date when the date is before the company's today and something is left. A debt with no due date counts from its document date, as on the dashboard and in the receivables report. It is a mark only: nothing is added to the debt.
- A debt that is not in the books yet says so ("Not in the journal yet" or "Posting failed") and has no button. Wait, or ask the accountant to fix the account and retry under **Reports > Posting failures**.
- The oldest document is first. A debt paid in full is last.

## Take a customer's whole debt as one sum

For the cashier: one figure and one button on the customer's card.

1. Open **Sales > Customers** and choose the customer. **The customer owes** says everything left to pay: the invoices of all shops and the debts from before ErpCore. With no debt it says "No debt." You need to read payments (`payments.read`).
   On a phone, the card of a customer who owes opens on the debt: under the sum, the documents that can be paid here (number, date, what is left), and at the foot of the screen **Take payment** and **Close**. The fields of the card open under **Customer details**, the addresses and other lists under **Addresses and other lists**. When a number is written, **Call** stands beside the name. The phone fills **Till** with the till last chosen on this device and says so under it.
2. Press **Take payment** (right `payments.write`). In the window **Date** is today and cannot be changed, and **Amount** is filled with everything that can be taken here. Choose **Method**; with several tills, also the **Till**. With cash, type what the customer hands over in **Money received** to see the change.
3. The table shows which documents the money goes to: the oldest is paid first. Under it is what stays owed.
4. Press **Take payment**.

**Expected:** "Payment recorded." and the sum on the card goes down. There is **Print receipt**: one receipt, however many documents the money paid. It has the whole sum, under it the documents paid (number and sum) and what the customer still owes. Later the same receipt is printed from any row of that money in **Sales > Payment receipts**. In the books each document gets its own payment, and each is taken back on its own; a payment taken back is left off a receipt printed afterwards.

Limits:

- When part of the debt is not taken here (another shop's invoice, or an invoice of no shop), a member limited to some shops sees only the sum of that part (**Not taken here (its own shop or the office)**) and cannot take it. No document number or shop name is shown.
- More than can be taken here is not accepted: the window says the most you can type.
- A member limited to some shops takes cash or card only. The office records a bank transfer.
- An overpaid invoice is not taken off the sum, and order money no invoice used is not counted.
- A shop's retail buyer has no such button: its invoices are paid in full, one by one.

## Take a payment on a debt

You can take the payment in two places. The window is the same.

1. Either open **Cash and bank > Opening money and debts**, or open the customer's card (**Sales > Customers**, choose the customer) and look at the block **Old debts**.
2. Press **Take payment** next to the debt. The button shows only for a debt that is in the books and has something left. You need the right to write payments (`payments.write`). On the customer's card you also need to read payments, and a member limited to some shops does not see the block.
3. In the window **Payment receipt**, check the customer, the old document, **Debt**, **Paid** and what is left. Choose **Date** (not before the start date), **Method** (**Cash**, **Card** or **Bank**) and **Amount**. For **Cash** or **Card**, when the company has more than one till, also choose the **Till**; without it the payment is refused. The amount is filled with what is left.
4. Press **Save**.

**Expected:** "Payment recorded." The debt shows the new **Paid** and **Left**. A debt paid in full says "Paid in full". The payment is in the payment receipts list under the old document number and the customer, and a cash payment raises the till.

Beside "Payment recorded." there is **Print receipt** ([print a payment receipt](sales-documents.md#print-a-payment-receipt)).

Limits:

- An amount above what is left is refused. The window says how much is still to be paid and the most you can take.
- A date before the start date is refused.
- To take a payment back, open **Sales > Payment receipts**, select the payment and press **Reverse** in the toolbar (right `payments.reverse`: Admin and Accountant; Sales can take a payment but not take it back). Then the debt can be reversed too.

## Take back a debt typed wrong

1. Press **Reverse** next to the debt.
2. Write the reason. It stays for good: write no person's name.
3. Confirm.

**Expected:** "Reversed. You can enter the debt again." The record stays: a second one with the opposite amount is added.

Limits:

- A debt with a payment on it cannot be reversed: reverse the payments first (see above).
- The start date is in a closed period: nothing is saved or reversed. The message says to move the closing date back first.
- The start date cannot be changed while an old debt stands.

## Advances customers paid before you started

An advance is money a customer had paid in the old program for goods they have not had yet. **Do not enter real advances before your accountant confirms the accounts.**

The same companies and people as above can enter them. The chart also needs an account for customers' advances: a Ukrainian company sets it with its accountant first.

1. Open **Cash and bank > Opening money and debts** and find the block **Customers' advances**.
2. Press **+ Add advance**. Choose the customer and write the amount. **Old document number** and **Document date** may stay empty. A customer can have one advance without a number.
3. Press **Save**: all lines are saved, or none, with every wrong line listed.

**Expected:** the advance is in the list. The tills and the bank do not change: this money is already in the opening money. **Sales > Payment receipts**, tab **Money on orders**, lists it after the orders.

To correct one, press **Reverse** beside it, write the reason and confirm. Then enter it again. It cannot be reversed while the start date is in a closed period, and the start date cannot be changed while an advance stands. An advance that has paid an invoice, or was given back in part, cannot be reversed either: undo that first. The message names the invoices and the days.

### Pay an invoice from the advance

You need the right to reverse payments (`payments.reverse`: Admin and Accountant) and no limit to some warehouses.

1. Open a posted invoice of the same customer. While the invoice owes money and the advance has some left, the invoice says **This customer has an advance from the old program. Left:** and the amount.
2. Press **Pay from the old advance**. If there are several advances, choose one. The amount is filled in: what is left of the advance, or what the invoice owes if that is less. You can write a smaller one.
3. Save.

**Expected:** the invoice owes that much less and shows **Paid from the old advance** with the number, the amount and the date. The tills, the bank and the day's totals do not change. The use is dated today, or later if the invoice or the last use of the advance is dated later.

To undo it, press **Take back** beside that line and write the reason. The invoice owes the money again and the advance holds it again; you can use it once more, on the same invoice too. If money was given back to the customer on that invoice, undo that first.

**Where you see what is left:** the columns **Left** and **Used on** in the block **Customers' advances**; the customer's debt, as **Left of the advance from the old program**; **Money on orders**; and the [receivables report](reports.md), under the table. It is never taken off the debt by itself. A member limited to some warehouses does not see it.

### Give money of the advance back

When the customer wants the money and not the goods. You need the right to give money back (`payments.refund`), access to this page, and no limit to some warehouses.

1. Open **Cash and bank > Opening money and debts**, block **Customers' advances**. Press **Give money back** beside the advance. The button is there while the advance has money left.
2. Choose the method, and the till if you have several. Nobody knows how the old program was paid, so cash also needs the right to reverse payments (`payments.reverse`: Admin and Accountant). Without it, give the money back by card or through the bank.
3. Write the amount, at most what is left, and the reason. Do not write personal data in the reason.
4. Press **Give money back**.

**Expected:** **Left** is that much smaller and the advance shows **Given back** with the date, the method and the amount. The money leaves the till or the bank and counts in the day's totals. **Sales > Payment receipts** lists it as **Money returned** with **Old advance** and its number. It is dated today, or later if the advance was last used or given back on a later day.

Written by mistake? Press **Reverse** beside that line and write the reason (`payments.reverse`). The advance holds the money again. If the money really went to the customer, do not reverse it.

## What it does to the books

Each debt is booked on the start date: receivables against opening balances (account `000`). That account waits for the accountant's confirmation: do not enter real company data before that. See [Opening money in the accounts](posting-reference.md#opening-money). The receivables report, the dashboard and the month-end check count it. The report shows customers, not single debts.

## Sources

`src/Web/erpcore-web/src/tills/OpeningDebts.tsx` and `OpeningMoney.tsx`; `src/Web/erpcore-web/src/tills/CustomerDebts.tsx`; `src/Web/erpcore-web/src/documents/PaymentDialog.tsx`; `src/Modules/Payments/ErpCore.Modules.Payments/Endpoints/OpeningDebtEndpoints.cs`; `OpeningDebtService.cs`; `OpeningAdvances.tsx`; `OpeningAdvanceEndpoints.cs`; `OpeningAdvanceService.cs`; `OldAdvanceMoney.tsx`; `OldAdvanceDialog.tsx`; `OpeningAdvanceUses.cs`; `AdvanceGiveBack.tsx`; `OpeningAdvanceGiveBacks.cs`.
