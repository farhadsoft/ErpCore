# Audit log: who changed what

## Purpose

Read your company's audit log on screen, filter it and download it (web app: GH #306).

## Prerequisites

- A signed-in session ([getting-started](getting-started.md)).
- Permission `audit.entries.read` (starter roles: Admin and Accountant).

## Read the log

1. Open **Settings > Audit log** (in the **System** group). The entries of all time are listed, newest first, 50 at a time.
2. Each entry is one row: date and time, the user's e-mail (or ID; "System" when there is no user), the action, the record type, the start of the record ID, and the names of the changed fields.
3. Click a row (or press → or Enter) to open it: a table **Field / Before / After**, the full record ID and **All history of this record**, which lists every entry about that record. ← closes the row, ↑ and ↓ move between rows. An empty value shows as "—"; a personal value shows as "personal data — hidden".
4. Press **Load more** for older entries.

## Filter

1. Fill in any of **Record type**, **Record ID**, **User** and **Action**, then press **Apply**. Typed filters do nothing until you press it.
2. **User** is a list of the company's members, disabled ones included, by email. A pending or revoked invitation is not listed. If the list cannot be loaded, type the full user ID.
3. **Period** applies at once. The days are those of the company's time zone ([Settings](settings.md)), the one the times in the list are shown in, and the end day is included. A start after the end shows "The start date cannot be after the end date."
4. **Clear** removes the filters and the period.

## Download

Press **CSV** or **XLSX**. The file (`audit-entries.csv` or `.xlsx`) holds the applied filters and the period, not only the rows on screen. The download is itself recorded in the log. A failure shows "Could not export: {reason}" and you stay on the screen. 100,000 rows or more is refused: narrow the filters.

## Expected result

The entries match the filters. More than one row can be open at a time. Under the table are the number of entries shown and the note "Personal fields are hidden; passwords and keys are masked." With none you see "No audit entries yet." or "No entries match these filters."

## Limits

- What goods cost (on receipts, stock, transfers and sales, and in opening debts to suppliers) shows as `***` without the permission `inventory.cost.read`, on screen and in the file. Amounts of journal entries need `ledger.read`. Amounts of money paid out (to suppliers, expenses, transfers, the owner's money) need `payments.out`.
- Prices in price lists, price-setting documents and product cards, sale prices too, also show as `***` without `inventory.cost.read`. The ready-made Admin and Accountant roles see all of these values.
- Failed sign-ins and account lockouts are not shown on this screen: they are kept outside the company log, so the **Action** list does not offer them.
- **Record type** suggests names as you type (for example "Sign-in session"); the technical name also works. **Record ID** is free text.

## Common errors

| Message | Cause and fix |
|---|---|
| "You do not have permission to read the audit log." | Your role lacks `audit.entries.read`. Ask an administrator. |
| "Enter the full user ID." | The typed user ID is not complete. |

## Related pages

- [api-appendix.md](api-appendix.md) — the same data by API
- [navigation.md](navigation.md)
