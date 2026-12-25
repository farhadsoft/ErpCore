# What is new in 0.1.9

Version 0.1.9 is released on 25 December 2026. The full list is in the [changelog](../../../CHANGELOG.md). Upgrading from 0.1.8: [self-hosting](../../self-hosting.md).

## Read before you upgrade

- **The database changes.** The upgrade applies the change by itself. Make a backup first.
- **If you upgrade from 0.1.7 or older,** first read [What is new in 0.1.8](whats-new-0.1.8.md) and do its steps before the backup.
- **A member limited to some warehouses writes on today's date only:** a sale, a return, a posting, a payment, a refund, a shop expense, an undo and a goods receipt. A draft of an earlier day is posted by the office, or re-dated to today first. Customer orders, and members without a limit, are as before. See [several shops](several-shops.md#8-limit-a-member-to-their-own-warehouses).
- **A credit note cannot be dated before its invoice.**
- **The reconciliation on the Receivables report now compares the report's own total with account 211,** so a payment or credit note dated before its invoice can now show as a difference.
- **`/health` may answer `Degraded`** if a posted document has no journal entry.
- **Keyboard keys change.** A member who may use every section now has six: **Alt+5** opens Reports and **Alt+6** opens Settings.
- **Expense rights do not change.** In a company that already existed, only **Admin** records and reverses expenses; the Shop manager records those of the own shop.

## New

- **Expenses on screen** under **Cash and bank > Expenses**, with expense articles for the administrator. See [expenses](expenses.md).
- **Load from file** above the product list and the customer list. A bad row stops the whole load; existing records are not changed. See [products](products.md#load-products-from-a-file) and [customers](partners.md#load-customers-from-a-file).
- **The selling limit of a member** is set under **Settings > Users and roles**. See [selling limit](invitations.md#selling-limit-of-a-member).
- **Documents without a journal entry** are listed on **Reports > Posting failures**. See [documents without a journal entry](reports.md#documents-without-a-journal-entry).
- **A stock count warns of unposted sales invoices and returns** that hold a counted product. See [stocktaking](stocktaking.md#invoices-and-returns-that-are-not-posted-yet).
- **The kind of a warehouse** (warehouse or shop) and **the number of a customer order** are shown on screen.
- **Moving the closing date back** now asks first.

## New (API only, no screen)

- **A company that is not a VAT payer** records its status from a date. An Azerbaijani company that is not a VAT payer on the invoice date posts without a tax number (VÖEN).
- **A print form without tax numbers, for companies of Azerbaijan,** for a document of a time when the company was not a VAT payer. The stored and emailed PDF stays the full form.
- **The member list** answers each member's selling limit.

Routes: [API appendix](api-appendix.md).

## Fixed

- **A signed-in user is no longer sent to the sign-in page** when a second request arrives while the sign-in is renewed.
- **After a lost answer** the expense, payment and money-back windows say that it is not known whether it was recorded. Check before you enter it again.
- **Receipts, issues and transfers** refuse a quantity or unit cost with more than four decimals.
- **After a restart of the database** `/health` no longer answers `503` once.
- **In Polish,** an open posting failure reads "Otwarty".

## Not ready yet

- The VAT status and the print form without tax numbers have no screen.
- The server does not yet refuse the print form without tax numbers for a company of another country.
- Product series, journal entries for customer advances and old debts, and two-step transfers are being built. No setting switches them on.
- Goods counted on paper and typed in after a sale are not noticed by the stock count check. Save right after counting.
- A goods issue and a transfer are still dated today.
- The Azerbaijani, Ukrainian and Polish texts of this release have no native read.
