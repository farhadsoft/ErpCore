# Whom we owe, and paying a supplier

Steps are read from the screen code in `main`. They were not tried in a browser for this page.

## Purpose

A goods receipt makes the company owe its supplier. This part keeps that debt, lets you pay it from a till or the bank, and lets you write what you already owed suppliers on the start date.

## Who can use it

- To see whom you owe, to pay and to enter opening debts, the company must **not** be a VAT payer today. It must also not be one on the payment's date or on the start date. Otherwise the server refuses with `payments.supplier_debts_vat_payer` ("Debts to suppliers are not kept here for a VAT payer yet"). Listing payments and reversing them are not refused.
- To see whom you owe, to pay, and to list opening debts: the right to pay money out (`payments.out`) **and** the right to see costs (`inventory.cost.read`), because a debt is made of what goods cost. Admin holds every right. Accountant has them in a company created after the pay-money-out right came (`StarterRoles.cs`). Warehouse has the cost right but not `payments.out`, so it cannot use this.
- To undo a payment: `payments.out` and `payments.reverse`.
- To list payments: `payments.out`.
- To write or take back an opening debt: `payments.opening` (Admin).
- A member limited to some shops is refused on every route (`403 access.out_of_scope`).

## What is a debt

- Each **posted goods receipt** that names a supplier. Its amount is the cost of its lines.
- The supplier's **opening debt**, if one was written.
- Not debts: returned sales, opening stock and stock counts.
- All receipts with no supplier make one row together, without a supplier. It cannot be paid here.
- A cancelled receipt is not a debt.

A payment does not name a receipt. It closes the oldest debts first: the opening debt, then the receipts in the order they were posted.

## Whom we owe

**Purchases > Reports > Whom we owe.** Needs `payments.out` and `inventory.cost.read`.

1. The top line shows **We owe**, the total, and the number of suppliers.
2. The list shows each **Supplier**, **Receipts** (how many are unpaid), **Oldest debt** (its date) and **Debt**. The supplier with the oldest debt comes first. The row without a supplier is always last. **Find a supplier** narrows the list.
3. Open a supplier (double-click, or Enter). You see the name, the phone (if you may read partners), **We owe**, the date the debt starts, and a table: **Receipt**, **Date**, **Shop**, **Debt**. The opening debt comes first.
4. Press **Close** to close the supplier's window.

The row **Goods from no named supplier** cannot be opened or paid here.

A VAT payer sees a message instead of the list: the debt does not include VAT yet.

API: `GET /api/payments/payables`, `GET /api/payments/payables/{supplierId}`.

## Pay a supplier

You can start in four places:

- **Whom we owe:** select a supplier, then **Pay**.
- A supplier's page under **Whom we owe:** **Pay**.
- A goods receipt you have just posted: under it stands "<supplier>: we owe" with the sum and **Pay**. Use **Post**: **Post and close** closes the receipt. It is shown only to a member with `payments.out` and `inventory.cost.read`, and not for a VAT payer.
- **Cash and bank > Payments to suppliers:** **Pay** (Ins). It first asks whom you are paying: only the suppliers you owe, each with the debt. The button is shown with the right to see costs, and not in a company that pays VAT.

In the **Payment to a supplier** window:

1. Check the supplier and the debt.
2. Type the **Amount**, or press **All** to take the whole debt.
3. In **Paid from** choose **Till (cash)** or **Bank**. For cash, choose the **Shop** when the window asks for it.
4. Check the **Date**. It starts on today.
5. Look at the table. It shows which debts the sum closes, oldest first: **Paid off** or **In part**, and what is **Left owed**. For cash it also shows what is in the till and what will be left.
6. Press **Save**.

If a cash payment is above what the program has in the till, **Save** asks first: it shows what is **In the till**, the payment and what stands **After the payment**. Nothing is saved yet. Choose **Record the owner's money** when the owner put in their own money (the payment stays filled in; press **Save** again afterwards), **Pay anyway** to save the payment as typed, or **Back** to check the sum and the till. A bank payment is not asked about, and a member limited to shops without `payments.reverse` is refused by the server as before.

**Expected:** **Payment recorded.** The window shows the number (series `TO`, for example TO/2026/0001), the debts it went to, **Debt left** and, for cash, **Left in the till**.

The window has no employee and no comment. The API takes both: `POST /api/payments/supplier-payments`.

Rules the server enforces:

- The date is not after the company's today. It is not before the start date of the till (cash) or of the company (bank), and not in a closed period.
- The amount is above zero and at most what is owed now. It is also at most what was owed on the payment's date, and on the day of every later payment. The window says how much fits and offers **Use** with that sum.
- If the debt changed while the window was open, nothing is saved. The window reads the debt again: check it and pay again.
- If no answer came from the server, check the list before you try again. The same payment sent again from the open screen is not paid twice.
- A supplier who is no longer bought from can still be paid.

## Take a payment back

**Cash and bank > Payments to suppliers.** Needs `payments.out` and `payments.reverse`.

1. Select the payment.
2. Press **Reverse**.
3. Check the **Reversal date** (it starts on the payment's date) and write the **Reason** (1 to 500 characters, one line).
4. Press **Reverse**.

**Expected:** a second row with the same number and the opposite amount. The debt is back and the money comes back.

- A payment that is not in the books yet cannot be reversed: wait, or retry the posting under **Reports > Posting failures**.
- The date is not before the payment's and not after today.
- The journal does not reverse this entry: reverse the payment here.

API: `POST /api/payments/supplier-payments/{id}/reverse`.

## Payments list

**Cash and bank > Payments to suppliers.** Needs `payments.out`.

The list opens on **This month**; change the period above it. Columns: **Number**, **Date**, **Supplier**, **Paid from** (with the shop for cash), **Amount**, **Status**. The status says whether the books have the row: **Posted**, **Not in the journal yet** or **Posting failed**, and marks reversals. It shows 50 rows at a time, newest first; the arrows under the list bring the next ones.

**Method** above the list shows cash or bank payments only. Under the rows stand **Cash, whole period**, **Bank, whole period** and **Total, whole period**: all payments of the period, not only those on screen, with reversals taken off. With the right to read the journal, **account card** beside a total opens the account on the same period.

Today's cash payments also show in that till's day, under **Cash and bank > Tills**, as **Paid to suppliers**.

API: `GET /api/payments/supplier-payments` (`from`, `to`, `supplierId`, `method`; `limit` 1-500 and `cursor` for pages, the next one in the `Next-Cursor` header). `GET /api/payments/supplier-payments/totals` with the same filters adds up the whole period by method.

## Opening debts to suppliers

What the company already owed on its start date.

**Cash and bank > Opening money and debts**, part **What we owe suppliers**. It shows when the start date is set and you have `payments.out` and `inventory.cost.read`. To enter or reverse you also need `payments.opening`, and to choose a supplier `parties.read`.

1. Choose the **Supplier** and type the **Amount**.
2. For more suppliers press **+ Add a supplier** (up to 100).
3. Press **Save**. All lines are saved, or none.

**Expected:** each supplier is listed with **Debt**, **Paid** and **Left**, and the total of what is left is at the top. A debt paid in full is last and says **Paid in full**. A refused line is named: "Line 2: …".

To take one back: press **Reverse** beside it, write the reason and press **Reverse**. The button shows once the debt is in the books, and is off for a debt with a payment.

- A supplier has one opening debt.
- Only for an active supplier.
- Saving and reversing are refused while the start date is in a closed period.
- If a payment went to the opening debt, even when other debts would cover it, it cannot be reversed: reverse the payment first.
- **Debt** stays as typed. **Paid** is what the payments to the supplier have closed of it: the opening debt is paid before any goods receipt. **Left** is the rest.
- The start date cannot move while an opening debt stands.
- A VAT payer cannot enter opening debts yet.

For many suppliers, load the debts from a file: press **Load debts to suppliers from a file** in the same part (a member limited to some shops does not see it). The steps are those of [customers' debts](old-debts.md#load-debts-from-a-file). A row holds the supplier's name or tax ID and the amount. A supplier's rows are added up into one debt; document numbers and dates are not saved, and the table of columns says so. What you choose for the columns is remembered separately from the file of customers' debts. If you split the debts into several files, keep all rows of one supplier in the same file: a supplier whose debt is already written is refused. Suppliers the program does not have are counted in one line; **Load suppliers from a file** beside it (right `parties.write`) adds them from this same file, one card for all rows of a supplier, and the debt file is checked again.

API: `POST` and `GET /api/payments/supplier-opening-debts`, `POST …/{id}/reverse`.

## What it does to the books

- A payment: debit the supplier-debts account, credit the till (cash) or the bank.
- An opening debt: debit opening balances (`000`; `9000` in the German chart), credit the supplier-debts account. Account `000` waits for the accountant: do not enter real company data before that. See [Opening money in the accounts](posting-reference.md#opening-money).
- The supplier-debts account is the one each goods receipt books to (chart role `grni`): **531** in the Azerbaijani chart, **300** in the Polish, **631** in the Ukrainian, **1610** in the German (`templates/charts-of-accounts/`).

## How to test it in the UI

Use a test company that is not a VAT payer and has its start date set, and sign in as an Admin. The sums are examples.

1. **Warehouse > Documents > Goods receipt:** choose a supplier with no debt, one product, quantity 10, cost 10.00. Press **Post**. Expected: under the receipt, the supplier's name, "we owe" 100.00 and **Pay**.
2. Press **Pay**, type 40, choose **Bank**, press **Save**. Expected: **Payment recorded.**, a `TO` number, **Debt left** 60.00.
3. **Purchases > Reports > Whom we owe:** expected: the supplier with **Debt** 60.00.
4. **Cash and bank > Payments to suppliers:** select the payment, **Reverse**, write a reason, **Reverse**. Expected: a second row with -40.00, and 100.00 owed again in **Whom we owe**.
5. **Cash and bank > Opening money and debts:** under **What we owe suppliers**, enter 50.00 for another supplier and press **Save**. Expected: the line appears, and **Whom we owe** shows that supplier with 50.00. This step needs `payments.opening` and `parties.read`.

## Not ready yet

- A payment that names one receipt. A printed receipt.
- A VAT payer: the input VAT has no place yet.
- Cancelling a goods receipt whose debt is paid: reverse the payment first ([cancel a wrong goods receipt](cancel-goods-receipt.md)).

## Sources

`main` after PR #1354 (`b9638c76`). Screens: `payables/Payables.tsx`, `payables/PaySupplierDialog.tsx`, `payables/PayAfterReceipt.tsx`, `payables/SupplierPayments.tsx`, `payables/OpeningSupplierDebts.tsx`, `tills/OpeningMoney.tsx`, `navigation.ts`, `locales/en.json`. Server: `SupplierPaymentEndpoints.cs`, `SupplierPaymentService.cs`, `SupplierOpeningDebtService.cs`, `SupplierDebts.cs`, `PostingRules.cs`, `SupplierReceiptQuery.cs`. Tests: `Payables.test.tsx`, `PaySupplierDialog.test.tsx`, `PayAfterReceipt.test.tsx`, `SupplierPayments.test.tsx`, `OpeningSupplierDebts.test.tsx`, `SupplierPaymentTests.cs`, `SupplierPaymentLedgerTests.cs`, `SupplierPaymentMigrationTests.cs`.
