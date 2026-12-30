# Ledger

## What it is for

The append-only double-entry journal and its reports (`src/Modules/Ledger/`).

## Feature status

| Feature | Status | Evidence |
|---|---|---|
| Trial balance on screen | DONE | **Reports > Trial balance** (`src/Web/erpcore-web/src/ledger/TrialBalance.tsx`, `ledger/trialBalance.test.tsx`, PR #276); `GET /api/ledger/trial-balance` |
| Journal entries of one sales document | DONE | **Entries and movements** on a posted invoice ([sales.md](sales.md)) |
| Account card screen (the journal, one account at a time) | DONE (not checked in a browser) | **Reports > Account card** (`ledger/AccountCard.tsx`, `ledger/accountCard.test.tsx`); `GET /api/ledger/accounts/{code}/entries`, `GET /api/ledger/entries/{id}` |
| Posting failures screen, with **Retry all** | DONE (not checked in a browser) | **Reports > Posting failures** (`ledger/PostingFailures.tsx`, `ledger/postingFailures.test.tsx`); `GET /api/ledger/posting-failures`, `POST /api/ledger/posting-failures/retry` |
| Documents without a journal entry on screen | DONE (not checked in a browser) | **Reports > Posting failures**, second list (`ledger/UnpostedDocuments.tsx`, `ledger/unpostedDocuments.test.tsx`); `GET /api/ledger/unposted` |
| One list of all journal entries | NOT STARTED | No API route lists them |
| Reversal and retrying a single posting failure on screen | NOT STARTED | API only |
| Chart of accounts screen | DONE (list, add, rename, deactivate) | **Settings > Chart of accounts** (`src/Web/erpcore-web/src/ledger/ChartOfAccounts.tsx`, `chartOfAccounts.test.tsx`, PR #308); `GET`/`POST /api/ledger/accounts`, `PUT /api/ledger/accounts/{code}` |

Opening cash and bank money posts to the journal too, against the account of the role `opening_balance` (`000` in the Azerbaijani, Ukrainian and Polish charts, `9000` in the German one); see [payments.md](payments.md), workflow 9. Such an entry is not reversed in the journal (`409 ledger.reverse_payment_instead`, `LedgerService.cs`), and a figure not yet posted counts as a document without a journal entry (`PaymentsJournalDue.cs`).

## User workflow: trial balance

Role needed: `ledger.read` (`Admin`, `Accountant`).

1. Open **Reports > Trial balance**. Result: one row per account with debit, credit and difference, and a total.
2. Choose a period. Result: only the entries of that period. No opening balance is included.

## User workflow: chart of accounts

Role needed: `ledger.read` to read, `ledger.manage` to change (`Admin`, `Accountant`).

1. Open **Settings > Chart of accounts**. Result: all accounts by code.
2. Press **Create**, fill in **Code**, **Name**, **Type**, **Parent account**, press **Save**. Result: the account is listed.
3. Click a code, change **Name** or clear **Active**, press **Save**. Result: the row changes.

## Count differences for a company that already has a chart

The two accounts come with the chart template only when the chart is first loaded. An existing company adds them once. `ledger.manage` is needed.

1. **Settings > Chart of accounts**: add two accounts, of type revenue for the surplus and type expense for the shortage. Never pick an account that is used for stock, sales revenue or receivables: the reports would no longer reconcile. The server does not check this.
2. `PUT /api/ledger/roles/stock_count_gain` and `PUT /api/ledger/roles/stock_count_loss` with `{ "accountCode": "…" }`. There is no screen for this.
3. `GET /api/ledger/posting-failures?unresolved=true`, then `POST /api/ledger/posting-failures/retry` once for all of them (**Retry all** on the screen). An entry takes the count's date.

A count made after the update that stays in the "not in the journal" figure, with no failed posting listed, is for the administrator: look in the server log.

## How to test it in the UI

1. Sign in as Admin and post a sales invoice.
2. Open **Reports > Trial balance**. Expected: after the posting reaches the ledger, total debit equals total credit.
3. Choose a period with no entries. Expected: "No journal entries in the chosen period."
4. Set the start date after the end date. Expected: "The start date cannot be after the end date."
5. Open **Reports > Posting failures** (`ledger.read`). Expected: below the failures, a second list headed **Documents without a journal entry**. When nothing is missing it says "Every document is in the journal or among the posting failures." A filled list cannot be made from the screens (`ledger/unpostedDocuments.test.tsx` covers it).

## How to test the chart of accounts in the UI (PR #308)

1. Sign in as Admin and open **Settings > Chart of accounts**. Expected: a table of accounts.
2. Press **Create**, enter code `9999`, name `Test`, press **Save**. Expected: the row appears with **Active**.
3. Press **Create** again with code `9999`. Expected: "The code 9999 already belongs to the account “Test”. Enter another code.", and **Code** is marked (`ledger/ChartOfAccounts.tsx`, PR #1656).
4. Click `9999`, clear **Active**. Expected: a warning about automatic postings. Press **Save**: the status is **Inactive**.

## Limits and known gaps

- Posting roles are set by API only. An account cannot be deleted.
- The server does not check that a parent account exists (`LedgerService.CreateAccountAsync`); the screen only offers existing codes.

- No download button and no opening balance on the trial balance or the account card.
- The account card shows the first 500 lines of a period; the server cuts there without saying so, so the screen warns when it gets 500.
- A posting failure carries the source's ID, not the document number.
- **Documents without a journal entry** shows the oldest 200 and the total. A document counts 15 minutes after it was recorded. A stock count older than the company's oldest count in the journal is left out, so a company with no count in the journal is not warned about counts.
