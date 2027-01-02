# API appendix: backend-only features

## Purpose

This page is the endpoint detail for the features listed in [not-yet-on-screen.md](not-yet-on-screen.md) that **work only through the API today**: sending an invoice, deleting an order, reversing a ledger entry, retrying a single posting failure, mapping posting roles, ending a member's sessions, barcodes, the rule for automatic product and warehouse codes and MCP. These features have no screen in the SPA; they are driven by HTTP requests, not clickable pages. Some sections below describe the API behind a screen that now exists ([inventory](stocktaking.md), [settings](settings.md), [sales documents](sales-documents.md), [reports](reports.md), [chart of accounts](chart-of-accounts.md), [audit log](audit-log.md), [search](navigation.md), list downloads, loading from a file). Current feature status: [status.md](../../status.md).

Every endpoint, permission, request/response field and error code was **read from the source** (`src/Modules/*/Endpoints/*.cs`); nothing is invented. The company, person, GUID and amount values in the example payloads are fictitious; no token or secret is shown.

## Common rules

- **Authentication:** the API is called either with the BFF session cookie (the SPA's own fetch requests) or with an OpenIddict **bearer access token**. `/mcp` accepts a bearer token only (never the session cookie). The token is read from the `Authorization` header only, not from a query parameter or a form field. Every endpoint has `.RequireAuthorization()` and, for a business operation, `.RequirePermission(...)`.
- **Missing permission:** `403 Forbidden`. A permission is granted in the current company (through a role); the Admin role holds every permission (`*`). Starter roles: **Admin** (all), **Accountant**, **Sales**, **Shop manager**, **Cashier**, **Shop expenses**, **Warehouse**, **Price editor** — each section notes which role holds which permission. Shop manager holds everything Sales does, plus `payments.shop_expense`; it is not repeated where Sales is named. Cashier holds only some of them and is named where it does. Shop expenses holds only `payments.shop_expense`, and Price editor only `sales.price.edit`.
- **Tenant isolation (RLS):** every request sees only the rows of the token's/cookie's company. A foreign id answers `404` (it does not confirm existence).
- **Amounts and quantities:** every money and quantity field is a **decimal string** in JSON (`"100.00"`), never a JSON number. Sending a number is refused with `400`: sales answers `sales.amount_format`; payments and inventory refuse the body before any error code is assigned. Dates are `yyyy-MM-dd`.
- **Error format:** RFC 7807 Problem Details; the machine-readable code travels in the `code` extension, field errors in `errors`.
- **Repeatability:** the `Idempotency-Key` header is wired on **exactly 56 `POST` routes** on `main` (`IdempotencyFilter`): `POST /api/payments/payments`, `POST /api/payments/payments/{id}/reverse`, `POST /api/payments/refunds`, `POST /api/payments/refunds/{id}/reverse`, `POST /api/payments/expenses`, `POST /api/payments/expenses/{id}/reverse`, `POST /api/payments/till-counts`, `POST /api/payments/till-counts/{id}/reason`, `POST /api/payments/shop-expenses`, `POST /api/payments/orders/{orderId}/advances`, `POST /api/payments/orders/{orderId}/advances/refunds`, `POST /api/payments/advances/{id}/reverse`, `POST /api/payments/advance-applications/{id}/reverse`, `POST /api/payments/openings`, `POST /api/payments/openings/{id}/reverse`, `POST /api/payments/transfers`, `POST /api/payments/transfers/{id}/reverse`, `POST /api/payments/owner-money`, `POST /api/payments/owner-money/{id}/reverse`, `POST /api/payments/supplier-payments`, `POST /api/payments/supplier-payments/{id}/reverse`, `POST /api/payments/supplier-opening-debts`, `POST /api/payments/supplier-opening-debts/{id}/reverse`, `POST /api/payments/opening-debts`, `POST /api/payments/opening-debts/{id}/reverse`, `POST /api/payments/opening-advances`, `POST /api/payments/opening-advances/{id}/reverse`, `POST /api/payments/opening-advances/{id}/uses`, `POST /api/payments/opening-advances/{id}/refunds`, `POST /api/payments/opening-debts/import/apply`, `POST /api/payments/supplier-opening-debts/import/apply`, `POST /api/sales/orders`, `POST /api/sales/orders/{id}/invoice`, `POST /api/sales/orders/{id}/transfer` (the key is required), `POST /api/sales/invoices`, `POST /api/sales/invoices/{id}/credit-notes`, `POST /api/sales/invoices/{id}/post`, `POST /api/sales/vat-statuses`, `POST /api/inventory/receipts`, `POST /api/inventory/documents/{id}/receipts`, `POST /api/inventory/documents/{id}/return-confirmations`, `POST /api/inventory/documents/{id}/returns`, `POST /api/inventory/documents/{id}/write-offs`, `POST /api/inventory/issues`, `POST /api/inventory/transfers`, `POST /api/inventory/counts`, `POST /api/inventory/opening-stock`, `POST /api/inventory/opening-stock/{id}/cancel`, `POST /api/inventory/receipts/{id}/cancel`, `POST /api/inventory/opening-stock/import/apply`, `POST /api/inventory/documents/drafts`, `POST /api/inventory/documents/drafts/{id}/post`, `POST /api/payments/customers/{id}/payment` (the key is required). A repeat with the same key by the same user replays the first answer with `Idempotent-Replay: true` for 24 hours; another user with that key gets `409 idempotency.key_used`. Other `POST` routes (such as `warehouses`, `ledger/accounts`, `invitations`, `price-lists`, `parties`, and the checks `POST /api/inventory/opening-stock/import`, `POST /api/payments/opening-debts/import` and `POST /api/payments/supplier-opening-debts/import`) do not attach this filter.
- **Numbering:** document numbers come only from the **Numbering** module (gapless series); a number is never derived from an ID. Numbering has no separate HTTP endpoint — it is called internally during posting (`NumberSeriesServiceTests`).

---

## 1. Sales orders and invoices (`/api/sales`)

Source: `src/Modules/Sales/ErpCore.Modules.Sales/Endpoints/SalesEndpoints.cs`, `SalesWire.cs`, `SalesProblems.cs`. Every amount/quantity field is a decimal string.

### Endpoints

| Method + path | Permission | Request body | Success response | Result |
|---|---|---|---|---|
| `GET /api/sales/orders` | `sales.read` | — (`from`, `to`, `q`, `customerId`, `status`, `limit`, `cursor` query) | `200` `OrderResponse[]` | Lists the company's orders, newest first; `cursor` means "older than this id" |
| `GET /api/sales/orders/{id}` | `sales.read` | — | `200` `OrderResponse` | Reads one order |
| `POST /api/sales/orders` | `sales.write` | `OrderBody` | `201` `OrderResponse` | Creates a draft order |
| `PUT /api/sales/orders/{id}` | `sales.write` | `OrderBody` | `200` `OrderResponse` | Changes a draft order |
| `DELETE /api/sales/orders/{id}` | `sales.write` | — | `204` | Deletes a draft order |
| `GET /api/sales/old-price-sales` | `sales.price.override` (Admin) | — (`from`, `to`, `warehouseId`, `limit`, `cursor`) | `200` `[{id, date, orderId, orderNumber, invoiceId, invoiceNumber, lineNo, warehouseId, productId, productName, unitCode, quantity, unitPrice, discountPercent, lowestPrice, deposit, currency, createdBy, postedBy, recordedAt}]` | Lists posted invoice lines sold at the price of an order of an earlier day, below the lowest price the invoice's creator could give on the day of posting (`lowestPrice`), or let through only by the order's money (`lowestPrice` is then the lowest price of the member who posted, unless the creator's was already above the price); the latest posting first. `lowestPrice` is null when no price list had the product. `date` is the invoice's issue date, `recordedAt` the moment of posting. `deposit` (all the money taken on the order less what was given back, also what its earlier invoices used) needs `payments.read`, otherwise null |
| `POST /api/sales/orders/{id}/invoice` | `sales.write` | `InvoiceOrderBody` | `201` `InvoiceResponse` | Makes a draft invoice of all or part of an order |
| `GET /api/sales/orders/transferable` | `sales.order_transfer` | — (`limit`, `cursor`) | `200` `TransferableOrderResponse[]` | Orders of every shop with goods left to send, newest first, with no price and no customer; `cursor` means "older than this id" |
| `POST /api/sales/orders/{id}/transfer` | `sales.order_transfer` | `OrderTransferBody`, `Idempotency-Key` header required | `201` `{documentId, number}` | Sends goods of the order to the order's warehouse as a transfer dated today |
| `GET /api/sales/invoices` | `sales.read` | — (`kind`, `status`, `customerId`, `from`, `to`, `q`, `warehouseId`, `correctsInvoiceId`, `limit`, `cursor`) | `200` `InvoiceResponse[]` | Lists invoices and credit notes, newest first; `cursor` means "older than this id" |
| `GET /api/sales/invoices/drafts/count` | `sales.read` | — (`to` query, `yyyy-MM-dd`) | `200` `{count}` | How many invoices and credit notes are saved and not posted, dated up to `to`, without those marked for deletion |
| `GET /api/sales/invoices/{id}` | `sales.read` | — | `200` `InvoiceResponse` | Reads one invoice/credit note |
| `GET /api/sales/invoices/{id}/pdf` | `sales.read` | — | `200` `application/pdf` (file) | Downloads the PDF of a posted document. `?form=simple` leaves out the tax number of the seller and of the buyer (decision 101): only for a document of a company of Azerbaijan that was not a VAT payer (`409` `sales.print_form_not_allowed`), rendered on each request, never stored, file `<number>-simple.pdf`. Any other value: `400` `sales.print_form_unknown` |
| `GET /api/sales/invoices/{id}/pdf-preview` | `sales.read` | — | `200` `application/pdf` | Renders a draft as a PDF with a `QARALAMA` watermark and no number; a posted one answers `409`, and so does an invoice draft whose VAT status changed since it was saved (`sales.vat_status_changed`: open and save it). `?form=simple` as on `/pdf` |
| `POST /api/sales/invoices` | `sales.write` | `InvoiceBody` | `201` `InvoiceResponse` | Creates a draft invoice |
| `PUT /api/sales/invoices/{id}` | `sales.write` | `InvoiceBody` | `200` `InvoiceResponse` | Changes a draft invoice |
| `POST /api/sales/invoices/{id}/credit-notes` | `sales.credit` (+ `sales.credit_price` for `kind: "price"`) | `CreditNoteBody` | `201` `InvoiceResponse` | Creates a credit note (return of goods or price change) for a posted invoice |
| `POST /api/sales/invoices/{id}/send` | `sales.send` | empty or `{}` (`to` is forbidden) | `202 Accepted` | Emails a posted document to its buyer |
| `POST /api/sales/invoices/{id}/post` | `sales.post` (+ `sales.credit` for a credit note, + `sales.credit_price` for a price one, + `payments.write` with a `payment`) | optional `{employeeId?, version?, payment?}` | `200` `InvoiceResponse` | Numbers the document, moves stock, publishes the ledger event. An invoice of an order first uses the money held on the order, for the ordered goods it sells and at no more than the order's prices. An invoice for the retail buyer of a shop is posted only with its whole payment, see "Counter sale" below |
| `GET /api/sales/price-lists` | `sales.write` | — | `200` `[{id, name, isDefault, currency}]` | Lists the price lists a sales document may use, the default first. The cost list (Maya) is never one of them |
| `GET /api/sales/price-lists/{id}/prices` | `sales.write` | — (`on` required, `yyyy-MM-dd`; `productId` repeated, 1–100 times) | `200` `{currency, prices: [{productId, unitPrice, validFrom}], limited, lowestPrices: [{productId, lowestPrice}]}` | The price of each product on that date: the latest `validFrom` not after `on`. A product without a price is left out |
| `GET /api/sales/price-rule` | `sales.write` | — | `200` `{"rule": "free" \| "limit" \| "list", "priceListId"}` | At which prices the caller may sell: `free` (`sales.price.edit` or `sales.price.override`), `limit` (any price down to their own lowest selling price), `list` (the price list's only). `priceListId`: the list a new document of the caller starts with, or null |
| `GET /api/sales/vat-status` | any member of the company | — | `200` `{today, isVatPayer, since, nextChange}` | Whether the company is a VAT payer today. `since` is the date of the record in force (null: nothing is recorded and the company counts as a payer); `nextChange` is `{effectiveFrom, isVatPayer}` of the first later day on which the status differs, or null |
| `GET /api/sales/vat-statuses` | `identity.company.manage` (Admin) | — | `200` `[{id, effectiveFrom, isVatPayer, recordedAt, recordedBy, replaced}]` | The history of the VAT status, the latest date first. `replaced`: a later record with the same date overrides this one |
| `POST /api/sales/vat-statuses` | `identity.company.manage` (Admin) | `{"effectiveFrom": "yyyy-MM-dd", "isVatPayer": bool}`, both required | `201` the record | Records the status from a date (2000-01-01 or later, past or future). Records are never edited or deleted, and no document changes. It waits for postings in progress |

**Roles:** `sales.read` — Admin, Accountant, Sales, Cashier. `sales.write`/`sales.post` — Admin, Accountant, Sales, Cashier. `sales.send` — Admin, Accountant, Sales. `sales.credit` — Admin, Accountant, Sales, Cashier. `sales.credit_price` (lowering a price with no goods back) — Admin, Accountant only (not in the Sales role). `sales.price.edit` (typing prices and discounts on orders and invoices) — Admin and Price editor only. `sales.order_transfer` — Admin, Warehouse (never Sales); in a company that existed before this right, Admin only.

### Request bodies (fields)

- **`OrderBody`**: `customerId` (Guid, required), `orderDate` (string `yyyy-MM-dd`, required), `lines[]` (required), `version` (int; a `PUT` needs the one you read, otherwise `409` `sales.stale_version`), `warehouseId` (Guid, optional), `comment` (string, optional), `priceListId` (Guid, optional); a `PUT` that leaves out `warehouseId`, `comment` or `priceListId` clears it.
  - **`OrderLineBody`**: `productId` (Guid), `quantity` (decimal string), `unitPrice` (decimal string), `discountPercent` (decimal string, optional).
  - **Line limits** (`POST` and `PUT /api/sales/orders`): `quantity` above 0, `unitPrice` 0 or more, `discountPercent` from 0 to 100. Otherwise the request gets `400` `sales.lines_invalid` and nothing is saved. `lines[]` holds at most 500; more is `400` `sales.too_many_lines`: split the order into two. An older order with more lines can still be read, deleted, marked for deletion and invoiced in parts of at most 500 lines.
- **`OrderTransferBody`**: `fromWarehouseId` (Guid, one of the caller's warehouses), `lines[]` (`productId`, a product of the order; `quantity`, above 0; `characteristicId`, the series, only for a product kept by series). The target is the order's warehouse and is not in the body. Each product can be sent at most up to what is left: ordered, less the larger of what was taken in and what posted invoices sold, less what is on the way; what was written off may be sent again. A draft invoice does not stop a send. While two-step transfers are off, the goods are in the target at once. The answer holds no price and no customer. The order then lists the transfer, and cannot be changed or deleted (`sales.order_has_documents`).
- **`InvoiceOrderBody`**: `issueDate` (string, required), `saleDate` (string, optional), `warehouseId` (Guid, optional; without it the invoice takes the order's warehouse), `version` (int, optional: the order's version you read), `lines[]` (optional; without it everything still open on the order is invoiced).
  - **`SellLineBody`**: `orderLineId` (Guid, a line of this order, named once), `quantity` (decimal string, above 0 and at most the line's `openQuantity`), `unitPrice` and `discountPercent` (decimal strings, optional; without them the order line's). A member with a selling limit is held to it: a price or discount sent here that is below it is refused with `409` `sales.price_below_minimum`, and the order's own prices pass on an order dated today and not written ahead for it, or on any order whose money taken in advance is not all given back. `useTodayPrice` (bool, optional): sells the line at its `todayPrice` without a discount; no `unitPrice` or `discountPercent` beside it (`400` `sales.lines_invalid`), and `409` `sales.today_price_not_lower` when that price is no longer offered.
- **`InvoiceBody`**: `customerId` (Guid), `issueDate` (string, required), `saleDate` (string, optional), `warehouseId` (Guid, required), `lines[]` (at most 500; more is `400` `sales.too_many_lines`, also on the preview and the stock check), `exemptionBasis` (string, optional — VAT exemption), `dueDate` (string, optional), `version` (int; a `PUT` needs the one you read, otherwise `409` `sales.stale_version`), `comment` (string, optional), `priceListId` (Guid, optional; a `PUT` without it clears it). The list is only remembered: prices are the ones in `lines[]`.
  - **`InvoiceLineBody`**: `productId`, `quantity`, `unitPrice`, `discountPercent` (decimal strings).
- **`version` when posting an invoice or invoicing an order**: send the `version` you read. If the document was changed since, the answer is `409` `sales.stale_version` and nothing is posted or created: read the document again. Without `version` nothing is compared.
- **`CreditNoteBody`**: `issueDate` (string, optional), `lines[]`.
  - **`CreditLineBody`**: `invoiceLineId` (Guid — which invoice line), `quantity` (decimal string — returns only), `newUnitPrice` (decimal string — price changes only). A line names no series: it is the invoice line's, and a `characteristicId` sent here is refused.
- `CreditNoteBody` also has `kind`: `"return"` (default) or `"price"`. Only goods lines can be returned. A new price must be lower than the current one. A credit note draft cannot be changed.
- Credit note errors: `400` `sales.credit_kind_invalid`, `sales.credit_not_goods`, `sales.credit_price_invalid`, `sales.lines_invalid`; `409` `sales.credit_stale`, `sales.credit_zero`, `sales.credit_note_fixed`.

### Response bodies

- **`OrderResponse`**: `id`, `customerId`, `orderDate`, `status`, `invoiceId` (Guid?, the first invoice of the order that is not marked for deletion and that the caller may see), `lines[]` (`id`, `lineNo`, `productId`, `quantity`, `unitPrice`, `discountPercent`, `openQuantity`: what no invoice of the order holds yet, `todayPrice`: today's price when money is on the order and it is lower than the order's, otherwise null; only when one order is read or saved), `invoices[]` (`id`, `number`, `status`, `issueDate`, `warehouseId`, `markedForDeletion`; a member limited to some warehouses sees those warehouses' invoices), `transfers[]` (`documentId`, `number`, `documentDate`: what was sent from the order, oldest first; a member limited to some warehouses sees those of an order to their own warehouse), `version`, `customerName`, `markedForDeletion`, `warehouseId`, `comment`, `createdBy`, `priceListId`, `priceListName`. The two order reads (`GET /api/sales/orders` and `GET /api/sales/orders/{id}`), and no other answer, also carry the states, counted from the documents on every read: `sold` (`none`, `part`, `full`: what posted invoices hold); `moved` (`none`, `part`, `full`: what the warehouse of the order has taken in from its transfers; left out for an order without goods, and for one sold in full that nothing was sent for); and, only with `payments.read`, `paid` (`state`, `amount`, `total`). `total` is the order at its own prices with the VAT of its date. `amount` is the money held on the order plus, for each posted invoice of every warehouse, what was paid on it but no more than the order's part of it less credit notes; extra goods and a raised price do not count. `state` is `full` when `amount` reaches `total`, or when everything is sold and nothing is owed. `GET /api/sales/orders/{id}` also carries `toSend[]`, with the fields of the `lines[]` of `TransferableOrderResponse`.
- **`TransferableOrderResponse`**: `id`, `number`, `warehouseId` (the shop), `orderDate`, `lines[]` (`productId`, `productName`, `characteristicId` and `characteristic` for a series, else null; `quantity` ordered, `moved` taken in by the shop, `inTransit`, `leftToSend`). Only goods, and only orders that are not marked, name a warehouse and have something left. A member limited to some warehouses gets the orders of all shops.
- **`InvoiceResponse`**: `id`, `kind` (`invoice` / `credit_note`), `status`, `number` (string?, after posting), `correctsInvoiceId`, `orderId`, `customerId`, `issueDate`, `saleDate`, `dueDate`, `warehouseId`, `currency`, `net`, `vat`, `gross`, `cost`, `exemptAmount`, `exemptionBasis`, `retentionUntil`, `buyerName`/`buyerTaxId`/`buyerAddress`, `sellerName`/`sellerTaxId`/`sellerAddress`, `postedAt`, `lines[]`, `version`, `customerName`, `markedForDeletion`, `creditKind`, `comment`, `createdBy`, `priceListId`, `priceListName` (both empty on a credit note), `isVatPayer` (the VAT status the document was priced under; the preview of a draft carries it too), `employeeId` and `employeeName` (the employee who did the posting, with the name as it was then; empty on a draft and on a document posted before this field existed). A draft invoice made from an order also carries `advanceToApply` (what posting will use now of the money held on the order, `0.00` when it holds none) and `toPay` (the rest), for a caller with `payments.read`; otherwise, and where posting would refuse the money, both are left out. Each line: `id`, `lineNo`, `productId`, `productName`, `productKind`, `unitCode`, `quantity`, `unitPrice`, `discountPercent`, `vatRateCode`, `vatPercent`, `net`, `vat`, `gross`, `unitCost`, `newUnitPrice`. `GET /api/sales/invoices/{id}` of a posted invoice also fills `creditableQuantity` and `currentUnitPrice` on each line, from posted credit notes only. Both are null everywhere else, including the response of `…/post`, drafts and credit notes. `cost` and each line's `unitCost` need `inventory.cost.read`: without it `cost` is left out and `unitCost` is null.

### Error codes (SalesProblems)

- `404`: `sales.order_not_found`, `sales.invoice_not_found`, `sales.price_list_not_found`; on a transfer from an order also `inventory.warehouse_not_found` (also an inactive one) and `inventory.product_not_found`.
- `400` on a transfer from an order: `sales.idempotency_key_required`, `sales.lines_invalid`, `inventory.posting_invalid` (the source is the order's own warehouse), `inventory.characteristic_required`, `identity.period_closed`.
- `409` on a transfer from an order: `sales.order_marked`, `sales.order_no_warehouse`, `sales.order_nothing_left`, `sales.order_quantity_exceeded`, `inventory.insufficient_stock`, `inventory.write_contended`, `numbering.series_busy`.
- `409`: `sales.invoice_posted`, `sales.order_invoiced`, `sales.order_already_invoiced`, `sales.order_has_documents` (the order has invoices or transfers), `sales.order_marked`, `sales.order_quantity_exceeded`, `sales.today_price_not_lower`, `sales.order_invoice_customer_fixed`, `sales.order_money_recorded` (money was recorded on the order: it keeps its customer and warehouse and is not deleted), `sales.order_money_held` (money is held on it: its lines stay and it is not marked for deletion), `sales.order_advance_customer_mismatch` and `sales.order_advance_other_shop` (the order holds money, and the invoice being posted names another customer or warehouse), `sales.stale_version`, `sales.write_contended`, `sales.vat_status_changed`, `sales.print_form_not_allowed`, `sales.invoice_not_posted`, `inventory.insufficient_stock`, `inventory.already_posted`, `sales.exemption_basis_missing`, `sales.issue_date_out_of_order`, `sales.issue_date_before_last`, `sales.credit_note_date_before_last`, `sales.sale_date_out_of_range`, `sales.seller_tax_id_missing`, `sales.base_currency_invalid`, `sales.document_marked`, `sales.price_list_currency`, `sales.price_below_minimum`, `sales.price_date_not_allowed`, `sales.price_not_in_list`, `sales.date_not_today` (a member limited to some warehouses writes, posts or takes back a sales document on today's date only) (see below). For a counter sale: `sales.retail_buyer_full_payment_required` (with `customerName`), `sales.retail_payment_must_equal_total` (with `toPay` for a caller with `payments.read`), `sales.retail_nothing_to_pay`, `sales.retail_buyer_other_shop` and `sales.retail_buyer_not_offered` (both with `customerName` and `warehouseName`, the invoice's warehouse; the second also with `customerInUse` and `warehouseInUse`), `sales.payment_not_allowed_on_posted` (with `number`). Posting a saved draft invoice whose customer has been switched off since: `sales.invoice_customer_off` (with `customerName` and `fromOrder`).
- A caller with neither `sales.price.edit`, `sales.price.override` nor a selling limit sells at the list only. A new or changed line of an order or invoice is refused with `409`: `sales.price_change_not_allowed` (with `productCode`, `productName`, `listName`, `listPrice`), `sales.discount_change_not_allowed` (with `productCode`, `productName`), `sales.price_not_in_list` (with `productCode`, `productName`, `listName`, `on`), `sales.price_list_missing` (the company has no default list) or `sales.price_date_not_allowed` (the document is not dated the company's today; with `from`, `to`, `date`). Several refused lines come together in `priceLines`. Another list on a save without a new line is `sales.price_list_change_not_allowed` (with `listName`, the one that may be used). A caller with a selling limit and without `sales.price.edit` gets the same code for any list other than their own, the default one or the one already on the document (while its customer stays the same). A line kept as it was, or with a smaller quantity, is not checked while the customer, date and list stay. Credit notes are not checked.
- `sales.issue_date_out_of_order` is a date after today. The two `…_before_last` codes are a date before the latest posted invoice (or credit note) of that year, and carry `lastDate` (`yyyy-MM-dd`), which can be after today.
- `sales.seller_tax_id_missing`: posting without the company's tax number (VÖEN). It is asked of a company of Azerbaijan only when it is a VAT payer on the issue date (for a credit note: by the status of the invoice it corrects), and always of a company of Poland or Germany.
- `403`: `sales.credit_required` (posting a credit note needs `sales.credit`), `sales.credit_price_required` (a price credit note needs `sales.credit_price` to create or post), `sales.payment_right_required` (posting with a `payment` needs `payments.write`), `sales.sender_unconfirmed`, `sales.owner_unconfirmed` (sending needs both emails confirmed).
- `429`: `sales.send_rate_limited` (three sends per invoice per day, an hourly cap per company and a daily instance cap).
- `429`: `sales.print_rate_limited` (previews and `form=simple` copies one company may ask for in a minute, together) and `sales.print_busy` (they are drawn one at a time, and no turn came in time), both with `Retry-After`. The issued PDF has neither limit.
- `400`: `sales.line_unit_stale` (a product's unit changed after the draft was saved; `unitLines` gives every such line from 0 with `productName`, `was` and `now`), `sales.payment_not_allowed_for_customer` (with `customerName`), `sales.retail_payment_date_invalid` (with `from` and `to`; when the amount differs from what is left to pay too, a caller with `payments.read` gets both fields in `errors`, and `toPay`), `sales.request_invalid`, `sales.print_form_unknown`, `sales.amount_format`, `payments.method_invalid` (the payment of a counter sale; judged before its amount), `sales.price_list_unknown`, `sales.price_lookup_invalid`, `sales.credit_note_period_closed`, `sales.credit_note_before_invoice` (a credit note dated before its invoice, at create and at post), etc. (caller input).
- `500`: `sales.document_integrity`.
- A `to` field in the send body is refused: `sales.recipient_override_forbidden` (400) — the document goes only to the buyer's address on the invoice.

**Counter sale** (screen: [counter sale](counter-sale.md)): `payment` of `POST /api/sales/invoices/{id}/post` is `{method, amount, date?}`: `method` `cash`, `card` or `bank`, `amount` a decimal string, `date` (`yyyy-MM-dd`) from the invoice's date to the company's today, today without it. It is only for an invoice of the shop's own retail buyer and must be exactly the total less the money held on the order that this invoice uses; with nothing left to pay the invoice is posted without `payment`. The money goes into the till of the invoice's warehouse. Invoice, stock and payment are saved together or not at all.

### Member's lowest selling price

A member with a [selling limit](#6-members-invitations-and-roles-apiidentity) sells no lower than their price list less their discount. The default list is used for a product their list has no price for.

- Checked: creating and changing draft orders and invoices, invoicing an order, and price credit notes. Return credit notes and the preview are not checked.
- For a limited member, an order or invoice must be dated today when it is created, when a line is added or changed, and when an order is invoiced. They post an invoice only on its issue date.
- Without `sales.price.edit` (role **Price editor**), a limited member names only their own price list, the default one, or the one already on the document while its customer stays the same. Another is `409` `sales.price_list_change_not_allowed`.
- An unchanged line is not checked again: same product, price and discount, no larger quantity, and the same customer, date and price list. A draft saved on an earlier day and dated today is checked again, also when it is posted.
- Unmarking a marked invoice of an order: a line passes without a check only while the order still has that quantity left at the same product, price and discount. The others are checked at today's prices, with no date rule.
- A price credit note is compared on its invoice's issue date.
- `409` `sales.price_below_minimum` carries `productCode`, `productName`, `lowestPrice`. `sales.price_not_in_list` carries `productCode`, `productName`. With several such lines `priceLines` lists every one: `line` (from 0), `code` and the same fields.
- `sales.price.override` (Admin only) sells below the limit, and such a save is audited without amounts.
- `limited` and `lowestPrices` are about the caller, at today's prices.

### PDF — Print on the Sales documents screen

`GET /api/sales/invoices/{id}/pdf` returns the PDF of a posted invoice/credit note (the first download stores the document and its SHA-256; later downloads serve those bytes after verifying the hash). On screen it is **Print** under [Sales documents](sales-documents.md). You can also open the URL directly in a signed-in tab. An API call with a bearer token (`curl`) or a `fetch` GET with the session cookie works too.

### Tests

`OrderInvoiceTests`, `InvoicePostingTests`, `CreditNoteTests`, `FirstBusinessFlowE2ETests`, `NumberSeriesServiceTests`, `SalesPermissionTests`, `PostingRulesTests`, `ExemptInvoiceTests`, `InvoiceSaleDateTests`, `InvoiceImmutabilityTests`, `PostedDocumentGuardsTests`, `InvoiceSendTests`, `InvoicePdfTests`, `SalesWireTests`, `VersionTokenTests`, `SalesPriceListTests`.

---

## 2. Payments and receivables (`/api/payments`)

Source: `src/Modules/Payments/ErpCore.Modules.Payments/Endpoints/PaymentsEndpoints.cs`. Note: the group prefix is `/api/payments`, so the payment path is `/api/payments/payments`.

### Endpoints

| Method + path | Permission | Request body | Success response | Result |
|---|---|---|---|---|
| `POST /api/payments/payments` | `payments.write` | `PaymentBody` | `201` payment object | Records a payment against a posted invoice or an old debt. On an invoice for the retail buyer of a shop only the whole amount still owed: `409` `payments.retail_buyer_full_amount_required` (with `number` and `owed`) |
| `POST /api/payments/refunds` | `payments.refund` | `RefundBody`, `Idempotency-Key` header required | `201` refund object | Gives back what the buyer is owed after a credit note, never more. Cash is given back up to the cash taken on the invoice; more needs `payments.reverse` too, else `409` `payments.cash_above_taken` |
| `POST /api/payments/payments/{id}/reverse` | `payments.reverse` | `PaymentReversalBody` | `201` payment object | Undoes a payment recorded by mistake: a second row with the opposite amount; the payment itself stays |
| `POST /api/payments/refunds/{id}/reverse` | `payments.reverse` | `PaymentReversalBody`, `Idempotency-Key` header required | `201` refund object | Undoes a refund recorded by mistake: a second row with the opposite amount; the refund itself stays |
| `POST /api/payments/expenses` | `payments.out` | `ExpenseBody`, `Idempotency-Key` header required | `201` expense object | Records money the company spent from a till or the bank |
| `POST /api/payments/expenses/{id}/reverse` | `payments.out`, `payments.reverse` | `PaymentReversalBody`, `Idempotency-Key` header required | `201` expense object | Undoes an expense recorded by mistake: a second row with the same number and the opposite amount |
| `GET /api/payments/expenses` | `payments.out` | — (`from`, `to`, `warehouseId`, `category`, `method` query, all optional) | `200` expense list object | The company's expenses, newest first, with the total of each category |
| `GET /api/payments/expense-articles` | `payments.out` or `payments.articles` | — | `200` `{rows: [{id, code, name, builtIn, active, forShops}]}` | What an expense can be for: the five every company has, then the company's own by name, retired ones included |
| `POST /api/payments/expense-articles` | `payments.articles` | `{name, forShops}` (`forShops` optional) | `201` article object | Adds an article of the company's own |
| `PUT /api/payments/expense-articles/{id}` | `payments.articles` | `{name, active, forShops}` | `200` article object | Renames an article, retires it or brings it back |
| `POST /api/payments/shop-expenses` | `payments.shop_expense` | `ShopExpenseBody`, `Idempotency-Key` header required | `201` expense object | Records what the member's own shop paid from its till today |
| `GET /api/payments/shop-expenses` | `payments.shop_expense` | — | `200` expense list object | Today's cash expenses of the own shop: those on the articles opened for the shops, and the member's own whatever happens to the article |
| `GET /api/payments/shop-expenses/articles` | `payments.shop_expense` | — | `200` `{rows: [{code, name, builtIn}]}` | The active articles opened for the shops |
| `POST /api/payments/orders/{orderId}/advances` | `payments.write` | `AdvanceBody`, `Idempotency-Key` header required | `201` advance object | Takes money in advance on a customer order, before its invoice |
| `POST /api/payments/orders/{orderId}/advances/refunds` | `payments.refund` | `AdvanceRefundBody`, `Idempotency-Key` header required | `201` advance object | Gives money held on the order back, never more |
| `POST /api/payments/advances/{id}/reverse` | `payments.reverse` | `{reason}`, `Idempotency-Key` header required | `201` advance object | Undoes money taken or given back by mistake: a second row with the opposite amount; the first one stays. `id` may also be one of an old advance's `giveBacks` |
| `POST /api/payments/advance-applications/{id}/reverse` | `payments.reverse` | `{reason}`, `Idempotency-Key` header required | `201` one object of `applications` | Takes the order's money back from an invoice that used it: the invoice owes it again and the order holds it again. The invoice does not use it a second time. Also takes back a use of an old advance (`uses[].id`), which can then be used again; for a member limited to some warehouses that is `404 payments.advance_not_found` |
| `GET /api/payments/orders/{orderId}/advances` | `payments.read` | — | `200` order money object | What is held on the order, how much more can be taken, and every row |
| `GET /api/payments/advances/held` | `payments.read` | — (`date` query, optional) | `200` held money object | The orders that hold money at the end of a date, the advances from the old program, and the total of both |
| `GET /api/payments/tills` | `payments.out` | — | `200` till list object | The cash in each till, the sum, and the cash account of the ledger |
| `GET /api/payments/month-end` | `payments.read`, `payments.out` and `ledger.read` | — (`month` = `yyyy-MM` query; without it the current month) | `200` `{month, from, to, currency, checks}` | Checks 5 to 7 of the [month end](month-end.md): cash, bank with cards, money on orders. Each has `number`, `key`, `documents`, `journal`, `difference` (`documents` - `journal`) and `matches`. Also `tillsBelowZero` (`warehouseId`, `warehouseName`, `balance`: the tills below zero on the month's last day) and `counts` (`total` of the month, and `differing`: `id`, `warehouseId`, `warehouseName`, `date`, `counted`, `expected`, `difference`, `reason`, newest first) |
| `GET /api/payments/tills/today` | `payments.out` | — (`warehouseId` or `noShop=true`; without either, all tills) | `200` till day object | What happened in a till today |
| `POST /api/payments/till-counts` | `payments.write` | `warehouseId` (Guid; may be left out when only one till is possible), `counted` (decimal string, zero or more, up to two decimals), `Idempotency-Key` header required | `201` till count object | The cash counted in a till, beside what the program says. No money moves |
| `POST /api/payments/till-counts/{id}/reason` | `payments.write`; only whoever counted | `reason` (one line, required), `Idempotency-Key` header required | `201` till count object | Why the count and the program differ; given once and never changed |
| `GET /api/payments/till-counts` | `payments.read` | — (`warehouseId`, `limit` 1–500, default 50, `cursor`) | `200` object with `rows`; `Next-Cursor` header while more follow | The counts, newest first |
| `GET /api/payments/openings` | `payments.out` | — | `200` `{startDate, currency, rows}` | The company's start date and its opening figures, reversed ones included |
| `PUT /api/payments/openings/start-date` | `payments.opening` | `{date}` | `200` `{startDate}` | Sets the day from whose start the company keeps its money here |
| `POST /api/payments/openings` | `payments.opening` | `OpeningBody`, `Idempotency-Key` header required | `201` opening object | Records what a till or the bank starts with, once |
| `POST /api/payments/openings/{id}/reverse` | `payments.opening` | `{reason}`, `Idempotency-Key` header required | `201` opening object | Takes a wrong figure back on its own date; then it can be entered again |
| `POST /api/payments/transfers` | `payments.out` | `TransferBody`, `Idempotency-Key` header required | `201` transfer object | Moves the company's own money: till to till, till to bank or bank to till |
| `GET /api/payments/transfers` | `payments.out` | — (`from`, `to`, `warehouseId` query, all optional) | `200` `{rows}` | The transfers, newest first; `warehouseId` finds either end |
| `POST /api/payments/transfers/{id}/reverse` | `payments.out` and `payments.reverse` | `PaymentReversalBody`, `Idempotency-Key` header required | `201` transfer object | Undoes a transfer recorded by mistake: a second row with the same number and the opposite amount |
| `POST /api/payments/owner-money` | `payments.out` | `OwnerMoneyBody`, `Idempotency-Key` header required | `201` owner's money object | Records what the owner put into a till or the bank, or took out |
| `GET /api/payments/owner-money` | `payments.out` | — (`from`, `to`, `warehouseId` query, all optional) | `200` `{rows}` | The owner's money, newest first |
| `POST /api/payments/owner-money/{id}/reverse` | `payments.out` and `payments.reverse` | `PaymentReversalBody`, `Idempotency-Key` header required | `201` owner's money object | Undoes such a record the same way |
| `GET /api/payments/payables` | `payments.out` and `inventory.cost.read` | — | `200` payables object | Whom the company owes for goods, the oldest debt first. |
| `GET /api/payments/payables/{supplierId}` | `payments.out` and `inventory.cost.read` | — | `200` one supplier's debts | The debts of one supplier that are not fully paid. |
| `POST /api/payments/supplier-payments` | `payments.out` and `inventory.cost.read` | `SupplierPaymentBody`, `Idempotency-Key` header required | `201` supplier payment object | Pays a supplier from a till or the bank. |
| `GET /api/payments/supplier-payments` | `payments.out` | — (`from`, `to`, `supplierId`, `method`, `limit`, `cursor` query, all optional) | `200` `{rows}`, with `limit` also the `Next-Cursor` header | The payments to suppliers, newest first; with `limit` (1-500) in pages. |
| `GET /api/payments/supplier-payments/totals` | `payments.out` | — (`from`, `to`, `supplierId`, `method` query, all optional) | `200` `{currency, count, total, methods: [{method, count, amount}]}` | The payments to suppliers added up by method over the whole period, not one page; an undo takes its payment off |
| `POST /api/payments/supplier-payments/{id}/reverse` | `payments.out` and `payments.reverse` | `PaymentReversalBody`, `Idempotency-Key` header required | `201` supplier payment object | Undoes such a payment: a second row with the same number and the opposite amount |
| `GET /api/payments/supplier-opening-debts` | `payments.out` and `inventory.cost.read` | — | `200` `{rows}` | What suppliers were owed on the start date: `amount` as typed, `paid` and `remaining`; reversed ones are not listed |
| `POST /api/payments/supplier-opening-debts` | `payments.opening` | `SupplierOpeningDebtsBody`, `Idempotency-Key` header required | `201` `{rows}` | Records those debts, all lines or none |
| `POST /api/payments/supplier-opening-debts/{id}/reverse` | `payments.opening` | `{reason}`, `Idempotency-Key` header required | `201` opening debt object | Takes a wrong one back, on its own date |
| `GET /api/payments/supplier-opening-debts/import/template` | `payments.opening` | — (`language` query: `en`, `az`, `uk` or `pl`; `en` for anything else) | `200` XLSX | The workbook to fill in with the opening debts to suppliers, with a sheet that explains the columns |
| `POST /api/payments/supplier-opening-debts/import/columns` | `payments.opening` | the file itself; `columns`, `headerRow`, `keepTotals` and `language` query (optional) | `200` look | Says what the columns of the file would be and saves nothing |
| `POST /api/payments/supplier-opening-debts/import` | `payments.opening` | the file itself (`text/csv` or the XLSX content type) | `200` check result | Checks a file and saves nothing: every row is `new`, `empty` or `invalid` |
| `POST /api/payments/supplier-opening-debts/import/apply` | `payments.opening` | the same; `Idempotency-Key` header required | `200` load result | Loads the file, all of it or nothing |
| `GET /api/payments/opening-debts` | `payments.read` | — (`customerId` query, optional) | `200` `{rows}` of old debt objects | The old debts of customers that are not reversed, oldest document first |
| `POST /api/payments/opening-debts` | `payments.opening` | `{lines}`, `Idempotency-Key` header required | `201` `{rows}` | Records what customers already owed on the company's start date, 1 to 100 debts, all or none |
| `POST /api/payments/opening-debts/{id}/reverse` | `payments.opening` | `{reason}`, `Idempotency-Key` header required | `201` old debt object | Takes a wrong old debt back on its own date; then it can be entered again |
| `GET /api/payments/opening-debts/import/template` | `payments.opening` | — (`language` query: `en`, `az`, `uk` or `pl`; `en` for anything else) | `200` XLSX | The workbook to fill in with the old debts of customers, with a sheet that explains the columns |
| `POST /api/payments/opening-debts/import/columns` | `payments.opening` | the file itself; `columns`, `headerRow`, `keepTotals` and `language` query (optional) | `200` look | Says what the columns of the file would be and saves nothing |
| `POST /api/payments/opening-debts/import` | `payments.opening` | the file itself (`text/csv` or the XLSX content type) | `200` check result | Checks a file and saves nothing: every row is `new`, `empty` or `invalid` |
| `POST /api/payments/opening-debts/import/apply` | `payments.opening` | the same; `Idempotency-Key` header required | `200` load result | Loads the file, all of it or nothing |
| `GET /api/payments/opening-advances` | `payments.read` | — (`customerId` query, optional) | `200` `{rows}` of old advance objects | What customers had paid in advance on the start date and is not reversed, oldest document first |
| `POST /api/payments/opening-advances` | `payments.opening` | `{lines}`, `Idempotency-Key` header required | `201` `{rows}` | Records those advances, 1 to 100, all or none |
| `POST /api/payments/opening-advances/{id}/reverse` | `payments.opening` | `{reason}`, `Idempotency-Key` header required | `201` old advance object | Takes a wrong one back on its own date; then it can be entered again. `409 payments.opening_advance_in_use` while an invoice uses it or money of it was given back (`invoices` and `givenBackOn`, the days, name them) |
| `POST /api/payments/opening-advances/{id}/uses` | `payments.reverse` | `{invoiceId, amount}`, `Idempotency-Key` header required | `201` one object of `applications` | Pays a posted invoice of the same customer from an old advance. No money moves. A member limited to some warehouses gets `403 access.out_of_scope` |
| `POST /api/payments/opening-advances/{id}/refunds` | `payments.refund` | `{method, amount, reason, warehouseId, employeeId}`, `Idempotency-Key` header required | `201` advance object, kind `refund`, with `openingAdvanceId` and no `orderId` | Gives money of an old advance back to its customer. Cash needs `payments.reverse` too. Undone at `/api/payments/advances/{id}/reverse`. A member limited to some warehouses gets `403 access.out_of_scope` |
| `GET /api/payments/payments` | `payments.read` | — (`invoiceId`, `openingDebtId`, `from`, `to`, `method`, `limit`, `cursor` query, all optional) | `200` payment array | The company's payments and the money taken and given back on customer orders, newest first; with `invoiceId` or `openingDebtId` the payments of that one only. With `limit` (1-500) it pages: pass the `Next-Cursor` response header back as `cursor`; without `limit`, every row |
| `GET /api/payments/payments/totals` | `payments.read` | — (`invoiceId`, `openingDebtId`, `from`, `to`, `method` query, all optional) | `200` `{currency, count, total, methods: [{method, count, amount}]}` | The payment list added up by method over the whole period, not one page: money given back and undone is taken off. Same filters as the list; a member limited to some warehouses gets the sum of the rows they see |
| `GET /api/payments/day-totals` | `payments.read` | — (`date`, `warehouseId` query, both optional) | `200` day total object | The money recorded for one date, by method, by person and till, and row by row. A member limited to some warehouses must name an own `warehouseId`, else `403 access.out_of_scope` |
| `GET /api/payments/day-totals/till` | `payments.read`; a member without a warehouse limit also needs `payments.out` | — (`warehouseId` query, required) | `200` till day object | What should be in one shop's till today. A limited member names an own warehouse |
| `GET /api/payments/day-totals/unpaid` | `payments.read` | — (`warehouseId` query, required; `date` query, optional) | `200` `{ date, totals: [{ amount, currency }], invoices: [{ invoiceId, number, customerId, customerName, amount, outstanding, currency }] }` | The posted invoices of one shop dated that day (without `date`, today) that owe money now. A limited member names an own warehouse |
| `GET /api/payments/unpaid-retail` | `payments.read` | — (`warehouseId` query, optional) | `200` `{ currency, total, invoices: [{ invoiceId, number, outstanding }] }` | The sales to shops’ retail buyers that owe again, whatever their date; refused to a member limited to some shops |
| `GET /api/payments/receivables/{invoiceId}` | `payments.read` | — | `200` receivable object | Reads what one invoice still owes |
| `GET /api/payments/receivables` | `payments.read` | — (`invoiceId` query, repeated, at most 100) | `200` array of `{ invoiceId, gross, credited, paid, outstanding, currency }` | What several invoices still owe. Drafts, credit notes, unknown ids and invoices outside the member's warehouses are left out; more than 100 is `400 payments.too_many_invoices` |
| `GET /api/payments/customers/{id}/debt` | `payments.read` | — | `200` customer debt object | What one customer owes in all: the posted invoices of every shop and old debts |
| `POST /api/payments/customers/{id}/payment` | `payments.write` | `CustomerPaymentBody`, `Idempotency-Key` header required | `201` customer payment object | Takes money against that debt today, oldest document first, one payment per document, all or none |

**Roles:** `payments.read` — Admin, Accountant, Sales, Cashier. `payments.write` and `payments.refund` — Admin, Accountant, Sales, Cashier. `payments.reverse` — Admin, Accountant. `payments.opening` — Admin. `payments.out` — Admin; Accountant too in a company created since this right exists. `payments.articles` — Admin. `payments.shop_expense` — Admin, Shop manager, Shop expenses. A member limited to warehouses and without `payments.reverse` gets `409 payments.till_not_enough` for more cash out of a till than it holds (shop expense, expense, refund, order advance given back, transfer, money to the owner).

### Request / response

- **`PaymentBody`**: exactly one of `invoiceId` (Guid) and `openingDebtId` (Guid: an old debt of a customer; a member limited to some warehouses gets `404 payments.opening_debt_not_found`), `paymentDate` (string `yyyy-MM-dd`, required; a member limited to some warehouses may leave it out and gets the company's today), `method` (string, required), `amount` (decimal string, required), `warehouseId` (Guid, optional: the till, for `cash` and `card` only), `employeeId` (Guid, optional: an active employee; without it your own). `method` is `cash`, `card` or `bank`.
- **`RefundBody`**: `invoiceId`, `method`, `amount` as above, `refundDate` (required for `card` and `bank`, not allowed for `cash`; a member limited to some warehouses may leave it out), `warehouseId` (optional), `employeeId` (optional).
- **`ExpenseBody`**: `date` (`yyyy-MM-dd`, required, not after the company's today; a member limited to some warehouses may leave it out and gets today), `category` (required: the `code` of an active article: `rent`, `salary`, `transport`, `utilities`, `other` or one the company added), `method` (required: `cash` or `bank`), `amount` (decimal string, required), `warehouseId` (Guid: the shop whose till paid; required for `cash` when the company has several active warehouses, not allowed for `bank`), `employeeId` (optional), `comment` (optional, up to 500 characters on one line).
- **`ShopExpenseBody`**: `category` (required: an article opened for the shops), `amount` (decimal string, required), `warehouseId` (only when the member is limited to several shops), `employeeId` (optional), `comment` (optional). The date is the company's today and the method is `cash`. The own shop is the one the member is limited to, or the company's only active one.
- **`AdvanceBody`**: `method` (`cash`, `card` or `bank`, required), `amount` (decimal string, required), `date` (optional: only the company's today is accepted, else `400` `payments.advance_date_today`, or `409` `payments.date_not_today` for a member limited to some warehouses), `warehouseId` (optional: the till, for `cash` and `card` only; without it the order's warehouse), `employeeId` (optional). At most the value of the order's goods not yet on a posted invoice can be held. Only a company that is not a VAT payer takes money in advance. While the money taken less the money given back is zero, a member with a selling limit is checked against today's price list; from then on the order keeps its prices.
- **`AdvanceRefundBody`**: `method`, `amount`, `warehouseId`, `employeeId` as above, `reason` (required, 1–500 characters on one line). The date is the company's today. Cash is given back up to the cash taken on the order, less the cash already given back on it and the cash its invoices gave back beyond their own cash payments; more needs `payments.reverse` too, else `409` `payments.cash_above_taken`.
- **`PaymentReversalBody`**: `date` (`yyyy-MM-dd`, required; not before the date of the payment or refund it takes back, and not after the company's today, or after that row's own date when it is later), `reason` (required, 1–500 characters on one line, stored trimmed).
- **Payment response**: `id`, `invoiceId` (`null` on an order's money and on a payment of an old debt), `paymentDate`, `method`, `amount`, `currency`, `createdAt`, `createdBy`, `kind` (`payment` or `refund`, and `payment_undo` or `refund_undo` for an undo; on a customer order `advance` or `advance_refund`, and `advance_undo` or `advance_refund_undo`; the `amount` of a refund of either is negative), `warehouseId`, `reversesId` (on an undo: the payment or refund it takes back; its `amount` is the opposite), `reversedById` (on a payment or refund: its undo), `reason` (of the undo), `employeeId` and `employeeName` (the name on that day; empty on rows recorded before employees existed), `orderId` and `orderNumber` (on an order's money, else `null`), `customerId` (on an order's money, on a payment of an old debt and on money of an old advance, else `null`), `openingDebtId` (on a payment of an old debt, else `null`), `openingAdvanceId` (on money given back from an old advance, kind `advance_refund`, and on its undo, else `null`), `oldNumber` and `customerName` (on a row of either, else `null`).
- **Expense response**: `id`, `number` (`XR/2026/0001`; an undo repeats it), `date`, `category`, `categoryName` (the name that day; `null` for the five, which each client words itself), `method`, `amount`, `currency`, `warehouseId`, `warehouseName`, `employeeId`, `employeeName`, `comment`, `reversesId`, `reversedById`, `reason`, `books` (`posted`, `pending`, or `failed` when the ledger refused it), `createdAt`, `createdBy`. The list is `{rows, totals: [{category, categoryName, amount}], total, currency}`, where `categoryName` in `totals` is the name now; an undo lowers the totals.
- **Advance response**: `id`, `orderId`, `kind` (`received` or `refund`; a refund's `amount` is negative), `date`, `method`, `amount`, `currency`, `warehouseId`, `reversesId`, `reversedById`, `reason`, `employeeId`, `employeeName`, `createdAt`, `createdBy`.
- **Order money response**: `orderId`, `currency`, `held` (taken less given back and used on invoices), `canTake` (the value of the open goods less what is held, never below 0; `0.00` for a VAT payer, an order marked for deletion or without a warehouse. It does not check that the chart has an account for `customer_advances`: taking money is then refused with `ledger.role_unmapped`), `rows` (advance objects, newest first), `applications` (`{id, orderId, openingAdvanceId, invoiceId, date, amount, reversesId, reversedById, reason, createdAt, createdBy}`, the amounts posted invoices used; a row that takes one back is negative; `orderId` is null for a use of an old advance, `openingAdvanceId` for a use of an order's money).
- **`OpeningBody`**: `method` (`cash` or `bank`, required), `amount` (decimal string, required, zero or more), `warehouseId` (the till, for `cash` only; may be left out when the company has one active warehouse or none), `date` (`yyyy-MM-dd`, required for a shop's till: not before the company's start date, not after its today; the bank takes the start date).
- **`TransferBody`**: `date` (as in `ExpenseBody`), `fromMethod` and `toMethod` (`cash` or `bank`, required), `amount` (decimal string, required), `fromWarehouseId` and `toWarehouseId` (Guid: the shop of a till; not allowed for `bank`; may be left out when the company has one active warehouse or none), `fromNoShop` (`true` takes out cash that was recorded without a shop), `employeeId` (optional), `comment` (optional, up to 500 characters on one line). A member limited to some warehouses moves money out of their own tills into any till, never from or to the bank.
- **`OwnerMoneyBody`**: `date` (as above), `direction` (`in`: the owner puts money in; `out`: takes it), `method` (`cash` or `bank`), `amount`, `warehouseId` (for `cash` only), `employeeId`, `comment`.
- **`SupplierPaymentBody`**: `supplierId`, `date` (as above), `method` (`cash` or `bank`), `amount`, `owed` (the debt you were shown), `warehouseId` (for `cash` only), `employeeId`, `comment`.
- **`SupplierOpeningDebtsBody`**: `lines`, 1 to 100 of `{supplierId, amount}`; a refusal of one line has `line` (from 1).
- **Transfer response**: `id`, `number` (`PK/2026/0001`; an undo repeats it), `date`, `fromMethod`, `fromWarehouseId`, `fromWarehouseName`, `toMethod`, `toWarehouseId`, `toWarehouseName`, `amount` (negative on an undo), `currency`, `employeeId`, `employeeName`, `comment`, `reversesId`, `reversedById`, `reason`, `books` (`none` between two tills: the ledger has one cash account, so there is nothing to post), `createdAt`, `createdBy`.
- **Owner's money response**: `id`, `number` (`SP/2026/0001`), `date`, `direction`, `method`, `warehouseId`, `warehouseName`, `amount` (negative on an undo), and the rest as in the transfer.
- **Payables response** (`payables`): `total`, `suppliers`, `rows` (`{supplierId, supplierName, receipts, since, owed}`; the row without `supplierId` is goods received from nobody named, which cannot be paid here), `currency`. `owed` is the opening debt and the posted receipts less the payments. One supplier (`payables/{supplierId}`): `supplierId`, `supplierName`, `owed`, `since`, `debts` in the order payments close them (`{kind, id, number, date, warehouseId, warehouseName, amount, paid, owed}`, `kind` is `opening` or `receipt`), `currency`.
- **Supplier payment response**: `id`, `number` (`TO/2026/0001`), `date`, `supplierId`, `supplierName`, `method`, `warehouseId`, `warehouseName`, `amount` (negative on an undo), and the rest as in the transfer.
- **Opening debt response**: `id`, `supplierId`, `supplierName`, `entryDate`, `amount`, `currency`, `reversesId`, `books`.
- **Till list response** (`tills`): `rows` (`{warehouseId, name, active, startDate, balance, hasMoney}`; `warehouseId` is `null` for cash recorded without a shop), `total`, `bookBalance`, `currency`. A member limited to locations gets their own tills and `null` for `total` and `bookBalance`.
- **Till day response** (`tills/today`, `day-totals/till`): `date`, `start`, `sales`, `returned`, `advancesIn`, `advancesBack`, `expenses`, `supplierPayments`, `transfers` (into the till less out of it), `ownerMoney` (put in less taken), `now`, `waiting` (`{count, amount}`: not in the ledger yet), `currency`. `now` = `start` + `sales` − `returned` + `advancesIn` − `advancesBack` − `expenses` − `supplierPayments` + `transfers` + `ownerMoney`.
- **Till count response** (`till-counts`): `id`, `warehouseId` and `warehouseName` (`null` in a company without a shop), `date` (the company's day), `counted`, `expected` (what the till held at that moment), `difference` (`counted` − `expected`; negative when cash is missing), `currency`, `reason` (`null` until it is given), `canGiveReason` (`true` for whoever counted, while there is a difference and no reason), `createdAt`, `createdBy`. A member limited to locations gets every count of their own tills; a member with `payments.out` gets all; anyone else gets only what they counted.
- **Opening response**: `id`, `method`, `warehouseId`, `warehouseName`, `date`, `amount` (negative on a reversal), `currency`, `reversesId`, `reversedById`, `reason`, `books`, `createdAt`, `createdBy`.
- **Old debts** (`opening-debts`): for a company in Azerbaijan or Ukraine that is not a VAT payer on its start date and today. `lines`: `customerId`, `number` (the old document's, up to 64 characters), `documentDate` (before the start date), `dueDate` (optional, not before `documentDate`), `amount` (decimal string above zero). A refusal of one line has `line` (from 1) and the field `/lines/{index}/{field}`. **Old debt object**: `id`, `customerId`, `customerName`, `number`, `documentDate`, `dueDate`, `entryDate` (the start date), `amount` (negative on a reversal), `paid`, `remaining`, `currency`, `reversesId`, `books` (`posted`, `pending`, `failed`).
- **Old advances** (`opening-advances`): for the same companies as old debts, whose chart also has an account for the role `customer_advances` (`409 payments.opening_advance_no_account`). `lines`: `customerId`, `amount` (decimal string above zero), `number` (optional, up to 64 characters; without it the words "Köhnə avans" or "Старий аванс"), `documentDate` (optional, before the start date; without it the day before). A refusal names every wrong line in `lineFaults` (`line` from 1, `field`, `code`). **Old advance object**: `id`, `customerId`, `customerName`, `number`, `documentDate`, `entryDate` (the start date), `amount` (negative on a reversal), `currency`, `reversesId`, `books` (`posted`, `pending`, `failed`), `left` (what is neither used nor given back), `uses` (`{id, invoiceId, invoiceNumber, date, amount}`, those not taken back, oldest first), `giveBacks` (`{id, date, method, amount, warehouseId}`, those not undone, oldest first; `amount` is positive). **A use** is dated the company's today, or later when the invoice, the start date or the advance's last use is later. It is refused with `409`: `payments.opening_advance_other_customer`, `payments.opening_advance_exceeds_left` (`aboveInvoice` is true when it is above the invoice's debt too), `payments.opening_advance_exceeds_invoice`, `payments.original_not_booked`; and with `422 payments.opening_advance_is_undo` for a row that takes an advance back. **Money given back** is dated the company's today, or the advance's latest day if that is later. It is refused with `409`: `payments.opening_advance_exceeds_left` (`cashRefused` is true when it may not be given in cash either), `payments.opening_advance_cash_right` (cash without `payments.reverse`), `payments.original_not_booked`. A member limited to some warehouses gets `403 access.out_of_scope`.
- **Debt files** (the four `opening-debts/import` and the four `supplier-opening-debts/import` routes; `OpeningDebtImportEndpoints.cs`, `DebtFileWire.cs`): the body is the file itself, XLSX or CSV (UTF-8), at most 2 MB and 2000 rows. The same companies may use them as the lists typed by hand. Columns: `customer` or `supplier`, `taxId`, `amount`, `number`, `documentDate`, `dueDate`; the names of the template in four languages and those of other programs are taken too. A row finds its customer or supplier by tax ID, or without one by the exact name, letter case aside; nobody is created or guessed. A tax ID or a document number may be a number cell: a whole number of up to 15 digits is taken as its digits, and a tax ID nobody has is looked for once more with the zeros its country's length asks for (`AZ`, `PL` 10, `UA` 8 and 10, `DE` 9). Any other number is refused with `metadata.import_cell_not_text`. `nearest` on a row not found is the one name that is close, only a hint. When nobody has the row's tax ID but somebody has its name, `sameName[]` lists them (`name`, and `taxId` for a caller with `parties.read`; at most 3) and `nearest` is left out. `notLoaded[]` on a missing name or number holds the headers of columns that may have it and are not loaded. An amount in a text cell may have both marks when exactly two digits follow the last one (`1.250,00`). The check, the load and `/columns` take the optional `columns=1:customer,2:amount,5:-` (`-` is not loaded), `headerRow` (1–10) and `keepTotals=true`; a choice written wrongly is `400` `metadata.import_choice_invalid`. An unknown column, or no name or amount, is `400` `metadata.import_header_invalid`, and so is a balance such as `Saldo` (`balance`) until `columns` says it is the `amount`. `/columns` marks the document columns of a supplier file `not_kept`. Answers carry `headerRow`, the total rows left out in `totals`, and `remembered`. Choices are kept for the company, apart for customer and supplier files. Use a new `Idempotency-Key` to load with other columns.
  - **Customers**: a row with neither number nor date is the customer's one total. It gets the number `totalNumber` (`Köhnə borc` in Azerbaijan) and the date `totalDate`, the day before the start date. A file never adds a total beside other old debts of the customer, nor documents beside a total. The check answers `entryDate`, `currency`, `totalNumber`, `totalDate`, `counts` and `rows[]` (`row`, `outcome`, `name`, `customerId`, `customerName`, `number`, `documentDate`, `dueDate`, `amount`, `filled`, `errors[]`).
  - **Suppliers**: one opening debt each, so the rows of a supplier are added up; `documentsNotKept` says that numbers or dates in the file are not saved. The check answers `entryDate`, `currency`, `counts`, `documentsNotKept`, `suppliers[]` (`supplierId`, `supplierName`, `rows`, `amount`) and `rows[]`.
  - `counts`: `rows`, `toSave`, `empty`, `invalid`, `filled`, `parties`, `amount`. An error of a row: `field`, `column`, `code`, `message` and, where they help, `rows` (other rows of the file), `typed`, `nearest`, `standing` (the sum already written, only for a caller who may read it: `payments.read` for customers, `payments.out` and `inventory.cost.read` for suppliers), `meant` (the tax IDs a number may be with its zeros, or the amounts to write instead of one such as `1.250`). The load answers `entryDate`, `currency`, `counts`. Codes of the rows: `payments.opening_row_party_missing`, `payments.customer_not_found` / `payments.supplier_not_found`, `payments.opening_row_party_ambiguous`, `payments.opening_row_tax_id_two_ways` (the cell is a number that is more than one tax ID with zeros before it), `payments.customer_not_allowed` / `payments.supplier_not_allowed`, `payments.retail_buyer_no_debt`, `payments.opening_row_number_missing`, `payments.opening_row_date_missing`, `payments.opening_row_date`, `payments.opening_row_amount`, `payments.opening_row_amount_mark` (a text cell with one point or comma, one to three digits that do not start with 0 before it and exactly three after it, such as `1.250` or `1,250`: a thousand or a fraction, so it is not guessed), `payments.opening_row_negative`, `payments.amount_invalid`, `payments.opening_debt_number_invalid`, `payments.opening_debt_date_invalid`, `payments.opening_debt_due_date_invalid`, `payments.opening_debt_duplicate`, `payments.opening_debt_total_refused`, `payments.opening_debt_total_exists`, `payments.opening_debt_total_mixed`, `payments.supplier_debt_exists`.
  - Refusals: `400` `payments.opening_file_empty`, `payments.key_required`, `metadata.limit_exceeded`, `metadata.import_limit_exceeded`, `metadata.import_header_invalid`; `409` `metadata.import_running`, `metadata.import_busy`; `415` `metadata.import_type_unsupported`; `422` `metadata.import_rows_invalid` (a load with an invalid row: `counts` and the first 100 invalid rows, nothing is saved); `500` `metadata.import_stopped`.
- **Receivable response** (`receivables`): `invoiceId`, `gross`, `credited`, `paid`, `outstanding`, `currency`, `refundable`, `latestDocumentDate` — the amounts are decimal strings.
- **Customer debt** (`customers/{id}/debt`): `customerId`, `customerName`, `currency`, `total` (everything left to pay), `here` (what the caller may take), `retailBuyer`, `rows` (`{kind, id, number, date, remaining}`, oldest first, what `here` is made of; `kind` is `invoice` or `opening_debt`), `oldAdvance` (what is left of the customer's old advances, not taken off `total`; null for a member limited to some warehouses and for a retail buyer). A member limited to some warehouses gets their invoices and the old debts. For the retail buyer of a shop `total` and `here` are `0.00` and `rows` is empty.
- **`CustomerPaymentBody`**: `method` (`cash`, `card` or `bank`), `amount` (decimal string), `warehouseId` (optional, the till), `employeeId` (optional). There is no date: the server writes the company's today. **Answer:** `customerId`, `paymentDate`, `method`, `amount`, `currency`, `warehouseId`, `rows` (`{id, kind, documentId, number, amount}`, one per payment). Each payment is undone like any other.
- **Refusals of the two debt routes:** `404` `payments.customer_not_found`; `409` `payments.exceeds_customer_debt` (more than can be taken here), `payments.retail_buyer_by_invoice` (the retail buyer of a shop pays each invoice from the invoice), `payments.customer_bank_not_here` (a member limited to some warehouses asks for `bank`). Source: `CustomerDebtEndpoints.cs`, `CustomerDebtService.cs`.
- **Day total response** (`day-totals`): `date`, `currency`; `cash`, `card` and `bank`, each `{in, back, undone: {count, amount}, result}` with `result` = `in` − `back` + `undone.amount`; `people` (one entry per `createdBy` and `warehouseId` with the same three); `rows` of that date and `otherDate` (entered during that day, dated another; in no total), each `{kind, id, invoiceId, warehouseId, date, method, amount, createdAt, createdBy, reversesId, orderId, orderNumber, customerId, openingDebtId, openingAdvanceId, oldNumber, customerName}`; `paidFromAdvances` `{total, orders: [{orderId, number, customerId, amount}], openingAdvances: [{id, number, customerId, amount}]}`, the order money and the old advances that invoices used on that date less what was taken back from them, in no total because it was counted when it was taken. Money taken on an order is in `in`, money given back on it or from an old advance in `back`. An undo is in `undone` on its own date, never in `in` or `back`. Without `date` it is the company's today; a date that is unreadable or outside 2000–2100 is `400 payments.date_invalid`. A `warehouseId` keeps the rows of that till; rows without a till show only without it, and `paidFromAdvances` keeps the orders of that warehouse and no old advance.
- **Held money response** (`advances/held`): `date`, `currency`, `total`, `orders` (`{orderId, number, customerId, amount}`), `openingAdvances` (`{id, number, customerId, amount}`, the [advances from the old program](old-debts.md#advances-customers-paid-before-you-started)), what is left of each, counted at the end of `date` (without it the company's today). A member limited to some warehouses gets the orders of those and no advance from the old program; `total` is of what they get.

### Error codes (PaymentsProblems)

- `404`: `payments.invoice_not_found`, `payments.payment_not_found`, `payments.refund_not_found`, `payments.expense_not_found`, `payments.article_not_found`, `payments.order_not_found`, `payments.advance_not_found`, `payments.opening_not_found`, `payments.till_not_found`, `payments.move_not_found`, `payments.supplier_not_found`, `payments.supplier_payment_not_found`, `payments.supplier_debt_not_found`, `payments.opening_debt_not_found`.
- `409`: `payments.opening_exists` (the till or the bank has a figure; reverse it first), `payments.start_date_missing` (the company has no start date yet), `payments.start_date_in_use` (an opening figure, an opening debt to a supplier or an old debt of a customer relies on the date), `payments.old_debts_country_unsupported` (old debts are for companies in Azerbaijan and Ukraine), `payments.old_debts_vat_payer` (for now, only for companies that are not VAT payers), `payments.opening_debt_duplicate` (the customer has a debt with this old number), `payments.retail_buyer_no_debt` (an old debt cannot be written on the retail buyer of a shop; the answer has `customerName`), `payments.opening_debt_reversed` (an old debt is reversed once, and a reversed one takes no payment), `payments.opening_debt_has_payments` (undo its payments first), `payments.opening_debt_not_booked` (the ledger has not posted the debt yet), `payments.start_has_earlier_rows` (something is recorded before that date; the answer has `earliest`), `payments.till_earlier_than_company` (cash of the till is recorded before the company's start date; undo that cash first, dated before the day the till starts; the answer has `earliest`), `payments.date_not_today` (a member limited to some warehouses writes money, expenses and undos on today's date only; an undo of a row dated later takes that row's date), `payments.reverse_date_early` (the undo is dated before its record, or a payment's undo before the last undo of a refund of the invoice), `payments.exceeds_outstanding` (the payment is more than the remaining debt; for a supplier the answer has `most`, and `date`, the day that sets it, when a day is the reason: the payment's own or that of a later payment), `payments.already_reversed` (a payment, refund, expense, transfer, record of the owner's money, payment or opening debt to a supplier or opening figure is undone once), `payments.original_not_booked` (the ledger has not posted the expense, the transfer, the owner's money, the payment or debt to the supplier or the opening figure yet), `payments.own_shop_unknown` (the company has several shops and the member is not limited to one), `payments.article_retired` (nothing new on a retired article), `payments.article_exists` (the company has the name, in any case, also on a retired article), `identity.employee_inactive`, `payments.undo_refund_first` (without this payment, more would have been given back than was paid), `payments.cash_above_taken` (a `cash` refund is above the cash taken on the invoice and the member does not have `payments.reverse`; that cash is the invoice's own `cash` payments and the part of its order's `cash` that it used, less the `cash` already given back on it; while the order still holds money, the order keeps the cash first). On suppliers: `payments.supplier_debts_vat_payer` (not for a VAT payer), `payments.debt_changed` (the debt is another one by now; the answer has `owed`), `payments.supplier_not_allowed` (not an active supplier), `payments.supplier_debt_exists` (one opening debt per supplier), `payments.supplier_debt_paid` (a payment went to the opening debt; undo the payment first). On an order's money: `payments.advance_above_open` (more than the open goods are worth), `payments.exceeds_held` (more than is held), `payments.cash_above_taken` (more cash than is left of the cash taken; whoever has `payments.reverse` may), `payments.advance_in_use` (the money was given back or used since), `payments.advance_vat_not_supported` (the company is a VAT payer), `payments.order_warehouse_required` (the order names no warehouse), `payments.undo_refund_first` (money given back on the invoice rests on the amount it used), `sales.order_marked`, `sales.price_below_minimum`, `sales.price_not_in_list`, `ledger.role_unmapped` (the chart has no account for `customer_advances`), `ledger.account_unknown` (its account is not active; the answer has `account`).
- `422`: `payments.not_reversible` (an undo cannot be undone).
- `400`: `payments.before_start_date` (before the start date of the till or of the company; the answer has `startDate`; also for a goods receipt), `payments.opening_date_invalid` (the figure's date does not fit the company's start date), `payments.date_future` (a date after the company's today), `payments.month_invalid` (the month is not written `yyyy-MM`), `payments.amount_format` (the amount is not a decimal string with at most two decimals), `payments.amount_mark` (money taken or given back on an order, or an opening figure, written such as `1.250` or `1,250`, which can be read two ways; the answer has `typed`, `whole` and, where it is an amount, `fraction`), `payments.amount_invalid` (zero, negative, or above `9999999999999999.99`), `payments.category_invalid` (the company has no article with that code), `payments.article_name_invalid` (1–100 characters on one line), `payments.article_incomplete` (`active` or `forShops` is missing), `payments.article_builtin` (the five are not renamed; send `name` as `null`), `payments.article_not_for_shops` (`salary` is not opened for the shops), `payments.method_invalid`, `payments.target_invalid` (a payment names exactly one invoice or old debt), `payments.comment_invalid`, `payments.till_required`, `payments.till_invalid`, `identity.employee_unknown`, `payments.key_required`, `payments.date_invalid`, `payments.advance_date_today` (money on an order is dated today), `payments.reverse_date_future`, `payments.reason_invalid`, `payments.supplier_debt_lines_invalid` (not 1 to 100 lines), `payments.opening_debt_lines_invalid` (from 1 to 100 debts at once), `payments.opening_debt_number_invalid`, `payments.opening_debt_date_invalid` (the document date is before the start date), `payments.opening_debt_due_date_invalid`, `payments.customer_not_found`, `payments.customer_not_allowed` (not a customer, or inactive), `identity.period_closed` (a payment, a refund, an expense, money on an order or an undo of one of them dated on or before the day the company's books are closed until; the answer has `closedUntil`), etc.
- Also on `POST /api/payments/refunds`: `409` `payments.exceeds_overpaid` (more than `refundable`: what the buyer is owed, never more than was paid), `409` `payments.refund_later_document` (the invoice has a payment, advance used, credit note or undone refund dated after today), `409` `payments.refund_date_early` (`refundDate` is before the latest of those), `400` `payments.refund_cash_date` (a `cash` refund carries no `refundDate`) and `400` `payments.refund_date_future` (`refundDate` is after the company's today).

### Tests

`PaymentsFlowTests`, `IdempotencyTests`, `ReceivableLockTests`, `PaymentAppendOnlyTests`, `RefundTests`, `PaymentUndoTests`, `PaymentUndoDatabaseTests`, `RefundUndoTests`, `RefundUndoDatabaseTests`, `DayTotalsTests`, `OrderAdvanceTests`, `OrderAdvanceListTests`, `OrderAdvanceDatabaseTests`, `SupplierPaymentTests`, `SupplierPaymentLedgerTests`, `CustomerOpeningDebtTests`, `CustomerOpeningDebtMigrationTests`.

---

## 3. Inventory (`/api/inventory`)

Source: `src/Modules/Inventory/ErpCore.Modules.Inventory/Endpoints/InventoryEndpoints.cs`, `InventoryWire.cs`, `InventoryProblems.cs`.

### Endpoints

| Method + path | Permission | Request body | Success response | Result |
|---|---|---|---|---|
| `GET /api/inventory/warehouses` | `inventory.read` | — | `200` `WarehouseDto[]` | Lists the warehouses |
| `POST /api/inventory/warehouses` | `inventory.write` | `WarehouseInput` | `201` `WarehouseDto` | Creates a warehouse |
| `PUT /api/inventory/warehouses/{id}` | `inventory.write` | `WarehouseInput` | `200` `WarehouseDto` | Changes a warehouse (`isActive:false` deactivates, never deletes) |
| `POST /api/inventory/receipts` | `inventory.write` | `StockPostingBody` | `201` `PostingResponse` | Receives stock at a unit cost |
| `POST /api/inventory/issues` | `inventory.write` | `StockPostingBody` | `201` `PostingResponse` | Issues stock at the moving average cost |
| `POST /api/inventory/transfers` | `inventory.write` | `StockPostingBody` | `201` `PostingResponse` | Moves stock between two warehouses |
| `POST /api/inventory/opening-stock` | `inventory.opening` | `OpeningStockBody` | `201` document | Enters the goods the company already had, as of a date (AZ and UA companies only) |
| `POST /api/inventory/opening-stock/{id}/cancel` | `inventory.opening` | optional `{employeeId?}` | `200` document with `reversalLines` | Takes an opening stock document back by reversal movements |
| `POST /api/inventory/receipts/{id}/cancel` | `inventory.receipt.cancel` | `{reason}` (1 to 500 characters); `Idempotency-Key` header (optional) | `200` document with `cancelledAt`, `cancelledBy`, `cancelReason`, `reversalDocumentId` and `reversalLines` | Cancels a posted goods receipt: the goods leave stock again, and the debt and the books are corrected |
| `GET /api/inventory/opening-stock/import/template` | `inventory.opening` | — (`language` query: `en`, `az`, `uk` or `pl`; `en` for anything else; optional `warehouseId` and `part`) | `200` XLSX | The workbook to fill in with opening stock: the columns of an opening stock file and a sheet that explains them. With `warehouseId` it also has a row for each active good |
| `GET /api/inventory/opening-stock/import/goods` | `inventory.opening` | — | `200` `{goods, rowsPerFile, files}` | Counts the active goods and the filled templates they take |
| `POST /api/inventory/opening-stock/import` | `inventory.opening` | the file itself (`text/csv` or the XLSX content type); `asOf` query | `200` check result | Checks a file and saves nothing: every row is `new`, `existing`, `empty`, `invalid`, or listed as not booked: `not_received`, `more`, `below_zero`, `counted`, `later_opening`, `no_cost` or `no_value` |
| `POST /api/inventory/opening-stock/import/apply` | `inventory.opening` | the same; `asOf` and `employeeId` query (`employeeId` optional); `Idempotency-Key` header (optional) | `200` load result | Loads the file, all of it or nothing: one opening stock document per warehouse |
| `POST /api/inventory/opening-stock/import/columns` | `inventory.opening` | the file itself; `columns`, `headerRow`, `keepTotals` and `language` query (optional) | `200` look | Says what the columns of the file would be and saves nothing |
| `GET /api/inventory/balances` | `inventory.read` | — (`warehouseId`, `productId` query) | `200` `BalanceResponse` | One product's balance in one warehouse |
| `GET /api/inventory/stock` | `inventory.read` | — (`productId` repeated, 1–100 different ids; `warehouseId` optional) | `200` `{productId, warehouseId, quantity}[]` | Quantity on hand per warehouse, reserved goods included; zero quantities and unknown products give no row; no cost for anyone. No id: `400` `inventory.stock_products_required`; over 100: `400` `inventory.stock_too_many_products`. A row with goods of a series or not `New` also has `parts[]` (`characteristicId`, `characteristic`, `stateId`, `state`, `canBeSold`, `quantity`; together they make the row) and `sellableQuantity`, reservations not taken off. No `split` parameter is needed. A member limited to some warehouses gets these two only for their own warehouses |
| `GET /api/inventory/stock/goods` | `inventory.read`, `catalog.read` | — (`warehouseId`) | `200` `{productId, code, name, unit, quantity}[]` | Everything that lies in one warehouse, in one answer: what a stock count is filled from and checked against. Zero quantities give no row; a switched-off product still in stock is listed; `parts[]` and `sellableQuantity` as in `/stock`; no cost. A member limited to some warehouses may name only their own: another is `403` `access.out_of_scope` |
| `GET /api/inventory/stock/characteristics` | `inventory.read` | — (`productId` repeated, 1–100 different ids; `warehouseId` optional) | `200` `{productId, warehouseId, characteristicId, characteristic, isActive, quantity}[]` | Quantity on hand of each series, per warehouse, in the New state only; zero quantities are left out; a member limited to locations sees their own warehouses |
| `GET /api/inventory/movements` | `inventory.read` | — (`productId`, `warehouseId`, `from`, `to`, `limit`, `cursor`, `sourceType`, `sourceId`) | `200` `{items, nextCursor}` | Movements, newest first, keyset paging (limit 1–200, default 50); each row carries `warehouseName`; `sourceType` (`sales.invoice`/`sales.credit_note`) with `sourceId` lists one document's movements |
| `GET /api/inventory/settings` | `inventory.settings.manage` | — | `200` `{allowNegativeStock, requireTransferReceipt, useCharacteristics}` | The inventory settings |
| `PUT /api/inventory/settings` | `inventory.settings.manage` | `InventorySettingsInput` | `200` `{allowNegativeStock, requireTransferReceipt, useCharacteristics}` | Changes whether stock may go negative, whether a transfer needs a second step and whether the company keeps series; `requireTransferReceipt` and `useCharacteristics` stay as they are when left out |
| `GET /api/inventory/settings/warehouse-code` | `inventory.read` | — | `200` `SeriesFormat` | How the codes of new warehouses look; `A-001` and up until the company saves its own rule |
| `PUT /api/inventory/settings/warehouse-code` | `inventory.settings.manage` | `SeriesFormatInput` | `200` `SeriesFormat` | Changes that rule; existing codes stay |
| `GET /api/inventory/settings/warehouse-code/preview` | `inventory.read` | — | `200` `{next}` | The next code by the rule; reserves nothing |
| `GET /api/inventory/documents` | `inventory.read` | — (`kind`, `warehouseId`, `from`, `to`, `limit`, `cursor` query) | `200` `{items, nextCursor}` | Posted receipts, issues, transfers and opening stock (`kind=opening`): latest document date first; `limit` 1-200, 50 by default |
| `GET /api/inventory/transfer-differences` | `inventory.read` | — (`from`, `to`, `fromWarehouseId`, `toWarehouseId`, `productId`, `reason` = `short`, `damaged`, `wrong_goods` or `extra`, `limit`, `cursor`) | `200` `{items, nextCursor, count, currency, writtenOffCost, stillOpenCost}` | Sent lines that differed and what became of them; the period is the day a difference was first recorded; `limit` 1-200, 50 by default; costs and currency only with `inventory.cost.read` |
| `GET /api/inventory/documents/{id}` | `inventory.read` | — | `200` document with `lines` | One receipt, issue, transfer or opening stock document with its lines, quantities and costs; a transfer sent from a customer order also has `salesOrder` (`id`, `number`) |
| `GET /api/inventory/documents/drafts` | `inventory.read` | — (`kind` = `receipt` or `transfer`, `warehouseId`, `limit`, `cursor` query) | `200` `{items, nextCursor}` | Receipts and transfers saved and not posted, newest first; `limit` 1-200, 50 by default |
| `GET /api/inventory/documents/drafts/count` | `inventory.read` | — | `200` `{count}` | How many receipts and transfers are saved and not posted, without those marked for deletion |
| `POST /api/inventory/documents/drafts` | `inventory.write` | `StockDraftBody`, `Idempotency-Key` header (optional) | `201` draft | Saves a goods receipt or a warehouse transfer to finish later |
| `GET /api/inventory/documents/drafts/{id}` | `inventory.read` | — | `200` draft with `lines` | One draft with its lines |
| `PUT /api/inventory/documents/drafts/{id}` | `inventory.write` | `StockDraftBody` with `version` | `200` draft | Replaces the whole draft |
| `POST /api/inventory/documents/drafts/{id}/post` | `inventory.write` | `{version, employeeId?, documentDate?}`, `Idempotency-Key` header (optional) | `201` `PostingResponse` | Posts the draft as a receipt or a transfer |
| `POST /api/inventory/documents/drafts/{id}/mark-for-deletion` | `inventory.write` | — | `200` draft | Marks the draft for deletion; it cannot be posted |
| `POST /api/inventory/documents/drafts/{id}/unmark-for-deletion` | `inventory.write` | — | `200` draft | Takes the mark off |
| `POST /api/inventory/documents/{id}/receipts` | `inventory.transfer.receive` | `TransferReceiptBody`, `Idempotency-Key` header required | `200` document | Records what arrived of a transfer that is on the way |
| `POST /api/inventory/documents/{id}/return-confirmations` | `inventory.transfer.receive` | `TransferReturnBody`, `Idempotency-Key` header required | `200` document | The sending warehouse confirms that goods going back have arrived |
| `POST /api/inventory/documents/{id}/returns` | `inventory.write` | `TransferReturnBody`, `Idempotency-Key` header required | `200` document | The sending warehouse takes back what never arrived (or never left) |
| `POST /api/inventory/documents/{id}/write-offs` | `inventory.transfer.writeoff` | `TransferWriteOffBody`, `Idempotency-Key` header required | `200` document | Writes off goods on the way as lost |
| `GET /api/inventory/warehouses/{id}/open-transfers` | `inventory.read` | — (`productId` repeated, optional, at most 100) | `200` `OpenTransferResponse[]` | The goods on the way to and from one warehouse, per transfer and product; no cost |
| `GET /api/inventory/counts` | `inventory.read` | — (`status`, `warehouseId`, `from`, `to`, `limit`, `cursor` query) | `200` `CountSummaryResponse[]` | Lists stock counts, newest first (at most 500 without `limit`). With `limit` (1-500) it pages: the `Next-Cursor` response header. |
| `GET /api/inventory/counts/{id}` | `inventory.read` | — | `200` `CountResponse` | One count with its lines and differences |
| `POST /api/inventory/counts` | `inventory.write` | `CountBody` | `201` `CountResponse` | Starts a stock count |
| `PUT /api/inventory/counts/{id}/lines` | `inventory.write` | `CountLineBody[]` (optional `version` query) | `200` `CountResponse` | Replaces the lines of a draft count |
| `POST /api/inventory/counts/{id}/post` | `inventory.write` | optional `{employeeId?, version?}` | `200` `CountResponse` | Posts the count (one `count_adjustment` per non-zero difference); a line for a service product answers `400 inventory.product_not_stocked` and nothing is posted |
| `POST /api/inventory/counts/unposted-documents` | `inventory.write` | `{warehouseId, productIds}` | `200` `UnpostedSalesResponse` | The unposted invoices and returns of the warehouse that hold one of these products: `total`, and the newest 20 as `documents[]` (`id`, `kind` `invoice` or `credit_note`, `issueDate`, `customerId`, `goods[]` of `productId` and `quantity`), no price. It writes nothing; a `POST` because of the length of the list. At most 500 products |

**Roles:** `inventory.opening` — Admin only. `inventory.read` — Admin, Accountant, Sales, Shop manager, Cashier, Warehouse. `inventory.write` — Admin, Warehouse (not in Accountant/Sales). `inventory.transfer.receive` — Admin, Sales, Shop manager, Warehouse. `inventory.transfer.writeoff` — Admin only. `inventory.settings.manage` — Admin, Accountant. `inventory.cost.read` — Admin, Accountant, Warehouse (seeing cost). Without it, the inventory answers below leave out `unitCost`, `totalCost`, `averageCost` and `hasZeroCost`, `warnings` is empty, and the movements export has no `Unit cost`, `Total cost` and `Currency` columns.

### Request / response

- **`WarehouseInput`**: `code` (string), `name` (string), `isActive` (bool), `kind` (string, optional: `warehouse` or `shop`; a new warehouse without it is a `warehouse`, a `PUT` without it keeps the kind; `shop` also makes the warehouse's retail buyer (see [counter sale](counter-sale.md)); any other value is `400` `inventory.warehouse_invalid`). **`WarehouseDto`**: `id`, `code`, `name`, `isActive`, `version`, `kind`.
- **A member limited to locations** (an Admin sets the limit on screen: [several shops](several-shops.md#8-limit-a-member-to-their-own-warehouses)): the stock documents, movements and counts, their exports and the receipts, issues, transfers and count entry answer within the member's warehouses. A record of another location answers `404`; a write that names one answers `403` `access.out_of_scope`. A transfer may go to any warehouse; only its target records what arrived. Opening stock, stock settings, warehouse codes, and creating or changing a warehouse or a goods state are refused. Balances, stock and the warehouse list stay open.
- **A transfer that is sent and then received** (`POST /api/inventory/documents/{id}/receipts`): while the `requireTransferReceipt` setting is on, a posted transfer puts the goods on the way; while it is off, they move at once. `TransferReceiptBody`: `lines[]` (`lineNo`, `good`, `damagedIn`, `damagedBack`, `extra`, `reason`, `note`; every line of the document once, `good` also when it is 0), `wrongItems[]` (`productId`, `quantity`, `note`), `note`, `employeeId`; quantities are decimal strings. A line names no series: it is the sent line's, and a `characteristicId` sent here is refused. `good` and `damagedIn` come into the target warehouse, `damagedBack` stays on the way as going back, and what does not arrive is short (reason `short` or `wrong_goods`). `extra` and `wrongItems` are noted only and never become stock. A line takes `extra` only when it is received in full (`good` + `damagedIn` + `damagedBack` equals what is still on the way), else `400 inventory.request_invalid`. The receipt is dated today in the company's time zone and is refused in the closed period. Refusals: `400` `inventory.idempotency_key_required`, `403` `access.out_of_scope` (a limited member at another target), `409` `inventory.transfer_not_on_the_way`, `inventory.transfer_closed`, `inventory.transfer_more_than_open`. Source: `InventoryEndpoints.cs`; tests: `TransferReceiptTests`, `TransferReceivingTests`.
- **What did not arrive or is going back** (only on a transfer that is on the way). `TransferReturnBody`: `lines[]` (`lineNo`, `quantity`; only the lines you act on), `note`, `employeeId`. `TransferWriteOffBody`: `lines[]` (`lineNo`, `neverArrived`, `goingBack`), `note`, `employeeId`. A confirmation takes at most what is going back on the line; taking back what never arrived, or writing it off, at most what is on the way and not going back. Goods taken back come into the source warehouse at the cost they were sent at. A write-off changes no balance: the movements show the goods coming in and going out again as a loss, at the sent cost, which the books record like a goods issue (debit cost of goods sold, credit inventory). The action is dated today in the company's time zone and is refused in the closed period. Both ends of the actions follow the location limit: confirm, take back and write off are done by the source warehouse (a limited member at another warehouse gets `403` `access.out_of_scope`). Refusals: `400` `inventory.idempotency_key_required`, `inventory.request_invalid`, `409` `inventory.transfer_not_on_the_way`, `inventory.transfer_closed`, `inventory.transfer_more_than_open`. Tests: `TransferReceiptTests`, `TransferClosingTests`.
- **Counting while goods are on the way.** `OpenTransferResponse`: `documentId`, `number`, `direction` (`to_warehouse` or `from_warehouse`), `otherWarehouseId`, `productId`, `quantity` (still on the way), `goingBack` (the part the receiving side sent back). `POST /api/inventory/counts/{id}/post` answers the same rows in `openTransfers` for the counted products. It only tells; the count is posted all the same.
- **`StockPostingBody`**: `warehouseId` (Guid), `targetWarehouseId` (Guid?, transfer only), `lines[]`, `documentDate` (`yyyy-MM-dd`, optional, receipts only: today if absent), `sourceKey` (string, optional — prevents a double post), `employeeId` (Guid?, optional — the employee who did it; without it the signed-in user's own employee is used), `supplierId` (Guid?, optional, receipts only), `supplierDocumentNumber` (string, optional, receipts only, at most 64 characters), `comment` (string, optional, receipts and issues only, at most 500 characters). Neither text may hold a control or invisible formatting character (`400` `inventory.posting_invalid`).
  - **`PostingLineBody`**: `productId` (Guid), `quantity` (decimal string), `unitCost` (decimal string, optional — required for a receipt).
- **Drafts of a receipt or a transfer** (`documents/drafts`). `StockDraftBody`: `kind` (`receipt` or `transfer`), `warehouseId`, `targetWarehouseId` (transfer only), `supplierId`, `supplierDocumentNumber`, `comment` (receipt only), `employeeId`, `documentDate` (receipt only: the date the draft keeps; the day of the save when left out; not after today or before 2000-01-01, and today for a member limited to some warehouses), `lines[]` (at most 500; `id`, `productId`, `quantity`, `unitCost`, `stateId`, `characteristicId`, `characteristic`), `version` (on `PUT`). Quantities and costs are decimal strings and may be missing; a transfer line takes no cost. Saving refuses every wrong value at once (`errors` by field, `faults[]` with `line`, `product`, `rule`): a number below zero, over 99,999,999 or with more than four decimals, the quantities of all lines together over 99,999,999, a service, or a warehouse that is unknown or switched off.
  - **What a draft is:** it has no number and moves no stock, so it is in no balance, report or debt. Nothing removes it by itself. A list row has `savedOn` (the draft's date: the receipt's `documentDate`, else the day of the last save), `ageDays` (since the first save), `old` (over 30 days), `deletionMarked`, `version`, `lineCount` and, for a receipt, `totalCost`. A member limited to some warehouses sees only the drafts of those warehouses; the receiving side of a transfer does not see it.
  - **Without `inventory.cost.read`:** `totalCost` and `unitCost` are left out and a line has `costTyped`. Send the line back with its `id`, the same product and no `unitCost`, and the typed cost stays.
  - **Posting:** the number and the date are given then, and the document keeps the draft's `id`. `documentDate` is for a receipt only (today if absent). Every rule of `POST /receipts` or `/transfers` applies. A missing quantity, receipt cost, receiving warehouse or line is refused, all at once (`faults[]`).
  - **Source:** `InventoryEndpoints.cs` (`MapDrafts`), `StockDocumentService.Drafts.cs`; tests: `StockDraftTests`.
- **`OpeningStockBody`**: `warehouseId` (Guid), `asOf` (`yyyy-MM-dd`, required, from 2000-01-01 to today in the company's time zone), `lines[]` as in `StockPostingBody` (`unitCost` required, both above zero, at most 4 decimals, a product, or one series of it, once, at most 500 lines), `sourceKey` (optional), `employeeId` (Guid?, optional). A cancelled opening document also has `cancelledAt`, `cancelledBy`, `cancelledEmployeeId`, `cancelledEmployeeName`, `reversalDocumentId` and `reversalLines` (negative quantities and costs).
- **Opening stock file** (the five `opening-stock/import` routes; `OpeningStockImportEndpoints.cs`, `OpeningStockImportWire.cs`): the body is the file itself, XLSX or CSV (UTF-8), at most 2 MB and 2000 rows, one row per warehouse and product (per series for a product kept by series). A code in a number cell is taken as its digits, when it is a whole number of up to 15 digits; a series must be text. `asOf` (`yyyy-MM-dd`) dates all of it, from 2000-01-01 to today in the company's time zone. A quantity and a unit cost are rounded to four decimals. The check answers `asOf`, `currency`, `counts` (`total`, `new`, `existing`, `empty`, `invalid`, `rounded`, `notBooked`), `warehouses[]` (per warehouse the lines and the total cost to add, and those loaded already) and `rows[]` (`row`, `outcome`, `warehouseCode`, `productCode`, `productName`, `quantity`, `unitCost`, `totalCost`, `rounded`, `documentId` and `documentNumber` of a row loaded already, `errors[]`; for an unknown product or warehouse code `meant[]`, up to three codes it may be, had it lost the zeros it starts with; a row names its warehouse by code or by name, a code winning, and `warehouseCode` is then the code; `inventory.opening_row_warehouse` and `inventory.opening_row_warehouse_name` (two warehouses have the name) carry `warehouses[]`, up to 10 of the warehouses to choose from as `code (name)`; `inventory.opening_row_amount_mark` is a unit cost in a text cell such as `1.250`, which can be read two ways, and carries `meant[]`, what to write instead). The load answers `asOf`, `currency`, `counts`, `documents[]` (`id`, `number`, `warehouseId`, `warehouseCode`, `lineCount`, `totalCost`) and `totalCost`. A file with nothing new answers `200` without documents. Without `inventory.cost.read`, every cost is left out. The load is a route of its own: an `Idempotency-Key` belongs to the route, not to the file, so use a new key for another file, another date, other columns or another warehouse, or after a refusal. `columns` says what the columns of the file are, as for [products and customers](#load-products-customers-and-suppliers-from-a-file-apimetadatarecordsentityimport), without `word`. `warehouseId` on the check and the load is the active warehouse a file without a warehouse column is about; a file with that column says it row by row. The template with a `warehouseId` has that warehouse's code, the code, name and unit of each active good (no services, nothing marked for deletion), an empty quantity and today's price of the cost list, if that list is in the company's currency and the caller has `inventory.cost.read`. It holds at most 2000 goods in the order of their codes; `part`, from 1, asks for the next ones. `404 inventory.warehouse_not_found` for an unknown or inactive warehouse, `400 inventory.opening_template_part` with `files` for a part that does not exist.
- **Series on document lines:** while the company switch is on, a line of a marked product names its series with `characteristicId` (stock documents, opening stock, counts, sales orders and invoices). A receipt, opening stock or count line may give `characteristic`, the text, instead; a new text adds the series. A count line may leave the series out only for stock held without one, and the post can then only lower it.
- **`InventorySettingsInput`**: `allowNegativeStock` (bool), `requireTransferReceipt` (bool, optional — a transfer has to be received; left out, it stays as it is), `useCharacteristics` (bool, optional — the company switch for series; left out, it stays as it is). Switching it off is refused while a series is in stock or on the way (`409 inventory.characteristics_in_stock`, `products`: how many products) or an unfinished order still has something to sell on a line naming one (`409 inventory.characteristics_on_orders`, `orders[]`: up to 10 numbers); nothing in the request is saved then.
- **`CountBody`**: `warehouseId` (Guid), `lines[]`. **`CountLineBody`**: `productId` (Guid), `countedQuantity` (decimal string), `recounted` (bool, optional, used by `PUT` only).
- **Book quantity and version of a count**: the server keeps the book quantity of each line from the moment the product first appears on the draft, and does not show it before posting. `PUT …/lines` keeps it, whatever number is sent; it is read again only for a product new on the draft or a line sent with `recounted: true`. Posting answers `409 inventory.count_moved` when the stock of any line has changed since, or no quantity was kept for it (drafts written by an earlier version): nothing is posted, and the answer names every such product (`products[]`: `productId`, `productCode`, `productName`). Send `recounted: true` only for a line that was really counted again: a client that always sends it switches this check off for itself. `version` rises with each line replace and with posting; send the version you read as `?version=` on `PUT` and as `version` in the post body, and a count changed meanwhile answers `409 inventory.count_stale`. Without a version no such check is made.
- **`PostingResponse`**: `documentId`, `movements[]`, `number`, `documentDate`, `status`, `warnings[]` (`unit_cost_zero`, `issue_cost_zero`), `employeeId`, `employeeName`. A stock document in the journal or on its own page carries `employeeId` and `employeeName` too. **`MovementResponse`**: `id`, `documentId`, `lineNo`, `kind`, `warehouseId`, `productId`, `quantity`, `unitCost`, `totalCost` (`{amount, currency}`), `occurredAt`, `documentDate`.
- **`BalanceResponse`**: `quantity`, `totalCost`, `averageCost`, `currency`.
- **`CountResponse`**: `id`, `warehouseId`, `status`, `documentId`, `number`, `documentDate`, `employeeId`, `employeeName` (set when the count is posted), `lines[]` (`id`, `productId`, `countedQuantity`, `expectedQuantity`, `difference`), `version`.
- **Employee on a posting** (invoice, credit note, receipt, issue, transfer, opening stock and its cancel, stock count): the optional `employeeId` is checked before anything is written. `400` `identity.employee_unknown` (no such employee in the company), `409` `identity.employee_inactive` (the employee is deactivated). Nothing is posted and no number is taken in either case.
- **Supplier on a receipt**: `400` `inventory.supplier_unknown` (no such partner in the company), `400` `inventory.not_a_supplier` (the partner is not marked as a supplier), `409` `inventory.supplier_inactive`. Nothing is posted and no number is taken. `GET /api/inventory/documents/{id}` answers with `supplierName` (the name the supplier had at posting) and `supplierDocumentNumber`, never the supplier's id.

### Error codes (InventoryProblems)

- `404`: `inventory.not_found`, `inventory.warehouse_not_found`, `inventory.product_not_found`.
- `409`: `inventory.already_posted` (same `sourceKey`), `inventory.date_not_today` (a member limited to some warehouses posts a goods receipt on today's date only), `inventory.count_posted`, `inventory.count_moved`, `inventory.count_stale`, `inventory.warehouse_code_taken` (`holder` says who has it), `inventory.characteristics_in_stock`, `inventory.characteristics_on_orders`, `inventory.insufficient_stock`, `inventory.counted_since` (a receipt dated on or before a posted count of one of its products), `inventory.sold_before_count`, `inventory.sold_before_opening`, `inventory.short_on_date` (a sales invoice or credit note dated before today: the goods were counted since, their opening stock is dated later, or a day from that date to today would be left below zero; `dateFaults` lists every such line), `inventory.warehouse_stale`, `inventory.write_contended`, `inventory.opening_stock_moved`, `inventory.opening_stock_not_received`, `inventory.opening_chart_unready`, `inventory.opening_cancel_moved`, `inventory.cancel_already_cancelled`, `inventory.cancel_not_opening`, `inventory.cancel_not_receipt`, `inventory.cancel_not_enough_stock`, `inventory.cancel_counted_after`, `inventory.cancel_entry_reversed`, `inventory.cancel_paid`, `inventory.cancel_no_value`, `inventory.cancel_debt_unknown`, `inventory.cancel_period_closed`, `numbering.series_busy`, `numbering.format_stale`, `catalog.code_series_exhausted`. A refusal that says who has a code, a tax ID or an article names it only to a caller with `inventory.read`; without it the name fields are left out.
- Drafts: `409` `inventory.draft_stale` (the `version` sent is older than the draft's), `inventory.draft_posted` (with `number` and `documentId`), `inventory.draft_marked` (posting a marked draft). `404` `inventory.not_found` also for another location's draft. `400` `inventory.request_invalid` (no `version`, a wrong `kind` or `limit`).
- `422`: `inventory.source_key_reserved` (a `sourceKey` that starts with `sales:` or `inventory:`; only sales documents and stock counts use them); `numbering.prefix_invalid`, `numbering.digits_invalid`, `numbering.start_invalid`, `numbering.code_series_disabled` (warehouse codes).
- `400`: `inventory.request_invalid` (a `null` entry in `lines`), `inventory.date_in_future` (a receipt dated after today), `inventory.date_before_floor` (before 2000-01-01), `inventory.opening_country_unsupported` (a company outside Azerbaijan and Ukraine), a missing or out-of-range `asOf`, `inventory.posting_invalid` (quantity/cost string format), `numbering.format_incomplete` (a missing field of the warehouse code rule), etc. A count with a `countedQuantity` below zero is refused on create and on line replace; `errors` names `/lines/{i}/countedQuantity`. Zero is allowed (PR #314).
- Opening stock file: `404` `inventory.warehouse_not_found` (`warehouseId` is not an active warehouse); `400` `metadata.import_choice_invalid` (`columns`, `headerRow` or `keepTotals`), `metadata.limit_exceeded` (over 2 MB), `metadata.import_limit_exceeded` (over 2000 rows, with `limit` and `max`), `metadata.import_header_invalid`, `metadata.import_file_empty`, `metadata.import_file_unreadable`, `metadata.import_not_utf8`, `metadata.import_active_content`, `identity.period_closed` (`asOf` is in the company's closed period); `415` `metadata.import_type_unsupported` (not an XLSX or CSV content type); `422` `metadata.import_rows_invalid` (a load with an invalid row: the first 100 rows are listed, nothing is loaded); `409` `metadata.import_running` (a second load in the company while one runs), `metadata.import_busy` (the server is reading another file; try again); `500` `metadata.import_stopped`. The row errors carry codes such as `inventory.opening_row_required` and `inventory.opening_row_moved`.
- `413`: a code rule over 4096 bytes (`PUT /settings/warehouse-code`).

### Tests

`OpeningStockTests` (with the cancel cases), `OpeningCancelPostingTests`, `StockPostingTests`, `CountPostingTests`, `StockConcurrencyTests`, `StockMovedOutboxTests`, `StockMovementAppendOnlyTests`, `InventoryModuleTests`; the opening stock file: `OpeningStockTests.File.cs`, `OpeningStockFileLogTests`, the `opening-stock-file` case of `IdempotentRoutes.cs`, `OpeningStockTests.FilledTemplate.cs` and the four routes in `PermissionMatrixTests.cs`.

---

## 4. Ledger — accounting (`/api/ledger`)

Source: `src/Modules/Ledger/ErpCore.Modules.Ledger/Endpoints/LedgerEndpoints.cs`. The journal is **append-only**: no update/delete; a correction is only a reversal (storno).

### Endpoints

| Method + path | Permission | Request body | Success response | Result |
|---|---|---|---|---|
| `GET /api/ledger/accounts` | `ledger.read` | — | `200` `AccountView[]` | The chart of accounts |
| `POST /api/ledger/accounts` | `ledger.manage` | `AccountBody` | `201` `AccountView` | Adds an account to the chart |
| `PUT /api/ledger/accounts/{code}` | `ledger.manage` | `AccountUpdateBody` | `200` `AccountView` | Renames/deactivates an account (the code never changes) |
| `GET /api/ledger/roles` | `ledger.read` | — | `200` `RoleView[]` | The account each posting role resolves to |
| `PUT /api/ledger/roles/{role}` | `ledger.manage` | `RoleBody` | `200` `RoleView` | Maps a role to an active account of this company |
| `GET /api/ledger/trial-balance` | `ledger.read` | — (`from`, `to` query) | `200` trial balance object | Sums the journal per account |
| `GET /api/ledger/accounts/{code}/entries` | `ledger.read` | — (`from`, `to`, `offset`, `limit` query) | `200` account card | One page of the lines of one account with running balance, and the totals of the whole period (`limit` 1-500, default 100) |
| `GET /api/ledger/entries` | `ledger.read` | — (`sourceType`, `sourceId` query) | `200` `{items}` | The entry one sales document posted, then its reversals, oldest first; `sourceType` is `sales.invoice` or `sales.credit_note`, anything else is `400` |
| `GET /api/ledger/entries/{id}` | `ledger.read` | — | `200` entry object | Reads one journal entry |
| `POST /api/ledger/entries/{id}/reverse` | `ledger.manage` | `ReverseBody` | `200` entry object | Reverses an entry with a storno entry. An opening stock entry is refused (`ledger.opening_not_reversible`): cancel the document instead. An entry of a payment, a refund, other money or a debt to a supplier, or of its undo, is refused too (`ledger.reverse_payment_instead`), and so is one of a stock document (`ledger.stock_entry_not_reversible`). The date is not before the entry's (`409 ledger.reverse_date_early`) and not after the later of the entry's date and the company's today (`400 ledger.reverse_date_future`); a date that is not `yyyy-MM-dd` is `400 ledger.request_invalid` |
| `GET /api/ledger/posting-failures` | `ledger.read` | — (`unresolved` query, default true) | `200` `PostingFailureView[]` | The postings the ledger refused |
| `POST /api/ledger/posting-failures/{id}/retry` | `ledger.manage` | — | `200` `PostingFailureView` | Re-posts after the chart was fixed |
| `POST /api/ledger/posting-failures/retry` | `ledger.manage` | — | `200` `{ total, posted, failed }` | Re-posts every open failure, oldest first. One that fails again stays open and stops nobody; after a cut-off run call it again |
| `GET /api/ledger/unposted` | `ledger.read` | — | `200` `{ total, documents[] }` | Documents without a journal entry 15 minutes after they were recorded, refused postings left out: the oldest 200 with `sourceType`, `sourceEventId`, `number`, `recordedAt`, and the total |

**Roles:** `ledger.read`/`ledger.manage` — Admin, Accountant (not in Sales/Warehouse).

### Request / response

- **`AccountBody`**: `code` (string), `name` (string), `type` (string), `parentCode` (string, optional). **`AccountView`**: `id`, `code`, `name`, `type`, `parentCode`, `isActive`.
- **`AccountUpdateBody`**: `name` (string), `isActive` (bool).
- **`RoleBody`**: `accountCode` (string). **`RoleView`**: `role`, `accountCode`.
- **`ReverseBody`**: `date` (string `yyyy-MM-dd`, required — null is `ledger.request_invalid`).
- **Trial balance response**: `rows[]` (`code`, `name`, `debit`, `credit`, `balance`, `openingBalance`, `closingBalance`; balances are debit positive), `totalDebit`, `totalCredit`, `totalOpeningDebit`, `totalOpeningCredit`, `totalClosingDebit`, `totalClosingCredit`, `unresolvedPostingFailures` (int), `currency`.
- **Account card**: `code`, `name`, `currency`, `openingBalance`, `totalDebit`, `totalCredit`, `balance` (closing), `lineCount`, `offset`, `unresolvedPostingFailures`, `rows[]` (`entryId`, `date`, `description`, `debit`, `credit`, `balance`). All but `rows[]` and `offset` cover the whole period.
- **Entry response**: `id`, `date`, `description`, `sourceType`, `sourceEventId`, `reversesEntryId`, `currency`, `totalDebit`, `totalCredit`, `lines[]` (`lineNo`, `accountCode`, `accountName`, `debit`, `credit`).
- **`PostingFailureView`**: `id`, `sourceType`, `sourceEventId`, `errorCode`, `errorMessage`, `occurredAt`, `resolvedAt`.

### Error codes (LedgerProblems)

- `404`: `ledger.account_unknown` (the account is not in the chart or not active; the answer has `account`, its code), `ledger.entry_not_found`, `ledger.posting_failure_not_found`.
- `409`: `ledger.already_reversed` (an entry is corrected once), `ledger.opening_not_reversible` (an opening stock entry; cancel the document), `ledger.code_taken`, `ledger.write_contended` (another request mapped the same account role at the same moment; try again), `ledger.reverse_payment_instead` (the entry belongs to a payment or a refund; they are undone with `POST /api/payments/payments/{id}/reverse` and `POST /api/payments/refunds/{id}/reverse`, other money and debts to suppliers with their own `reverse` route), `ledger.stock_entry_not_reversible` (the entry belongs to a stock document: the stock and the debt to the supplier would stay as they are).
- `400`: `ledger.request_invalid`, etc.

### Tests

`LedgerPostingTests`, `JournalAppendOnlyTests`, `LedgerTenantTests`, `JournalEntryTests`, `LedgerModuleTests`.

---

## 5. Company profile and logo (`/api/identity`)

Source: `src/Modules/Identity/ErpCore.Modules.Identity/Endpoints/CompanyEndpoints.cs`.

### Endpoints

| Method + path | Permission | Request body | Success response | Result |
|---|---|---|---|---|
| `GET /api/identity/company` | `.RequireAuthorization()` (any member) | — | `200` profile object | Reads the current company's profile, with `countryCode` (two letters) and `baseCurrency`; both are set when the company is created, and no request changes them. `paymentTermDays` is the company's payment term, or `null` for 14 days |
| `PUT /api/identity/company` | `identity.company.manage` | `CompanyBody` | `204` | Updates the profile |
| `PUT /api/identity/company/logo` | `identity.company.manage` | multipart, a single file field | `204` | Uploads the logo |
| `GET /api/identity/company/session-lifetime` | `identity.company.manage` | — | `200` `{hours, minHours, maxHours}` | The company's session lifetime in hours (default 24) |
| `PUT /api/identity/company/session-lifetime` | `identity.company.manage` | `{"hours": 1..720}` | `204` | Sets it; this company's sessions follow at once (GH #6) |
| `GET /api/identity/company/calendar` | `.RequireAuthorization()` (any member) | — | `200` `{timeZone, today, closedUntil}` | The company's time zone and today's date in it; the forms and reports start from this date. `closedUntil` is the last closed day, or `null` |
| `PUT /api/identity/company/time-zone` | `identity.company.manage` | `{"timeZone": …}` | `204` | Sets the company's time zone, from a fixed list; a missing or unknown one is `400` `identity.time_zone_invalid` |
| `PUT /api/identity/company/closed-until` | `identity.company.manage` | `{"closedUntil": "yyyy-MM-dd" \| null}` | `204` | Sets the last closed day, or reopens with `null`; a day that is not before today, or a missing value, is `400` `identity.closed_until_invalid`. A document dated in the closed period is then `400` `identity.period_closed` with `closedUntil` (posting a credit note draft: `400` `sales.credit_note_period_closed`) |
| `PUT /api/identity/company/payment-term` | `identity.company.manage` | `{"days": 0..365 \| null}` | `204` | Sets the days from the issue date to the due date of an invoice that states none; `null` puts the 14 days back. Another value, or a missing one, is `400` `identity.payment_term_invalid`. Saved documents keep their dates; a credit note always gets 14 days |
| `GET /api/identity/company/display-format` | `.RequireAuthorization()` (any member) | — | `200` `{"format": …}` (`null` when nothing is saved) | The company's number, money, percent and date format |
| `PUT /api/identity/company/display-format` | `identity.formats.manage` | `{"format": {…}}` or `{"format": null}` | `204` | Saves or clears it |
| `PUT /api/identity/company/legal` | `identity.company.manage` | `{iban, secondTaxId, legalForm, issueEQaime}` (`issueEQaime` required) | `204` | Saves the legal details |

**Roles:** reading the profile, the calendar and the display format — any member; reading the session lifetime and changing anything here — only `identity.company.manage` (Admin), except the display format, which needs `identity.formats.manage` (Admin).

### Employees

| Endpoint | Permission | Body | Success | What it does |
|---|---|---|---|---|
| `GET /api/identity/employees` | `identity.employees.read` | — | `200` list of `{id, name, warehouseId, userId, isActive}` | The company's employees |
| `POST /api/identity/employees` | `identity.employees.manage` | `{name, warehouseId?, userId?, isActive?}` | `201` | Adds one |
| `PUT /api/identity/employees/{employeeId}` | `identity.employees.manage` | `{name, warehouseId?, userId?, isActive}` | `200` | Replaces the record (a field left out is cleared; `isActive` is required); changes or deactivates one, there is no delete |
| `POST /api/identity/employees/own` | `identity.employees.read` | `{name}` | `201` | The caller's own record, once |

Read is held by Admin, Accountant, Sales, Cashier and Warehouse; manage by Admin. Codes: `identity.employee_name_invalid` (empty, over 100 characters, or with hidden or control characters), `identity.employee_active_required`, `identity.employee_user_not_member`, `identity.employee_warehouse_unknown` (`400`), `identity.employee_not_found` (`404`), `identity.employee_exists`, `identity.employee_user_taken` (`409`), `identity.employee_no_user` (`403`).

### Request / response

- **`CompanyBody`**: `name`, `taxId`, `addressLine1`, `addressLine2`, `city`, `postalCode`, `email`, `phone` (all strings, optional).
- **Profile response**: `name`, `taxId`, `addressLine1`, `addressLine2`, `city`, `postalCode`, `email`, `phone`, `hasLogo` (bool), `iban`, `secondTaxId`, `legalForm`, `issueEQaime`. The four address fields come back as stored, even when incomplete; documents print an address only when it has both `addressLine1` and `city`.
- **Logo:** `multipart/form-data` with exactly **one** file field; otherwise `identity.company_invalid` (400).
- **Display format** (PRs #217 and #228): JSON of at most 1024 bytes. `format` needs exactly these properties: `version` (1); `number` with `decimal` ("," or ".") and `group` ("", ",", ".", "'" or a no-break space, different from `decimal`); `money` with `decimals` ("auto" or 0–4), `currency` ("symbol" or "code"), `position` ("before" or "after"), `gap` ("none" or "space") and `negative` ("minus", "hyphen" or "parentheses"); `percent` with `gap`; `date` with `pattern` (day, month and year once each, joined by one of `.` `/` `-` or a space) and `hours` (12 or 24). The screens use the saved value ([Settings > Formats](settings.md), PR #285). `identity.formats.manage` is held by Admin only among the starter roles.

### Error codes

- `404`: `identity.company_not_found`.
- `400`: `identity.company_invalid`, `identity.display_format_invalid`, etc.

### Tests

`CompanyProfileTests`, `LogoSanitizerTests`.

---

## 6. Members, invitations and roles (`/api/identity`)

Source: `src/Modules/Identity/ErpCore.Modules.Identity/Endpoints/MemberEndpoints.cs`, `IMemberAdmin.cs`. Sending an invitation, changing roles, disabling and accepting have screens ([invitations.md](invitations.md)).

### Endpoints

| Method + path | Permission | Request body | Success response | Result |
|---|---|---|---|---|
| `GET /api/identity/members` | `identity.members.read` | — | `200` `MemberSummary[]` | Lists members and pending invitations. `sellingLimit` is `{priceListId, priceListName, maxDiscountPercent}` or `null`: the limit in effect (`null` also for a holder of every permission). `priceListName` names the list, or the company's default list when `priceListId` is `null`; it is `null` when the list is gone |
| `GET /api/identity/members/names` | `audit.entries.read` | — | `200` `[{"userId", "email"}]` | Lists the id and email of active and disabled members, for the audit log's user filter. Any role with `audit.entries.read` therefore sees these addresses |
| `POST /api/identity/members/invitations` | `identity.members.manage` | `InviteBody` | `201` `{membershipId}` | Invites an address with roles |
| `PUT /api/identity/members/{membershipId}/roles` | `identity.members.manage` | `RolesBody` | `204` | Replaces a member's roles |
| `GET /api/identity/members/{membershipId}/selling-limit` | `identity.members.read` | — | `200` `SellingLimit` | Reads the member's selling limit. [Sales documents are checked against it](#members-lowest-selling-price) |
| `PUT /api/identity/members/{membershipId}/selling-limit` | `identity.members.manage` | `SellingLimitBody` | `204` | Sets or changes the limit: a price list less a largest discount |
| `DELETE /api/identity/members/{membershipId}/selling-limit` | `identity.members.manage` | — | `204` | Lifts the limit; also `204` when there was none |
| `POST /api/identity/members/{membershipId}/disable` | `identity.members.manage` | — | `204` | Disables a member. A pending invitation is refused (`409` `identity.invitation_pending`); revoke it instead |
| `POST /api/identity/members/{membershipId}/invitation/resend` | `identity.members.manage` | — | `204` | Resends a pending invitation (new link) |
| `POST /api/identity/members/{membershipId}/invitation/revoke` | `identity.members.manage` | — | `204` | Withdraws a pending invitation |
| `POST /api/identity/members/{membershipId}/sessions/revoke` | `identity.members.manage` | — | `204` | Ends the member's signed-in sessions in this company only (GH #6) |
| `GET /api/identity/roles` | `identity.roles.read` | — | `200` `RoleSummary[]` | Lists the roles with their permissions |

**Roles:** `identity.members.read`/`identity.roles.read`/`identity.members.manage` — Admin (member administration is admin-only).

### Request / response

- **`InviteBody`**: `email` (string), `roles[]` (string array).
- **`RolesBody`**: `roles[]` (string array).
- **`SellingLimitBody`**: `priceListId` (GUID; left out or `null` means the company's default list), `maxDiscountPercent` (decimal string, 0 to 100, at most 2 decimals; left out or `null` means 0). An empty string is refused with `400`.
- **`SellingLimit`**: `limited` (true or false), `priceListId`, `maxDiscountPercent` (decimal string, `null` when not limited).
- **`MemberSummary`**: `membershipId`, `userId`, `email`, `status`, `roles[]`, `expiresAt` (pending invitation only).
- **`RoleSummary`**: `id`, `name`, `permissions[]`.

### Error codes

- `404`: `identity.member_not_found`, `identity.invitation_not_found` (a foreign id is also 404).
- `409`: `identity.member_exists`, `identity.invitation_pending`, `identity.invitation_not_pending`, `identity.invitation_revoked`.
- `429`: `identity.invitation_rate_limited` (invite and resend: per company per day, and per address).
- Selling limit: `403` `identity.cannot_change_own_selling_limit` or `identity.cannot_manage_higher_member`; `409` `identity.member_has_full_access` or `identity.invitation_revoked`; `400` `identity.price_list_not_found` (also for the cost list) or `identity.max_discount_invalid`.
- `403`: `identity.cannot_grant_unheld_permission` (cannot grant a permission you do not hold), `identity.cannot_change_own_roles`, `identity.cannot_disable_self`, `identity.last_admin` (cannot remove the last admin), `identity.cannot_revoke_own_sessions`, `identity.cannot_manage_higher_member`. Also 403 when the token names no user.
- `400`: `identity.role_not_found`, etc.

### Tests

`MemberAdminTests`, `InvitationLifecycleTests`, `InvitationAcceptTests`, `TenantMembershipTests`, `SellingLimitTests`.

---

## 7. Catalog extras: price lists, barcodes, VAT (`/api/catalog`)

Source: `src/Modules/Catalog/ErpCore.Modules.Catalog/Endpoints/CatalogEndpoints.cs`, `ICatalogService.cs`, `CatalogProblems.cs`. Creating/editing the product itself goes through `/api/metadata/records/product` (has a screen: [products.md](products.md)); these are the extras the generic form cannot express.

### Endpoints

| Method + path | Permission | Request body | Success response | Result |
|---|---|---|---|---|
| `GET /api/catalog/vat-rates` | `catalog.read` | — | `200` rate array | The current country's VAT rates valid today, each with `isEnabled` and `isDefault` — the company's own choice. A switched-off rate stays listed, so documents that already carry it keep pricing. A company recorded as not a VAT payer is the exception, in a country with a "not subject" rate (AZ, PL): that rate is offered and is the default, whatever the company chose. Making another rate the default is then `409 catalog.vat_not_payer`, and switching "not subject" off is `409 catalog.vat_default_in_use`. When the company is a payer again, it has no default until it chooses one. The VAT status is recorded with `POST /api/sales/vat-statuses`; it is also recorded on the **Tax** tab of **Settings > Company** ([settings.md](settings.md)) |
| `PUT /api/catalog/vat-rates/{code}` | `catalog.vat.manage` (Admin) | `{"isEnabled": bool, "isDefault": bool}`, both required | `200` the rate | Switches a rate on or off, or makes it the default (PR #237) |
| `GET /api/catalog/products/not-subject` | `catalog.read` | — (`search`, `after`, `limit` 50, at most 200) | `200` `{total, items: [{id, code, name, version}], next}` | The products whose rate is "not subject", by code, without those marked for deletion. `next` is the `after` of the following page |
| `POST /api/catalog/products/vat-rate` | `catalog.write` and `catalog.vat.manage` | `{vatRate, products: [{id, version}]}` (at most 500), or `{vatRate, all: true, search?, except?}` | `200` `{changed, notChanged: [{id, code, name, reason}]}` | Moves products from "not subject" to a rate the company offers. A product changed since it was read stays and is listed (`catalog.product_changed`, `catalog.not_found`); posted documents and drafts do not change. Errors: `400` `catalog.vat_rate_invalid`, `catalog.vat_rate_disabled`, `catalog.request_invalid`; `409` `catalog.write_contended` |
| `GET /api/catalog/settings/article` | `catalog.read` | — | `200` `{uniqueArticle}` | Whether two products may not carry the same article; `false` until the company switches it on |
| `PUT /api/catalog/settings/article` | `catalog.settings.manage` (Admin) | `{uniqueArticle}` | `200` `{uniqueArticle}` | Forbids or allows a repeated article. `409` `catalog.article_doubles` with `doubles` (`{article, total, products}`, at most 100 articles of 10 products) and `total` while articles are repeated; the setting stays off |
| `GET /api/catalog/products/same-article` | `catalog.read` | — (`article`, `except` product id) | `200` `{uniqueArticle, total, products}` | At most 3 products carrying the article, by code, those marked for deletion included. Case, outer spaces and Azerbaijani letters do not count |
| `GET /api/catalog/settings/product-code` | `catalog.read` | — | `200` `SeriesFormat` | How the codes of new products look; `P-00001` and up until the company saves its own rule |
| `PUT /api/catalog/settings/product-code` | `catalog.settings.manage` (Admin) | `SeriesFormatInput` | `200` `SeriesFormat` | Changes that rule; existing codes stay |
| `GET /api/catalog/settings/product-code/preview` | `catalog.read` | — | `200` `{next}` | The next code by the rule; reserves nothing |
| `GET /api/catalog/units` | `catalog.read` | — | `200` `{code}[]` | The units of measure |
| `POST /api/catalog/products/{id}/barcodes` | `catalog.write` | `BarcodeInput` | `201` `BarcodeView` | Adds a barcode to a product |
| `GET /api/catalog/barcodes` | `catalog.read` | — (`code` query) | `200` `BarcodeView[]` | The barcode with exactly this code (letter case counts, spaces at the ends do not): one or none, never a `404`. Inactive and marked products are found too. No code: `400` `catalog.barcode_required` |
| `POST /api/catalog/products/{id}/mark-for-deletion`, `/unmark-for-deletion` | `catalog.write` | — | `204` | Sets or removes the deletion mark; `isActive` is unchanged |
| `DELETE /api/catalog/products/{id}/barcodes/{barcodeId}` | `catalog.write` | — | `204` | Removes a barcode |
| `GET /api/catalog/price-lists` | `catalog.read` | — | `200` `PriceListView[]` | The price lists. Without `inventory.cost.read` the cost list (Maya) is left out, and the two routes below answer `404` for it |
| `POST /api/catalog/price-lists` | `catalog.prices.post` (Admin) | `PriceListInput` | `201` `PriceListView` | Creates a list in the company's base currency. A name another list has, without regard to case, is `409` `catalog.price_list_name_taken`; `Kod` and `Ad` are `400` `catalog.price_list_name_reserved` |
| `PUT /api/catalog/price-lists/{id}/items` | `catalog.prices.post` | `PriceItemInput` | `200` `PriceItemView` | Sets a product's net price from a date. `409` `catalog.price_setting.already_set` when a posted price document set the price of that date; `faults` names it |
| `GET /api/catalog/products/{id}/price-history` | `catalog.read` | — (`offset`, `limit` query, 50 by default, at most 200) | `200` `{total, rows}` | Every price of the product, by documents and on the card, the newest first; `inForce` marks the price that counts today. The cost list needs `inventory.cost.read` |
| `GET /api/catalog/price-setting/documents/{id}/check` | `catalog.read` | — | `200` `{faults, belowCost, wholesaleAboveSale}` | What posting the draft would be refused for, and two warnings. Writes nothing. `belowCost` is left out without `inventory.cost.read`. `409` `catalog.price_setting.not_draft` |
| `POST /api/catalog/price-setting/documents/{id}/post` | `catalog.prices.post` | `{version}` (may be left out) | `200` the document | Posts a draft. A refusal has every fault in `faults`: `kind`, `row`, the product, the price list, `documentId` and `documentNumber` of the other document, and `fix`. `422` `catalog.price_setting.invalid`, `catalog.price_date_past`; `409` `catalog.price_setting.already_set`, `catalog.price_setting.not_draft`, `catalog.write_contended` |
| `GET /api/catalog/price-lists/{id}/price` | `catalog.read` | — (`productId`, `on` query) | `200` `PriceItemView` | The price valid on a date |
| `GET /api/catalog/price-setting/file` | `catalog.read` and `reporting.export` | — (`format` = `csv` (default) or `xlsx`, `csv=excel-eu`) | `200` file | Today's prices of every product, the [price file](#price-file) |
| `GET /api/catalog/price-setting/file/parts` | `catalog.read` and `reporting.export` | — | `200` `{products, rowsPerFile, files}` | How many parts of the [price file](#price-file) load back as one document each; `part`, from 1, on `/price-setting/file` takes one (`400` `catalog.price_file.part` for one that does not exist) |
| `POST /api/catalog/price-setting/import` | `catalog.read` and `catalog.write` | the file itself (`text/csv` or the XLSX content type) | `201` `{id, products, prices}` | A [price file](#price-file) as one new draft price document |
| `POST /api/catalog/price-setting/import/columns` | `catalog.read` and `catalog.write` | the file itself; `columns`, `headerRow`, `keepTotals` and `language` query (optional) | `200` look | Says what the columns of a price file would be and saves nothing |
| `GET /api/catalog/products/{id}/characteristics` | `catalog.read` | — | `200` `CharacteristicView[]` | The product's values (series, shade, size), deactivated ones included. Screen: [stock by series](series.md) |
| `POST /api/catalog/products/{id}/characteristics` | `catalog.write` | `{"value": string}` | `201` `CharacteristicView` | Adds a value. `422` `catalog.characteristics_not_tracked` while the product is not marked (`characteristic-tracking` below) |
| `PUT /api/catalog/products/{id}/characteristics/{valueId}` | `catalog.write` | `{"value", "isActive", "version"}` | `200` `CharacteristicView` | Renames or deactivates a value. There is no delete |
| `GET /api/catalog/products/{id}/characteristic-tracking` | `catalog.read` | — | `200` `{isTracked, isSwitchedOn}` | Whether the product is kept by series, and whether the company switch is on |
| `PUT /api/catalog/products/{id}/characteristic-tracking` | `catalog.write` | `{"isTracked": bool}` | `200` `{isTracked, isSwitchedOn}` | Marks or unmarks the product. Screen: [stock by series](series.md) |

**Roles:** `catalog.read` — Admin, Accountant, Sales, Cashier, Warehouse. `catalog.write` — Admin, Accountant, Warehouse (not in Sales).

### Request / response

- **VAT rate**: `code`, `percent`, `category`, `label`, `validFrom`, `validTo`, `isEnabled`, `isDefault`. The rates are fixed in the code per country. A product that takes a switched-off rate is refused (`catalog.vat_rate_disabled`); documents that already carry the rate are not changed.
- **`BarcodeInput`**: `code` (string), `kind` (string — `ean13`, `ean8`, `code128`). **`BarcodeView`**: `id`, `productId`, `code`, `kind`.
- **`PriceListInput`**: `name` (string), `isDefault` (bool — making a list default clears the previous default; at most one per company). **`PriceListView`**: `id`, `name`, `isDefault`, `currency`, `standardKind` (`cost`, `sale` or `wholesale`; null for a list the company added).
- **`PriceItemInput`**: `productId` (Guid), `unitPrice` (decimal string), `validFrom` (string date, optional). **`PriceItemView`**: `id`, `priceListId`, `productId`, `unitPrice`, `validFrom`.
- **`CharacteristicView`**: `id`, `value` (1 to 100 characters, once per product whatever its case), `isActive`, `version`. All three fields of the `PUT` body are needed; an old `version` is refused. A body over 4096 bytes is `413`.
- **`SeriesFormatInput`** and **`SeriesFormat`** (product and warehouse codes): `prefix` (0-16 letters, digits and `- _ . /`, starting with a letter or a digit), `digits` (1-9), `yearPart` (bool — the company's year after the prefix, and a count of its own each year), `startValue` (1-999999999), `enabled` (bool), `version` (the one read; 0 for the built-in rule). All are required. A product or a warehouse saved with an empty code gets the next code of the rule; a typed code is kept. With the rule switched off (`enabled: false`), an empty code is `422` `numbering.code_series_disabled`.

### Price file

`Kod`, an optional `Ad` that is not read, and one column per price type, named as the type is (`PriceFileEndpoints.cs`, `PriceFileReader.cs`; the rules for the person are in [set prices](set-prices.md#price-file)). The list of Price setting documents calls both.

- **Download:** products marked for deletion are left out, and so is the cost column without `inventory.cost.read`. Writes an audit row (entity type `catalog.prices`, action `export`).
- **Load:** XLSX or CSV (UTF-8), at most 2 MB and 5000 rows. Makes a draft dated today through the same service as the price screen; no price changes until the draft is posted. Every call that succeeds makes a new draft.
- **Columns with other names:** `headerRow` and `keepTotals` work as in a product file, and the answer of the load has the same `headerRow`, `totals[]` and `remembered`. A load remembers `columns` for the next price file; "not loaded" said by a caller without `inventory.cost.read` is not remembered. `columns` on the load says what each column is: `Kod`, `Ad`, the id of a price type, or `-` for one that is not read. `POST …/import/columns` answers what the columns would be and saves nothing; without `inventory.cost.read` it does not name the cost list, and a column that is no field has no `samples`.
- **Errors:** `400` `metadata.import_choice_invalid` (`columns`, `headerRow` or `keepTotals`), `metadata.limit_exceeded` (over 2 MB), `metadata.import_limit_exceeded`, `metadata.import_header_invalid` (with `columns`), `metadata.import_file_empty`, `metadata.import_file_unreadable`, `metadata.import_not_utf8`, `metadata.import_active_content`; `409` `metadata.import_running` (a price file of this company is being loaded), `metadata.import_busy` (the server is reading another file); `415` `metadata.import_type_unsupported`; `422` `catalog.price_file.no_prices`, `catalog.price_file.too_large` (over 20,000 prices or 20 price columns; `size`: `rows`, `lists`, `prices`, `maxPrices`, `maxLists`, `rowsPerFile` (left out where fewer rows would not help) and `listsPerFile`), `metadata.import_rows_invalid` (`counts` and the first 100 `rows`, and `size` too when the file is also too large; nothing is saved). Each of those rows has `row`, `productCode` (what the file says), `productName` (the product's name, or the file's name cell for an unknown code) and `errors`; an error about a column has `column` (its number) and `header` (what the file calls it, left out for a column without a header).
- **Row errors:** `catalog.price_file.code_required`, `catalog.price_file.price_invalid`, `catalog.price_file.price_ambiguous` (`meant` holds what to write instead), `catalog.price_file.product_unknown`, `catalog.price_file.product_marked`, `metadata.import_code_two_ways` (the cell is a number that is one code of the company as it is and another with zeros before it; `meant` holds the others), `metadata.import_duplicate_row`, `metadata.import_cell_not_text`, `metadata.import_cell_formula`, `metadata.import_cell_error`, `metadata.import_cell_characters`, `metadata.import_cell_without_header`. A `product_unknown` row may carry `meant[]`: up to three product codes it may be, had it lost the zeros it starts with. A code in a number cell is taken as its digits, when it is a whole number of up to 15 digits.

### Error codes (CatalogProblems)

- `404`: `catalog.not_found`, `catalog.price_not_found`, `catalog.vat_rate_unknown`.
- `409`: `catalog.barcode_taken` (another product's code), `catalog.code_taken` (`holder` says who has it), `catalog.vat_default_in_use`, `catalog.vat_last_rate`, `catalog.vat_not_payer`, `catalog.vat_rate_conflict`, `catalog.write_contended`, `numbering.format_stale`, `catalog.code_series_exhausted`, `numbering.series_busy` (another save is taking a code; save again). A refusal that says who has a code, a tax ID or an article names it only to a caller with `catalog.read`; without it the name fields are left out.
- `409`: `catalog.article_taken` (the company does not let articles repeat; `products` and `total` say who has it; product create and update), `catalog.article_doubles` (the switch is refused). `400`: `catalog.article_setting_invalid`. A file row has `catalog.article_taken` or `catalog.article_in_file`, as a warning, or as an error while the switch is on.
- `400`: `catalog.unit_in_use` (field `/unit`: the product is used, so its unit cannot change), `catalog.barcode_invalid` (an EAN-13/EAN-8 check digit is wrong), `catalog.vat_setting_invalid`, `catalog.vat_rate_disabled`, `numbering.format_incomplete` (a missing field of a code rule), etc.
- `422`: `catalog.vat_default_must_be_enabled`, `numbering.prefix_invalid`, `numbering.digits_invalid`, `numbering.start_invalid`, `numbering.code_series_disabled`.
- `413`: a code rule over 4096 bytes (`PUT /settings/product-code`).
- Series values: `404` `catalog.not_found`, `catalog.characteristic_not_found`; `409` `catalog.characteristic_value_taken`, `catalog.characteristic_stale`; `422` `catalog.characteristics_not_tracked`; `400` `catalog.characteristic_invalid`.
- The series mark: `404` `catalog.not_found`; `409` `inventory.characteristics_off` (marking while the company switch is off), `catalog.tracking_in_stock` (unmarking while a series is in stock or on the way; `values[]`), `catalog.tracking_on_orders` (unmarking while an unfinished order still has something to sell on a line naming one; `orderCount`, and `orders[]` only for a caller with `sales.read`), `catalog.write_contended`; `422` `catalog.kind_tracks_characteristic` (a service); `400` `catalog.characteristic_invalid` (`/isTracked` is missing). `values` and `orders` name up to 10.

### Tests

`VatRatesTests`, `BarcodesTests`, `CatalogProductTests`, `PermissionMatrixTests`, `BoundPermissionTests`.

---

## 8. Partner extras: addresses, contacts and roles (`/api/parties`)

Source: `src/Modules/Parties/ErpCore.Modules.Parties/Endpoints/PartyEndpoints.cs`, `Application/IPartyService.cs`, `Endpoints/PartiesProblems.cs`, `Infrastructure/PartyService.cs`. Creating and editing the base partner card goes through `/api/metadata/records/{customer,supplier}` (has a screen: [partners.md](partners.md)), which shows the address book and contact persons under the card, using the routes below, and adds the second role.

**Searching and archiving the base card** (PR #236): `GET /api/metadata/records/{customer,supplier}?q=<text>` searches the filterable text fields, ignoring case (at most 200 characters, otherwise `metadata.query_invalid`). Every party has a boolean `isActive`: a new one is always active; archive it with a `PUT` of the record with `isActive: false` (on screen, clear **Aktiv** in the form).

### Endpoints

| Method + path | Permission | Request body | Success response | Result |
|---|---|---|---|---|
| `GET /api/parties/{id}` | `parties.read` | — | `200` `PartyView` | Returns one partner with its addresses and contacts |
| `POST /api/parties/{id}/addresses` | `parties.write` | `AddressInput` | `201` `PartyView` | Adds an address to a partner |
| `PUT /api/parties/{id}/addresses/{addressId}` | `parties.write` | `AddressInput` | `200` `PartyView` | Updates an existing address |
| `DELETE /api/parties/{id}/addresses/{addressId}` | `parties.write` | — | `200` `PartyView` | Removes an address |
| `POST /api/parties/{id}/contacts` | `parties.write` | `ContactInput` | `201` `PartyView` | Adds a contact person to a partner |
| `PUT /api/parties/{id}/contacts/{contactId}` | `parties.write` | `ContactInput` | `200` `PartyView` | Updates a contact person |
| `DELETE /api/parties/{id}/contacts/{contactId}` | `parties.write` | — | `200` `PartyView` | Removes a contact person |
| `POST /api/parties/{id}/roles` | `parties.write` | `RoleRequest` | `200` `PartyView` | Grants the `customer` or `supplier` role (a role already held is a no-op) |
| `GET /api/parties/retail-buyers` | `parties.read` | — | `200` `RetailBuyerView[]` | Lists the retail buyer of each shop (empty when there is none) |
| `PUT /api/parties/retail-buyers/{warehouseId}` | `identity.company.manage` | `{"offered": bool}` | `200` `RetailBuyerView`, or `204` | Creates, brings back or stops offering the retail buyer of a warehouse; `204` when `offered` is `false` and there is none |

**Retail buyer of a shop** (screen: [counter sale](counter-sale.md)): one customer per company and warehouse, named "Retail buyer, <warehouse>" in the language of the company's country (`AZ`, `UA`, `PL`; English for any other) and renamed with the warehouse. Creating a warehouse of kind `shop`, or changing one to `shop`, makes its buyer by itself (`WarehouseHandlers.cs`). `RetailBuyerView`: `id`, `name`, `warehouseId`, `offered`. Its card cannot be changed: a record update or import, a role, an address, a contact and a group assignment are refused with `parties.retail_buyer_protected`. Its orders belong to that shop: creating or changing an order for it with another warehouse or none, and taking money in advance on such an order when the two differ, are refused with `409` `sales.order_advance_other_shop`.

**Roles:** `parties.read` — Admin, Accountant, Sales, Cashier, Warehouse. `parties.write` — Admin, Accountant, Sales (not in the Warehouse role). `parties.add_customer` — Cashier.

**Adding a customer only** (`parties.add_customer`): together with `parties.read` it opens `POST /api/metadata/records/customer` and nothing else. A filled `creditLimit` or `group` is refused with `400 parties.add_only_field`. A tax ID another record already has is refused with `409` `parties.tax_id_taken_customer`, `parties.tax_id_taken_inactive_customer`, `parties.tax_id_taken_supplier` or `parties.tax_id_taken_inactive_supplier` (with the `existingPartyId` and `party` extensions).

### Request / response

- **`AddressInput`**: `kind` (string: `registered`, `delivery`, `billing`), `line1` (string, required), `line2` (string?, optional), `city` (string, required), `postalCode` (string, required), `country` (2-letter country code, required), `isPrimary` (bool — `true` clears any earlier primary address of the same `kind`).
- **`ContactInput`**: `name` (string, required), `role` (string?, optional), `email` (string?, optional, validated), `phone` (string?, optional).
- **`RoleRequest`**: `role` (`"customer"` or `"supplier"` — turns an existing customer into a supplier, or vice versa, without creating a duplicate party row).
- **`PartyView`**: `id`, `version`, `kind` (`individual` / `legal`), `isCustomer`, `isSupplier`, `name`, `taxId`, `country`, `email`, `phone`, `creditLimit` (`{amount, currency}`?), `addresses[]` (`id`, `kind`, `line1`, `line2`, `city`, `postalCode`, `country`, `isPrimary`), `contacts[]` (`id`, `name`, `role`, `email`, `phone`).

### Error codes (PartiesProblems)

- `404`: `parties.not_found` (missing party or child address/contact).
- `409`: `parties.tax_id_taken` (with the `existingPartyId`, `party`, `partyActive` and `taxId` extensions), `parties.stale`. A refusal that says who has a code, a tax ID or an article names it only to a caller with `parties.read`; without it the name fields and `existingPartyId` are left out.
- `400`: `parties.address_invalid`, `parties.contact_invalid`, `parties.role_invalid` (`role` must be `customer` or `supplier`).
- `400`: `parties.retail_buyer_protected`, `parties.retail_buyer_warehouse_invalid` (unknown or inactive warehouse).

### Tests

`PartyRolesTests`, `PartyQueryTests`, `TaxIdsTests`, `PartiesModuleTests`.

---

## Stock report (`/api/reporting/stock`)

**Reports > Stock balances** has a [screen](reports.md); this is the API behind it. The screen asks for the split by series and state (`split=true`) while **Series and states** is on. Source: `ReportingEndpoints.cs`, `ReportingWire.cs`, `ReportService.cs` (Reporting module); `StockSplit` in `IStockQuery.cs` (Inventory module).

### Endpoints

| Method + path | Permission | Query | Success response |
|---|---|---|---|
| `GET /api/reporting/stock` | `reporting.stock` | `asOf`, `groupBy`, `warehouseId`, `product`, `split`, `reconciliation`, `limit`, `cursor`, `all` | `200` JSON |
| `GET /api/reporting/stock/reconciliation` | `reporting.stock` | `asOf` | `200` JSON |
| `GET /api/reporting/month-end` | `ledger.read` | `month` | `200` JSON |
| `GET /api/reporting/stock/export` | `reporting.stock` and `reporting.export` | `asOf`, `groupBy`, `warehouseId`, `product`, `split`, `format`, `csv` | `200` file |

**Starter roles:** Admin and Accountant. A member limited to locations is refused all these routes with `403 access.out_of_scope`. In `month-end`, the figures of a check are `null` when the member has no right to its report.

### Query

- `asOf` (`yyyy-MM-dd`): without it, today by the company's time zone. A past date has no reserved or free figures.
- `groupBy`: `warehouse` or `product`. Without it there is one row for each product, over all warehouses.
- `warehouseId`: one warehouse. `product`: a part of the product's name.
- `limit`: rows in one page, from 1 to 500; 500 by default. `cursor`: the `nextCursor` of the previous page.
- `all=true`: one answer holds every row, up to the row cap of a download, and `limit` is ignored. `GET /api/reporting/sales` takes it too.
- `split=true`: splits rows by series and state. It also needs `inventory.read`. Without that right the split is left out, with no error.
- `reconciliation=false`: leaves out the comparison with the journal (`reconciliation` is then `null`), so the rows come sooner. Without it the answer has the comparison, as before.

### Response

- `asOf`, `currency`, `rows[]`, `totalQuantity`, `totalUnit`, `totalValue`, `totalReserved`, `totalFree`, `nextCursor`, `reconciliation`.
- With `groupBy`, also `groupBy`, `groups[]`, `onTheWayGroups[]`, `onTheWayTotal`, `onTheWayInTotal`.
- `rows[]`: `warehouseId`, `warehouseName`, `productId`, `productName`, `quantity`, `unit`, `value`, `reserved`, `free`, `onTheWay`.
- Values are `null` without `inventory.cost.read`, and so is `reconciliation`.
- `/stock/reconciliation` answers `asOf` and `reconciliation`: the same comparison on its own. It is always the whole company's. The screen asks for it after the rows.

### The split

A row has two more fields, `parts[]` and `sellableQuantity`, when some of its goods are of a series or are not in the state **New**. Other rows do not have the two fields.

- `parts[]`: `characteristicId`, `characteristic`, `stateId`, `state`, `canBeSold`, `quantity`.
- The parts add up to the row's `quantity`. What is in **New** without a series is one part of its own, first in the list, with `state` `New` and `characteristicId` and `stateId` `null`.
- `sellableQuantity` is the quantity in states that may be sold. Reservations are not taken off.
- Totals and group figures do not change.

In a download with `split=true`, each row that has a split is followed by one line for each part, with its quantity under **Of which**.

### Error codes

- `400`: `reporting.request_invalid` (a bad date or grouping), `reporting.format_invalid`.
- `403`: a missing permission; `access.out_of_scope` for a member limited to locations.
- `409`: `reporting.mixed_currency`.
- `413`: `reporting.export_too_large`.

### Tests

`Reporting/ReportingReportTests.cs`, `Reporting/ReportingStockDateTests.cs`, `Inventory/StockSplitReadTests.cs`, `Auth/PermissionMatrixTests.cs`.

---

## Reports by product (`/api/reporting`)

**Sales by product** and **Income by product** have [screens](reports.md#sales-by-product-and-income-by-product); this is the API behind them. They are not the **Sales report** grouped by product. Source: `ProductReportEndpoints.cs`, `ProductReports.cs`, `ReportingWire.cs` (Reporting module).

### Endpoints

| Method + path | Permission | Query | Success response |
|---|---|---|---|
| `GET /api/reporting/sales-by-product` | `reporting.sales` | `from`, `to`, `warehouseId`, `search`, `limit`, `cursor` | `200` JSON |
| `GET /api/reporting/sales-by-product/export` | `reporting.sales` and `reporting.export` | `from`, `to`, `warehouseId`, `search`, `format`, `csv` | `200` file |
| `GET /api/reporting/income-by-product` | `reporting.sales` and `inventory.cost.read` | `from`, `to`, `warehouseId`, `search`, `priceListId`, `limit`, `cursor` | `200` JSON |
| `GET /api/reporting/income-by-product/export` | `reporting.sales`, `inventory.cost.read` and `reporting.export` | `from`, `to`, `warehouseId`, `search`, `priceListId`, `format`, `csv` | `200` file |

**Starter roles:** Sales by product is for Admin, Accountant and Sales. Income by product and both downloads are for Admin and Accountant. A member limited to locations is refused all four routes with `403 access.out_of_scope`.

### Query

- `from`, `to` (`yyyy-MM-dd`): without them the period runs from the first day of this month to today, by the company's time zone.
- `warehouseId`: one warehouse (shop). An invoice without a warehouse is counted only when this filter is not used.
- `search`: a part of the product's name or code, or a whole barcode.
- `limit`: rows in one page, 100 by default, from 1 to 500. `cursor`: the `nextCursor` of the previous page.
- `format`: `csv` (default) or `xlsx`. `csv=excel-eu` gives semicolons and comma decimals.

### What is counted

1. Posted invoices and credit notes whose **issue date** is in the period. A credit note is taken off in its own period.
2. One row per product, ordered by name in the Azerbaijani alphabet.
3. `unit` and `quantity` are `null` when the figures would add different units.
4. `rowCount` and `totals` cover the whole filtered result, not only the page.

### Response: Sales by product

- `from`, `to`, `currency`, `showVat`, `rowCount`, `nextCursor`.
- `rows[]`: `productId`, `name`, `code`, `unit`, `quantity`, `net`, `vat`, `gross`.
- `totals`: `unit`, `quantity`, `net`, `vat`, `gross`.
- `reconciliation`: the comparison with the ledger, as in the sales report. It comes only on the first page, without `warehouseId` and `search`; otherwise it is `null`.
- `showVat` is `true` when the period has VAT or the company is a VAT payer on the `to` date. When it is `false`, `net` and `vat` are `null`.

### Response: Income by product

- `from`, `to`, `currency`, `showVat`, `priceListId`, `priceListName`, `rowCount`, `nextCursor`, `reconciliation`.
- As in Sales by product, `reconciliation` comes only on the first page, without `warehouseId` and `search`.
- `rows[]`: `productId`, `name`, `code`, `unit`, `quantity`, `sales`, `cost`, `income`, `noPrice`.
- `totals`: `unit`, `quantity`, `sales`, `cost`, `income`, `noPriceProducts`, `leftOutSales`.
- `sales` is the amount without VAT. `income` is `sales` less `cost`.
- **Without `priceListId`:** `cost` is the cost booked by the stock movements of those documents. Returns are taken off.
- **With `priceListId`:** `cost` is quantity × the list's price on the day of the sale. A return takes the price of its sale.
- **A service** has no cost: `cost` is `null` and `income` equals `sales`.
- **No price:** if the list has no price for one of a product's sales or returns, the row has `noPrice: true` and no `cost` or `income`. The totals of cost and income leave such products out. `noPriceProducts` counts them and `leftOutSales` is their sales. So `sales` = `cost` + `income` + `leftOutSales`.

### Downloads

A file holds all rows of the filtered result and a total row. It has no ledger comparison. With no VAT, a Sales by product file has one **Amount** column instead of Net, VAT and Gross. At a list's prices the cost column names the list. In an Income by product file, a product without a price has **No price** in its cost and income cells, and a row **Of it without a price** with those products' sales follows **Total**. Each download writes one audit entry: action `export`, entity type `reporting.export`. The search text is not stored.

### Error codes

- `400`: `reporting.request_invalid` (a bad date, `from` after `to`, or a broken cursor), `reporting.format_invalid`.
- `403`: a missing permission, `inventory.cost.read` included, is an ordinary `403`.
- `404`: `reporting.price_list_not_found`.
- `409`: `reporting.mixed_currency` (a document or the price list is in another currency).
- `413`: `reporting.export_too_large` (100,000 rows or more).

### Tests

`Reporting/ProductReportTests.cs`, `Auth/ProductReportVisibilityTests.cs`, `Auth/PermissionMatrixTests.cs`, `ProductReportsTests.cs`.

---

## Search (`/api/search`)

`GET /api/search?q=` — any signed-in member. Returns `customers` and `suppliers` (name or tax ID contains the text), `products` (code or name; `markedForDeletion` says whether the product is marked for deletion) and `documents`, at most 5 of each kind. Customers, suppliers and products are searched from one character; `documents` from two (shorter: an empty list). A document hit is `{kind, id, number, date, name, reference}`: `kind` is one of `order`, `invoice`, `credit_note`, `receipt`, `issue`, `transfer`, `opening`, `count`, `price_document`, `supplier_payment`, `expense`, `money_transfer`, `owner_money`; `number` is null on a draft; `name` is the customer or supplier; `reference` is the supplier's own number on a receipt. A hit holds no amount. `more` names the kinds that have more than 5 hits. A kind is absent without `parties.read`, `catalog.read` (products and price documents), `sales.read`, `inventory.read`, `payments.out` or `payments.shop_expense` (own shop's expenses), and each kind keeps the location limit of its own list. Errors: `400` `search.query_required`, `search.query_too_long` (over 100 characters), `search.query_invalid` (control characters). Source: `SearchEndpoints.cs`, `GlobalSearch.cs`; tests `SearchTests.cs`, `SearchDocumentsTests.cs`.

- **Matching:** case is ignored, the letters `ə ş ç ö ü ğ ı` also match `e s c o u g i`, the text is trimmed, and `%`, `_` and `\` are searched as ordinary characters. Blank text gives `search.query_required`.
- **Order:** customers and suppliers by name, products by code, documents by kind. Customer orders, invoices, credit notes and counts come most recently created first (not by their document date). Receipts, issues, transfers, opening stock, price documents and money records come by document date, newest first.
- **What is found:** deactivated customers, suppliers and products are still returned, with `isActive: false`. A draft with no number is found only if it has a name to match: an invoice or credit note by the customer's name, a receipt by the supplier's name or the supplier's own document number. Other drafts with no number are not found.
- **Fields:** customers and suppliers `id`, `name`, `taxId`, `isActive`; products `id`, `code`, `name`, `isActive`; documents `kind`, `id`, `number`, `date`, `name`, `reference` (the kinds are listed above). The body also repeats the trimmed `query`.

**On screen:** the **Search everywhere (Ctrl+F)** box in the top bar ([navigation](navigation.md)).

---

## Download lists (CSV / XLSX)

Each route below downloads one list as a file (PR #287). The lists have **CSV** and **XLSX** buttons that call these routes. The caller needs the permission in the table **and** `reporting.export` (starter roles: Admin and Accountant; Sales and Warehouse do not have it).

| Route | Read permission | Filters |
|---|---|---|
| `GET /api/sales/orders/export` | `sales.read` | `from`, `to`, `q`, `customerId`, `status` |
| `GET /api/sales/invoices/export` | `sales.read` | `kind`, `status`, `customerId`, `from`, `to`, `q`, `warehouseId` |
| `GET /api/payments/payments/export` (last columns: `Order id`, `Order number`, `Opening debt id`, `Old document number`, `Customer`, `Opening advance id`) | `payments.read` | `invoiceId`, `openingDebtId`, `from`, `to`, `method` |
| `GET /api/inventory/warehouses/export` | `inventory.read` | — |
| `GET /api/inventory/movements/export` | `inventory.read` | `productId`, `warehouseId`, `from`, `to`, `sourceType` + `sourceId` |
| `GET /api/inventory/transfer-differences/export` | `inventory.read` + `reporting.export` | `from`, `to`, `fromWarehouseId`, `toWarehouseId`, `productId`, `reason` |
| `GET /api/inventory/counts/export` | `inventory.read` | `status`, `warehouseId`, `from`, `to` |
| `GET /api/catalog/price-lists/export` | `catalog.read` | — |
| `GET /api/catalog/vat-rates/export` | `catalog.read` | — |
| `GET /api/metadata/records/{entity}/export` | the entity's read permission, as for its list | `where`, `sort`, `q`, `hideMarked` |

- `format` is `csv` (the default) or `xlsx`; any other value is `400 reporting.format_invalid`.
- `csv=excel-eu` gives semicolons and comma decimals.
- 100,000 rows or more is `413 reporting.export_too_large`; narrow the filters.
- Sales orders and invoices have one row per document, not per line. The last two columns are `Comment` and `Responsible id` (the creator's user id, empty for older documents).
- A records file has `Id`, one column per field (English label; money is an amount and a currency column), `Created at`, `Updated at`. The `group` column of customers, suppliers and products holds the group's name.
- `hideMarked=true` leaves records marked for deletion out of a records file. Without it they are all there.
- VAT rates are the rates valid today, by the company's time zone.
- Each download writes one audit entry: action `export`, entity type such as `inventory.movements` or `metadata.records.customer`, with format, row count and filters. Search and `where` text is not stored, only that it was used. A refused export writes none.
- There is no list export for stock balances (use the stock report export), the ledger, or members and roles. Audit entries have their own export (see the Audit section).

Code: `ListExport.cs`, `ExportWriter.cs`, `*ExportEndpoints.cs`. Tests: `Reporting/ListExportTests.cs`.

---

## Load products, customers and suppliers from a file (`/api/metadata/records/{entity}/import`)

Products, customers and suppliers can be created from an XLSX or CSV file. The screen is **Load from file** above their lists ([products](products.md#load-products-from-a-file), [customers](partners.md#load-customers-from-a-file), [suppliers](partners.md#load-suppliers-from-a-file)). `{entity}` is `product`, `customer` or `supplier`; any other entity is `404`. Prices are not loaded.

| Method + path | Permission | Request body | Success response | Result |
|---|---|---|---|---|
| `GET /api/metadata/records/{entity}/import/template?language=az` | the entity's read **and** write permission | — | `200` XLSX | The file to fill in: one column per field, the company's own fields included, and a second sheet that explains them. `language` is `az`, `en`, `uk` or `pl`; anything else gives English |
| `POST /api/metadata/records/{entity}/import` | same | the file itself, content type `text/csv` or `application/vnd.openxmlformats-officedocument.spreadsheetml.sheet` | `200` report | Checks every row and saves nothing |
| `POST /api/metadata/records/{entity}/import?apply=true` | same | same | `200` report | Checks the file again and creates the new records |
| `POST /api/metadata/records/{entity}/import/columns` | same | the file itself; `columns`, `word`, `headerRow`, `keepTotals` and `language` query (optional) | `200` look | Says what the columns and the words of the file would be and saves nothing |

**Roles:** products need `catalog.read` and `catalog.write` (Admin, Accountant, Warehouse); customers and suppliers need `parties.read` and `parties.write` (Admin, Accountant, Sales).

- **The file:** one of the first ten rows holds the column names: the field's name, its label in any language, or a name other programs use for it (`ColumnWords` in `ImportProfile.cs`; the company's own label wins). A unit may be short too (`ChoiceWords`: `əd`, `kq`, `lt`). A CSV is UTF-8, with `,` or `;` between the cells. At most 2 MB, 2,000 rows, 30 columns and 1,000 characters in a cell. A formula, an unknown column name, or a code or tax ID typed as a number is refused.
- **What was said about the file** (query of the check, the load and the look; the file is never changed): `columns=1:code,2:name,5:-` gives a column, by its number from 1, a field, or `-` for one that is not loaded. A column that is not in the list is read by its header. `headerRow=3` says which row holds the column names, from 1 to 10; without it the row with the most known names is taken, and the rows above are not loaded. `keepTotals=true` loads the rows that look like totals, which are left out otherwise. `word=unit:C62:pcs`, repeated for up to 50 words, gives a word of a choice its value. A check and a load that read the columns remember `columns` and `word` for the company and the kind of file, by the text of the header or word; a look does not. In an opening stock file, "not loaded" said by a caller without `inventory.cost.read` is not remembered, and neither is another choice of theirs for the cost column. What is remembered fills in what the next request does not say, and never overrides what it does say or a header that names the field itself. `headerRow` and `keepTotals` are not remembered.
- **The look** (`/import/columns`): `rows` (how many), `columns[]` (`column`, `header`, up to three `samples`, `field`, `problem`: `unknown`, `ambiguous`, `unsupported`, `repeated`, `unnamed`, or `suggested` when `field` is only proposed and the check needs it said in `columns`, and `elsewhere[]`: the loads that take such a column, `prices`, `openingStock` or `debts`), `fields[]` (`name`, `label` in `language`, `needed`, and the `options[]` of a choice), `words[]` (`field`, `word`, its `value` or null, `rows`; at most 50, the unexplained ones first), `wordCount`, `headerRow`, `firstRows[]` (up to ten: `row` and the `cells[]`, null for an empty one) and `totals[]` (`row`, `word`: the rows that look like totals), and `remembered` (whether a column or word is as chosen for an earlier file). The looks at a price file and an opening stock file answer the same, with no words and no `elsewhere`.
- **The report:** `applied`, `remembered`, `counts`, `headerRow`, `totals[]` (the total rows left out: `row`, `word`) and `rows[]` (`number` in the file, `outcome`, `name`, `key`, `existing`, `errors[]` with `field`, `column`, `code`, `message`, `rules`, `rows`, and for a cell that is none of its field's choices `typed` and the `allowed[]` values; for `metadata.import_amount_mark`, a money amount in a text cell with one point or comma, one to three digits that do not start with 0 before it and exactly three after it, such as `1.250` or `1,250`, `typed` and `meant[]`, what to write instead: such an amount is a thousand or a fraction, so it is not guessed. A number cell of a workbook is read as it is). The outcome is `new`, `role`, `existing` or `invalid` after a check, and `created`, `roleAdded`, `skipped` or `failed` after a load.
- **A file with a row per document** (`repeats=true` on the check and the load; customers and suppliers only, a product file ignores it): rows with one tax ID, or without one with the same name and phone, are one party. The first of them is in `rows[]` with `repeats`, how many further rows of the party are not listed; a wrong row is always listed by itself and not counted. Different names under one tax ID are `metadata.import_two_names` in each of the rows (`typed` is the tax ID, `meant[]` the names, `rows` the other rows). A row without a tax ID beside rows of the same name that have one, where it is not clear that they are one party (two tax IDs, or a card for only one of them), is `metadata.import_tax_id_needed` (`rows` the rows with a tax ID).
- **One wrong row stops the load:** the answer is `422 metadata.import_rows_invalid` with the same `rows`, and nothing is saved.
- **Loading the same file again** adds only what is missing. A product is recognised by its code; a customer or a supplier by its tax ID, or without one by name and phone. An existing record is never changed, except for a missing role (below).
- **Empty cells:** a product gets the unit "piece", the kind "goods" and the company's default VAT rate. A company that is not a VAT payer has "not subject" as its default. An Azerbaijani company that answered at sign-up that it pays VAT has 18 %. **Any other new company has no default VAT rate**: choose one on the **Tax** tab of **Settings > Company** first, or fill in the column; otherwise the row is refused with `catalog.vat_rate_no_default`. A customer or a supplier gets the company's country, and is a legal entity with a tax ID and an individual without one.
- **Product groups:** the column `group` (its label works too, for example "Qrup") holds a group's name, or its whole path from the top with `" / "` between the names; `1/2` without the spaces stays one name. Names are matched without regard to letter case. `newGroups` lists the paths of the groups the company does not have: a check only names them, a load creates them and puts each new product in its group. A product the company has stays where it is, and its path makes nothing. A row is refused when two groups in the same place carry one of its names (`catalog.group_ambiguous`), when the path has more than 5 names (`catalog.group_too_deep`), or when a name is empty or over 200 characters (`catalog.group_name_invalid`). If the tree changes between the check and the save so that a path no longer names one group, that row is `failed` and the others are saved. A load that stops half way can leave new groups empty; loading the file again uses them.
- **Kept by series:** the column `kept_by_series` (its label works too) of a product file takes yes or no (`bəli`/`xeyr`, `yes`/`no`, `так`/`ні`, `tak`/`nie`, `ja`/`nein`, `да`/`нет`, `true`/`false`, `1`/`0`) and marks a new product. Only a file has this field; the record API refuses it, and a card is marked through `PUT /api/catalog/products/{id}/characteristic-tracking`. A row is refused for a service (`catalog.kind_tracks_characteristic`) and while the company switch is off (`inventory.characteristics_off`). A product the company has keeps its mark; a row that says something else gets the warning `catalog.series_mark_unchanged` in `warnings[]` and is loaded as usual.
- **One party in both roles:** a tax ID of a customer file that belongs to a supplier, or the other way round, is the outcome `role`: `existing` is the card and `existingName` its name. A load gives it the missing role and changes nothing else (`roleAdded`). If the card got that tax ID only after the check, the row is `failed` with `parties.exists_as_supplier` or `parties.exists_as_customer`; load the file again. A shop's retail buyer is refused with `parties.retail_buyer_protected`.

**Error codes:** `400` `metadata.import_choice_invalid` (`columns`, `word`, `headerRow` or `keepTotals`), `metadata.limit_exceeded` (over 2 MB), `metadata.import_limit_exceeded` (with `limit` and `max`), `metadata.import_header_invalid` (with `columns`), `metadata.import_file_empty`, `metadata.import_file_unreadable`, `metadata.import_not_utf8`, `metadata.import_active_content` (macros or links to other files); `409` `metadata.import_running` (this list is being loaded), `metadata.import_busy` (the server is reading another file); `415` `metadata.import_type_unsupported`; `422` `metadata.import_rows_invalid`; `500` `metadata.import_stopped` (with the `row` it reached; load the same file again).

Code: `RecordImportEndpoints.cs`, `RecordImportService.cs`, `ImportFileReader.cs`. Tests: `Metadata/RecordImportTests.cs`, `Import/ImportFileReaderTests.cs`, `Import/ImportFieldsTests.cs`.

---

## AI configuration proposals (`/api/ai`)

**The feature is off until the operator configures a provider** ([AI configuration assistant](../../ai-configurator.md)); until then a proposal answers `409 ai.not_configured`. The screen is **Ask AI** in **Settings > Studio**. Code: `AiEndpoints.cs` (PR #317, PR #326, PR #328).

| Endpoint | Permission | Result |
|---|---|---|
| `GET /api/ai/status` | `metadata.definitions.manage` | `200` `{configured, provider, model, limits}`. Never a key. `configured` is `false` until a provider is set up |
| `POST /api/ai/configuration/proposals` | `metadata.definitions.manage` | `200` `{baseVersion, patch, rationale, warnings}` with a configured provider. Nothing is applied |

Among the starter roles only Admin has the permission.

- **Body** (at most 16 kB): `entity`, `instruction` (1 to 2,000 characters), `baseVersion` (the overlay version you read), `language` (optional; anything that is not a language tag counts as `en`).
- **Limits:** one request in flight per user, 10 per user per rolling hour, 60 per company per rolling day, and 500 per rolling day for all companies together (defaults). An accepted request counts even when it then fails, `ai.not_configured` included. Over a limit: `429 ai.rate_limited` with `Retry-After` in seconds. Operators: [self-hosting](../../self-hosting.md#ai-assistant-limits).
- **Errors:** `400 ai.request_invalid`; `413 ai.request_too_large`; `422` instruction or proposal refused; `404 metadata.entity_not_found`; `409 metadata.overlay_stale` (the entity changed since you read it) or `ai.not_configured`; `429 ai.rate_limited`; `502` provider did not answer.

**How to test it:** sign in as Admin, open the browser console on the web app and run `await (await fetch('/api/ai/status')).json()`. Expected without a provider: `configured: false` and the limits.

---

## 9. Audit (`/api/audit`)

Source: `src/Modules/Audit/ErpCore.Modules.Audit/Endpoints/AuditEndpoints.cs`, `scripts/audit-maintenance.sh`.

### Endpoints

| Method + path | Permission | Request body | Success response | Result |
|---|---|---|---|---|
| `GET /api/audit/entries` | `audit.entries.read` | — (`entityType`, `entityId`, `userId`, `action`, `from`, `to`, `cursor`, `take` query) | `200` `{ items, nextCursor }` | The change log, newest first (`occurredAt`, then `id`), one page at a time (take 1–100, default 50) |
| `GET /api/audit/entries/export` | `audit.entries.read` | — (the same filters, `format` = `csv` (default) or `xlsx`, `csv=excel-eu`) | `200` file | The whole filtered range as a file, newest first; writes its own audit row (entity type `audit.entries`, action `export`) |

**Roles:** `audit.entries.read` — Admin, Accountant.

### Response

Each row: `id`, `entityType`, `entityId`, `action`, `changes`, `userId`, `occurredAt`, `correlationId`. The audit trail blanks entity personal fields (`[personal]`) and stars secrets; a price of a price list reads `***` without `inventory.cost.read`; **security events** (session, invitation and company changes — GH #115) store the client `ip` and `userAgent` (capped at 256 characters) raw in `changes` until erased.

**Filters:** `entityType`, `entityId` and `action` (`Created`, `Updated`, `Deleted`, or another stored action such as `export`) match exactly; `userId` is a GUID; `from` (inclusive) and `to` (exclusive) are ISO 8601 dates or times, read as UTC when they carry no offset, and `from` must be before `to`. A bad filter returns `400` with code `audit.filter_invalid`.

**Paging:** pass the previous page's `nextCursor` as `cursor` to get the next, older page; `nextCursor` is `null` on the last page. A cursor is opaque; a broken one returns `400` with code `audit.cursor_invalid`. Rows with the same `occurredAt` are never skipped or repeated, because the order breaks ties by `id`.

**`changes`:** always an array of `{ "field": string, "old": string | null, "new": string | null }`. A `Created` row has `old` null, a `Deleted` row keeps the last values in `old` with `new` null. Older rows stored in another shape are read as follows: an object becomes one change per property (value in `new`), any other value becomes one change with field `details`.

**`correlationId`:** the trace id of the request that wrote the row (W3C `traceparent`), so a row can be matched to the request's logs.

**Export:** columns Occurred at, Entity type, Entity id, Action, User id, Changes, Correlation id, Id. The Changes column is the `changes` array as JSON, with Azerbaijani letters kept as they are. An Excel cell holds at most 32,767 characters, so an XLSX cuts a longer Changes value and ends it with `… [cut: N characters; the CSV export has them all]`; the CSV keeps the whole value. 100,000 rows or more returns `413` with code `reporting.export_too_large` (narrow the filters); an unknown format returns `400` with code `reporting.format_invalid`.

### Erasing personal data and network-data retention (GDPR) — not an HTTP endpoint

There is **no** HTTP endpoint for erasure/purge in audit. Erasure runs only through `scripts/audit-maintenance.sh` (`erase`, `erase-user`, `purge`, `erase-network`, `hold`, `release`), with the migration role, via the NOLOGIN `erpcore_audit_maintainer` role's four `SECURITY DEFINER` functions (`audit.erase_subject`, `audit.erase_global_subject`, `audit.purge_before`, `audit.erase_network_before`). `erase-network` blanks `ip`/`userAgent` values older than `AUDIT_NETWORK_RETENTION_DAYS` (default 90 days, matching `Audit:NetworkDataRetentionDays`) to `[erased]`. `erpcore_app` cannot call these functions.

### Tests

`AuditTests`, `AuditListTests`, `AuditCaptureTests`, `AuditAtomicityTests`, `AuditMaintenanceTests`, `AuditNetworkRetentionTests`, `AuditNetworkTests`.

---

## 10. MCP (`/mcp`)

Source: `src/Modules/Integration/ErpCore.Modules.Integration/IntegrationModule.cs`, `Mcp/TenantTools.cs`, `Mcp/McpToolPermissions.cs`.

### Endpoint

| Method + path | Authentication | Result |
|---|---|---|
| `POST /mcp` | **Bearer access token** (OpenIddict validation scheme; never the session cookie) | The MCP server; tools see only the token's company data |

The MCP endpoint authenticates a bearer token, not a permission — each tool additionally requires its own permission (checked against the resolver the endpoint policy uses). A tool has no tenant parameter; RLS and the tenant middleware provide the isolation.

### Tools

| Tool | Required permission | Result |
|---|---|---|
| `list_roles` | `identity.roles.read` | The current company's roles, with the permissions each grants |

A new tool cannot ship ungated: `McpGate` refuses a tool with no entry in the `McpToolPermissions` map.

### Tests

`McpToolPermissionTests`, `McpToolRegistryTests`.

---

## Related pages

- [not-yet-on-screen.md](not-yet-on-screen.md) — the list of features with no screen
- [status.md](../../status.md) — current feature status
- [reports.md](reports.md) — the reports screen (tables, CSV/XLSX downloads; invoice PDFs are printed from Sales documents)
- [invitations.md](invitations.md) — accepting invitations (has a screen)
- [products.md](products.md), [partners.md](partners.md) — the metadata record screens
