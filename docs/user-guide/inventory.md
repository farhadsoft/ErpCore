# Inventory

## What it is for

The Inventory module (`src/Modules/Inventory/`) manages warehouses, append-only stock movements (`receipt`, `issue`, `transfer`, and `count_adjustment`), moving-average product balances per warehouse, physical stock counts, and company inventory settings (`allowNegativeStock`). Every quantity and unit cost on the wire is a decimal string (`InventoryEndpoints.cs`, `StockMovementAppendOnlyTests.cs`).

## Feature status

| Feature | Status | Evidence |
|---|---|---|
| Transactional `Idempotency-Key` on `POST /api/inventory/receipts`, `POST /api/inventory/issues`, and `POST /api/inventory/transfers` | DONE | `src/Kernel/ErpCore.Infrastructure/Idempotency/IdempotencyFilter.cs`, `IdempotencyStore.cs`, `IdempotencyRecorder.cs`, `src/Modules/Inventory/ErpCore.Modules.Inventory/Endpoints/InventoryEndpoints.cs`, `Infrastructure/StockPostingService.cs`; `IdempotencyRouteTests.cs`, `IdempotencyConstraintTests.cs`, `IdempotencyLockReleaseTests.cs` (PR #151, GH #128) |
| Warehouses (`GET/POST/PUT /api/inventory/warehouses`) | DONE | `InventoryEndpoints.cs` (`StockPostingTests.cs`); screen: **Warehouses** in the Warehouse section lists, creates and edits them (`inventory/Warehouses.tsx`, `WarehouseForm.tsx`; PR #274) |
| Stock receipts, issues, transfers, balances, and movements (`/api/inventory/{receipts,issues,transfers,balances,movements}`) | DONE (no drafts) | `InventoryEndpoints.cs` (`StockPostingTests.cs`, `StockConcurrencyTests.cs`, `StockMovedOutboxTests.cs`). On screen: **Warehouse > Goods receipt**, **Goods issue**, **Warehouse transfer** (`inventory/StockPostingForm.tsx`, `posting.test.tsx`, PR #338); balances in **Reports**; read-only **Stock movements** (PR #243) |
| Document numbers, company document date and zero-cost warnings (receipt `MD`, issue `MX`, transfer `YR`, count `IV`) | DONE (server and screen) | `Domain/StockDocument.cs`, `Infrastructure/StockDocumentService.cs`, `StockPostingService.cs`, `Endpoints/InventoryWire.cs`; `StockDocumentTests.cs`, `StockDocumentMigrationTests.cs` (PR #842) |
| Stock document journals and posted view | DONE (no drafts, copy, print or deletion mark) | `GET /api/inventory/documents`, `/documents/{id}` (`inventory.read`); `journal/StockDocumentsJournal.tsx`, `inventory/StockDocumentView.tsx`; `StockDocumentReadTests.cs`, `StockDocuments.test.tsx` |
| Stock counts (`POST /api/inventory/counts`, `PUT /api/inventory/counts/{id}/lines`, `POST /api/inventory/counts/{id}/post`) | DONE | `InventoryEndpoints.cs` (`CountPostingTests.cs`); screen: **Warehouse > Stocktaking** (`inventory/CountForm.tsx`; PR #274). Count differences post to the ledger (GH #42). Before posting, the screen names unposted invoices and returns that hold a counted product (`POST /api/inventory/counts/unposted-documents`, `CountUnpostedTests.cs`) |
| Stock count list and read (`GET /api/inventory/counts`, `GET /api/inventory/counts/{id}`) | DONE | `InventoryEndpoints.cs`, `InventoryService.cs`, `CountReadTests.cs` (PR #252); screen: `journal/CountsJournal.tsx` (PR #274) |
| Inventory settings (`GET/PUT /api/inventory/settings`) | DONE | UI: **Settings > Warehouse settings** (`settings/InventoryTab.tsx`, PR #285); API in `InventoryEndpoints.cs` (`InventoryPermissions.SettingsManage`) |

## User workflows

`Shop manager` may do everything `Sales` may; it is not repeated below where `Sales` is named.

### 1. Create a warehouse and post stock receipts, issues, or transfers (API)

Role needed: `inventory.write` (`Admin` or `Warehouse` in `StarterRoles.cs`) to create warehouses or post movements; `inventory.read` (`Admin`, `Accountant`, `Sales`, or `Warehouse`) to read warehouses, balances, and movements.

1. Call `POST /api/inventory/warehouses` with `{ "code": "MAIN", "name": "Main Warehouse", "isActive": true }` (`201 Created`). Warehouses are deactivated via `PUT /api/inventory/warehouses/{id}` with `"isActive": false`, never deleted.
2. Receive stock via `POST /api/inventory/receipts` with `{ "warehouseId": "<guid>", "lines": [{ "productId": "<guid>", "quantity": "5", "unitCost": "10.00" }] }` and an optional `Idempotency-Key` header (at most 200 characters; optional `sourceKey` in the body also deduplicates at the movement level via `inventory.already_posted`).
3. Issue stock at moving-average cost via `POST /api/inventory/issues` (`{ "warehouseId": "<guid>", "lines": [{ "productId": "<guid>", "quantity": "2" }] }`) or transfer between warehouses via `POST /api/inventory/transfers` (`{ "warehouseId": "<guid>", "targetWarehouseId": "<guid>", "lines": [{ "productId": "<guid>", "quantity": "2" }] }`), each accepting `Idempotency-Key`.
4. Result: `StockDocumentService.PostAsync` updates locked balances, appends movement rows, writes the numbered document header, publishes `StockMoved` to the Wolverine outbox, and records the `201 Created` response into `inventory.idempotency_keys` inside the same database transaction (`StockDocumentService.cs`, `StockPostingService.cs`, `IdempotencyRouteTests.cs`). The answer carries `documentId`, `movements`, `number`, `documentDate`, `status` (`posted`) and `warnings`. Repeating the call with the same `Idempotency-Key` within 24 hours replays the first `201 Created` response with `Idempotent-Replay: true`.
5. Inspect balances with `GET /api/inventory/balances?warehouseId=<guid>&productId=<guid>` and keyset-paginated movements with `GET /api/inventory/movements?warehouseId=<guid>&productId=<guid>&limit=50&cursor=<guid>`. Since PR #235 movements come **newest first**, `cursor` means "older than this id" (behaviour change), `from` and `to` (`yyyy-MM-dd`, inclusive, days by the company's time zone; a movement recorded before GH #53 counts on its UTC day) bound the list, and each row carries `warehouseName` (`InventoryEndpoints.cs`, `InventoryService.cs`).
6. To list only the movements one sales document posted, add `sourceType=sales.invoice` or `sales.credit_note` and `sourceId=<document id>`. Both are required together (PR #248, `InventoryEndpoints.cs`; see [Sales, workflow 7](sales.md#7-see-what-one-sales-document-posted-api)).

### 2. Run a physical stock count and manage negative-stock policy (API)

Role needed: `inventory.write` for stock counts; `inventory.settings.manage` (`Admin` or `Accountant`) for settings.

1. Start a draft count with `POST /api/inventory/counts` (`{ "warehouseId": "<guid>", "lines": [{ "productId": "<guid>", "countedQuantity": "8" }] }`), update lines if needed with `PUT /api/inventory/counts/{id}/lines`, and post differences with `POST /api/inventory/counts/{id}/post` (`CountPostingTests.cs`). A counted quantity below zero is refused with `400 inventory.posting_invalid` on create and on line replace; zero is a valid count (PR #314, `StockPostingTests.cs`).
2. Read or update negative-stock policy with `GET /api/inventory/settings` and `PUT /api/inventory/settings` (`{ "allowNegativeStock": false }`).
3. List counts with `GET /api/inventory/counts` (`inventory.read`). Filter by `status` (`draft` or `posted`), `warehouseId`, and `from`/`to` (the day the count was started, by the company's time zone). Newest first, at most 500.
4. Read one count with `GET /api/inventory/counts/{id}`. After posting, each line shows `expectedQuantity` and `difference` (counted minus expected).
   The server keeps each line's book quantity from the moment the product is first on the draft. Posting answers `409 inventory.count_moved` when the stock has changed since or no quantity was kept, until the line is sent again with `recounted: true`. `version` (`?version=` on the line replace, `version` in the post body) refuses a change made on a stale read: `409 inventory.count_stale` (`StockPostingService.AdjustAsync`, `InventoryService.SetCountLinesAsync`, `CountMovedTests.cs`).
5. A line for a service product is refused when the count is posted: `400 inventory.product_not_stocked`, pointer `/lines/{i}/productId`. Create and line replace still accept it. Nothing is posted and the count stays a draft (`StockPostingService.AdjustAsync`, `CountPostingTests.cs`, PR #446).

### 3. Add or change a warehouse (UI)

Role needed: `inventory.write` (`Admin` or `Warehouse`).

1. Open **Warehouse > Warehouses** (az **Anbar > Anbarlar**).
2. Press **Create**, or open a row. The title is "New warehouse" or "Warehouse {code}".
3. Enter **Code** (at most 32 characters) and **Name** (at most 200). Tick **Inactive** to retire a warehouse. Press **Save** (`inventory/WarehouseForm.tsx`).
4. If another save of the same warehouse happens at the same moment, one succeeds and the other gets `409 inventory.warehouse_stale`; reload and try again (PR #426, `InventoryWriteRaceTests.cs`).

### 4. Count stock (UI)

Role needed: `inventory.read` to see, `inventory.write` to save and post. Merged in PR #274.

1. Open **Warehouse > Stocktaking** (az **Anbar > İnventarizasiya**). The list shows date, warehouse, number of lines and status. **Period** and **Filter** (status, warehouse) narrow it.
2. Press **Create**. The form is titled "New stock count". Choose an active warehouse. It cannot change after the count is created.
3. Add lines: **Product** and **Counted quantity** (zero or more, at most 4 decimals). Press **Save** to keep a draft.
4. Press **Post** or **Post and close** and confirm. Unsaved changes are saved first. Stock is adjusted to the counted quantities. If the stock of a product changed after it was counted, posting is refused, the line is marked and offers **Counted again** (`CountMovedTests.cs`). A count with a service product is refused and stays a draft; remove that line (the product picker still offers services, `inventory/CountForm.tsx`, PR #446).
5. Result: the posted count is read-only and shows **Expected** and **Difference** per line. A count cannot be posted from the list.

**Retrying a new count (PR #439, GH #279).** If the answer to the first **Save** is lost, pressing **Save** again does not make a second draft:

1. The screen sends an `Idempotency-Key` with `POST /api/inventory/counts`.
2. Pressing **Save** again with the same warehouse and lines returns the same draft. No second draft is made.
3. If you change the warehouse or a line first, the screen uses a new key, so a new draft is made.
4. An API client gets the same behaviour only if it sends the header.
5. To test: DevTools → Console, send the same `POST /api/inventory/counts` twice with one `Idempotency-Key` and the `X-XSRF-TOKEN` header (built as in the Idempotency-Key test below); without that header the request fails with `400`. **Expected:** the same `id` twice, `Idempotent-Replay: true` on the second.

### 5. Receive, issue or transfer stock (UI)

Role needed: `inventory.write` and `inventory.read` (`Admin` or `Warehouse`). The menu shows these three items only to members with both. Merged in PR #338.

1. Open **Warehouse > Goods receipt** (az **Anbar > Mədaxil**), **Goods issue** (**Məxaric**) or **Warehouse transfer** (**Anbarlar arası yerdəyişmə**). Its journal opens. Press **Create**.
2. Choose the **Warehouse**. A transfer has **From warehouse** and **To warehouse**, which must differ. Only active warehouses are offered.
3. On each line choose a **Product** (goods only; services are not offered, PR #346) and a **Quantity** (above zero, at most 4 decimals). **Add line** adds more. A receipt also asks **Unit cost without VAT**, in the company's base currency. An issue or transfer uses the average cost of the source warehouse.
4. Press **Post** and confirm. There is no draft, and a posted document cannot be changed or cancelled.
5. Result: "Posted", with the document's number and date; it is listed in its own journal (**Goods receipt**, **Goods issue** or **Warehouse transfer**). Stock changes at once; see **Warehouse > Stock movements**. A receipt or issue then reaches the ledger in the background (receipt: debit inventory, credit goods received not invoiced; issue: debit cost of goods sold, credit inventory). A posted stock count books each difference (surplus: debit inventory, credit `stock_count_gain`; shortage: debit `stock_count_loss`, credit inventory). A transfer does not post to the ledger (`PostingRules.For(StockMoved)`).
6. **Create** starts the next document. If the server gives no clear answer, press **Post** again: the form cannot post the same document twice.

## How to test it in the UI (receipt, issue, transfer, PR #338)

These steps are written from the code and have not been clicked through.

1. Start the demo stack (`scripts/local-up.sh --seed`) and sign in as `admin@demo.example.com` / `Demo!Passw0rd#1`.
2. **Warehouse > Goods receipt**, **Create**: choose **Main warehouse**, a product, quantity `10`, unit cost `5`, **Post**, confirm. **Expected:** "Posted."
3. **Warehouse > Goods issue**, **Create**: the same warehouse and product, quantity `2`, **Post**, confirm. **Expected:** "Posted."
4. **Warehouse > Stock movements**. **Expected:** a receipt and an issue.
5. **Goods issue**, **Create**, with a quantity larger than the stock, while negative stock is not allowed. **Expected:** "The document was not posted:" with the product, available and requested quantity.
6. **Warehouse > Warehouses** > **Create**, code `SECOND`, name `Second store`, **Save**.
7. **Warehouse > Warehouse transfer**, **Create**: **From warehouse** **Main warehouse**, **To warehouse** **Second store**, the same product, quantity `3`, **Post**, confirm. **Expected:** "Posted."
8. **Warehouse > Stock movements**. **Expected:** two transfer rows, `3` out of **Main warehouse** and `3` into **Second store**.

## How to test it in the UI (warehouses and stocktaking, PR #274)

These steps are written from the code and have not been clicked through.

1. Start the demo stack (`scripts/local-up.sh --seed`) and sign in as `admin@demo.example.com` / `Demo!Passw0rd#1`.
2. **Warehouse > Warehouses** > **Create**, code `TEST`, name `Test store`, **Save**. **Expected:** it appears in the list.
3. **Warehouse > Stocktaking** > **Create**. Choose **Main warehouse**, choose a product, enter counted quantity `5`, **Save**. **Expected:** "Saved." and a note that the difference is worked out on posting.
4. **Post**, **Continue**. **Expected:** the count is **Posted** and each line shows **Expected** and **Difference**.
5. **Warehouse > Stock movements**. **Expected:** an adjustment for the difference, if it is not zero.

## How to test it in the UI (`Idempotency-Key`, PR #151)

1. Start the demo stack (`scripts/local-up.sh --seed`), open `http://localhost:8080/Account/Login` in Chrome, Edge, or Firefox, and sign in as `admin@demo.example.com` / `Demo!Passw0rd#1`.
2. Open DevTools → **Console** on the SPA screen and send the same stock receipt twice with one `Idempotency-Key`:
   ```js
   const xsrf = document.cookie.split('; ').find(c => c.startsWith('XSRF-TOKEN='))?.split('=')[1];
   const warehouse = (await (await fetch('/api/inventory/warehouses')).json())[0].id;
   const product = (await (await fetch('/api/metadata/records/product')).json()).items.find(p => p.data.kind === 'goods').id;
   const before = await (await fetch(`/api/inventory/balances?warehouseId=${warehouse}&productId=${product}`)).json();
   const body = JSON.stringify({ warehouseId: warehouse, lines: [{ productId: product, quantity: '3', unitCost: '12.50' }] });
   const headers = { 'Content-Type': 'application/json', 'X-XSRF-TOKEN': xsrf, 'Idempotency-Key': 'ui-demo-rcpt-1' };
   const r1 = await fetch('/api/inventory/receipts', { method: 'POST', headers, body });
   const r2 = await fetch('/api/inventory/receipts', { method: 'POST', headers, body });
   const after = await (await fetch(`/api/inventory/balances?warehouseId=${warehouse}&productId=${product}`)).json();
   console.log('first:', r1.status, r1.headers.get('Idempotent-Replay'), (await r1.json()).documentId);
   console.log('second:', r2.status, r2.headers.get('Idempotent-Replay'), (await r2.json()).documentId);
   console.log('quantity before -> after:', before.quantity, '->', after.quantity);
   ```
3. **Expected result:** both responses return `201` with the same `documentId`, `r2` has `Idempotent-Replay: "true"`, and `quantity` increases by `3` once (not `6`).

## Download the list as CSV or XLSX (PR #287; buttons: PR #297)

1. Call `GET /api/inventory/{warehouses,movements,counts}/export` (`inventory.read`) with the list's filters and `format=csv` or `format=xlsx`.
2. You also need `reporting.export` (starter roles: Admin and Accountant).
3. Result: each call returns one file for one list and writes its own audit entry. 100,000 rows or more answers `413 reporting.export_too_large`.

On screen: the **CSV** and **XLSX** buttons of **Warehouses**, **Stocktaking** (period, status, warehouse) and **Stock movements** (period, warehouse) (`components/ListExportLinks.tsx`). How to test: sign in as Admin, open one of these lists, press **CSV**; expected: a file downloads. A Sales or Warehouse user sees no buttons. Details: [API appendix](../user/en/api-appendix.md#download-lists-csv--xlsx). Tests: `tests/ErpCore.IntegrationTests/Reporting/ListExportTests.cs`.

## Not enough stock: the message (PR #295, PR #301)

1. The API answers `409 inventory.insufficient_stock` with `productId`, `productCode`, `productName`, `available` and `requested` (`StockPostingService.cs`). Its `title` is English and names the product by code and name.
2. The web app shows the refusal in the chosen language (az, en, uk), with quantities in the company display format, in the sales journal, the invoice form, the stock count and the receipt, issue and transfer forms (`i18n/useProblemTitle.ts`).
3. How to test it: post a sales invoice for more than the warehouse holds. Expected: the document is not posted and the message names the product, the available and the requested quantity.

## Posting the same source key, and lost races

- One `sourceKey` posts once per company, whatever the warehouse. A second posting waits for the first; if the first commits, the second gets `409 inventory.already_posted`; if it rolls back, the second posts (`StockPostingService.cs`, `StockPostingTests.cs`, PR #422).
- A `sourceKey` that starts with `sales:` (sales documents) or `inventory:` (documents the system posts itself, such as a stock count) is reserved: a receipt, an issue or a transfer sent with one gets `422 inventory.source_key_reserved` and posts nothing.
- Two first saves of the inventory settings at once: one gets `409 inventory.write_contended`; try again (PR #426, `InventoryWriteRaceTests.cs`).

## Document numbers and warnings (PR #842)

1. A posted receipt, issue, transfer or count takes a number per company, kind and year: `MD/2026/0001`, `MX/2026/0001`, `YR/2026/0001`, `IV/2026/0001` (`StockDocument.cs`).
2. A count takes its number even when nothing differs. A draft count has none. A refused or failed posting uses up no number. A replayed `Idempotency-Key` answers the same number (`StockPostingService.cs`, `StockDocumentTests.cs`).
3. The document date is the date of posting in the company's time zone.
4. `warnings` does not stop the posting. `unit_cost_zero`: a receipt line has unit cost 0. `issue_cost_zero`: an issued or moved line cost 0 (`StockDocumentService.cs`). A count answer has no warnings.
5. The database refuses to delete a posted document header, or to change its number, date, kind, status or warehouses, for every role (migration `20261222000001_AddStockDocuments.cs`).
6. Documents posted before the update get a header without a number. They stay unnumbered. Sales invoices get no stock document.

### How to test it in the UI

1. Sign in as Admin on the demo stack. Open **Warehouse > Goods receipt**. **Expected:** the journal, with **Number**, **Date**, **Warehouse**, **Lines** and **Comment**.
2. Press **Create**. Choose a warehouse and a product, enter quantity `1` and unit cost `0`, press **Post**, then **Yes**. **Expected:** a number like `MD/2026/0001` in the title and the **Number** field, today's date in the company's time zone, and a warning that the unit cost is 0.
3. Press **Close**. **Expected:** the journal shows the document with the mark "cost 0".
4. Click its number. **Expected:** a read-only document with unit cost, total cost and the same warning.

This receipt changes the demo stock and the average cost.

### How to test it with the API

1. Start the demo stack and sign in as Admin, as in the `Idempotency-Key` test above.
2. In DevTools → **Console**, run:
   ```js
   const xsrf = document.cookie.split('; ').find(c => c.startsWith('XSRF-TOKEN='))?.split('=')[1];
   const warehouse = (await (await fetch('/api/inventory/warehouses')).json())[0].id;
   const product = (await (await fetch('/api/metadata/records/product')).json()).items.find(p => p.data.kind === 'goods').id;
   const r = await fetch('/api/inventory/receipts', { method: 'POST', headers: { 'Content-Type': 'application/json', 'X-XSRF-TOKEN': xsrf },
     body: JSON.stringify({ warehouseId: warehouse, lines: [{ productId: product, quantity: '1', unitCost: '0' }] }) });
   console.log(await r.json());
   ```
3. **Expected:** `201`, a `number` like `MD/2026/0001` (the next free one), today's `documentDate` by the company's time zone, `status: "posted"`, `warnings: ["unit_cost_zero"]`. This receipt changes the demo stock and the average cost.

## Limits and known gaps

- **Receipts, issues and transfers on screen:** no saved drafts, no comment field on the new form, and no copy, print or deletion mark. Closing a document resets the journal's filters and page (GH #863). Inventory settings are on **Settings > Warehouse settings** ([identity.md](identity.md), PR #285). The count form refuses a negative counted quantity, but the server accepts one (GH #273).
- **Ledger posting:** transfers are not posted, on purpose: they net to zero inside the one inventory account. Count differences are posted; counts posted before that are never booked (GH #42). Service products accepted in stock counts is GH #44.
- **Idempotency follow-ups:** payload fingerprinting, transient refusal replay, and endpoint path normalisation are tracked in GH #147; PostgreSQL TCP keepalives in deploy are tracked in GH #148.
