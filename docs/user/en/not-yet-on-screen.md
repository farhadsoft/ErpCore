# Not yet on screen

## Purpose

A short list of features that are ready in the backend but have **no screen** in the SPA. Only the items under **Backend ready, no screen** work through the API. Full status: [status.md](../../status.md). API details (endpoints, permissions, request/response, tests): [api-appendix.md](api-appendix.md).

## Not in the menu yet

What is not built yet is not shown, to any role: there is no menu item or button for it. An item that is missing from the menu can also be hidden by your role ([navigation](navigation.md)).

| Menu or screen | Not there yet | Reason |
|---|---|---|
| Purchases | Purchase documents, Supplier orders, Returns to suppliers, Purchase analysis | The screens are not built yet |
| Cash and bank | Cash receipt order, Cash payment order, Bank statements, Bank accounts, Cash flow | The screens are not built yet |
| Goods receipt, Goods issue and Warehouse transfer journals | **Copy**, **Post**, **Mark for deletion**, **Print** | Not built yet. A draft of a receipt or a transfer is posted and marked in its own window ([stock documents](stock-documents.md#save-a-receipt-or-a-transfer-and-post-it-later)) |
| A posted goods receipt, goods issue or warehouse transfer | **Create based on**, **Entries and movements**; **Print** on a goods issue | Not built yet. A goods receipt and a transfer have **Print** ([stock documents](stock-documents.md#print-a-posted-goods-receipt)) |
| A new goods issue | **Save** | It has no saved draft yet |

## Backend ready, no screen

- **Sales:** sending an invoice to the buyer, deleting a sales order. Orders, invoices, marking a draft for deletion and creating credit notes have screens: [sales documents](sales-documents.md).
- **Payments and receivables:** you cannot write off a debt or net it against another one, on screen or through the API. Paying an [old debt](old-debts.md) has a screen (taking money on a customer order, giving it back, undoing it and taking it back from an invoice do have a screen: [money on a customer order](sales-documents.md#money-on-a-customer-order)). Recording a payment has a screen: [sales documents](sales-documents.md#record-a-payment).
- **Ledger (accounting):** reversal (storno), retrying a single posting failure (the screen retries all) and posting roles. A list of all journal entries does not exist, on screen or through the API. The [chart of accounts](chart-of-accounts.md), the [trial balance](reports.md#trial-balance), the [account card](reports.md#account-card) and the [posting failures](reports.md#posting-failures) have screens.
- **Roles and permissions:** you cannot create or edit a role or its permissions, on screen or through the API. Inviting, resending, revoking, accepting, changing a member's roles and disabling a member have screens: [invitations](invitations.md). Ending a member's signed-in sessions has no screen ([API appendix](api-appendix.md)).
- **Member selling limit:** the limit is set and removed under [Settings > Users and roles](invitations.md#selling-limit-of-a-member). The list of users shows each member's limit. No screen lists the lowest prices ([API appendix](api-appendix.md#members-lowest-selling-price)).
- **Catalog extras:** barcodes. Price lists are created on screen under **Sales > Price lists** and a price for one product is added on its card ([set prices](set-prices.md)); renaming or deleting a list is not there. The offered VAT rates and the default are set on the [Settings](settings.md) screen. The legal rates stay fixed in the code per country. Switching a rate off is never a way to say "not a VAT payer" (#83, #89). Background: [ADR-0009](../../adr/0009-company-configurable-vat-rates.md).
- **Product and warehouse codes:** the rule for automatic codes (prefix, digits, year, start number) and a preview of the next one. The rule has no screen ([API appendix](api-appendix.md)).
- **Audit:** erasing personal data (GDPR) has no screen and no API. The server's administrator does it with `scripts/audit-maintenance.sh`. Reading and downloading the log has a [screen](audit-log.md).
- **MCP:** the `/mcp` server — with a bearer token and a permission, only your own company's data.

## No screen at all (planned)

- **On stock documents:** no copy yet, and no saved draft or print for a goods issue ([stock documents](stock-documents.md#not-on-screen-yet)).
- **The e-qaimə panel:** does not exist (A2 rollout step 7; #102 blocked).
- **The Onboarding screen** does not exist.

## Note

The items under **Backend ready, no screen** have an API; "ready" there means **the API, not a screen**. For an owner, a feature without a clickable screen does not count as "Ready" — [status.md](../../status.md) shows this difference explicitly.

## Related pages

- [navigation.md](navigation.md) — the menu
- [invitations.md](invitations.md) — accepting invitations (has a screen)
- [reports.md](reports.md) — the reports (have a screen)
- [api-appendix.md](api-appendix.md) — API details
