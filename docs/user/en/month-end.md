# End of the month for the accountant

## Purpose

Check that the month's figures agree with each other before you pass them on. This page describes what the program does today. It is not accounting or tax advice.

You need the **Accountant** or **Admin** role.

**The books can be closed through a date** ([part 4](#4-close-the-month)). Until you close it, nothing locks a month, and a document dated inside the month can still be posted later. Run the checks again just before you pass the figures on, and before you close the month.

In the examples the month is December: first day 1 December, last day 31 December.

## 1. Finish the documents

The **Accountant** role can open goods receipts, issues and transfers (read only, in the **Warehouse** menu) but cannot post stock documents or counts. Ask a person who can (for example the **Admin**) to do steps 1 to 3.

1. Before you count, post every goods receipt, goods issue and transfer of goods that have already moved. A receipt posted after the count for goods already counted adds them twice. On the count day the program accepts it; from the next day it refuses a date on or before the count day, but not a later one. A goods issue and a transfer take the date of the day you post them. For a goods receipt you can choose an earlier day, so that a late entry still falls in the month ([limits](stock-documents.md#date-of-a-goods-receipt)). Post the sales invoices and returns of goods that have already left or come back, too: stock does not change until they are posted. The count form names the unposted ones ([stocktaking](stocktaking.md#invoices-and-returns-that-are-not-posted-yet)).
2. **Check the month's goods receipts before you count**, and cancel a wrong one: **Warehouse > Goods receipt**, open it, **Cancel document** ([cancel a wrong goods receipt](cancel-goods-receipt.md); **Admin** only). A cancel is dated **today**, never back-dated: a December receipt cancelled in January stays in December's figures. Once one of its products has been counted in that warehouse after the receipt, it cannot be cancelled. It is also refused when the warehouse no longer holds the whole quantity received, because goods were sold, issued or moved. A receipt whose debt is paid, even in part, is not cancelled until the payment is reversed. Then enter the right receipt and post it, before you count.
3. Then count stock and post the counts on the last day of the month: a count takes the day you post it, so one posted the next morning belongs to the new month, in stock and in the journal. Post what moves after the count on the same day.
4. Open **Sales > Sales documents** and filter by status **Draft**. Post the invoices and credit notes that belong to the month. **Post each one on the day it is dated, if you can** ([why](#where-a-difference-comes-from)).
5. Record the payments that came in and the payments you made to suppliers (**Cash and bank > Payments to suppliers**, [how](supplier-payments.md)). Give each its real payment date.
6. Open **Reports > Receivables** and look for rows marked **Unpaid retail sale**. A retail sale is paid in full when it is posted, so such a row means the money was not recorded, or the payment was reversed. Open that invoice under **Sales > Sales documents** and use **Record payment** for the whole amount still owed: a part is refused. You need the right to record payments. The **Unpaid retail sale** line above the report gives the count, the amount and the numbers of such invoices, whatever date you picked.
7. Open **Reports > Posting failures**. The list should be empty. A document listed there is not in the journal. Fix the cause and choose **Retry all**; if you do not see the button, ask your administrator. The second list, **Documents without a journal entry**, should be empty too; if it is not, tell your administrator. Empty lists do not mean that everything is in the journal: counts posted before counts were written to the journal are not listed here.

## 2. Is the journal balanced?

1. Open **Reports > Trial balance**. Leave the start of the period empty and set the end to the last day.
2. In the **Total** row, **Debit** must equal **Credit**.

Keep this result. You compare the balances of accounts 205 and 211 with it. The figure is in **Closing balance**.

## 3. What must agree

Do the checks in this order. Account numbers are those of the Azerbaijani chart ([posting reference](posting-reference.md)).

| # | Report | Must equal | In the trial balance |
|---|---|---|---|
| 1 | **Reports > Stock balances**, **Settings…** > **As of** = last day, no warehouse or product filter: **Total**, value | Account 205 | Period with no start, end = last day |
| 2 | **Reports > Receivables**, **As of** = last day, no customer: **Total** row, **Total** column | Account 211 | Period with no start, end = last day |
| 3 | **Reports > Sales analysis**, **From** and **To** = the month, no customer or product: **Total**, **Net** | Account 601, **Turnover**: **Credit** minus **Debit** | The month only |
| 4 | The same report: **Total**, **VAT** | Account 521, credit minus debit | The month only |
| 5 | **Sales > Payment receipts**, period = the month: **Cash, whole period** under the list, minus the month's cash expenses, minus the month's cash payments to suppliers, plus the cash of each till under **Cash and bank > Opening money and debts** that is dated in the month, plus **Change in the tills** (see the notes) | Account 221, debit minus credit | The month only |
| 6 | The same list: **Bank, whole period** plus **Card, whole period** (shown only when there is card money), minus the month's bank expenses, minus the month's bank payments to suppliers, plus the **Bank** figure under **Cash and bank > Opening money and debts**, if it is dated in the month, plus **Change in the bank** (see the notes) | Account 223, debit minus credit | The month only |
| 7 | **Sales > Payment receipts**, tab **Money on orders**, date = last day: total (only if you take money on customer orders or entered advances from the old program) | Account 543, credit balance | Period with no start, end = last day |

Notes:

- Checks 1, 2 and 7 read **Closing balance**. Checks 3 to 6 read **Turnover**.
- **Cash and bank > Tills** has no figure for a past day. With **All shops** chosen, **In all tills** is today's figure and equals the closing balance of account 221 up to today, apart from money that is not in the journal yet (see [tills](tills.md)).
- Under the payment list stand the totals of the whole period by method, not of the rows on screen. Refunds, money on customer orders and undos are counted with their signs. **Method** above the list shows the rows and the total of one method. With the right to read the journal, **account card** beside a total opens the account on the same period.
- An undo is a row of its own with the opposite sign, and it stands on the other side of the account. So compare debit **minus** credit: **Debit** alone does not agree after any undo.
- The month's expenses are the total in **Cash and bank > Expenses**, period = the month, **Paid from** = **Till (cash)** for check 5 and **Bank** for check 6. An expense not in the journal yet, or whose posting failed, is in that total but not in the account: the line under the totals says how much.
- **Payments to suppliers** are a list of their own: they are not in **Payment receipts**, **Expenses** or the moves of money. Open **Cash and bank > Payments to suppliers** and set the period to the month (it opens on **This month**). If you are closing last month, choose **Last month**. Under the list stand the totals of the whole period: **Cash, whole period** goes into check 5, **Bank, whole period** into check 6. A reversal is already taken off. A payment marked **Not in the journal yet** or **Posting failed** is in the list but not in the account. You need the right to pay money out.
- **Change in the tills** and **Change in the bank** are what moves of money and the owner's money did in the month. Open **Cash and bank > Tills**, choose **All shops** (a company with one till has no such choice and needs none), and under **Moves and owner's money** set **Month** to the month you close. They are added with their signs; with no records in the list they are zero. You need the right to pay money out. The list shows this month and last month only, so do these two checks before the month after next begins. A record to or from the bank, or of the owner's money, that is not in the journal yet is in the figure but not in the account.
- Account 531 is what the company owes suppliers for goods. Every goods receipt and every opening debt to a supplier raise it. A payment to a supplier and a cancelled goods receipt lower it ([paying a supplier](supplier-payments.md), [posting reference](posting-reference.md#payment-to-a-supplier-and-the-opening-debt)); a VAT payer cannot pay a supplier here yet. If your company is not a VAT payer, **Purchases > Reports > Whom we owe** shows who you owe how much (**We owe**): that is **today's** figure, not the month end's. For a VAT payer this screen does not work yet. A receipt with no supplier is counted in **We owe** too, in the row **Goods from no named supplier**. It cannot be paid there.
- Account 701 is the cost of what was sold or issued. A difference that a cancelled goods receipt cannot take out of stock also goes there. No report shows the whole of it. Goods written off on the way are in **Warehouse > Transfer differences and losses**, column **Loss (cost)**. Its period is the day the difference was first recorded, not the day of the write-off, so a loss noticed in an earlier month is not in this month's list. Clear **From** (or set it before the oldest difference), then take the rows whose **Written off on** date is in the month. The screen shows 100 rows at a time, so press **Show … more lines** until every row is there, or download the file, before you add up the month. In the file the columns are **Written off on** and **Written off cost**. The total under **Loss (cost)** is of every row the filters match, also rows not yet on screen, not of the month. A line written off on two days shows the last day, with the cost of both.
- To see what makes up a balance, open **Reports > Account card**, choose the account and click a line. It shows 100 lines at a time: press **Show 100 more lines** for the rest.
- The server works these seven checks out itself: `GET /api/reporting/month-end` has 1 to 4, `GET /api/payments/month-end` has 5 to 7 ([API appendix](api-appendix.md)). It counts every document of the month. A difference is a document that is not in the journal yet, an entry made by hand, or one of the older causes in [Where a difference comes from](#where-a-difference-comes-from). **Reports > Accounting > Month end** shows them on one screen: choose the month with the arrows, and each check reads **Matches** or shows the difference. Both sides of a row are links, to the list or report on one side and the account card on the other, already set to that month (checks 5 and 6 link to each list whose money they add up; the link to transfers and the owner's money is there for this month and the last one only). Below are the draft documents, the unfinished stock counts, what is not in the journal, and whether the month is closed. A dash is a figure your role may not read: that row is not compared. In the first 15 days of a month the page opens on the month before, until that month is closed.
- Under **Before closing**, who reads the money also sees the tills that are below zero on the last day of the chosen month (today, for the current month), with their balances, and the till counts of the month that differ, with their reasons. **Look before closing** beside the headline jumps there. The seven checks can all agree while a till is below zero: put it right before you close the month.

## 4. Close the month

The **Admin** does this (permission `identity.company.manage`; the standard **Accountant** role does not have it). Only a day that is over can be closed: 31 December from 1 January on.

1. When every check agrees, open **Settings > Company**.
2. In **Books closed until**, choose the last day of the month.
3. Press **Save closing date**. If something is still open (a difference, a draft, an unfinished stock count, a document not in the journal), the screen lists it and asks: **No** closes nothing, and each line leads to its screen; **Yes** closes anyway.

**Result:** none of these can be dated on that day or earlier. The program refuses it and says that the books are closed through that date. When the post of an invoice or a goods receipt is refused for this, the message names the document and says what to do.

- a goods receipt, posting a stock document or a count, opening stock;
- an invoice or a credit note (posting a draft too);
- a payment, money given back, money on a customer order;
- an expense, a move of money, the owner's money, a payment to a supplier;
- opening money and opening debts;
- the undo of any of these, and a ledger reversal.

Drafts left in closed days are named separately on **Month end**, under **Before closing**, also when a later month is on screen: a draft of a closed day can no longer be posted with its date, and each kind says what to do. Give a sales invoice a later date. A credit note draft cannot be changed: create a new one with a later date and mark the old one for deletion. A warehouse document or a stock count posted now gets a date after the closed period. If it did happen in those days, the administrator can move the closing date back. When an invoice is dated in the closed period, the posting question says so before **Yes**.

If the screen says that some journal postings failed, do step 7 of [part 1](#1-finish-the-documents) first: a retry keeps the old date. More: [Settings](settings.md#company).

## Reading the message above a report

The Sales, Stock and Receivables reports compare one figure with the journal: sales **Net**, the stock value, the receivables total. VAT, payments and the trial balance are not compared. Do all the checks anyway.

**Sales and Receivables:** a message shows only when something is wrong. **No message means that figure agrees.**

**Stock:** the rows show first, then "Comparing the stock value with the journal…", then a result. **Wait for the result:** here, no message does not mean "agrees". The comparison needs the right to see costs.

| Message | Where | What to do |
|---|---|---|
| "N postings failed — see the ledger's posting failures" | all three | Open **Reports > Posting failures**. |
| "Posting in progress (N documents)" | all three | Wait a moment and press **Generate**. |
| "Sub-ledger and ledger differ by X" | Sales, Receivables | The report minus the journal is X. See below. |
| "Stock value matches the journal: X" | Stock | The figure agrees. |
| "The difference of X comes from stock counts" | Stock | All of the difference is older counts that wrote no entry. Tell your accountant ([how to explain it](#explaining-the-stock-difference-from-older-counts)). |
| "Stock and journal differ by X" | Stock | Read the text under it. Open the report again in a few minutes; if the difference stays, see below. If you may read the journal, a **Month end** link stands under the text instead. |
| "The stock value could not be compared with the journal: …" | Stock | Try again. Until a result shows, do check 1 yourself against the trial balance. |

While one of the first two shows, a difference is not shown.

**Remove the filters before you check.** With a warehouse or product filter the stock report shows no comparison result at all (only the first two messages can still show). With a customer or product filter the sales message is still about the whole report. In both cases the report shows the note "Reconciliation is shown for the unfiltered report only." With a customer chosen on Receivables, the message is still about the whole report, and no note shows.

## Where a difference comes from

| Cause | What it touches | What you can do today |
|---|---|---|
| **Stock counts posted before counts were written to the journal.** | Stock and account 205 | Explain it (below). There is no screen to enter the entry. |
| **An invoice or credit note posted before version 0.1.14 with a date before the day it was posted**, across the month end. The journal has the document's date. Stock moved on the day of posting. Example: dated 31 December, posted 2 January. From 0.1.14 stock moves on the document's date. | Stock and account 205, as of 31 December | Note the document and the cost of its goods (**Account card**, account 205). The difference disappears in reports as of the posting day or later. |
| **A payment or a credit note dated before its invoice's date**, across the month end. Example: invoice dated 2 January, payment dated 31 December. A credit note can no longer be dated before its invoice; one posted earlier stays. | Receivables: the report's total is higher than account 211 by that amount, as of 31 December. The report shows **Sub-ledger and ledger differ by X**. | Note the payment or the credit note. |
| **A posting that failed or is still running** | Any check | See the message table above. |
| **An entry reversed by hand** (API only). Only the journal changes. | Any check | Ask who reversed it. **Account card** shows the line. |

**Warehouse transfers** write no journal entry, but they do not make a difference in the total: the value leaves one warehouse and arrives in the other. The journal has no warehouses, so only the total can be compared. When a transfer is received in two steps, goods on the way are in the total but in no warehouse's own total, so take check 1 with no warehouse filter. A write-off of goods on the way does write an entry: Dr 701 / Cr 205.

### Explaining the stock difference from older counts

1. Open **Warehouse > Stock movements**. Leave the start of the period empty, set the end to the last day, and choose all warehouses.
2. Download **XLSX**.
3. In the file keep the rows where **Kind** is `count_adjustment` and the date is on or before the day your company got the version that writes counts to the journal. On that day itself leave out counts that have a journal entry. Add up **Total cost**, with the signs.
4. The sum should equal X in "The difference of X AZN comes from stock counts". If the message is "Stock and journal differ by …", compare it with the amount the text gives for stock counts. It counts **all** older counts, not only this month's. A shortage gives a minus.
5. If it does not equal X, look for the other causes in the table.

## Not built yet

- Manual journal entries, and opening balances of accounts other than the opening cash, bank money, stock, and debts of customers and to suppliers.
- A VAT report or return.
- Supplier invoices and purchase documents, cash orders and bank statements. What exists: goods receipts, [payments to suppliers](supplier-payments.md) and [expenses](expenses.md).
- A download of the list of payments to suppliers.
- Editing a recorded payment. A wrong one is taken back with **Reverse** (Admin and Accountant): [Reverse a record entered by mistake](sales-documents.md#reverse-a-record-entered-by-mistake).
- A download of the trial balance or the account card. Use **Print**.

## For developers

`src/Modules/Reporting/ErpCore.Modules.Reporting/Infrastructure/ReportService.cs` (what is compared), `src/Web/erpcore-web/src/reporting/api.ts` `reconciliationBanner` (which message shows), `src/Modules/Inventory/ErpCore.Modules.Inventory/Infrastructure/StockQuery.cs` and `StockPostingService.cs` (stock dates), `src/Modules/Ledger/ErpCore.Modules.Ledger/Application/PostingRules.cs` (entries). Money out: `src/Modules/Payments/ErpCore.Modules.Payments/Infrastructure/MoneyRows.cs`, `src/Web/erpcore-web/src/payables/SupplierPayments.tsx`, `GET /api/payments/supplier-payments`, test `SupplierPaymentLedgerTests.cs`. Stock message: `reporting/api.ts` `stockReconciliationLine`, `pages/ReportsPage.tsx` (also the unpaid retail mark). Cancel: `src/Web/erpcore-web/src/inventory/CancelReceipt.tsx`, `StockPostingService.ReceiptCancel.cs`.

## Related pages

- [Month end: the seven checks](month-end-checks.md)
- [Reports](reports.md)
- [Posting reference](posting-reference.md)
- [Stock documents](stock-documents.md)
- [Paying a supplier](supplier-payments.md)
- [Tills](tills.md)
- [Cancel a wrong goods receipt](cancel-goods-receipt.md)
