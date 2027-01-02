# Posting reference (for the accountant)

## Purpose

Which journal entry each document writes for a company in Azerbaijan: accounts, amounts, date and reversal. It describes what the code does today. It is not accounting advice.

The Azerbaijani chart is a simplified placeholder, marked "draft – needs accountant review" (`templates/charts-of-accounts/az.json`). Review the accounts before you rely on them.

## Before the first document

- The chart is loaded at the company's first posting, by the company's country. Accounts you added before are kept ([chart of accounts](chart-of-accounts.md#add-an-account)).
- The account names are stored in Azerbaijani, as in the Ministry of Finance rules Q-15 of 09.12.2019, so every screen shows them in Azerbaijani. A company that got English names is renamed once, at its next posting; until it posts again it keeps them.
- An entry is written in the company's base currency. A document in another currency is refused.
- The entry is written shortly after the document, not in the same step. A refused entry is listed under **Reports > Posting failures**. The document stays posted. After the cause is fixed, choose **Retry all** there; one alone is retried by API only: `POST /api/ledger/posting-failures/{id}/retry`.

## Accounts

| Posting role | Account | Name on screen | In English |
|---|---|---|---|
| `receivables` | 211 | Alıcılar və sifarişçilərin qısamüddətli debitor borcları | Settlements with customers |
| `revenue_goods`, `revenue_services` | 601 | Satış | Sales revenue |
| `vat_output` | 521 | Vergi öhdəlikləri | Tax liabilities |
| `cogs` | 701 | Satışın maya dəyəri üzrə xərclər | Cost of sales |
| `inventory` | 205 | Mallar | Goods |
| `stock_count_gain` | 611 | Sair əməliyyat gəlirləri | Other operating income |
| `stock_count_loss` | 731 | Sair əməliyyat xərcləri | Other operating expenses |
| `expense_transport` | 711 | Kommersiya xərcləri | Commercial expenses |
| `expense_other` | 721 | İnzibati xərclər | Administrative expenses |
| `grni` (goods received, not invoiced) | 531 | Malsatan və podratçılara qısamüddətli kreditor borcları | Short-term payables to suppliers and contractors |
| `cash` | 221 | Kassa | Cash |
| `bank` | 223 | Bank hesablaşma hesabları | Bank settlement accounts |
| `opening_balance` | 000 | İlkin qalıqlar (köməkçi) | Opening balances (auxiliary) (Azerbaijani chart `templates/charts-of-accounts/az.json`) |
| `owner_money` | 002 | Sahibkarın pulu (müvəqqəti) | Owner's money (provisional) (accountant to confirm) |
| `customer_advances` | 543 | Alınmış qısamüddətli avanslar | Short-term advances received (accountant to confirm) |

A company can point a role at another account (`PUT /api/ledger/roles/{role}`, permission `ledger.manage`). Entries already written do not change.

## Sales invoice

Date: the **issue date** of the invoice. Description (new entries): `Satış qaiməsi {number}` for a company in Azerbaijan, `Sales invoice {number}` in other countries. Entries posted before keep the text they have.

The goods leave the warehouse on the same date: the stock movement takes the issue date, not the day you press **Post** ([the date and the stock](sales-documents.md#the-date-and-the-stock)).

| Debit | Credit | Amount |
|---|---|---|
| 211 | | Total with VAT |
| | 601 | Total without VAT, after discounts (goods and services) |
| | 521 | VAT. No line when the VAT is zero |
| 701 | | Cost of the goods issued (average cost at posting) |
| | 205 | The same cost |

The cost lines appear only for goods with a cost that is not zero. When the cost is below zero (negative stock, or rounding, can cause it), the two cost lines take the opposite sides; the same holds for a goods receipt or goods issue. Services have none. Lines on the same account and side are added together.

Example (invented figures): 10 units at 100 AZN plus 18% VAT, average cost 60 AZN per unit. Dr 211 1,180; Cr 601 1,000; Cr 521 180; Dr 701 600; Cr 205 600.

## Sales credit note

Date: the **issue date** of the credit note. Description: `Kredit qaiməsi {number}` (Azerbaijan), `Sales credit note {number}` (other countries). The invoice's entry with the sides swapped, for the credited amounts only.

Returned goods come back into stock on the same date. The invoice's own stock movement stays where it was.

| Debit | Credit | Amount |
|---|---|---|
| | 211 | Credited total with VAT |
| 601 | | Credited total without VAT |
| 521 | | Credited VAT. No line when zero |
| 205 | | Goods returned, at the cost the invoice issued them at |
| | 701 | The same cost |

A price-change credit note moves no stock, so it has no 205 and 701 lines.

## Payment

Date: the **payment date**. Description: `Ödəniş, qaimə {invoice number} (nağd)`, `(kart)` or `(bank)` in Azerbaijan, `Payment, invoice {invoice number} (cash)`, `(card)` or `(bank)` elsewhere. Money given back to the buyer is described the same way: `Pul qaytarılması, qaimə {invoice number} (nağd)` / `Money returned, invoice {invoice number} (cash)`. The entry of an undone payment or refund reads `Storno: {old text}` / `Reversal: {old text}` (only `Storno` / `Reversal` when the old text was an internal id). If the invoice number cannot be read, the text is `Ödəniş (nağd)` / `Payment (cash)` without it. The payment's internal id is no longer written.

| Method | Debit | Credit | Amount |
|---|---|---|---|
| **Cash** | 221 | 211 | The amount paid |
| **Bank** | 223 | 211 | The amount paid |
| **Card** | 223 | 211 | The amount paid (a card goes to the bank account) |
| **Money given back, cash** | 211 | 221 | The amount given back |
| **Money given back, card or bank** | 211 | 223 | The amount given back |
| **Reversal of a payment or refund** | The credit account of the original | The debit account of the original | The original amount |

A payment is recorded against one posted sales invoice, or against one [old debt of a customer](#customers-old-debt), and cannot exceed what is still owed. The entry of a payment of an old debt books the same accounts and reads `Ödəniş (nağd)` / `Payment (cash)`, without a number. A payment is never edited. One recorded by mistake is reversed in **Sales > Payment receipts** with **Reverse** (permission `payments.reverse`; API: `POST /api/payments/payments/{id}/reverse`), on the date you give: the same accounts and amount with debit and credit swapped. Money given back is reversed the same way (`POST /api/payments/refunds/{id}/reverse`).

## Advance on a customer order

Recorded on the [customer order](sales-documents.md#money-on-a-customer-order) or through the API (`POST /api/payments/orders/{orderId}/advances`), and only for a company that is not a VAT payer. Date: the day the money was recorded, by your company's time zone. Description: `Alınmış avans (nağd)`, `(kart)` or `(bank)` in Azerbaijan, `Advance received (cash)`, `(card)` or `(bank)` elsewhere; money given back reads `Avansın qaytarılması` / `Advance given back` the same way.

| Operation | Debit | Credit | Amount |
|---|---|---|---|
| **Received, cash** | 221 | 543 | The amount received |
| **Received, card or bank** | 223 | 543 | The amount received |
| **Given back, cash** | 543 | 221 | The amount given back |
| **Given back, card or bank** | 543 | 223 | The amount given back |
| **Undo of either** | The credit account of the original | The debit account of the original | The original amount |
| **Used on the order's invoice** | 543 | 211 | The amount the invoice used |
| **Taken back from the invoice** | 211 | 543 | The amount it had used |

- Money on an order is not revenue: it stays on 543 until an invoice of the order uses it.
- Posting the order's invoice uses the money by itself: for the ordered goods the invoice sells, at no more than the order's prices, and never more than is held. The rest of the invoice is owed on 211. The entry has the invoice's date, or the latest date of the order's money when that is later.
- An amount used by mistake is taken back to the order (`POST /api/payments/advance-applications/{id}/reverse`), dated the day it is taken back, or the day it was used if that is later. The invoice then owes it and is paid the ordinary way.
- While the chart has no account for the role `customer_advances`, no money is taken (`409 ledger.role_unmapped`): set the role first. Money already held can still be given back.

## Customer's old debt

A debt a customer already had on the day the company started keeping money in ErpCore. It is entered on **Cash and bank > Opening money and debts** ([old debts](old-debts.md)), or through the API (`POST /api/payments/opening-debts`). Only a company in Azerbaijan or Ukraine that is not a VAT payer can enter it. Date of the entry: the **money start date**. Description: `İlkin borc {old document number}` in Azerbaijan, `Opening debt {old document number}` elsewhere.

| Debit | Credit | Amount |
|---|---|---|
| 211 | | The unpaid amount |
| | 000 | The same amount |

It is booked against the opening balances account, never against revenue. A debt typed by mistake is taken back with the same accounts and amount with debit and credit swapped, on the date of the original. The journal refuses to reverse either entry by hand.

## Customer's old advance

What a customer had paid before the company started keeping money in ErpCore, for goods not delivered yet. It is entered on **Cash and bank > Opening money and debts** ([old advances](old-debts.md#advances-customers-paid-before-you-started)), or through the API (`POST /api/payments/opening-advances`), by the same companies as old debts. Date of the entry: the **money start date**. Description: `Müştərinin ilkin avansı, {old document number}` in Azerbaijan, `Opening advance of a customer, {old document number}` elsewhere.

| Debit | Credit | Amount |
|---|---|---|
| 000 | | The amount paid in advance |
| | 543 | The same amount |

No till and no bank account is in the entry: that money is already in the opening money. An advance typed by mistake is taken back with the same accounts and amount with debit and credit swapped, on the date of the original.

An invoice [paid from the advance](old-debts.md#pay-an-invoice-from-the-advance) (`POST /api/payments/opening-advances/{id}/uses`) moves the money from the advance to the debt, on the day of the use:

| Operation | Debit | Credit | Amount |
|---|---|---|---|
| **Used on an invoice** | 543 | 211 | The amount used |
| **Taken back from the invoice** | 211 | 543 | The amount it had used |

Money of it [given back to the customer](old-debts.md#give-money-of-the-advance-back) (`POST /api/payments/opening-advances/{id}/refunds`) is booked as money given back on a customer order, with the same description:

| Operation | Debit | Credit | Amount |
|---|---|---|---|
| **Given back, cash** | 543 | 221 | The amount given back |
| **Given back, card or bank** | 543 | 223 | The amount given back |
| **Undo of it** | 221 or 223 | 543 | The original amount |

The Ukrainian template has no account for `customer_advances`: set the role with your accountant first. The accountant has not confirmed these accounts yet.

## Expense

Recorded under **Cash and bank > Expenses** ([expenses](expenses.md)). Date: the **expense date**. Description: `Xərc {number} (icarə)` in Azerbaijan, `Expense {number} (rent)` elsewhere, with the word of the category; an article the company added goes to `expense_other` and prints the word of `other`; the comment is not in the journal.

| Category | Debit | Credit | Amount |
|---|---|---|---|
| **Transport** | 711 | 221 (cash) or 223 (bank) | The amount spent, VAT included |
| **Rent, salary, utilities, other** | 721 | 221 (cash) or 223 (bank) | The amount spent, VAT included |
| **Reversal of an expense** | The credit account of the original | The debit account of the original | The original amount |

- In Ukraine the accounts are 93 (transport) and 92 (the others), in Germany 4730 and 4905, in Poland 402 and 409. An accountant of the country still has to confirm the German and Polish accounts.
- A company that already has entries gets the account and its role with its first expense. If it already has an account with that code, nothing is added: set the role yourself.
- An expense is taken back with **Reverse** in the expense list once it is in the journal, to the accounts it was posted to.

## Opening money

Entered once under **Cash and bank > Opening money and debts** ([tills](tills.md)). Date: the **day the till starts**, for the bank the company's start date. Description: `Kassanın ilkin qalığı` or `Bankın ilkin qalığı` in Azerbaijan, `Opening cash` or `Opening bank balance` elsewhere.

| Figure | Debit | Credit | Amount |
|---|---|---|---|
| **Cash of a till** | 221 | 000 | The cash at the start of that day |
| **Bank** | 223 | 000 | The figure of the bank statement |
| **Reversal** | The credit account of the original | The debit account of the original | The original amount, on the date of the original |

- A figure of zero writes no entry.
- The other side is the role `opening_balance`: 000 in the Azerbaijani, Ukrainian and Polish charts, 9000 in the German one. A company that already has entries gets the account and its role with its first such figure. If it already has an account with that code, nothing is added: the figure is listed under **Reports > Posting failures** until an administrator sets the role, and a retry posts it afterwards.
- The cash of all tills together equals the balance of account 221, apart from money that is not in the journal yet.

## Transfer of money and the owner's money

Recorded on **Cash and bank > Tills** ([tills](tills.md#move-money)); the API is in the [API appendix](api-appendix.md). Date: the date given. Description: `Pul köçürməsi {number} (kassadan banka)`, `Pul köçürməsi {number} (bankdan kassaya)`, `Sahibkar pul qoydu {number}` or `Sahibkar pul götürdü {number}` in Azerbaijan; `Transfer {number} (till to bank)`, `Transfer {number} (bank to till)`, `Money from the owner {number}` or `Money to the owner {number}` elsewhere.

| What | Debit | Credit | Amount |
|---|---|---|---|
| **Till to bank** | 223 | 221 | The amount moved |
| **Bank to till** | 221 | 223 | The amount moved |
| **Till to till** | — | — | No entry: all tills are one account |
| **The owner puts money in** | 221 (cash) or 223 (bank) | 002 | The amount |
| **The owner takes money** | 002 | 221 (cash) or 223 (bank) | The amount |
| **Reversal** | The credit account of the original | The debit account of the original | The original amount |

- **002 is provisional.** It stands until the accountant names the right account; then an administrator sets the role `owner_money`. It is neither income nor an expense.
- The German chart names 0730 (liabilities to shareholders), the Polish one 241 (settlements with owners). A sole trader may need other accounts; the accountant confirms. If the company already has an account with that code, nothing is added: the record is listed under **Reports > Posting failures** until an administrator sets the role, and a retry posts it afterwards.

## Payment to a supplier and the opening debt

On screen: [Whom we owe, and paying a supplier](supplier-payments.md). Only for a company that is not a VAT payer. Date: the date given; for an opening debt the company's **money start date**. Description: `Təchizatçıya ödəniş {number}` or `Təchizatçıya ilkin borc` in Azerbaijan, `Payment to supplier {number}` or `Opening debt to a supplier` elsewhere.

| What | Debit | Credit | Amount |
|---|---|---|---|
| **Payment** | 531 | 221 (cash) or 223 (bank) | The amount paid |
| **Opening debt** | 000 | 531 | What the supplier was owed on that day |
| **Reversal** | The credit account of the original | The debit account of the original | The original amount; for an opening debt on the date of the original |

- A payment names no receipt. It closes the oldest debt first: the opening debt, then the goods receipts in the order they were posted.
- What the company owes by the API equals the balance of account 531 once every record is in the journal and nobody posted to that account by hand. Goods received without a supplier count in the total; they cannot be paid here.
- An opening debt needs an account for the role `opening_balance` (`409 ledger.role_unmapped`). The charts name one (000; 9000 in the German chart); a company that already uses that code for another account sets the role first.

## Manual stock receipt and goods issue

These are **Warehouse > Goods receipt** and **Warehouse > Goods issue**. Date: an issue takes the day you press **Post**, by your company's time zone, and you cannot choose it. A receipt takes the **Date** on its form: today unless you pick an earlier day ([limits](stock-documents.md#date-of-a-goods-receipt)). Description: `Mal mədaxili` or `Mal məxarici` in Azerbaijan, `Stock receipt` or `Stock issue` elsewhere; one entry per line.

| Document | Debit | Credit | Amount |
|---|---|---|---|
| Goods receipt | 205 | 531 | Quantity × unit cost without VAT, as entered |
| Goods issue | 701 | 205 | Quantity × average cost |

A movement with zero cost writes no entry. A receipt records no input VAT. A [payment to the supplier](#payment-to-a-supplier-and-the-opening-debt) clears account 531; there are no purchase invoices.

### Cancelled goods receipt

**Cancel document** on a posted receipt writes one entry per product (per series, for a product kept by series), dated the day of the cancel, by your company's time zone. Description: `Mal mədaxilinin ləğvi` in Azerbaijan, `Stock receipt cancelled` elsewhere.

| What | Debit | Credit | Amount |
|---|---|---|---|
| The debt for the goods goes | 531 | | The receipt's cost |
| The goods leave stock | | 205 | The value stock can still give for them |
| The difference, when there is one | 701 (debit or credit, whichever balances) | | Receipt cost minus stock value |

The average cost in stock can differ from the receipt's cost, when the warehouse also held goods bought at another price. Sales made before the cancel keep their cost.

The stock movements made by a sales invoice or credit note write no entry of their own: their cost is already in that document's entry.

## Stock count

**Warehouse > Stocktaking**, when a count is posted. One entry for each product with a difference. Date: the count's posting day, by your company's time zone. Description: `İnventarizasiya: artıq` or `İnventarizasiya: əskik` in Azerbaijan, `Stock count surplus` or `Stock count shortage` elsewhere.

| Difference | Debit | Credit | Amount |
|---|---|---|---|
| Surplus (the stock value goes up) | 205 | 611 | The value of the difference |
| Shortage (the stock value goes down) | 731 | 205 | The value of the difference |

- The side follows the change of the stock **value**. With negative stock allowed, a count can lower the quantity and raise the value.
- A line that cost 0 writes no entry.
- Do not use a count to enter opening stock: the surplus is booked as income.
- Counts posted before this was added are never booked.
- A company that already had journal entries does not get the two new accounts. Until an administrator adds them and sets the two roles, each count line is listed under **Reports > Posting failures** ([the steps](../../user-guide/ledger.md#count-differences-for-a-company-that-already-has-a-chart)). The same list shows a count that was refused for another reason.
- A count posted after the update that stays in the "not in the journal" figure, with nothing in that list, is for the administrator: the server log has the cause.

## Opening stock

Opening stock (`opening-stock.md`) posts one entry per line, dated the `asOf` date: debit 205 (Ukraine: 281), credit 000. The amount of a line is quantity × unit cost. Account 000 is added to an existing chart at the first opening stock. Only AZ and UA companies can post it. Source: `PostingRules.cs`, `ledger.opening_not_reversible`.

## Reversal

- API only: `POST /api/ledger/entries/{id}/reverse` with `{ "date": "yyyy-MM-dd" }`, permission `ledger.manage`.
- It writes a new entry on **the date you give**, with the same accounts and amounts and debit and credit swapped. Description: `Storno: {old text}` in Azerbaijan, `Reversal: {old text}` elsewhere (at most 200 characters). When the old text was only an internal id (an older reversal), the text is just `Storno` / `Reversal`. The original entry stays.
- An opening stock entry cannot be reversed by hand (`409 ledger.opening_not_reversible`). Cancel the opening stock document instead.
- One entry is reversed once. A second try is refused. The reversal is an entry of its own and can itself be reversed.
- The date cannot be before the date of the original entry (`409 ledger.reverse_date_early`), nor after the later of that date and today in the company's time zone (`400 ledger.reverse_date_future`).
- The entry of a payment, of money given back, of an expense, of an advance, of a transfer, of the owner's money, of a payment or an opening debt to a supplier, of opening money or of an undo of one of them is not reversed here (`409`): undo the payment, the refund, the expense, the advance, the transfer, the owner's money, the payment or debt to the supplier or the opening figure itself.
- The entry of a stock document (a receipt, an issue, a count, a write-off) is not reversed here either (`409 ledger.stock_entry_not_reversible`): the stock and the debt to the supplier would stay as they are.
- **Only the journal changes.** The invoice or credit note stays posted, stock does not move, and the amount the invoice owes does not change.

## What does not post

- **Warehouse transfers.** No entry, also when the goods are sent first and received later. The one exception is a write-off of goods on the way: Dr 701, Cr 205, at the cost the goods were sent at.
- **Money moved from one till to another.** No entry: all tills are one account.
- **Sales orders** and unposted drafts.
- **Purchases:** purchase documents, supplier orders, supplier returns and input VAT are not built. Goods receipts and payments to suppliers do post.
- **Cash orders and bank statements** are not built. Customer payments are recorded from the invoice, expenses under **Cash and bank > Expenses**.
- **Manual journal entries** and **opening balances of accounts:** there is no screen or API to enter them. The opening cash and bank money ([tills](tills.md)) and the opening stock of goods ([opening stock](opening-stock.md)) have their own screens.

## Where to check

- A posted invoice or credit note: press **Entries and movements** and look under **Journal entries**. Payments are not listed there.
- **Reports > Account card** and **Reports > Trial balance** (`ledger.read`).

## For developers

Rules: `src/Modules/Ledger/ErpCore.Modules.Ledger/Application/PostingRules.cs`. Reversal: `Domain/JournalEntry.cs`, `Endpoints/LedgerEndpoints.cs`. Stock kinds: `src/Modules/Inventory/ErpCore.Modules.Inventory/Infrastructure/StockPostingService.cs`.
