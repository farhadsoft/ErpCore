# Not yet on screen

## Purpose

A short list of features that are ready in the backend but have **no screen** in the SPA. Today these features work only through the API; the screens to click have not been built yet. Full status: [status.md](../../status.md). API details (endpoints, permissions, request/response, tests): [api-appendix.md](api-appendix.md).

## Backend ready, no screen

- **Sales:** sending an invoice to the buyer, deleting a sales order. Orders, invoices, marking a draft for deletion and creating credit notes have screens: [sales documents](sales-documents.md).
- **Payments and receivables:** closing debts other than by a payment on an invoice. Recording a payment has a screen: [sales documents](sales-documents.md#record-a-payment).
- **Ledger (accounting):** one list of all journal entries, reversal (storno), retrying a posting failure and posting roles. The [chart of accounts](chart-of-accounts.md), the [trial balance](reports.md#trial-balance), the [account card](reports.md#account-card) and the [posting failures](reports.md#posting-failures) have screens.
- **Roles and permissions:** managing roles and their permissions. Inviting, resending, revoking, accepting, changing a member's roles and disabling a member have screens: [invitations](invitations.md).
- **Catalog extras:** creating price lists, their prices, and barcodes. The list of price lists (name and currency) is read-only on screen under **Sales > Price lists**. The offered VAT rates and the default are set on the [Settings](settings.md) screen. The legal rates stay fixed in the code per country. Switching a rate off is never a way to say "not a VAT payer" (#83, #89). Background: [ADR-0009](../../adr/0009-company-configurable-vat-rates.md).
- **Audit:** erasing personal data (GDPR). Reading and downloading the log has a [screen](audit-log.md).
- **MCP:** the `/mcp` server — with a bearer token and a permission, only your own company's data.

## No screen at all (planned)

- **The e-qaimə panel:** does not exist (A2 rollout step 7; #102 blocked).
- **The Onboarding screen** does not exist.
- **"Coming soon" items:** purchase documents, supplier orders, returns to suppliers, cash and bank and others; the [navigation](navigation.md) page lists them.

## Note

The features in this list have backend tests that exist and pass; "ready" here means **the API, not a screen**. For an owner, a feature without a clickable screen does not count as "Ready" — [status.md](../../status.md) shows this difference explicitly.

## Related pages

- [navigation.md](navigation.md) — the "Coming soon" items
- [invitations.md](invitations.md) — accepting invitations (has a screen)
- [reports.md](reports.md) — the reports (have a screen)
- [api-appendix.md](api-appendix.md) — API details
