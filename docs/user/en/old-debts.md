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

**Expected:** all lines are saved, or none. A line that is wrong is named: "Nothing was saved. Line 2: ...", and its field is marked red. Fix it and press **Save** again. After a save the list shows the debts and the lines are empty again.

If the answer is lost, a repeat uses the same key and does not write the debts twice, and the list is read again.

## The list

Each saved debt shows the customer, old document number, document date, due date, **Debt**, **Paid** and **Left**. The total of what is left is at the top.

- **Overdue** appears next to the due date when the date is before the company's today and something is left. It is a mark only: nothing is added to the debt.
- A debt that is not in the books yet says so ("Not in the journal yet" or "Posting failed") and has no button. Wait, or ask the accountant to fix the account and retry under **Reports > Posting failures**.
- A debt with no due date is never marked **Overdue** here, but the dashboard counts it as overdue from the document date, and the receivables report ages it from that date.
- The oldest document is first. A debt paid in full is last.

## Take a payment on a debt

You can take the payment in two places. The window is the same.

1. Either open **Cash and bank > Opening money and debts**, or open the customer's card (**Sales > Customers**, choose the customer) and look at the block **Old debts**.
2. Press **Take payment** next to the debt. The button shows only for a debt that is in the books and has something left. You need the right to write payments (`payments.write`). On the customer's card you also need to read payments, and a member limited to some shops does not see the block.
3. In the window **Payment receipt**, check the customer, the old document, **Debt**, **Paid** and what is left. Choose **Date** (not before the start date), **Method** (**Cash**, **Card** or **Bank**) and **Amount**. For **Cash** or **Card**, when the company has more than one till, also choose the **Till**; without it the payment is refused. The amount is filled with what is left.
4. Press **Save**.

**Expected:** "Payment recorded." The debt shows the new **Paid** and **Left**. A debt paid in full says "Paid in full". The payment is in the payment receipts list under the old document number and the customer, and a cash payment raises the till.

Limits:

- An amount above what is left is refused: "The payment is more than what is left of the debt."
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

## What it does to the books

Each debt is booked on the start date: receivables against opening balances (account `000`). That account waits for the accountant's confirmation: do not enter real company data before that. See [Opening money in the accounts](posting-reference.md#opening-money). The receivables report, the dashboard and the month-end check count it. The report shows customers, not single debts.

## Not ready yet

- Loading debts from a file does not exist.

## Sources

`src/Web/erpcore-web/src/tills/OpeningDebts.tsx` and `OpeningMoney.tsx`; `src/Web/erpcore-web/src/tills/CustomerDebts.tsx`; `src/Web/erpcore-web/src/documents/PaymentDialog.tsx`; `src/Modules/Payments/ErpCore.Modules.Payments/Endpoints/OpeningDebtEndpoints.cs`; `OpeningDebtService.cs`.
