# Sales

## What it is for

The Sales module (`src/Modules/Sales/`) manages draft sales orders, draft and posted sales invoices, credit notes that correct posted invoices, rendered invoice and credit-note PDFs, and email delivery to the buyer snapshot. Every quantity and money amount on the wire is a decimal string (`SalesEndpoints.cs`). Invoice payment terms set a `DueDate` deadline only (`Invoice.DefaultTermDays = 14` in `src/Modules/Sales/ErpCore.Modules.Sales/Domain/Invoice.cs`, unless the company set its own: Settings, Company, 0 to 365): by permanent project rule ([ADR-0007](../adr/0007-no-riba.md), guarded by `tests/ErpCore.ArchitectureTests/NoInterestTests.cs`), ErpCore contains no riba (no late-payment interest, no interest-bearing installments, no interest accrual, and no system-generated interest postings).

## Feature status

| Feature | Status | Evidence |
|---|---|---|
| Transactional `Idempotency-Key` on `POST /api/sales/orders`, `POST /api/sales/invoices`, `POST /api/sales/invoices/{id}/credit-notes`, and `POST /api/sales/invoices/{id}/post` | DONE | `src/Kernel/ErpCore.Infrastructure/Idempotency/IdempotencyFilter.cs`, `IdempotencyStore.cs`, `IdempotencyRecorder.cs`, `src/Modules/Sales/ErpCore.Modules.Sales/Endpoints/SalesEndpoints.cs`, `Infrastructure/SalesService.cs`; `IdempotencyRouteTests.cs`, `IdempotencyConstraintTests.cs`, `IdempotencyLockReleaseTests.cs` (PR #151, GH #128) |
| A member's lowest selling price on orders, invoices and price credit notes (workflow 16) | PARTIAL (server only: the limit has no screen; refusals show on the forms) | `PriceFloorCheck.cs`, `PriceFloor.cs`, `SalesService.cs`; `PriceFloorTests.cs`, `MemberPriceFloorTests.cs` (PR #1161) |
| An order with money on it keeps its prices; today's lower price on request; list of sales at old prices (workflow 17) | DONE | `SalesService.cs`, `PriceFloorCheck.cs`, `OldPriceSales.cs`, `OldPriceSaleEndpoints.cs`; `OldPriceSaleTests.cs` (PR #1289), `InvoiceFromOrderDialog.tsx`, `OldPriceSales.tsx`, `OrderOldPrice.test.tsx` |
| Sales orders (create, read, list, update, delete draft, convert to draft invoice) | DONE (API); PARTIAL (screen) | `SalesEndpoints.cs` (`OrderInvoiceTests.cs`, `VersionTokenTests.cs`); screen: **Sales > Customer orders** creates and edits a draft order and makes an invoice from it (`src/Web/erpcore-web/src/documents/SalesOrders.tsx`, `OrderForm.tsx`, `InvoiceFromOrderDialog.tsx`; PR #260). Deleting an order has no button |
| Goods of a customer order sent to the order's warehouse as a transfer (`POST /api/sales/orders/{id}/transfer`) | DONE | `SalesService.Transfers.cs`, `TransferCap.cs`, Inventory `TransferPosting.cs`; `OrderTransferTests.cs`, `TransferCapTests.cs`; screen: **Create based on > Warehouse transfer** on the order (`documents/SendForOrderDialog.tsx`, `OrderSend.test.tsx`) |
| The warehouse's list of orders with goods left to send, without prices or customers (`GET /api/sales/orders/transferable`) | DONE | `SalesService.Transfers.cs`, `LocationScopeTable.cs`; `OrderTransferTests.cs`; screen: **Warehouse > Send for orders** (`inventory/OrderShipments.tsx`, `OrderShipments.test.tsx`) |
| An order says what is paid, moved and sold | DONE (list columns and a line under the order's title; not checked in a browser) | `SalesService.States.cs`, `Domain/OrderStates.cs`; `OrderStatesTests.cs`, `OrderStateTests.cs`; web `OrderStates.test.tsx`; [details](#18-what-an-order-says-is-paid-moved-and-sold) |
| Sales invoices: create, read, update draft, post with gapless number and stock issue | DONE | API in `SalesEndpoints.cs` (`InvoicePostingTests.cs`, `InvoiceImmutabilityTests.cs`, `PostingRulesTests.cs`, `ExemptInvoiceTests.cs`); screen: `src/Web/erpcore-web/src/documents/InvoiceForm.tsx` with the Goods and Additional tabs, Save, Post, Post and close (`InvoiceForm.test.tsx`, 18 tests) (PR #231). A draft cannot be deleted on screen; it can be marked for deletion |
| Counter sale: an invoice for the retail buyer of a shop is posted together with its whole payment (workflow 19) | DONE (screens; not checked in a browser) | `SalesService.RetailSale.cs`, Payments `PaymentRecording.cs`; `CounterSaleTests.cs`, `CounterSaleOrderTests.cs`; web `documents/RetailPayDialog.tsx`, `documents/InvoiceForm.tsx`, `journal/RetailListPay.tsx`, `journal/CatalogJournals.tsx`, `inventory/WarehouseForm.tsx`; `documents/RetailSale.test.tsx`, `journal/RetailShops.test.tsx`; [user page](../user/en/counter-sale.md) |
| Sales documents journal (**Sales > Sales documents**) | DONE | `src/Web/erpcore-web/src/journal/DocumentJournal.tsx`, `documents/SalesDocuments.tsx`: status, number, date, customer, warehouse, amount, currency, order link; select, open, Copy, Post, Print; period, filter and column popovers (the hidden columns are kept in the browser per user and view, `journal/columns.ts`); 50 rows per page, newest first (`DocumentJournal.test.tsx`) (PR #230). Replaces the read-only `InvoicesPage.tsx` of PR #170 |
| Invoice and credit-note PDF download (`GET /api/sales/invoices/{id}/pdf`) | DONE | API in `SalesEndpoints.cs` (`InvoicePdfTests.cs`); screen: **Print** in the journal and **Print: Invoice** on a posted invoice, fetched through `apiFetch` and saved under the server's `Content-Disposition` name, always the last path segment only (`sales/api.ts` `pdfFileName`, `download.ts`; `sales/api.test.ts`). The sheet: [what the PDF prints](#what-the-printed-invoice-and-credit-note-show) (PR #1504) |
| Invoice totals preview (`POST /api/sales/invoices/preview`): net, VAT and gross without saving | DONE | `SalesEndpoints.cs` (`InvoicePreviewTests.cs`, PR #244); the invoice and order forms show these figures while you type (`src/Web/erpcore-web/src/documents/InvoiceForm.tsx`, `OrderForm.tsx`; PR #260) |
| Mark a draft invoice, credit note or order for deletion, and unmark it | DONE | `SalesEndpoints.cs` (`DeletionMarkTests.cs`, PR #249); **Mark for deletion** / **Unmark** in the sales, returns and orders journals (`journal/DocumentJournal.tsx`, `journal/RegisterJournals.tsx`; PR #260). Nothing is deleted by the mark |
| Credit notes: return of goods or price change (create a draft from a posted invoice, post with `sales.credit` + `sales.post`) | DONE | UI: **Create based on > Credit note** (`documents/CreditNoteForm.tsx`, PR #289); API: `SalesEndpoints.cs` (`CreditNoteTests.cs`, `SalesPermissionTests.cs`; PR #259, PR #283, PR #286) |
| Emailing a posted invoice or credit note to its buyer (`POST /api/sales/invoices/{id}/send`) | PARTIAL | API is DONE in `SalesEndpoints.cs` (`InvoiceSendTests.cs`); no send button on screen |
| Document structure: order, invoice, credit notes and payments of one sale in one window (PR #373) | DONE (web; not checked in a browser) | `src/Web/erpcore-web/src/documents/DocumentStructureDialog.tsx`, `DocumentStructure.test.tsx`, `tests/ErpCore.IntegrationTests/Sales/DocumentStructureTests.cs` |

## User workflows

`Shop manager` may do everything `Sales` may; it is not repeated below where `Sales` is named. `Cashier` does what a cashier's day needs (reads, saves and posts sales, credits them, records payments and refunds) but cannot record a shop's expense in a company created from now on (that needs `Shop expenses` beside it), send an invoice or undo a payment.

### 1. Create and invoice a sales order (API)

Role needed: `sales.write` (`Admin`, `Accountant`, or `Sales` in `StarterRoles.cs`); `sales.read` to list or read.

1. Call `POST /api/sales/orders` with `{ "customerId": "<guid>", "orderDate": "yyyy-MM-dd", "lines": [{ "productId": "<guid>", "quantity": "1", "unitPrice": "10.00", "discountPercent": "0" }] }` and an optional `Idempotency-Key` header (at most 200 characters).
2. Result: returns `201 Created` (`Location: /api/sales/orders/{id}`). When `Idempotency-Key` is sent, `IdempotencyRecorder` writes the rendered `201` answer into `sales.idempotency_keys` inside the same database transaction as the order (`SalesService.CreateOrderAsync`), and any repeat within 24 hours replays that response with `Idempotent-Replay: true` (`IdempotencyRouteTests.cs`).
A new order gets its number at this first save, for example `SF/2026/0007`: one series per company and order-date year. A save that fails uses no number; a deleted order leaves a gap. The number never changes, also when the date moves to another year, and the number of a deleted order is not given again (`SalesService.cs`, `OrderNumberTests.cs`; GH #823). Orders that existed before the upgrade are numbered per company and order-date year in the order they were created (`OrderNumberMigrationTests.cs`). The order answer also carries `invoiceNumber` and the invoice answer `orderNumber`; each is empty for a document of a shop outside the reader's shops. The screen shows the number in the customer order list, in the order's title, in **Document structure**, and on an invoice made from the order (`journal/RegisterJournals.tsx`, `documents/documentName.ts`).
3. Optionally update (`PUT /api/sales/orders/{id}`) or delete (`DELETE /api/sales/orders/{id}`) while still a draft, or list/read via `GET /api/sales/orders` and `GET /api/sales/orders/{id}`.
Creating and changing an order check the lines the same way: each quantity above 0, price not below 0, discount 0 to 100. Otherwise `400 sales.lines_invalid`, and a refused change leaves the order as it was (`OrderLinesError` in `SalesService.cs`, `OrderLineRangeTests.cs`, PR #1134).

An order, like an invoice, holds at most 500 lines. A longer one is refused with `400 sales.too_many_lines`, which says to split it into two. An order saved earlier with more lines can still be read, deleted, marked for deletion and invoiced in parts (`OrderLineRangeTests.cs`).
A new order, or a change to one, that names an inactive or a marked-for-deletion product is refused with `sales.product_invalid` (PR #267).
4. Convert the draft order into a draft invoice with `POST /api/sales/orders/{id}/invoice` (`{ "issueDate": "yyyy-MM-dd", "saleDate": "yyyy-MM-dd", "warehouseId": "<guid>" }`), returning `201 Created`. Without `lines` it takes everything still open; with `lines` (`orderLineId`, `quantity`, optionally `unitPrice` and `discountPercent`, or `useTodayPrice` from workflow 17) it takes part of the order, and the order stays a draft until its invoices cover it (`OrderPartSaleTests.cs`).

#### Send goods of an order to its shop (UI and API)

Role needed: `sales.order_transfer` (`Admin` or `Warehouse`, `StarterRoles.cs`; never `Sales`). In a company that existed before this, only `Admin` has it: no upgrade adds it to a role that is already there.

On screen: **Warehouse > Send for orders**, or **Create based on > Warehouse transfer** on the order ([user page](../user/en/sales-documents.md#sending-an-orders-goods-to-its-shop)). The list reads every page and filters in the browser: the server's list takes no shop or search filter. Only a member with `inventory.settings.manage` is told in the window whether goods wait to be received; others read that the document cannot be changed or cancelled.

Find what to send with `GET /api/sales/orders/transferable` (same right): the orders of every shop that are not marked, name a warehouse and have goods left to send, newest first, with `id`, `number`, `warehouseId`, `orderDate` and per product (and series) `quantity`, `moved`, `inTransit` and `leftToSend`. It shows no price, customer, comment or invoice, and a member limited to some warehouses sees all shops, because their warehouse may serve any of them. Services are not listed: they are never sent. `limit` is 50 by default and at most 200; pass the last `id` of a page as `cursor`.

1. `POST /api/sales/orders/{id}/transfer` with `{ "fromWarehouseId": "<guid>", "lines": [{ "productId": "<guid>", "quantity": "3" }] }` and an `Idempotency-Key` header (required). The source is one of your warehouses; the target is the order's warehouse.
2. Result: `201` with `documentId` and `number` of a transfer dated today, posted like any transfer. The order then shows it under `transfers`, and `GET /api/inventory/documents/{id}` names the order under `salesOrder`.
3. Per product at most what is left: ordered, less the larger of what was taken in and what posted invoices sold, less what is on the way (`TransferCap.cs`). Refused for a marked order, an order without a warehouse, the same or an inactive warehouse and a closed date.
4. An order with a transfer cannot be changed or deleted (`409 sales.order_has_documents`). It cannot be marked for deletion while the goods are on the way.

### 2. Create, post, download PDF, and send an invoice (API)

Role needed: `sales.write` to create/edit a draft; `sales.post` to post; `sales.read` to read/download PDF; `sales.send` to email.

1. Call `POST /api/sales/invoices` with `{ "customerId": "<guid>", "issueDate": "yyyy-MM-dd", "warehouseId": "<guid>", "lines": [...] }` and an optional `Idempotency-Key` header (`201 Created`, recorded inside the create transaction in `SalesService.CreateInvoiceAsync`).
2. Post the draft with `POST /api/sales/invoices/{id}/post` and an optional `Idempotency-Key` header.
3. Result: in one transaction, `SalesService.PostAsync` allocates the gapless legal number (`INumberSeriesService`), records stock movements (`IStockService`), publishes `SalesInvoicePosted` and `StockMoved` to the Wolverine outbox, and writes the `200 OK` answer into `sales.idempotency_keys`. If the host crashes right after commit, a client retry with the same `Idempotency-Key` replays the `200 OK` posted invoice with `Idempotent-Replay: true` and never consumes a second number or moves stock twice (`IdempotencyRouteTests.cs`).
4. Download the immutable SHA-256-verified PDF: in the web app, select the posted row in **Sales > Sales documents** and press **Print** (workflow 4 below), or call `GET /api/sales/invoices/{id}/pdf` (`sales.read`) with the session cookie — `curl`, or the URL in a signed-in browser tab, which reaches the host because the service worker leaves `/api` to the network (PR #169). The PDF is in the language of the company's country: `AZ` Azerbaijani, `UA` Ukrainian, `PL` Polish, `DE` German, any other or none English. The browser language and the buyer's country change nothing (`InvoiceLabels.cs`, PR #853).
5. Email the posted document to the buyer address snapped on the invoice via `POST /api/sales/invoices/{id}/send` with `{}` (`202 Accepted`; passing a `"to"` field is refused with `sales.recipient_override_forbidden`).

### 3. Correct a posted invoice with a credit note (API)

Role needed: `sales.credit` (`Admin`, `Accountant` or `Sales`) to create; both `sales.post` and `sales.credit` to post (`SalesEndpoints.cs`). Lowering a price with no goods back (a price credit note) also needs `sales.credit_price` (`Admin` or `Accountant`), both to create it and to post it; a return does not.

1. **Return of goods.** Call `POST /api/sales/invoices/{id}/credit-notes` with `{ "issueDate": "yyyy-MM-dd", "lines": [{ "invoiceLineId": "<guid>", "quantity": "1" }] }` and an optional `Idempotency-Key` header (`201 Created`, recorded in the create transaction in `SalesService.CreateCreditNoteAsync`). `kind` may be left out or be `"return"`. A line that is not goods answers `400 sales.credit_not_goods`.
2. **Price change.** Send `{ "kind": "price", "lines": [{ "invoiceLineId": "<guid>", "newUnitPrice": "8.00" }] }` to the same address. It credits the difference on the quantity still left on the line. The new price must be zero or more, lower than the current price, with at most 4 decimals (`sales.credit_price_invalid`). Do not send `quantity`. No stock moves. The PDF shows the old price, the new price and the difference (PR #259).
3. Call `POST /api/sales/invoices/{creditNoteId}/post` with an optional `Idempotency-Key` header (`200 OK`, recorded in the post transaction).
4. A credit note draft cannot be changed (`409 sales.credit_note_fixed`). Create a new one from the invoice.
5. Other refusals: an unknown `kind` (`400 sales.credit_kind_invalid`); a line named twice in a price change (`400 sales.lines_invalid`); another credit note changed the price or quantity since the draft was made (`409 sales.credit_stale`, make a new draft); nothing left to credit (`409 sales.credit_zero`).
6. A price rise needs a debit note. ErpCore does not have one.
7. **What is left.** `GET /api/sales/invoices/{id}` (`sales.read`) gives each line of a posted invoice `creditableQuantity` and `currentUnitPrice`, from posted credit notes only. The screen form shows them as **Still creditable** and **Current price** (az **Qalan miqdar**, **Cari qiymət**) (`SalesService.cs`, `documents/CreditNoteForm.tsx`, `PriceCreditNoteTests.cs`, PR #450).

### 4. Create, post and print an invoice in the web app (UI)

Role needed: `sales.read` to see documents, `sales.write` to create and save, `sales.post` to post (`Admin`, `Accountant` and `Sales` hold all three in `StarterRoles.cs`).

1. Sign in. The app opens **Sales > Sales documents** (az **Satış > Satış sənədləri**).
2. Result: the journal lists invoices newest first, 50 at a time; the arrows under the table turn the pages. **Sales > Returns** lists credit notes in the same journal, read-only.
3. Click a row to select it; click the number, double-click or press Enter to open it. **Copy** opens a new invoice filled from the selected one, **Post** posts a selected draft after a confirmation, **Print** downloads the PDF of a selected posted document. A disabled button says why.
4. **Create** opens the form: customer, warehouse, date, sale date and the lines on the **Goods** tab; **Additional** holds the due date and the VAT exemption basis, and **Comment** is below the lines. A due date left empty is set at saving to the date plus the company's [payment term](identity.md#5-view-or-update-company-profile-and-logo), 14 days if none is set (PR #1727). For customer, warehouse and product, type to get quick matches, or press the choose button (or F4) to open a window with a search box. Arrow keys move; Enter or a double-click chooses; Esc closes. While text is typed, **Enter** takes the highlighted row of the list under the field (a list opened in an empty box highlights nothing): the entry whose whole name or code was typed (the upper of two), otherwise the first row. A list holds 10 rows; an entry typed in full that they leave out is put on top. Leaving the box takes the text only when it is the whole name or code of exactly one entry (PR #1549, `LookupField.tsx`, `LookupField.test.tsx`). A number box keeps a half-typed number when another window takes the focus, and a value that arrives in the focused empty box is selected, so typing replaces it (PR #1549, `DecimalInput.tsx`, `DecimalInput.test.tsx`). **Create** in the window adds a new record (PR #270, `SelectionDialog.tsx`, `LookupField.tsx`). When choosing a product on a line, tick **Show stock** to add a column with the quantity on hand in the document's warehouse; the button on a row (or → on the highlighted row) lists the other warehouses. The tick is off at first and is remembered in the browser. The same tick is on every document with product lines; a price list shows the total of all warehouses (`stockColumn.tsx`).
5. Amount, VAT and Total come from the server while you type (preview); **Save** stores the draft. The screen calculates no money itself. **Post** or **Post and close** saves unsaved changes, then posts after a confirmation, with an `Idempotency-Key`.
6. **Close** (Esc) asks before leaving unsaved changes. Another section, menu item or the **ErpCore** name also asks first; **Stay** keeps the form (PR #253, `App.tsx`, `App.unsaved.test.tsx`).

The end-user wording is in [../user/en/sales-documents.md](../user/en/sales-documents.md) and [../user/az/sales-documents.md](../user/az/sales-documents.md).

### 5. Filter the order and invoice lists (API)

Role needed: `sales.read`. Merged in PR #235 (GH #233, GH #168).

1. Call `GET /api/sales/invoices` with any of: `from`, `to` (issue date, `yyyy-MM-dd`, both inclusive), `q` (matches the number, the buyer name printed on a posted document, or the customer's current name; case-insensitive), `warehouseId` (the issuing warehouse), plus the older `kind`, `status`, `customerId`, `limit`, `cursor` (`SalesEndpoints.cs`, `InvoiceFilter` in `ISalesService.cs`).
2. Call `GET /api/sales/orders` with any of: `from`, `to` (order date, inclusive), `q` (order number or customer name), `customerId`, `limit`, `cursor`.
3. Result: rows come **newest first**. Every invoice and order row now carries `customerName` (`SalesWire.cs`).
4. **Behaviour change:** `cursor` now means "older than this id". Pass the last id of a page to get the next, older page. A client that stored a cursor from the old oldest-first order will skip or repeat rows (`SalesService.cs`, `OrderByDescending(... Id)`).
5. Tests: `tests/ErpCore.IntegrationTests/Sales/JournalFilterTests.cs` (5 tests).

**How to test it in the UI:** in **Sales > Sales documents** use **Period** and **Filter**. Expected: the list narrows. The server filters and pages 50 rows at a time (`journal/DocumentJournal.tsx`, `sales/api.ts` `listInvoices`).

### 6. Search and archive customers (API)

Role needed: `parties.read` to search, `parties.write` to archive (Admin, Accountant, Sales; Warehouse reads only). `?q=` on an entity kept in `metadata.records` needs `metadata.records.read`. Merged in PR #236 (GH #234).

1. Call `GET /api/metadata/records/customer?q=<text>` (or `supplier`, or any entity). It searches every filterable text field of the entity, case-insensitive "contains", and combines with `where` (`RecordService.cs`, `RecordSql.cs`).
2. `q` longer than 200 characters (after trimming) answers `400` with `metadata.query_invalid`.
3. Every customer and supplier record now has a boolean `isActive` (`customer.json`, `supplier.json`; column `parties.is_active`, no migration). It is filterable, for example `where=[{"field":"isActive","op":"eq","value":true}]`.
4. **A new party always starts active:** `isActive` in the create body is ignored (`PartyRecordProvider.cs`, comment at the create path), because the web form sends an unchecked box as `false`.
5. **To archive**, send `PUT /api/metadata/records/customer/{id}` with `isActive: false`. A PUT that omits `isActive` keeps the current value. Sales refuses an inactive customer (tests in `tests/ErpCore.IntegrationTests/Parties/RecordSearchTests.cs`, 4 tests).
6. A party that is both customer and supplier has one shared `isActive` flag.

**How to test it in the UI:** open **Sales > Customers**, open a customer, clear **Active** and save; the list shows that row struck through. Then type part of a name in the search box above the list; the selector beside it narrows the search to one field (name or tax ID). Expected: only the matching customers, across all pages, and **CSV**/**XLSX** download the same rows. Case is ignored, and `i`, `ı`, `I`, `İ` count as one letter.

### 7. See what one sales document posted (API)

Merged in PR #248 (GH #247). Both calls only read. There is no screen for this yet.

1. Journal entry: call `GET /api/ledger/entries?sourceType=sales.invoice&sourceId=<invoice id>`. For a credit note use `sales.credit_note` and the credit note's id. Role needed: `ledger.read` (`Admin` or `Accountant` in `StarterRoles.cs`).
2. Result: `{ "items": [...] }`, the document's entry first, then any reversals of it, oldest first, with lines and totals (`LedgerEndpoints.cs`, `LedgerService.EntriesForSourceAsync`).
3. Stock movements: call `GET /api/inventory/movements?sourceType=sales.invoice&sourceId=<invoice id>`. Role needed: `inventory.read`. The other filters and paging work as before (`InventoryEndpoints.cs`, `InventoryService.cs`).
4. The list is empty for a draft and for another company's document. The ledger list is also empty while the posting is still in the queue, so call again a moment later. A refused posting is listed under `GET /api/ledger/posting-failures`. A document without goods has no movements.
5. `sourceType` must be `sales.invoice` or `sales.credit_note`, with a `sourceId`. Otherwise the answer is `400` (`ledger.request_invalid` or `inventory.request_invalid`).
6. Tests: `tests/ErpCore.IntegrationTests/Ledger/DocumentMovementsTests.cs`.

### 8. Price an invoice before saving it (API)

Merged in PR #244 (GH #241). Role needed: `sales.write`. The invoice and order forms use this call; see workflow 10 for the screen.

1. Call `POST /api/sales/invoices/preview` with the same body as `POST /api/sales/invoices`: `issueDate` and `lines` with `productId`, `quantity`, `unitPrice`, `discountPercent`. `customerId` and `warehouseId` may be left out (`SalesEndpoints.cs`).
2. Result `200`: `currency`, `net`, `vat`, `gross`, `lines` (per line: `lineNo`, `productId`, `vatRateCode`, `vatPercent`, `category`, `net`, `vat`, `gross`) and `rates` (the same three amounts per VAT rate). Every amount is a decimal string (`SalesWire.cs`).
3. The figures are the ones create and posting give for the same body (`InvoicePreviewTests.cs`, per-rate totals and per-line rounding).
4. Nothing is saved: no draft, no number, and an `Idempotency-Key` header is not spent.
5. A missing issue date, no lines, or an unknown, inactive or other-company product is refused; the product error points at `/lines/<n>/productId`. A member without `sales.write` gets `403`.

### 9. Mark a draft for deletion and unmark it (API)

Merged in PR #249 (GH #238). Role needed: `sales.write`. For the screen, see workflow 13.

1. Mark a draft invoice or credit note: `POST /api/sales/invoices/{id}/mark-for-deletion`. Mark a draft order: `POST /api/sales/orders/{id}/mark-for-deletion`. Undo with `.../unmark-for-deletion` on the same path (`SalesEndpoints.cs`).
2. Result: the document view with `markedForDeletion: true`. Repeating the call changes nothing, version included.
3. A marked draft can still be edited. It cannot be posted (invoice) or invoiced (order): `409 sales.document_marked`, and no number, stock movement or event is created. Unmark it first.
4. A posted invoice or credit note answers `409 sales.invoice_posted`; an invoiced order answers `409 sales.order_invoiced`.
   Unmarking an invoice made from an order can also answer `409`: the order is marked, its customer was changed, the goods were
   invoiced again (`sales.order_quantity_exceeded`), or, for a member with a price limit, a price no longer passes
   (`sales.price_below_minimum`, workflow 16).
5. Lists: `GET /api/sales/invoices?status=draft` and `GET /api/sales/orders?status=draft` leave marked drafts out; `status=marked` lists them (`SalesService.cs`).
6. The database refuses a marked non-draft row (CHECK constraint, `SalesDbContext.cs`).
7. A document in another company answers `404`; no `sales.write` answers `403` (`DeletionMarkTests.cs`).
8. The mark deletes nothing. No job removes marked drafts.
9. `DELETE /api/sales/orders/{id}` still hard-deletes a draft order, unless an invoice was made from it: `409 sales.order_has_documents`.

### 10. Preview a draft as a PDF (UI and API)

Role needed: `sales.read`. Screen: **Preview (PDF)** on a saved, unchanged draft (`documents/InvoiceForm.tsx`, PR #289; API PR #256, `SalesEndpoints.cs`).

1. Call `GET /api/sales/invoices/{id}/pdf-preview` for a draft invoice or credit note.
2. Result: a PDF in the posted layout with a diagonal draft watermark and no number. The watermark is in the invoice language: `QARALAMA` (az), `DRAFT` (en), `WERSJA ROBOCZA` (pl), `ENTWURF` (de) or the Ukrainian word (`Infrastructure/Pdf/InvoiceLabels.cs`). It shows the customer and company data as they are now (`InvoiceDocuments.cs`).
3. It is not stored or mailed. A posted document answers `409 sales.invoice_posted`; use `/pdf` (`InvoicePdfTests.cs`).
4. Previews and copies without tax numbers are drawn one at a time and at most 60 a minute per company. Over that the answer is `429 sales.print_rate_limited` or `sales.print_busy` with `Retry-After`; the issued PDF has neither limit (`UnissuedPaperGate.cs`, `UnissuedPaperLimitTests.cs`).

### What the printed invoice and credit note show

PR #1504 drew the sheet again. It is one A4 page layout for the posted PDF, the draft preview and the copy without tax numbers (`Infrastructure/Pdf/InvoicePdfRenderer.cs`, `Infrastructure/InvoiceDocuments.cs`).

**The sheet, from top to bottom**

1. The company logo, the title and the document number.
2. The dates, then the seller and the buyer side by side. The seller block can hold the company's phone.
3. One row for each line, in 9 pt type: number, name, quantity, unit, unit price, discount and the amounts. A price-change credit note prints the old price, the new price and the difference instead of the unit price. A series stands under the name. The column heads repeat on every page.
4. Under the lines: the number of lines and the quantity of each unit. Different units are never added together.
5. For a VAT payer: one row for each VAT rate (net, VAT, amount), the totals, and the exempt total with its basis when there are exempt lines. A company that is not a VAT payer gets one total and no VAT column.
6. Two signature lines, "Handed over by" and "Received by". They print on every document: invoice, credit note, draft preview (`InvoiceSheetTests.Every_document_ends_with_two_signature_lines`).
7. At the foot of every page: the document number and the page number, such as `1 / 2`. A draft has no number there.

**Page breaks.** The last two lines, the totals and the signatures stay on one page (`InvoiceSheetTests.The_last_two_lines_the_totals_and_the_signatures_never_part`).

**Small type.** A long column head makes all the column heads smaller. A large value makes the type of its column smaller. The smallest size is 6 pt (`Infrastructure/Pdf/InvoicePdfRenderer.cs`, `Infrastructure/Pdf/PaperText.cs`).

**Numbers and dates** (`Infrastructure/Pdf/PaperFormat.cs`, `PaperFormatTests.cs`)

- The company's saved display format decides the separators, the date order, the place of the currency, negative numbers and the percent sign.
- With no saved format, the document's language decides:

| Document language | Amount | Date |
|---|---|---|
| Azerbaijani, Ukrainian, Polish | `1 234,56` | `27.12.2026` |
| German | `1.234,56` | `27.12.2026` |
| English | `1,234.56` | `2026-12-27` |

- Two settings count only on screen. The paper always shows the currency's code, never its sign. Amounts always have two decimals, and a unit price up to four.

**The phone** (`Infrastructure/SellerAddressSnapshot.cs`, `SellerAddressSnapshotTests.cs`)

- Posting stores the company's phone on the document. A later change of the phone does not change that document (`InvoicePdfTests.A_document_prints_the_phone_it_was_posted_with_and_the_companys_own_format`).
- A document posted without a phone prints none, also after the company adds one. This covers every document posted before PR #1504 (`InvoicePdfTests.A_document_posted_without_a_phone_prints_none_after_the_company_gets_one`).
- A draft preview shows the phone the company has now.

**Which documents get the new layout**

- A posted PDF is made at its first download or first email, and is then stored. A stored PDF is never drawn again.
- A posted document whose PDF was never made gets the new layout. It also gets the display format of the day it is first made.
- The draft preview and the copy without tax numbers are never stored, so they always have the new layout.

### `Idempotency-Key` rules across keyed Sales routes (PR #151, GH #128)

- **Key limit:** trimmed key up to 200 characters; > 200 characters returns `400 Bad Request` (`idempotency.key_invalid`).
- **Concurrency:** `IdempotencyLock` takes a session advisory lock (`pg_try_advisory_lock`) on the request's database connection so an overlapping repeat immediately gets `409 Conflict` (`idempotency.in_progress`), while the unique index on `(tenant_id, key, endpoint)` in `sales.idempotency_keys` guarantees at most one execution (`IdempotencyConstraintTests.cs`).
- **Legacy bodyless rows:** rows with `body IS NULL` written before GH #128 continue answering `409 idempotency.in_progress` and are never re-executed or deleted by the hourly sweep (`IdempotencyStore.cs`).

### 10. Sales order to payment in the web app (UI)

Merged in PR #260. Roles: `sales.write` for orders and invoices, `sales.post` to post, `payments.write` to record a payment (`Admin`, `Accountant` or `Sales`, `StarterRoles.cs`).

1. Open **Sales > Customer orders** and press **Create**. The form is titled "New order".
2. Choose the customer and the date, add the lines, and press **Save**. The title becomes "Order of {date}". Amounts update while you type (`OrderForm.tsx`).
3. Press **Create based on** and choose **Sales invoice**. Choose the warehouse and the date, then press **Create**. A draft invoice opens (`InvoiceFromOrderDialog.tsx`).
4. The order is now **Invoiced** and cannot be changed. It offers **Open the invoice**.
5. On the invoice press **Post** and confirm.

### 11. Record a payment from a posted invoice (UI)

1. Open the posted invoice. Press **Create based on** and choose **Payment receipt** (`src/Web/erpcore-web/src/documents/CreateFromMenu.tsx`, `PaymentDialog.tsx`).
2. The window shows "Still to be paid". Check **Date**, **Method** (**Cash**, **Card** or **Bank**; it starts at **Cash**), **Till** (cash and card, only with more than one active warehouse) and **Amount** (filled with the open amount).
3. Press **Save**. Result: "Payment recorded."

The menu item is off on a draft invoice and on a credit note. **Credit note** in the same menu opens the credit note form for a posted invoice (PR #289, below).

### 12. See the movements of a posted document (UI)

1. Open a posted invoice or credit note and press **Entries and movements**.
2. Result: **Journal entries** (needs `ledger.read`) and **Stock movements** (needs `inventory.read`) of that document. Press **Close** (`src/Web/erpcore-web/src/documents/MovementsDialog.tsx`).

### 13. Mark a draft for deletion (UI)

1. In **Sales documents**, **Returns** or **Customer orders**, select a draft.
2. Press **Mark for deletion**. Press **Unmark** to undo it.
3. A marked invoice cannot be posted, and no invoice is made from a marked order. The status filter has **Marked for deletion** (`journal/JournalFilters.tsx`).

### 14. See the document structure of a sale (UI)

Roles: `sales.read` for the documents, `payments.read` for payments and totals. `Admin`, `Accountant` and `Sales` hold both (`StarterRoles.cs`).

1. Open a saved customer order, invoice or credit note.
2. Press **Document structure** (az **Sənəd strukturu**). On an unsaved document the button is off.
3. Result: one tree. The order is on top, the invoice under it, then the credit notes and payments. The document you came from is marked "(this document)".
4. The invoice, credit notes and payments show their stored amounts. The order shows no amount. Posted credit notes and payments show a minus.
5. Draft credit notes show "not counted" and no minus. Draft invoices and credit notes are labelled. Marked-for-deletion documents, the order too, are labelled.
6. For a posted invoice, the bottom shows **Invoice total**, **Credit notes**, **Paid** and **Still to be paid**.
7. Without `payments.read` the documents still show. A note says payments are not shown, and there are no totals.
8. API: `GET /api/sales/invoices?correctsInvoiceId=<invoice id>` lists the credit notes of one invoice (`sales.read`, `SalesEndpoints.cs`).

The tree is read-only. You cannot open a document from it (`DocumentStructureDialog.tsx`).

### 15. Comment and creator on orders and invoices

Server: PR #394. Screens: PR #404. Roles: `sales.write` to set a comment, `sales.read` to see it.

On screen: type **Comment** below the lines on the order or invoice form (`CommentField.tsx`). The sales-documents and customer-orders journals show **Comment** and **Responsible**, the creator's email; returns have **Responsible** only. **Responsible** shows a dash if the creator is unknown or you lack `identity.members.read` (`DocumentJournal.tsx`, `RegisterJournals.tsx`, `useMemberNames.ts`).

1. Send `comment` in the body of `POST` or `PUT /api/sales/orders` and `/api/sales/invoices` (`SalesEndpoints.cs`). The text is trimmed; blank means none. More than 1000 characters answers `400 sales.comment_invalid` (`DocumentComment.cs`, `SalesService.cs`).
2. A `PUT` that leaves `comment` out clears it (`SalesWire.cs`, `SalesService.cs`). The screen sends the comment with every save, including the one before **Post** (`draft.ts`, `orderDraft.ts`).
3. Making an invoice from an order copies the comment to the invoice (`SalesService.cs`, `DocumentCommentTests.cs`).
4. Each new order, invoice and credit note records the signed-in user as `createdBy`; the request body cannot set it. Documents made before this change have none. Credit notes have no comment when created. **Responsible** is read-only (owner decision, 14 Dec 2026).
5. The comment does not appear on the PDF or in the email (`DocumentComment.cs`).

**The comment is frozen after posting.** Do not put personal data in it (owner decision, 14 Dec 2026).

1. A posted invoice's comment cannot be changed or erased. The application answers `409` (`SalesService.UpdateInvoiceAsync`, `DocumentCommentTests.cs`) and the database trigger `sales.guard_invoice` refuses any change to a posted row (`20261129070257_AddPostedDocumentGuards.cs`).
2. Keeping the document overrides a request to erase (owner decision).
3. An invoiced order cannot be changed either (`409 sales.order_invoiced`, `SalesOrder.cs`). Its comment stays even if you change the copy on the draft invoice.
4. While the document is a draft, change the comment, or clear it with a `PUT` without `comment`.

### 16. Lowest selling price of a member (PR #1161)

A member with a [selling limit](identity.md#6-set-a-members-selling-limit) sells no lower than the price from their price list, less their largest discount. The price compared is the unit price after the line discount. A member without a limit is held to the price list instead, unless they may type prices (workflow 16a). Both rules live in `PriceFloorCheck.cs` (`PriceFloor.cs`).

Which list: the member's own. For a product it has no price for, the company's default list. The default list serves for every product when the member has no list, or it is gone or in another currency. The list named on the document does not change this.

Which list the document may name: the member's own, the company's default one, the one already saved on the draft while its customer is unchanged, or none. Another is refused with `409 sales.price_list_change_not_allowed` on `/priceListId` (`listName`: the member's own, else the default one), or `sales.price_list_missing` when there is neither. A colleague held to the list (workflow 16a) sells at the prices of the list on the document, so a limited member must not choose a cheaper one for them. With `sales.price.edit` any list may be named. The form offers only the allowed lists (`usePriceList.ts`).

When the check runs:

| Action | Lines checked | Date a limited member must use |
|---|---|---|
| Create an order or invoice | All | `orderDate` / `issueDate` is today |
| Change a draft order or invoice | New and changed lines. On an invoice of an order with money, not those at the order's price, within what the order still has (workflow 17) | Today, when a line is new or changed; always for such order lines |
| Make an invoice from an order | All lines sold, at today's prices. If the order is dated today and was last saved today, or money is on it, only those sent with another price or discount | `issueDate` is today |
| Price credit note | The new prices, at the invoice's issue date | No date rule |
| Unmark a marked invoice of an order | Those the order no longer has that quantity left for at the same price and discount, at today's prices | No date rule |
| Post an invoice | A draft saved on an earlier day and dated today. Also lines that passed only because of an order's money, once it is all given back (workflow 17) | `issueDate` is today |

A return credit note and the totals preview are not checked.

A line counts as unchanged when the product, price and discount are the same and the quantity is not larger. The customer, date and price list of the document must be the same too. A draft saved on an earlier day and dated today counts all its lines as new. Money on the order is the exception (workflow 17).

Refusals, all `409` (`SalesProblems.cs`):

| Code | Meaning | Extra fields |
|---|---|---|
| `sales.price_below_minimum` | The price after discount is too low | `productCode`, `productName`, `lowestPrice` |
| `sales.price_date_not_allowed` | The document is not dated today | — |
| `sales.price_not_in_list` | Neither list has a price for the product | `productCode`, `productName` |

With several lines below the limit or without a price, one answer names them all: `priceLines` lists each one's `line` (from 0), `code` and extra fields, and `errors` has a pointer for each line. For the first money on an order `errors` has only `/amount`. The top level carries the code and fields of the first.

What the order and invoice forms show (`useProblemTitle.ts`):

- Price too low: "Your lowest price for “{product}” is {price}." in the app language, with a reference that holds the code (`refusalFacts.sales.price_below_minimum` in `locales/en.json`).
- No price: "There is no price for this product. Ask the Admin to add one or to give you the "Price editor" role." The role is a starter role (`StarterRoles.cs`).
- Several lines: a list with the line number and the reason of each. The lines are marked, and a click goes to the line. The sale window does the same; a price credit note lists the lines and a click goes there, without a mark. The first-money window, the unmark message and the document list only list them.
- Wrong date: "To add or change a line, the document needs a current date."

Also:

- `sales.price.override` (starter role: `Admin` only) is never refused. When a holder saves a line below the lowest price of the document's creator, an audit entry is written without amounts. For a creator with no limit that binds them, the measure is the default list price.
- A new order or invoice sent without `priceListId` by a limited member starts with their own list.
- Unit prices are rounded to 4 decimals and discounts to 2 before totals are counted, for everyone.
- `GET /api/sales/price-lists/{id}/prices` also answers `limited` and `lowestPrices` for the caller, at today's prices. A product they cannot sell is left out.

### 16a. Who may type prices (GH #841)

`GET /api/sales/price-rule` (`sales.write`) answers which rule holds the caller, in this order, and in `priceListId` the list a new document of theirs starts with (null when none is theirs):

| Answer | Who | What the server accepts on a new or changed line |
|---|---|---|
| `free` | `sales.price.override` | Any price; a save below the creator's limit is audited |
| `limit` | A selling limit, also with `sales.price.edit` | Any price down to the lowest (workflow 16) |
| `free` | `sales.price.edit` (starter role `Price editor`) | Any price |
| `list` | Everybody else, `Accountant` included | The list's price on the document's date, discount 0, the document dated the company's today |

- The list is the company's default one, or the one already saved on the draft while its customer is unchanged.
- A line with the same product, price and discount and no larger quantity is kept as it was, while the document's customer, date and list stay. A line of an order's invoice may also carry the order's own price.
- Refusals are `409`, all lines at once in `priceLines`: `sales.price_change_not_allowed`, `sales.discount_change_not_allowed`, `sales.price_not_in_list`, `sales.price_list_missing`, `sales.price_date_not_allowed`. Another list on a save without a new line is `sales.price_list_change_not_allowed` (`listName`: the one that may be used).
- Posting keeps the saved price. Credit notes are not checked: a price reduction needs `sales.credit_price`.
- The forms show price, discount and list read-only (`usePriceList.ts`, `HeldPriceNotes.tsx`; tests `heldPrice.test.tsx`, `ListPriceRuleTests.cs`).

### 17. An order with money keeps its prices (PR #1289)

Only a company that is not a VAT payer takes money in advance ([Payments, money in advance](payments.md#8-money-in-advance-on-a-customer-order)). "Money is on the order" means: money was taken and not all of it was given back. Money already used by an invoice still counts (`OrderMoneyQuery.cs`).

**The order's prices stay.** Money of any size keeps all of them (`OldPriceSaleTests.cs`).

1. The first money checks the order's prices against the lowest price of whoever takes it (`AdvanceService.cs`). A limited seller cannot take the first money on an order priced below their limit. A holder of `sales.price.override` can; when a price is below the lowest price of the order's creator, an audit entry is written without amounts, as on a save.
2. An invoice from the order at its own price and discount then passes the selling limit, on any day. A limited member still dates it today.
3. A changed draft invoice keeps those prices too, up to the quantity the order still has at that price. So a draft of yesterday is dated today, saved and posted.
4. Any other price below the seller's lowest one is still refused.
5. After all the money is given back, a line that only the money let through is checked again at posting. A limited member gets `409 sales.price_below_minimum`. A member without a limit, or with `sales.price.override`, can post it. A draft of an order dated and saved today is not checked again.

**The customer may take today's price, when it is lower** (screen: the **Sell** window of the order).

1. `GET /api/sales/orders/{id}` (`sales.read`) shows `todayPrice` on a line with goods left to invoice. It needs money on the order and an order not marked for deletion. It is shown only when lower than the order's price after discount. The order lists do not carry it.
2. Today's price comes from the order's price list, or the default one. It is never below the reader's own lowest price.
3. `POST /api/sales/orders/{id}/invoice` (`sales.write`) with `"useTodayPrice": true` on a line sells it at today's price without a discount. Send no `unitPrice` or `discountPercent` with it (`400 sales.lines_invalid`).
4. When the price is no longer offered, the answer is `409 sales.today_price_not_lower`. Read the order again.
5. Money that the cheaper invoice does not use stays held on the order.

**List of sales at old prices** (**Sales > Sales at an old price**, or `GET /api/sales/old-price-sales`), right `sales.price.override` (starter role `Admin`).

1. Posting an invoice writes a row for a line at the order's price and discount, when the order is not both dated and saved today, and one of these is true:
   - the price is below the lowest price the invoice's creator could give that day (for a creator without a limit: the default list price; a product with no price in any list is listed too);
   - only the order's money let the line through. `lowestPrice` is then that of the member who posted.
2. **No money is needed for the first case.** An older order sold below the lowest price the invoice's creator could give that day is listed with `deposit` 0, also while money in advance is off.
3. Each row has the order, invoice, line, shop, product, quantity, price, discount, `lowestPrice`, who created and who posted the invoice. `deposit` is shown only with `payments.read`.
4. Filters: `from` and `to` (invoice date), `warehouseId`, `limit` (50, at most 200), `cursor` (last id). Latest posting first. A member limited to some shops sees only those rows.
5. Rows cannot be changed or deleted. Lines at today's price are not listed.

### 18. What an order says is paid, moved and sold

The web shows these as the **Paid**, **Moved** and **Sold** columns of **Sales > Customer orders** and as a line under the title of an open order (`OrderStateMark.tsx`, `useOrderStates.ts`, `OrderStates.test.tsx`; [user guide](../user/en/sales-documents.md)). The **Paid** column and the paid part of the line need `payments.read`. The badge **Partly sold** is gone from the status badge: the status stays **Draft** until the order is **Invoiced**. `GET /api/sales/orders` and `GET /api/sales/orders/{id}` (`sales.read`) carry them. They are counted from the documents on every read and never stored (`SalesService.States.cs`, `Domain/OrderStates.cs`). Each state is `none`, `part` or `full`.

| Field | Meaning | Left out when |
|---|---|---|
| `sold` | What posted invoices hold of the order's lines. A draft invoice counts for nothing. | never |
| `moved` | What the order's warehouse has taken in from transfers sent for the order. `full`: something was taken in and nothing is left to send or on the way. Goods only. | the order has no goods; or it is sold in full and nothing was ever sent for it |
| `paid` | `state`, `amount`, `total` | the caller has no `payments.read`, or the order cannot be valued |

- **`total`** is the order at its own prices, with the VAT of the order's date.
- **`amount`** is the money held on the order, plus what was paid on each posted invoice but no more than the order's part of it, less credit notes. Extra goods on an invoice do not count. A price rise does not count.
- **A return at a raised price** takes only the order's price off what counts as paid.
- **`state`** is `full` when `amount` reaches `total`, or when everything is sold and nothing is owed.
- **`toSend`** is on the read of one order only: per product and series (`characteristicId`), what was ordered, moved, on the way and left to send.
- A member limited to some shops lists their own shops' orders. `amount` counts the invoices of every warehouse.

Tests: `OrderStatesTests.cs` (Sales unit), `OrderStateTests.cs`.

#### How to test it with the API

1. Make an order for goods with a warehouse. Read it. **Expected:** `sold` and `moved` are `none`.
2. Make and post an invoice from the order for part of the quantity. **Expected:** `sold` is `part`.
3. Record a payment on that invoice. **Expected:** `paid.state` is `part`, and `paid.amount` is the payment.

Hiding `paid` cannot be tried with a starter role: each one that has `sales.read` also has `payments.read`, and no API creates a role. Only the test covers it (`OrderStateTests.cs`, `StarterRoles.cs`).

### 19. Sell at the counter

On screen ([user page](../user/en/counter-sale.md)):

1. An administrator (`identity.company.manage`) makes the shop's retail buyer: **Warehouse > Warehouses**, **Create buyer** in the **Retail buyer** column; or the tick on the warehouse form; or **+ Create** under the customer box of a new invoice (`CatalogJournals.tsx`, `WarehouseForm.tsx`, `InvoiceForm.tsx`). **Result:** one read-only customer card for that warehouse.
2. A seller (`sales.write`, `sales.post`, `payments.write`) opens a new invoice and chooses the warehouse. **Result:** the shop's buyer fills in (`InvoiceForm.tsx`). A new customer order does not fill it in (`OrderForm.tsx`).
3. **Post** opens the payment window. **Post and record payment** or Ctrl+Enter posts; Enter alone does nothing (`RetailPayDialog.tsx`). **Result:** the invoice is posted and owes nothing.

By API:

1. Offer the retail buyer of the shop: `PUT /api/parties/retail-buyers/{warehouseId}` with `{"offered": true}` (`identity.company.manage`).
2. Create an invoice for that buyer from the same warehouse.
3. Post it with its payment: `POST /api/sales/invoices/{id}/post` with `{"payment": {"method": "cash", "amount": "100.00"}}`, an `Idempotency-Key`, and the rights `sales.post` and `payments.write`. **Expected:** the invoice is posted and owes nothing.
4. The same without `payment` answers `409 sales.retail_buyer_full_payment_required`; with another amount `409 sales.retail_payment_must_equal_total`. Nothing is saved.

An invoice of an order uses the money held on the order first; the payment is exactly the rest. If the payment was undone later, the ordinary payment route takes the whole debt again and refuses a part.

## How to test it in the UI (counter sale)

1. Sign in as an Admin. Open **Warehouse > Warehouses** and press **Create buyer** in the **Retail buyer** column of a shop that has stock. **Expected:** "Created: Retail buyer, <shop>".
2. Open **Sales > Sales documents > Create** and choose that warehouse. **Expected:** the customer fills in with the shop's retail buyer.
3. Add a product and press **Post and close**. **Expected:** the **Payment receipt** window, with the amount filled in and **Method** on **Cash**.
4. Press Enter. **Expected:** nothing happens.
5. Change the amount to a smaller one. **Expected:** a message under the field and the post button is off.
6. Put the amount back and press Ctrl+Enter. **Expected:** the list; open the invoice and it reads **Paid in full**.
7. On it, **Create based on > Return (credit note)**, **Goods return**, **Save**, **Post**. Close the return to go back to the invoice. **Expected:** **To give back to the buyer** and **Give money back**.
8. Press **Give money back**, type the amount and confirm. **Expected:** "The money returned is recorded."

## How to test order states in the UI

Written from the code and `OrderStates.test.tsx`; not checked in a browser. Needs a member with `sales.read` and `payments.read`.

1. Open **Sales > Customer orders**. Expected: columns **Paid**, **Moved**, **Sold**, each with a circle and a short word (No, Part, Full).
2. Open a saved order. Expected: a line under the title reads paid (with `amount / total` unless it is **Not paid**), moved and sold. The status badge says **Draft**.
3. Post an invoice for part of the order. Expected: the line says **Partly sold**; the badge does not say it. A draft invoice does not change the line.
4. Sign in as a member without `payments.read`. Expected: no **Paid** column and no paid part in the line.
5. Open an order with no goods. Expected: **Moved** shows a dash.

## How to test it in the UI (order with money keeps its prices, PR #1289)

On a test copy only. Set up first as in [money in advance](payments.md#how-to-test-it-in-the-ui-money-in-advance-prs-1267-and-1272): company not a VAT payer. These steps follow the code; they were not clicked through.

1. As `admin@demo.example.com`: **Sales > Price setting**, give one product the price `100` in the default price list and post. Make sure a warehouse has stock of it.
2. **Settings > Users and roles**, **Selling limit** on `sales@demo.example.com`: choose **Limit this member's prices**, keep the default price list, discount `0`, save.
3. **Sales > Customer orders** > **Create**. Date: yesterday. Choose a customer, that warehouse and the product, price `80`. **Save**.
4. In a private window, sign in as `sales@demo.example.com`, same password. Open the order, **Create based on** > **Sales invoice**, **Create**. **Expected:** refused, the message names your lowest price `100`.
5. As admin, on the order: **Create based on** > **Payment receipt**, `1.00`, **Save**.
6. As the seller, open the order again and repeat step 4. **Expected:** a draft invoice at `80`. Do not post yet.
7. As admin, **Money on this order** > **Give money back**, `1.00`. As the seller, **Post** the draft. **Expected:** refused with the lowest price.
8. As admin, take `1.00` again. As the seller, **Post**. **Expected:** posted.
9. As admin, open `http://localhost:8080/api/sales/old-price-sales`. **Expected:** one row with price 80, lowest price 100, deposit 1.

## How to test it in the UI (lowest selling price, PR #1161)

These steps follow the code; they were not run in a browser.

1. Run `scripts/local-up.sh --seed` and sign in at `http://localhost:8080/Account/Login` as `admin@demo.example.com` / `Demo!Passw0rd#1`.
2. Open DevTools → **Console** and limit the demo seller to a 5 % discount:
   ```js
   const xsrf = document.cookie.split('; ').find(c => c.startsWith('XSRF-TOKEN='))?.split('=')[1];
   const seller = (await (await fetch('/api/identity/members')).json()).find(m => m.email === 'sales@demo.example.com');
   const url = `/api/identity/members/${seller.membershipId}/selling-limit`;
   (await fetch(url, { method: 'PUT', headers: { 'Content-Type': 'application/json', 'X-XSRF-TOKEN': xsrf }, body: JSON.stringify({ maxDiscountPercent: '5.00' }) })).status;
   ```
   Expected: `204`.
3. In a private window, sign in as `sales@demo.example.com` with the same password. Create an order in **Sales > Customer orders**, dated today, with one product at its default list price. Set **Discount (%)** to `10` and press **Save**. Expected: "The document was not saved (line 1): Your lowest price for “Gerät” is …", with a reference that starts with `sales.price_below_minimum`. If you chose another product, its name is shown.
4. Set the discount to `5` and press **Save**. Expected: "Saved."
5. Change the date to yesterday and press **Save**. Expected: "To add or change a line, the document needs a current date."
6. To lift the limit, run `fetch(url, { method: 'DELETE', headers: { 'X-XSRF-TOKEN': xsrf } })` in the admin's console.

## How to test it in the UI (order, payment, movements, mark, PR #260)

Start `scripts/local-up.sh --seed` and sign in as `admin@demo.example.com` / `Demo!Passw0rd#1`.

1. **Sales > Customer orders** > **Create**. Choose a customer and the product Gerät (code `GADGET`), quantity `10`, price `32`. **Expected:** Amount EUR 320.00, VAT EUR 60.80, Total EUR 380.80. Press **Save**. **Expected:** "Saved."
2. **Create based on** > **Sales invoice**, warehouse **Hauptlager**, **Create**. **Expected:** a draft invoice with the same line.
3. **Post**, **Continue**. **Expected:** the invoice has a number and the status **Posted**.
4. **Create based on** > **Payment receipt**. **Expected:** "Still to be paid: EUR 380.80". Enter `200.00`, press **Save**. **Expected:** "Payment recorded."
5. **Entries and movements**. **Expected:** journal entries (debit 380.80 on trade receivables) and a goods issue of 10 GADGET. **Close**.
6. **Close**, then **Sales > Customer orders**. **Expected:** the order shows **Invoiced**.
7. Create and save one more order, select it in the journal, press **Mark for deletion**. **Expected:** the status is **Marked for deletion**; **Unmark** restores it.

Steps 1 to 6 were clicked through on a local demo stack on 2026-12-13, with the former Polish demo company. The German names and EUR amounts above come from the code (`DemoProfile.cs`) and were not clicked through. Step 7 is written from the code and was not clicked.

## How to test it in the UI (journal and invoice form, PRs #230 and #231)

1. Start the demo stack and sign in (`README.md`):
   ```sh
   scripts/local-up.sh --seed
   ```
   Open `http://localhost:8080/Account/Login` in Chrome, Edge or Firefox and sign in as `admin@demo.example.com` / `Demo!Passw0rd#1`.
2. Look at the landing screen.
   - **Expected result:** **Sales > Sales documents** lists the seeded posted invoices; the seeded credit note is under **Sales > Returns** (`DemoSeeder.cs` posts all three, so the seed has no draft). The demo company is German, so amounts carry `EUR`; `i18n/format.ts` prints `₼` only for `AZN`.
3. Select a posted row and press **Print**.
   - **Expected result:** the browser saves a `.pdf` named from the server's `Content-Disposition` header; the address bar still reads `/`.
4. Press **Create**, then **Save** with the form empty.
   - **Expected result:** "Fill in: …" names the missing values and no request is sent.
5. Choose a customer, a warehouse, a product, quantity and price, then **Save**.
   - **Expected result:** Amount, VAT and Total appear while you type; **Save** sends one `POST /api/sales/invoices`.
6. Press **Post** and confirm.
   - **Expected result:** the document gets a number, the fields become read-only and **Print: Invoice** works. If stock is not enough, the reason is shown and the draft stays.
7. Press **Close**, open **Period** and **Filter** and narrow the list.
   - **Expected result:** only matching documents stay; clearing returns the full list.
8. The refusal paths (`403`, `409`, `500`) are covered by `DocumentJournal.test.tsx`, `InvoiceForm.test.tsx` and `sales/api.test.ts`. These steps were written from the code and tests of PRs #230 and #231 and were not clicked through in a browser for this page.

## How to test it (preview and deletion mark, PRs #244 and #249)

Both changes are API only. Use an API client that holds a signed-in session of the demo stack (`scripts/local-up.sh --seed`) or a bearer token, with `Admin` rights. These steps are written from the code and the tests and have not been run against a live stack.

1. `POST /api/sales/invoices/preview` with an issue date and one line of an active product.
   - **Expected result:** `200` with `net`, `vat`, `gross`, `lines`, `rates`. `GET /api/sales/invoices` shows no new row.
2. Create a draft with `POST /api/sales/invoices`, then `POST /api/sales/invoices/<id>/mark-for-deletion`.
   - **Expected result:** `markedForDeletion: true`. `GET /api/sales/invoices?status=draft` no longer lists it; `?status=marked` does.
3. `POST /api/sales/invoices/<id>/post`.
   - **Expected result:** `409 sales.document_marked`, no number taken.
4. `POST /api/sales/invoices/<id>/unmark-for-deletion`, then post.
   - **Expected result:** the invoice posts and gets its number.

## How to test it in the UI (`Idempotency-Key`, PR #151)

The screen does not let you repeat a key, so verify idempotent replay from the signed-in SPA session in browser DevTools:

1. Start the demo stack (`scripts/local-up.sh --seed`), open `http://localhost:8080/Account/Login` in Chrome, Edge, or Firefox, and sign in as `admin@demo.example.com` / `Demo!Passw0rd#1`.
2. Open DevTools → **Console** on the SPA screen and run two `POST /api/sales/orders` calls with the same `Idempotency-Key`:
   ```js
   const xsrf = document.cookie.split('; ').find(c => c.startsWith('XSRF-TOKEN='))?.split('=')[1];
   const customer = (await (await fetch('/api/metadata/records/customer')).json()).items[0].id;
   const product = (await (await fetch('/api/metadata/records/product')).json()).items[0].id;
   const body = JSON.stringify({ customerId: customer, orderDate: '2026-12-09', lines: [{ productId: product, quantity: '1', unitPrice: '25.00', discountPercent: '0' }] });
   const headers = { 'Content-Type': 'application/json', 'X-XSRF-TOKEN': xsrf, 'Idempotency-Key': 'ui-demo-order-1' };
   const r1 = await fetch('/api/sales/orders', { method: 'POST', headers, body });
   const r2 = await fetch('/api/sales/orders', { method: 'POST', headers, body });
   console.log(r1.status, r1.headers.get('Idempotent-Replay'), (await r1.json()).id);
   console.log(r2.status, r2.headers.get('Idempotent-Replay'), (await r2.json()).id);
   ```
3. **Expected result:**
   - First response: status `201`, `Idempotent-Replay` is `null`, returns the new order `id`.
   - Second response: status `201`, `Idempotent-Replay` is `"true"`, returns the **exact same** order `id`, and `GET /api/sales/orders` shows only one order created.

## How to test it in the UI (leaving an unsaved invoice, PR #253)

1. Open **Sales > Sales documents** and press **Create**.
2. Type a quantity. Do not save.
3. Click another section. Expected: "Changes are not saved. Do you want to leave?".
4. Press **Stay**. Expected: the form keeps your value.
5. Click the section again and press **Leave**. Expected: the new screen opens.

## How to test it in the UI (selection window, PR #270)

These steps are written from the code and have not been clicked through.

1. Start the demo stack (`scripts/local-up.sh --seed`), sign in, open **Sales > Sales documents** and press **Create**.
2. Click the **Customer** field and press F4. **Expected:** a window titled "Customer: select" with a search box and a list.
3. Type part of a name, move with the arrow keys, press Enter. **Expected:** the window closes and the field holds that customer.
4. Open it again and press Esc. **Expected:** the window closes and the field is unchanged.
5. Open the product window and press **Create**. **Expected:** a record form opens inside the window; its field labels and its **Save** button follow the UI language.

Credit notes have their own steps in the next section.

## How to test it in the UI (number and lookup boxes, PR #1549)

These steps are written from the code and have not been clicked through. You need a user with `sales.write`, a price list, and two products whose names start the same.

1. Open **Sales > Sales documents** and press **Create**.
2. In a line's **Product** box type the first letters. **Expected:** one row in the list is highlighted.
3. Press Enter. **Expected:** the line takes the highlighted product.
4. In **Quantity** type `2`. Switch to another application and come back. Type `5`. **Expected:** the box reads `25`.
5. On a new line type a product's whole name and press Enter. **Expected:** that product is taken, even if longer names are listed for the same letters.

## How to test it in the UI (credit note and draft preview, PR #289)

Sign in as Admin or Accountant.

1. Open a posted invoice with a goods line. Press **Create based on > Credit note**. Expected: the form "New credit note for {number}".
2. Press **Save** with no line filled. Expected: "Type the quantity returned on at least one line."
3. Type a quantity and press **Save**. Expected: the draft "Credit note (draft)" opens with amounts, and its fields cannot be changed.
4. Press **Preview (PDF)**. Expected: a watermarked PDF.
5. Press **Post** and confirm. Expected: the credit note gets a number and appears under **Sales > Returns**.

## How to test it in the UI (printed invoice, PR #1504)

Sign in as an Admin. The words on the paper follow the company's country; the English words are given below.

1. **Settings > Company**: type a **Phone** and press **Save**. **Expected:** "Saved."
2. **Settings > Formats**: choose **One format for the company**, change the decimal separator or the date order, and press **Save**. **Expected:** "Saved."
3. **Sales > Sales documents**: enter an invoice with two goods in different units. Post it. Press **Print**. **Expected:** a PDF with one row for each line. Under the rows: "2 lines" and one quantity for each unit. At the end: the total, "Handed over by" and "Received by". The phone is in the seller's block. Numbers and dates follow step 2.
4. Change the phone in **Settings > Company**. Print the same invoice again. **Expected:** the same PDF, with the old phone.
5. Enter a second invoice, press **Save**, then **Preview (PDF)**. **Expected:** a watermarked PDF with the new phone and two signature lines.
6. Enter an invoice with enough lines for two pages, and preview it. **Expected:** the column heads repeat, the foot says `1 / 2` and `2 / 2`, and the last two lines are on the same page as the total and the signatures.

These steps were written from the code and tests. The pages were not checked on real paper.

## How to test it in the UI (document structure, PR #373)

Start the demo stack (`scripts/local-up.sh --seed`) and sign in as the admin.

1. **Sales > Customer orders** > **Create**. Choose a customer and a product, press **Save**. Press **Document structure**. **Expected:** only the order, marked "(this document)".
2. **Close**. **Create based on** > **Sales invoice**, choose the warehouse, then **Create**. On the draft invoice press **Document structure**. **Expected:** the order, then the invoice labelled Draft. No totals.
3. **Close**, **Post**, confirm. **Create based on** > **Payment receipt**, record part of the amount. Press **Document structure**. **Expected:** the payment with a minus, and four totals.
4. **Close**. **Create based on** > **Credit note**, fill a quantity, **Save**. On the draft note press **Document structure**. **Expected:** the note shows "not counted".
5. **Post** the note and open the structure again. **Expected:** the note shows a minus, and **Still to be paid** is lower.

These steps were written from the code and tests. Nobody has checked the window in a browser.

## How to test it in the UI (order line limits, PR #1134)

Role needed: `sales.write`. These steps follow the code; they were not run in a browser.

1. Open **Sales > Customer orders** (az **Satış > Müştəri sifarişləri**) and open a saved draft order.
2. Set **Quantity** (az **Miqdar**) of a line to `0` and press **Save** (az **Yadda saxla**).
3. Expected: "The document was not saved: The lines are not valid: a document needs at least one line, and each line needs a quantity, a price and a discount between 0% and 100%. What you entered is kept and the form stays open." The message names no line (`OrderForm.tsx`, `en.json`).
4. Set the quantity back and set **Discount (%)** to `101`, then press **Save**. Expected: the same message. A negative **Price** is refused the same way.
5. If you tried a negative price, set it back to 0 or more. Set the discount to `100` and press **Save**. Expected: "Saved."

## Download the list as CSV or XLSX (PR #287; buttons: PR #297)

1. Call `GET /api/sales/orders/export` and `GET /api/sales/invoices/export` (`sales.read`) with the list's filters and `format=csv` or `format=xlsx`.
2. You also need `reporting.export` (starter roles: Admin and Accountant).
3. Result: each call returns one file for one list and writes its own audit entry. The orders file has a **Number** column and the invoices file an **Order number** column. Both files end with the columns **Comment** and **Responsible id**, the creator's user id, empty for documents made before creators were stored (`SalesExportEndpoints.cs`, `DocumentCommentTests.cs`). 100,000 rows or more answers `413 reporting.export_too_large`. The invoices file is written row by row, so it holds every document up to that cap.

On screen: the **CSV** and **XLSX** buttons of **Customer orders** (period and search text) and **Sales documents** / **Returns** (period, search text, status, warehouse) (`components/ListExportLinks.tsx`). How to test: sign in as Admin, open one of these lists, press **CSV**; expected: a file downloads. A Sales or Warehouse user sees no buttons. Details: [API appendix](../user/en/api-appendix.md#download-lists-csv--xlsx). Tests: `tests/ErpCore.IntegrationTests/Reporting/ListExportTests.cs`.

## Limits and known gaps

- **Selling limit (PR #1161):** the limit is set under **Settings > Users and roles**; no screen lists the lowest prices.
- **Posting does not repeat the price check for a draft saved today:** a limited member can post a draft saved today below their limit by anyone no limit binds, such as a member without a limit or a holder of `sales.price.override` (`SalesService.PostAsync`; read from the code, not run).
- An order saved before PR #1134 may still hold a line out of range: the change does not touch saved orders. Making an invoice from it is refused with `sales.lines_invalid`, because the invoice runs the line check too (`InvoiceOrderAsync` in `SalesService.cs`, `VatCalculator.cs`). Saving a change to it is refused until the line is corrected. TODO(verify): no test covers such an old order.
- Invoices made from orders before PR #373 have no stored order link. Their structure does not show the order. Opened from the order, it still shows the invoice.
- The structure window shows no stock movements or journal entries. Use **Entries and movements** for those.

- **Money taken on an order:** it keeps the order's prices (workflow 17). Posting the order's invoice uses it by itself, and may refuse another customer or warehouse while money is held. See [Payments, money in advance](payments.md#8-money-in-advance-on-a-customer-order).
- **Not on screen yet:** sending a document by e-mail and deleting a sales order.
- **Order to invoice from the screen (PR #260 body):** `POST /api/sales/orders/{id}/invoice` ignores `Idempotency-Key`, and order responses carry no product names, units or amounts, so an invoiced order shows "—" for amounts.
- **Not in the API:** `q` and the customer name on payment rows, `q` on stock movements and a warehouse name on invoice rows (they need a locked Contracts change, per the PR #235 body).
- **Idempotency follow-ups (GH #147):** reusing the same `Idempotency-Key` with a different request payload currently replays the first response instead of returning `422`; transient `4xx` refusals (such as `sales.write_contended`) are remembered for 24 hours; and endpoint matching uses the raw path case.
- **Dead-host TCP keepalive tuning (GH #148):** PostgreSQL `tcp_keepalives_*` is not tuned in `deploy/` yet when the database container outlives a dead app host.
- **Session-mode database connections required:** PgBouncer `pool_mode = transaction` and Npgsql `Multiplexing=true` are unsupported because RLS `app.tenant_id` and `IdempotencyLock` are session-bound (`docs/self-hosting.md`, `ModuleDbContextExtensions.cs`).
