# Not yet on screen

## Purpose

A short list of features that are ready in the backend but have **no screen** in the SPA. Today these features work only through the API; the screens to click have not been built yet. Full status: [status.md](../../status.md). API details (endpoints, permissions, request/response, tests): [api-appendix.md](api-appendix.md).

## Not in the menu yet

What is not built yet is not shown, to any role: there is no menu item or button for it. An item that is missing from the menu can also be hidden by your role ([navigation](navigation.md)).

| Menu or screen | Not there yet | Reason |
|---|---|---|
| Purchases | Purchase documents, Supplier orders, Returns to suppliers, Purchase analysis | The screens are not built yet |
| Cash and bank (the whole section) | Cash receipt order, Cash payment order, Bank statements, Cash desks, Bank accounts, Cash flow | The screens are not built yet |
| Goods receipt, Goods issue and Warehouse transfer journals | **Copy**, **Post**, **Mark for deletion**, **Print** | A posted stock document cannot be changed, and there is no saved draft yet |
| A posted stock document | **Print**, **Create based on**, **Actions** | Not built yet |
| A new stock document | **Save** | These documents have no saved draft yet |

## Backend ready, no screen

- **Sales:** sending an invoice to the buyer, deleting a sales order. Orders, invoices, marking a draft for deletion and creating credit notes have screens: [sales documents](sales-documents.md).
- **Payments and receivables:** closing debts other than by a payment on an invoice. Recording a payment has a screen: [sales documents](sales-documents.md#record-a-payment).
- **Ledger (accounting):** one list of all journal entries, reversal (storno), retrying a single posting failure (the screen retries all) and posting roles. The [chart of accounts](chart-of-accounts.md), the [trial balance](reports.md#trial-balance), the [account card](reports.md#account-card) and the [posting failures](reports.md#posting-failures) have screens.
- **Stock:** a transfer that is sent and then received. The server can record what arrived, but no setting switches two-step transfers on and no screen shows them ([API appendix](api-appendix.md)).
- **Roles and permissions:** managing roles and their permissions. Inviting, resending, revoking, accepting, changing a member's roles and disabling a member have screens: [invitations](invitations.md).
- **Member selling limit:** a member's own price list and largest discount are saved through the API only. Orders, invoices and price credit notes are checked against them, but no screen sets the limit or shows the lowest prices. The refusal of a price that is too low shows in English ([API appendix](api-appendix.md#members-lowest-selling-price)).
- **Catalog extras:** barcodes. Price lists are created on screen under **Sales > Price lists** and a price for one product is added on its card ([set prices](set-prices.md)); renaming or deleting a list is not there. The offered VAT rates and the default are set on the [Settings](settings.md) screen. The legal rates stay fixed in the code per country. Switching a rate off is never a way to say "not a VAT payer" (#83, #89). Background: [ADR-0009](../../adr/0009-company-configurable-vat-rates.md).
- **Loading from a file:** creating products and customers from an XLSX or CSV file, with a check that saves nothing first ([API appendix](api-appendix.md)). Prices are not loaded.
- **Product and warehouse codes:** the rule for automatic codes (prefix, digits, year, start number) and a preview of the next one. No code is given on saving yet: you still type it ([API appendix](api-appendix.md)).
- **Audit:** erasing personal data (GDPR). Reading and downloading the log has a [screen](audit-log.md).
- **MCP:** the `/mcp` server — with a bearer token and a permission, only your own company's data.

## No screen at all (planned)

- **On stock documents:** no saved draft, copy, print or deletion mark yet ([stock documents](stock-documents.md#not-on-screen-yet)).
- **The e-qaimə panel:** does not exist (A2 rollout step 7; #102 blocked).
- **The Onboarding screen** does not exist.

## Note

The features in this list have backend tests that exist and pass; "ready" here means **the API, not a screen**. For an owner, a feature without a clickable screen does not count as "Ready" — [status.md](../../status.md) shows this difference explicitly.

## Related pages

- [navigation.md](navigation.md) — the menu
- [invitations.md](invitations.md) — accepting invitations (has a screen)
- [reports.md](reports.md) — the reports (have a screen)
- [api-appendix.md](api-appendix.md) — API details
