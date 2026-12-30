# Chart of accounts

## Purpose

See your company's accounts, add one, rename one, or switch one off (GH #308).

## Prerequisites

- A signed-in session ([getting-started](getting-started.md)).
- `ledger.read` to see the list, `ledger.manage` to change it (starter roles Admin and Accountant have both).

## Add an account

The standard chart of your company's country arrives with its first posting. You may add your own accounts before that: until the company has a journal entry, a posting adds the standard accounts you do not have and leaves yours as they are. It uses your account for a posting role only when the account has the standard code, the standard type and a standard name (the English one or the chart's own language). Otherwise the document stays posted, but its journal entry is not written. It is listed under **Reports > Posting failures** with the role's name. Point the role at your account (`PUT /api/ledger/roles/{role}`) and press **Retry all**.

For a company in Azerbaijan the standard accounts have Azerbaijani names, also when the screen is in English. A company whose accounts were created in English gets the Azerbaijani names at its next posting, once: only an account that still has the English standard name. A name you chose is kept, and so is an English name you set afterwards.

1. Open **Settings > Chart of accounts** (in the **Accounting** group). The columns are **Code**, **Name**, **Type**, **Parent account** and **Status**.
2. Press **Create**.
3. Enter **Code** (up to 20 characters) and **Name** (up to 200), choose **Type** (Asset, Liability, Equity, Revenue, Expense) and, if needed, **Parent account**.
4. Press **Save**. Expected result: the account is in the list. A code already in use is refused.

## Rename or switch off

1. Click the account's **Code**.
2. Change **Name**, or clear **Active**. The code, type and parent cannot be changed.
3. When you clear **Active**, the dialog warns: "If automatic postings use this account, their entries will be refused while it is inactive."
4. Press **Save**. **Cancel** closes without saving.

## Limits

- Accounts cannot be deleted.
- This screen does not set which account each posting role uses (API: `PUT /api/ledger/roles/{role}`).
- There is no search, filter or download.
- Without `ledger.manage` there is no **Create** button and the codes are not links. After your role is changed, reload the page.
- A refused save is explained in the language of the program. A refusal the program has no sentence for shows the server's English text with a code.

## Common errors

| Message | Cause and fix |
|---|---|
| "You do not have permission to read the ledger." | Your role lacks `ledger.read`. |
| "You do not have permission to change accounts." | Your role lacks `ledger.manage`. |
| "The code … already belongs to the account “…”. Enter another code." | Use another code. If the list on your screen is older than that account, the message does not name it: "An account with the code … already exists. Enter another code." |

## Related pages

- [reports.md](reports.md#trial-balance) — trial balance
- [api-appendix.md](api-appendix.md)
