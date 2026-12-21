# Posting reference (for the accountant)

## Purpose

Which journal entry each document writes for a company in Azerbaijan: accounts, amounts, date and reversal. It describes what the code does today. It is not accounting advice.

The Azerbaijani chart is a simplified placeholder, marked "draft – needs accountant review" (`templates/charts-of-accounts/az.json`). Review the accounts before you rely on them.

## Before the first document

- The chart is loaded at the company's first posting, by the company's country. **Do not add an account before that** ([chart of accounts](chart-of-accounts.md), GH #65).
- Account names are stored in English, so the screens show the English names below.
- An entry is written in the company's base currency. A document in another currency is refused.
- The entry is written shortly after the document, not in the same step. A refused entry is listed under **Reports > Posting failures**. The document stays posted. After the cause is fixed, retry is API only: `POST /api/ledger/posting-failures/{id}/retry`.

## Accounts

| Posting role | Account | Name on screen | Name in the Azerbaijani chart |
|---|---|---|---|
| `receivables` | 211 | Settlements with customers | Alıcılar və sifarişçilərin qısamüddətli debitor borcları |
| `revenue_goods`, `revenue_services` | 601 | Sales revenue | Satış |
| `vat_output` | 521 | Tax liabilities | Vergi öhdəlikləri |
| `cogs` | 701 | Cost of sales | Satışın maya dəyəri |
| `inventory` | 205 | Goods | Mallar |
| `grni` (goods received, not invoiced) | 531 | Short-term payables to suppliers and contractors | Malsatan və podratçılara qısamüddətli kreditor borcları |
| `cash` | 221 | Cash | Kassa |
| `bank` | 223 | Bank settlement accounts | Bank hesablaşma hesabları |

A company can point a role at another account (`PUT /api/ledger/roles/{role}`, permission `ledger.manage`). Entries already written do not change.

## Sales invoice

Date: the **issue date** of the invoice. Description: `Sales invoice {number}`.

| Debit | Credit | Amount |
|---|---|---|
| 211 | | Total with VAT |
| | 601 | Total without VAT, after discounts (goods and services) |
| | 521 | VAT. No line when the VAT is zero |
| 701 | | Cost of the goods issued (average cost at posting) |
| | 205 | The same cost |

The cost lines appear only for goods with a cost above zero. Services have none. Lines on the same account and side are added together.

Example (invented figures): 10 units at 100 AZN plus 18% VAT, average cost 60 AZN per unit. Dr 211 1,180; Cr 601 1,000; Cr 521 180; Dr 701 600; Cr 205 600.

## Sales credit note

Date: the **issue date** of the credit note. Description: `Sales credit note {number}`. The invoice's entry with the sides swapped, for the credited amounts only.

| Debit | Credit | Amount |
|---|---|---|
| | 211 | Credited total with VAT |
| 601 | | Credited total without VAT |
| 521 | | Credited VAT. No line when zero |
| 205 | | Goods returned, at the cost the invoice issued them at |
| | 701 | The same cost |

A price-change credit note moves no stock, so it has no 205 and 701 lines.

## Payment

Date: the **payment date**. Description: `Payment {internal payment id}`.

| Method | Debit | Credit | Amount |
|---|---|---|---|
| **Cash** | 221 | 211 | The amount paid |
| **Bank** | 223 | 211 | The amount paid |

A payment is recorded against one posted sales invoice and cannot exceed what is still owed. There is no screen or API to edit or cancel a payment.

## Manual stock receipt and goods issue

These are **Warehouse > Goods receipt** and **Warehouse > Goods issue**. Date: the day you press **Post**, by the UTC date. Between 00:00 and 04:00 in Baku this is the previous day. You cannot choose it. Description: `Stock receipt` or `Stock issue`, one entry per line.

| Document | Debit | Credit | Amount |
|---|---|---|---|
| Goods receipt | 205 | 531 | Quantity × unit cost without VAT, as entered |
| Goods issue | 701 | 205 | Quantity × average cost |

A movement with zero cost writes no entry. A receipt records no input VAT and names no supplier. Nothing in the application clears account 531 later: there are no purchase invoices or supplier payments.

The stock movements made by a sales invoice or credit note write no entry of their own: their cost is already in that document's entry.

## Reversal

- API only: `POST /api/ledger/entries/{id}/reverse` with `{ "date": "yyyy-MM-dd" }`, permission `ledger.manage`.
- It writes a new entry on **the date you give**, with the same accounts and amounts and debit and credit swapped. Description: `Reversal of entry {id}`. The original entry stays.
- One entry is reversed once. A second try is refused. The reversal is an entry of its own and can itself be reversed.
- The server does not check the date against the original entry.
- **Only the journal changes.** The invoice or credit note stays posted, the payment stays recorded, stock does not move, and the amount the invoice owes does not change.
- A manual stock document has one entry per line, so each is reversed separately.

## What does not post

- **Stock counts.** Posting a count changes stock and writes **no** entry. Account 205 then differs from the stock value.
- **Warehouse transfers.** No entry.
- **Sales orders** and unposted drafts.
- **Purchases:** purchase documents, supplier orders, supplier returns, supplier payments and input VAT are not built.
- **Cash and bank documents** in the **Cash and bank** menu are not built. Customer payments are recorded from the invoice.
- **Manual journal entries** and **opening balances:** there is no screen or API to enter them.
- **Period closing:** not built.

## Where to check

- A posted invoice or credit note: press **Actions** and look under **Journal entries**. Payments are not listed there.
- **Reports > Account card** and **Reports > Trial balance** (`ledger.read`).

## For developers

Rules: `src/Modules/Ledger/ErpCore.Modules.Ledger/Application/PostingRules.cs`. Reversal: `Domain/JournalEntry.cs`, `Endpoints/LedgerEndpoints.cs`. Stock kinds: `src/Modules/Inventory/ErpCore.Modules.Inventory/Infrastructure/StockPostingService.cs`.
