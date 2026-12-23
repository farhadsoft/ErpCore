# Chart of accounts

## Purpose

See your company's accounts, add one, rename one, or switch one off (GH #308).

## Prerequisites

- A signed-in session ([getting-started](getting-started.md)).
- `ledger.read` to see the list, `ledger.manage` to change it (starter roles Admin and Accountant have both).

## Add an account

**Do not add an account before the company's first posting.** Once the company has any account, the standard chart is not loaded and journal entries are not made (GH #65). See [first day](first-day.md#before-the-first-posting-do-not-add-accounts).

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
- Server messages, such as a code already in use, are shown in English.

## Common errors

| Message | Cause and fix |
|---|---|
| "You do not have permission to read the ledger." | Your role lacks `ledger.read`. |
| "You do not have permission to change accounts." | Your role lacks `ledger.manage`. |
| "An account with the code '…' already exists." | Use another code. |

## Related pages

- [reports.md](reports.md#trial-balance) — trial balance
- [api-appendix.md](api-appendix.md)
