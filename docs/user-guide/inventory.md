# Inventory

## What it is for

The Inventory module (`src/Modules/Inventory/`) manages warehouses, append-only stock movements (`receipt`, `issue`, `transfer`, and `count_adjustment`), moving-average product balances per warehouse, physical stock counts, and company inventory settings (`allowNegativeStock`). Every quantity and unit cost on the wire is a decimal string (`InventoryEndpoints.cs`, `StockMovementAppendOnlyTests.cs`).

## Feature status

| Feature | Status | Evidence |
|---|---|---|
| Transactional `Idempotency-Key` on `POST /api/inventory/receipts`, `POST /api/inventory/issues`, and `POST /api/inventory/transfers` | DONE | `src/Kernel/ErpCore.Infrastructure/Idempotency/IdempotencyFilter.cs`, `IdempotencyStore.cs`, `IdempotencyRecorder.cs`, `src/Modules/Inventory/ErpCore.Modules.Inventory/Endpoints/InventoryEndpoints.cs`, `Infrastructure/StockPostingService.cs`; `IdempotencyRouteTests.cs`, `IdempotencyConstraintTests.cs`, `IdempotencyLockReleaseTests.cs` (PR #151, GH #128) |
| Warehouses (`GET/POST/PUT /api/inventory/warehouses`) | DONE | `InventoryEndpoints.cs` (`StockPostingTests.cs`); screen: **Warehouses** in the Warehouse section lists, creates and edits them (`inventory/Warehouses.tsx`, `WarehouseForm.tsx`; PR #274) |
| Stock receipts, issues, transfers, balances, and movements (`/api/inventory/{receipts,issues,transfers,balances,movements}`) | DONE (drafts: next row) | `InventoryEndpoints.cs` (`StockPostingTests.cs`, `StockConcurrencyTests.cs`, `StockMovedOutboxTests.cs`). On screen: **Warehouse > Goods receipt**, **Goods issue**, **Warehouse transfer** (`inventory/StockPostingForm.tsx`, `posting.test.tsx`, PR #338); balances in **Reports**; read-only **Stock movements** (PR #243) |
| Goods receipt and warehouse transfer drafts (`/api/inventory/documents/drafts`) | DONE (server and screen; not checked in a browser; no draft of a goods issue) | `InventoryEndpoints.cs` (`MapDrafts`), `StockDocumentService.Drafts.cs`, migration `AddStockDocumentDrafts`; `StockDraftTests.cs` (PR #1632). On screen: `inventory/StockPostingForm.tsx`, `inventory/useStockDraft.ts`, `journal/StockDocumentsJournal.tsx`, `stockDraft.test.tsx` (PR #1635); [workflow](#save-a-receipt-or-a-transfer-and-post-it-later) |
| Cancel a wrong posted goods receipt (`POST /api/inventory/receipts/{id}/cancel`) | DONE (server and screen; not checked in a browser) | UI: **Cancel document** on a posted receipt (`inventory/CancelReceipt.tsx`, `cancelReceipt.test.tsx`); `ReceiptCancelTests.cs`, `CancelReceiptCostingTests.cs`; [details](#8-cancel-a-wrong-goods-receipt-ui) |
| Document numbers, company document date and zero-cost warnings (receipt `MD`, issue `MX`, transfer `YR`, count `IV`) | DONE (server and screen) | `Domain/StockDocument.cs`, `Infrastructure/StockDocumentService.cs`, `StockPostingService.cs`, `Endpoints/InventoryWire.cs`; `StockDocumentTests.cs`, `StockDocumentMigrationTests.cs` (PR #842) |
| Stock document journals and posted view | DONE (drafts of receipts and transfers stand above the posted documents; no copy; only a draft can be marked for deletion; the journals have no print; a posted goods receipt or transfer has **Print**, a goods issue has none) | `GET /api/inventory/documents`, `/documents/{id}` (`inventory.read`); `journal/StockDocumentsJournal.tsx`, `inventory/StockDocumentView.tsx`; `StockDocumentReadTests.cs`, `StockDocuments.test.tsx` |
| Stock counts (`POST /api/inventory/counts`, `PUT /api/inventory/counts/{id}/lines`, `POST /api/inventory/counts/{id}/post`) | DONE | `InventoryEndpoints.cs` (`CountPostingTests.cs`); screen: **Warehouse > Stocktaking** (`inventory/CountForm.tsx`; PR #274). Count differences post to the ledger (GH #42). Before posting, the screen names unposted invoices and returns that hold a counted product (`POST /api/inventory/counts/unposted-documents`, `CountUnpostedTests.cs`) |
| Stock count list and read (`GET /api/inventory/counts`, `GET /api/inventory/counts/{id}`) | DONE | `InventoryEndpoints.cs`, `InventoryService.cs`, `CountReadTests.cs` (PR #252); screen: `journal/CountsJournal.tsx` (PR #274) |
| Inventory settings (`GET/PUT /api/inventory/settings`) | DONE | UI: **Settings > Warehouse settings** (`settings/InventoryTab.tsx`, PR #285); API in `InventoryEndpoints.cs` (`InventoryPermissions.SettingsManage`) |
| Transfers sent and then received (goods on the way) | DONE | UI: the switch in **Settings > Warehouse settings** (`settings/InventoryTab.tsx`); **Warehouse > Goods on the way** (`inventory/GoodsOnTheWay.tsx`), `TransferView.tsx`, `TransferReceive.tsx`, `TransferQuestions.tsx`, `TransferConfirmReturn.tsx`, `TransferPrint.tsx`, `CountTransfers.tsx`; tests `transferScreens.test.tsx`, `transferActions.test.tsx`, `settings.test.tsx`, `TransferReceiptTests.cs`; API in `InventoryEndpoints.cs` (PR #1274, PR #1282) |
| Report of transfer differences and losses | DONE (not checked in a browser) | UI: **Warehouse > Transfer differences and losses** (`inventory/TransferDifferences.tsx`, `transferDifferences.test.tsx`); API: `GET /api/inventory/transfer-differences` and `…/export` (`TransferDifferencesReportTests.cs`); [details](#transfer-differences-and-losses) |
| Stock by series (series, shade, size) | DONE | UI: the switch in **Settings > Company > Warehouse settings** (`settings/InventoryTab.tsx`); **Kept by series** and the series list on the product card (`series/CardSeries.tsx`); the **Series** field on document lines (`series/SeriesField.tsx`, `documents/DocumentLines.tsx`, `documents/InvoiceFromOrderDialog.tsx`, `inventory/StockPostingForm.tsx`, `inventory/CountForm.tsx`); tests `seriesSwitch.test.tsx`, `productCard.test.tsx`, `receiptSeries.test.tsx`, `countSeries.test.tsx`, `saleSeries.test.tsx`, `postedSeries.test.tsx`. Server: `StockPostingService.Characteristics.cs`, `InventoryService.cs`, `ProductCharacteristicEndpoints.cs`, `OpeningStockTemplate.cs`; `CharacteristicSwitchTests.cs`, `StockCharacteristicTests.cs`, `StockCountCharacteristicTests.cs` (PR #1275, PR #1294) |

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

#### Save a receipt or a transfer and post it later

Role needed: `inventory.write` (`Admin` or `Warehouse`) to save, post and mark; `inventory.read` to list and open.

On screen:

1. Open **Warehouse > Goods receipt** or **Warehouse transfer** and press **Create**. Choose the warehouse, then press **Save** (az **Yadda saxla**) or Ctrl+S. Result: "Saved. Not in stock yet."
2. The draft stands first in that journal, marked **Draft**, without a number. Open it to go on.
3. **Post** saves what is on screen and then posts. Result: a numbered document, and stock changes.
4. **Mark for deletion** sets a draft aside; **Unmark** brings it back.
5. The draft keeps its **Employee**. It opens with the name it was saved with, also for a colleague. It changes if you choose another name, or if that name was switched off or refused by the server (PR #1678; `employees/useEmployeeChoice.ts`, `inventory/StockPostingForm.tsx`, test `inventory/stockDraft.test.tsx`).

Limit: a member without `identity.employees.read` sends no name, so the server puts their own on a draft they save (`useEmployeeChoice.ts`, `EmployeeStamp.cs`).

How to test the employee on a draft (PR #1678; not tried in a browser):

1. Sign in as `Admin`. In **Settings > Employees**, add two employees for all shops: `Test A` and `Test B`.
2. Open **Warehouse > Goods receipt** and press **Create**. Choose the warehouse and one product, choose **Employee** `Test B`, press **Save**, then close the window.
3. Press **Create** again, choose **Employee** `Test A`, then close this form without saving. The device now remembers `Test A`.
4. Open the saved draft from the journal. **Expected:** **Employee** is `Test B`.
5. Change the quantity, press **Save**, close and open it again. **Expected:** still `Test B`.

How to test it in the UI: [stock documents](../user/en/stock-documents.md#save-a-receipt-or-a-transfer-and-post-it-later).

Through the API:

1. Save with `POST /api/inventory/documents/drafts`: `{ "kind": "receipt", "warehouseId": "<guid>", "lines": [{ "productId": "<guid>" }] }`. Result: `201` with the draft. It has no number and stock does not change.
2. Find it with `GET /api/inventory/documents/drafts` (filters `kind`, `warehouseId`).
3. Change it with `PUT /api/inventory/documents/drafts/{id}`: the whole draft again, with the `version` you read. If someone else saved first: `409 inventory.draft_stale`.
4. Post with `POST /api/inventory/documents/drafts/{id}/post` and `{ "version": <n> }`. Result: a numbered receipt or transfer with the same `id`, and stock changes. If something is missing, every unfinished line is named at once.
5. To set it aside, `POST …/{id}/mark-for-deletion`. It stays in the list and is not posted until `…/unmark-for-deletion`. There is no route that deletes it.

Fields, refusals and cost rights: [API appendix](../user/en/api-appendix.md). Source: `StockDocumentService.Drafts.cs`; tests: `StockDraftTests.cs`.

### 2. Run a physical stock count and manage negative-stock policy (API)

Role needed: `inventory.write` for stock counts; `inventory.settings.manage` (`Admin` or `Accountant`) for settings.

1. Start a draft count with `POST /api/inventory/counts` (`{ "warehouseId": "<guid>", "lines": [{ "productId": "<guid>", "countedQuantity": "8" }] }`), update lines if needed with `PUT /api/inventory/counts/{id}/lines`, and post differences with `POST /api/inventory/counts/{id}/post` (`CountPostingTests.cs`). A counted quantity below zero is refused with `400 inventory.posting_invalid` on create and on line replace; zero is a valid count (PR #314, `StockPostingTests.cs`). A new count that names an unknown or switched-off warehouse is refused with `404 inventory.warehouse_not_found`, pointer `/warehouseId`: "This warehouse was not found or is switched off. Choose another." (`InventoryService.cs`, `ForeignIdTests.cs`, PR #1519).
2. Read or update negative-stock policy with `GET /api/inventory/settings` and `PUT /api/inventory/settings` (`{ "allowNegativeStock": false }`).
3. List counts with `GET /api/inventory/counts` (`inventory.read`). Filter by `status` (`draft` or `posted`), `warehouseId`, and `from`/`to` (the day the count was started, by the company's time zone). Newest first, at most 500.
4. Read one count with `GET /api/inventory/counts/{id}`. After posting, each line shows `expectedQuantity` and `difference` (counted minus expected).
   The server keeps each line's book quantity from the moment the product is first on the draft. Posting answers `409 inventory.count_moved` when the stock has changed since or no quantity was kept, until the line is sent again with `recounted: true`. `version` (`?version=` on the line replace, `version` in the post body) refuses a change made on a stale read: `409 inventory.count_stale` (`StockPostingService.AdjustAsync`, `InventoryService.SetCountLinesAsync`, `CountMovedTests.cs`).
5. A line for a service product is refused when the count is posted: `400 inventory.product_not_stocked`, pointer `/lines/{i}/productId`. Create and line replace still accept it. Nothing is posted and the count stays a draft (`StockPostingService.AdjustAsync`, `CountPostingTests.cs`, PR #446).

### 3. Add or change a warehouse (UI)

Role needed: `inventory.write` (`Admin` or `Warehouse`).

1. Open **Warehouse > Warehouses** (az **Anbar > Anbarlar**).
2. Press **Create**, or open a row. The title is "New warehouse" or "Warehouse {code}".
3. Enter **Code** (at most 32 characters) and **Name** (at most 200). A new warehouse may leave **Code** empty: the program gives it, unless the company's warehouse code rule is off. Clear **Active** to retire a warehouse. Press **Save** (`inventory/WarehouseForm.tsx`).
4. If another save of the same warehouse happens at the same moment, one succeeds and the other gets `409 inventory.warehouse_stale`; reload and try again (PR #426, `InventoryWriteRaceTests.cs`).

### 4. Count stock (UI)

Role needed: `inventory.read` to see, `inventory.write` to save and post. Merged in PR #274.

1. Open **Warehouse > Stocktaking** (az **Anbar > İnventarizasiya**). The list shows date, warehouse, number of lines and status. **Period** and **Filter** (status, warehouse) narrow it.
2. Press **Create**. The form is titled "New stock count". Choose an active warehouse. It cannot change after the count is created.
3. Add lines: **Product** and **Counted quantity** (zero or more, at most 4 decimals). Press **Save** to keep a draft.
4. Press **Post** or **Post and close** and confirm. Unsaved changes are saved first. Stock is adjusted to the counted quantities. If the stock of a product changed after it was counted, posting is refused, the line is marked and offers **Counted again** (`CountMovedTests.cs`). If the warehouse was switched off meanwhile, posting is refused and the message says to switch it on under **Warehouses** (`inventory/postedPrint.test.tsx`). A count with a service product is refused and stays a draft; remove that line (the product picker still offers services, `inventory/CountForm.tsx`, PR #446).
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
4. Press **Post** and confirm. A posted document cannot be changed. A receipt or a transfer can also be saved first and posted later ([below](#save-a-receipt-or-a-transfer-and-post-it-later)); a goods issue cannot. A posted goods receipt can be cancelled ([workflow 8](#8-cancel-a-wrong-goods-receipt-ui)); a goods issue or a warehouse transfer cannot.
5. Result: "Posted", with the document's number and date; it is listed in its own journal (**Goods receipt**, **Goods issue** or **Warehouse transfer**). Stock changes at once; see **Warehouse > Stock movements**. A receipt or issue then reaches the ledger in the background (receipt: debit inventory, credit goods received not invoiced; issue: debit cost of goods sold, credit inventory). A posted stock count books each difference (surplus: debit inventory, credit `stock_count_gain`; shortage: debit `stock_count_loss`, credit inventory). A transfer does not post to the ledger (`PostingRules.For(StockMoved)`).
6. **Create** starts the next document. If the server gives no clear answer, press **Post** again: the form cannot post the same document twice.

### 6. Receive a transfer that was sent (UI)

The goods are on the way only while **Receiving must be confirmed** is on ([two steps](#transfers-in-two-steps-send-then-receive)). Role needed: `inventory.read` to see, `inventory.transfer.receive` to receive (`Admin`, `Warehouse`, `Sales`, `Shop manager`, `StarterRoles.cs`).

1. Open **Warehouse > Goods on the way** (`navigation.ts`, `GoodsOnTheWay.tsx`). Result: transfers sent and not closed; a number beside the menu item (`OnTheWayCount.tsx`).
2. Open a transfer. Press **Receive** if the form is not there yet (`TransferView.tsx`).
3. Check **Arrived** on each line. For a line that differs, choose a reason (`TransferReceive.tsx`, `receiveForm.ts`).
4. Press **Receive** or **Receive with difference** (`POST /api/inventory/documents/{id}/receipts`). Result: what arrived comes into the target warehouse; the rest stays on the way or goes back.

The sender's steps are on the same document: **Receive returned goods** (`inventory.transfer.receive`), **Return to sender** (`inventory.write`: `Admin`, `Warehouse`) and **Write off** (`inventory.transfer.writeoff`: `Admin`), for the sending warehouse (`TransferView.tsx`, `TransferQuestions.tsx`, `TransferConfirmReturn.tsx`). A write-off books Dr 701 / Cr 205 (`PostingRules.cs`). User page: [goods on the way](../user/en/goods-on-the-way.md).

### 7. Keep stock by series

Role needed: the switch on screen is for `Admin` (`inventory.settings.manage`; `Accountant` has the permission but no menu item opens the page, [settings](../user/en/settings.md)). Marking a product needs `catalog.write` (`Admin`, `Accountant`, `Warehouse` in `StarterRoles.cs`). Each document needs its usual permission.

1. Open **Settings > Company > Warehouse settings**. Under **Series** tick **Stock by series** and press **Save** (`settings/InventoryTab.tsx`). Result: goods product cards offer **Kept by series**.
2. Save other changes to the product card first. Then tick **Kept by series**. It is saved at once (`series/CardSeries.tsx`). Result: the card lists the product's series and what each holds. Services are refused.
3. On a **Goods receipt** or opening stock line, choose a series in the **Series** field, or type a new name (`inventory/StockPostingForm.tsx`, `series/SeriesField.tsx`).
4. On a goods issue, warehouse transfer, customer order or sales invoice line, choose a series that has stock in the warehouse. A credit note keeps the series of its invoice line.
5. In **Stocktaking**, count each series on its own line (`inventory/CountForm.tsx`).

By API: `useCharacteristics` in `PUT /api/inventory/settings`; `PUT /api/catalog/products/{id}/characteristic-tracking`; lines take `characteristicId`, and a receipt or opening stock also takes a new name in `characteristic`; `GET /api/inventory/stock/characteristics` reads stock per series (`inventory.read`).

Switching off, or unmarking a product, is refused while a series is in stock or on the way, or an unfinished order still has something to sell of one (`CharacteristicSwitchTests.cs`). Stock held before marking has no series; a count can only lower it, or move it into a series on the same count (`StockPostingService.cs`, `StockCountCharacteristicTests.cs`). Stock from an opening document can also be cancelled (`POST /api/inventory/opening-stock/{id}/cancel`, `inventory.opening`) and loaded again with series, while none of its products has been moved or counted since and its date is not in a closed period (`StockPostingService.ReverseOpeningAsync`, `OpeningStockImportService.cs`). User page: [stock by series](../user/en/series.md).

#### How to test it in the UI (stock by series, PR #1294)

1. As Admin, tick **Stock by series** in the warehouse settings and press **Save**.
2. Open a goods product and tick **Kept by series**. **Expected:** the card shows **Series**.
3. Post a **Goods receipt** with two lines of that product: 5 of series `A` and 3 of series `B`. **Expected:** the card lists `A` with 5 and `B` with 3.
4. Start a **Goods issue** from the same warehouse, choose the product and open **Series**. **Expected:** `A` and `B` with their quantities. Issue 2 of `A`. **Expected:** the card shows 3 for `A`.
5. Try to untick **Kept by series**. **Expected:** refused, with the series that still have stock.

### 8. Cancel a wrong goods receipt (UI)

Role needed: `inventory.receipt.cancel` (`Admin`; no other starter role has it, `StarterRoles.cs`). Without it the button is not shown.

1. Open **Warehouse > Goods receipt** and open the posted receipt.
2. Press **Cancel document**. Result: a window lists the goods that leave stock and, when the receipt has a supplier and you may see costs, how much less you owe them.
3. Type the **Reason** (1 to 500 characters) and press **Cancel document**.
4. Result: the receipt stays in the list, marked **Cancelled**. Open it to see who, when and why. Opposite stock movements and journal entries are written, dated **today**. A cancel is never back-dated.
5. The server refuses, and changes nothing, when: the goods are no longer all in stock; one of the products was counted in that warehouse after the receipt; the supplier's debt for it is paid, even in part; the books are closed through today. All nine refusals and the API call are on [the user guide page](../user/en/cancel-goods-receipt.md) (`StockPostingService.ReceiptCancel.cs`).

#### How to test it in the UI (cancel a goods receipt)

1. As Admin, post a goods receipt. Open it and press **Cancel document**.
2. Type a reason and confirm. **Expected:** the notice that the document was cancelled, and a **Receipt cancelled** movement in **Warehouse > Stock movements**.

## How to test it in the UI (receipt, issue, transfer, PR #338)

These steps are written from the code and have not been clicked through.

1. Start the demo stack (`scripts/local-up.sh --seed`) and sign in as `admin@demo.example.com` / `Demo!Passw0rd#1`.
2. **Warehouse > Goods receipt**, **Create**: choose **Hauptlager**, a product, quantity `10`, unit cost `5`, **Post**, confirm. **Expected:** "Posted."
3. **Warehouse > Goods issue**, **Create**: the same warehouse and product, quantity `2`, **Post**, confirm. **Expected:** "Posted."
4. **Warehouse > Stock movements**. **Expected:** a receipt and an issue.
5. **Goods issue**, **Create**, with a quantity larger than the stock, while negative stock is not allowed. **Expected:** "The document was not posted:" with the product, available and requested quantity.
6. **Warehouse > Warehouses** > **Create**, code `SECOND`, name `Second store`, **Save**.
7. **Warehouse > Warehouse transfer**, **Create**: **From warehouse** **Hauptlager**, **To warehouse** **Second store**, the same product, quantity `3`, **Post**, confirm. **Expected:** "Posted."
8. **Warehouse > Stock movements**. **Expected:** two transfer rows, `3` out of **Hauptlager** and `3` into **Second store**.
9. Post another goods receipt with **Post**. Press **Print** on the form (PR #1537). **Expected:** an A4 sheet with the new number. A goods issue posted the same way has no **Print**.

## How to test it in the UI (warehouses and stocktaking, PR #274)

These steps are written from the code and have not been clicked through.

1. Start the demo stack (`scripts/local-up.sh --seed`) and sign in as `admin@demo.example.com` / `Demo!Passw0rd#1`.
2. **Warehouse > Warehouses** > **Create**, code `TEST`, name `Test store`, **Save**. **Expected:** it appears in the list.
3. **Warehouse > Stocktaking** > **Create**. Choose **Hauptlager**, choose a product, enter counted quantity `5`, **Save**. **Expected:** "Saved." and a note that the difference is worked out on posting.
4. **Post**, **Continue**. **Expected:** the count is **Posted** and each line shows **Expected** and **Difference**.
5. **Warehouse > Stock movements**. **Expected:** an adjustment for the difference, if it is not zero.
6. Create a count for `Test store`, add a line and **Save**. In another tab, clear **Active** on `Test store` and press **Save**. Post the count (PR #1537). **Expected:** a red border on the warehouse box, and a message that names the warehouse and says to switch it on. Tick **Active**, press **Save** and post again. **Expected:** the count is **Posted**.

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

## Transfers in two steps: send, then receive

A company can require that a transfer is received: **Settings > Warehouse settings**, **Transfers**, **Receiving must be confirmed** (`inventory.settings.manage`). It is off by default. While it is on, a posted transfer is **on the way**: it is in no warehouse and cannot be sold. Turning it off leaves the transfers already on the way as they are. A warehouse with a transfer on the way cannot be deactivated.

| Action | Button | Roles | Warehouse of a limited member |
|---|---|---|---|
| Receive | **Receive** | Admin, Warehouse, Sales, Shop manager | receiving |
| Receive what was sent back | **Receive returned goods** | Admin, Warehouse, Sales, Shop manager | sending |
| Take back what never arrived | **Return to sender** | Admin, Warehouse | sending |
| Write off | **Write off** | Admin | sending |

Warehouse limits are opt-in: a member with no limit does everything their role allows in every warehouse. To let a seller receive only for their own shop, limit that seller to it.

- **Receiving:** enter what arrived on each line. A short or wrong quantity stays on the way. Damaged goods are taken into stock or sent back. Goods over what was sent are not received: note them, and the sender posts a second transfer.
- **Sending side:** goods come back, or are written off, at the cost they were sent with. These actions cannot be undone. Only **Receive returned goods** has a note field on screen (`TransferConfirmReturn.tsx`); **Return to sender** and **Write off** have none (`TransferQuestions.tsx`).
- **Reports:** goods on the way are not part of a warehouse's own quantity. The stock report shows them in their own groups: inside the total value without a warehouse filter, apart from it with one. The **Stock value** card on the home page names the part on the way.
- **Print:** a posted transfer opened from the journal has a **Print** button, whatever the setting, and **Ctrl+P** prints the same A4 sheet (`documents/usePrintSheet.ts`, `inventory/TransferPrint.tsx`). No cost. The number and `n / m` are on every page. The line count and the quantity per unit print once, under the last line. Until a receipt, return or write-off is recorded it has two signature lines, and an **Arrived** column when receiving must be confirmed. After that it says where each quantity went, with neither.
  - **Right after Post:** the form of a new transfer or goods receipt has the same **Print** button and **Ctrl+P** (`inventory/PostedPrint.tsx`). The sheet shows the stored document. There is no button after **Post and close**, or when the server answers that the document was already posted: open it from the journal (`inventory/StockPostingForm.tsx`). Tests: `postedPrint.test.tsx`.
  - **No button:** the receive and returned-goods forms have none, but Ctrl+P and the browser's print menu give the sheet there. A member limited to the receiving warehouse lands on the receive form at once (`inventory/TransferView.tsx`).
  - **Names first:** Print and Ctrl+P wait for the products, series, warehouses and company head (`inventory/useStockDocumentNames.ts`). If a product, series or warehouse read fails, the screen says so and nothing prints; pressing **Print** reads again. A failed company head read prints the sheet without it (`settings/useCompanyHead.ts`). The browser's menu print cannot be stopped: before the names are there it gives a one-sentence page (`documents/PrintNotices.tsx`). Tests: `transferActions.test.tsx`.

### How to test it in the UI

1. As Admin, turn on **Receiving must be confirmed** and save.
2. Post a transfer with two lines with **Post and close**, then open it from the journal. **Expected:** it is marked **On the way** and listed under **Warehouse > Goods on the way**.
3. Press **Print** on it. **Expected:** an empty **Arrived** column, signature lines, no cost.
4. **Receive** with one line short and the reason **Short**. **Expected:** the mark **Difference**.
5. Close the rest with **Return to sender** or **Write off**. **Expected:** **Closed**, and both steps in the history.
6. Press **Ctrl+P** on the closed transfer. **Expected:** a sheet with the history, no signature lines, no **Arrived** column, no cost.
7. Turn the setting off. Post a new transfer with **Post and close**, open it from the journal and press **Print**. **Expected:** two signature lines, no **Arrived** column.
8. In the browser's developer tools block `/api/inventory/warehouses`, open a transfer and press **Print**. **Expected:** "Not printed: the names of the products and warehouses could not be loaded…" and no print window. Unblock it and press **Print**. **Expected:** the sheet with the warehouse names.

## Transfer differences and losses

The report of what went wrong with transfers sent in two steps. It reads only. Screen: **Warehouse > Transfer differences and losses** (`inventory/TransferDifferences.tsx`). API: `GET /api/inventory/transfer-differences` and `…/export` (`InventoryEndpoints.cs`, `InventoryExportEndpoints.cs`).

- **Who:** `inventory.read` (Admin, Accountant, Cashier, Sales, Shop manager, Warehouse). Cost columns, totals and the currency need `inventory.cost.read` (Admin, Accountant, Warehouse). CSV and XLSX also need `reporting.export` (Admin, Accountant). A member limited to some warehouses sees the transfers from or to them.
- **Rows:** one for each sent line that was short or damaged at its first receipt, or was sent back or written off with no receipt. Goods noted as extra have rows of their own with no quantities. Short + damaged = taken into stock + sent back + written off + still open (`Domain/TransferDifferences.cs`).
- **Filters:** **From** and **To**, sending and receiving warehouse, product, reason (**Short**, **Damaged**, **Wrong goods**, **Extra**). The screen starts with the first day of the month to today.
- **Period:** it is the day the difference was **first recorded**. A write-off made in a later month stays under the first month (`StockDocumentService.Differences.cs`). Month-end steps: [month-end.md](../user/en/month-end.md).
- **Pages and totals:** 100 rows on screen, then **Show … more lines** (the API takes `limit` up to 200, 50 by default). The totals of written-off and still-open cost cover every row the filters match. The download has every row; more than 100,000 is `413 reporting.export_too_large`. Each download is written to the audit log.
- **Empty:** a company that never sent a transfer in two steps has no rows.

Tests: `TransferDifferencesTests.cs` (Inventory unit), `TransferDifferencesReportTests.cs`, `transferDifferences.test.tsx`.

### How to test it in the UI

1. As Admin, send a transfer in two steps and receive one line short (steps above). Open **Warehouse > Transfer differences and losses**. **Expected:** one row, the quantity under **Short** and **Still open**.
2. Choose **Write off** on the transfer, then press **Generate** on the report. **Expected:** the quantity moves to **Written off**, with **Written off on** and **Loss (cost)**.
3. Sign in as a Sales member. **Expected:** the report has no cost column and no download.

## Limits and known gaps

- A goods receipt dated before the company's start date is refused (`400 payments.before_start_date`, `StockPostingService.cs`). The start date is set under **Cash and bank > Opening money and debts** ([payments.md](payments.md), workflow 9); a company without one is not affected.
- **Series:** **Reports > Stock balances** (**Series and states**) and the product search show stock by series for each warehouse, quantity only: reserved, free and value are not kept by series (`reporting/StockReportTable.tsx`, `inventory/StockLookup.tsx`, `StockReport.test.tsx`, `StockLookup.test.tsx`). The warehouse and grand-total lines of the report carry no series or state figures. The product card adds up each series over the warehouses the member reads, and a document line shows what its warehouse has (`series/CardSeries.tsx`, `series/SeriesField.tsx`). A series is switched off, not deleted.

- **Receipts, issues and transfers on screen:** no saved draft of a goods issue, no copy, no comment field on a new transfer, and no deletion mark on a posted document. The journals have no print, and a goods issue has no sheet. Closing a document resets the journal's filters and page (GH #863). Inventory settings are on **Settings > Warehouse settings** ([identity.md](identity.md), PR #285). The count form refuses a negative counted quantity, but the server accepts one (GH #273).
- **Ledger posting:** transfers are not posted, on purpose: they net to zero inside the one inventory account. The one exception is a write-off of goods on the way (Dr 701 / Cr 205, `PostingRules.cs`). Count differences are posted; counts posted before that are never booked (GH #42). Service products accepted in stock counts is GH #44.
- **Idempotency follow-ups:** payload fingerprinting, transient refusal replay, and endpoint path normalisation are tracked in GH #147; PostgreSQL TCP keepalives in deploy are tracked in GH #148.
