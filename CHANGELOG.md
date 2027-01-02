# Changelog

Notable user-visible, operational and security changes.

## [0.1.18] - 2027-01-02

**Advances: the account that holds money taken in advance, 543, still waits for the accountant. Do not take real money in advance until the accountant says it is right.**

**Old debts and opening stock are booked against account 000, which also waits for the accountant. Do not load real company figures until the accountant has confirmed it.**

### Read before you upgrade

- **Make a backup first.** Three database migrations, applied by the upgrade itself, for the advances from the old program: the new table `payments.customer_opening_advances`; `payments.advance_applications`, changed so that an invoice can use an old advance; and `payments.order_advances`, changed so that money of an old advance can be given back. Nothing else listed here needs a migration, and there is no new `.env` key.
- **The compose files start PostgreSQL with `random_page_cost=1.1`,** the setting for a solid-state disk. The usual upgrade brings it: `up -d` makes the database container anew and the data stays in the `pgdata` volume. If your disk turns, take the setting out. If you keep your own compose file, add `-c random_page_cost=1.1` to the `command` of the `postgres` service.

### Added

- **Customers' advances from the old program,** in **Opening money and debts**: what a customer had paid before ErpCore for goods not had yet, up to 100 at once, all or none, every faulty line named. Booked on the start date, debit 000 and credit 543 in Azerbaijan; no till, bank or day total changes. For a company in Azerbaijan or Ukraine that is not a VAT payer, whose chart has an account for the role `customer_advances` (the Ukrainian template has none). API: `GET` and `POST /api/payments/opening-advances`, `POST /api/payments/opening-advances/{id}/reverse`.
- **An invoice can be paid from such an advance,** in full or in part, and the money taken back, with the right `payments.reverse`. Booked debit 543, credit 211; no money moves. What is left shows on the invoice, the customer's debt, the receivables report and beside the advance, and is never taken off a debt by itself. A member limited to some warehouses does not see these advances. API: `POST /api/payments/opening-advances/{id}/uses`; taken back by `POST /api/payments/advance-applications/{id}/reverse`. The `orderId` of an advance application can now be null.
- **Money of such an advance can be given back,** in full or in part, by cash, card or bank, with a reason: it leaves the till or the bank and counts in the day. It needs `payments.refund`, and cash also `payments.reverse`; a member limited to some warehouses is refused. Booked, in Azerbaijan, debit 543, credit 221 or 223; undoing it is the opposite. An advance given back, even in part, is not reversed until that is undone. Payment receipts and the day's entries list it as **Old advance**, and the payments export has a new last column “Opening advance id”. In a customers' debt file, the message for an amount below zero now points money paid in advance to **Customers' advances**, for a member who sees “What we owe suppliers”. API: `POST /api/payments/opening-advances/{id}/refunds`, undone by `POST /api/payments/advances/{id}/reverse`; `giveBacks` on an old advance, `openingAdvanceId` on payments and in the day total, and `givenBackOn` in `payments.opening_advance_in_use`.
- **Box and pack in the list of units** (codes `XBX` and `XPK`), on invoices, stock sheets and reports. A product file that says "qutu", "paket", "box", "pack", "кор." or "уп." loads without choosing the unit by hand.
- **Roll in the list of units** (code `XRO`), on invoices, stock sheets and reports; a product file that says "rulon", "roll", "rolka", "рул." or "рулон" loads it, and "упаков" is read as a pack. The opening stock file reads the columns "Партия" and "Серия" as series and "Себестоимость" as the unit cost without asking; while series are off, filled series rows are refused and the column is left out under **Change columns**. A purchase price column is still asked about.
- **“Kept by series” in the product file.** The column, last in the template, marks a new product; a product that is already there keeps its mark and its row says so. `yes` is refused for a service and while **Stock by series** is off. Your own yes-or-no fields in the product, customer and supplier files also take `так`/`ні`, `tak`/`nie`, `ja`/`nein` and `да`/`нет`. API: the file-only field `kept_by_series`, which the record API refuses; the warning `catalog.series_mark_unchanged`.
- **A warning for a series with no letter or digit, such as "?", in an opening stock file:** the check says how many rows have one and which. The file still loads; such batches become one series.

### Changed

- **Money on orders and check 7 of the month end count the old advances too;** check 7 reads “Money customers paid in advance on …”. `GET /api/payments/advances/held` has a new list `openingAdvances`, included in `total`. The receivables report files have a new last column “Old advance”.
- **The search box, the invoice search and the reading of today's cash in the till answer faster** in a company with much data. What a search finds does not change.
- **A closed month says which drafts can no longer be posted.** **Month end** names them under **Before closing**, with what to do for each kind, and the question before posting an invoice dated in the closed period says so before you confirm. A month that follows a closed one now reads "This month is open. Earlier days, up to …, are closed."
- **The customers and suppliers of an old-debts file load from that same file,** one card per tax ID (or name and phone). The file's errors say more: "Sənəd №" and "Qaimə №" are known, columns that are not loaded are named, and `1.250,00` and `1,250.00` are read as money. API: `repeats=true` on the check and load of a party file, codes `metadata.import_two_names`, `metadata.import_tax_id_needed` and `metadata.import_text_digits`, and the fields `sameName` and `notLoaded`.
- **File load and return windows are easier to read, above all on a phone.** The instruction for picking the row with the column names stays in view while the table is swiped, and the invoice list of a return names the searched goods first.
- **A debt file refused because the start date is in a closed period says to open the period in Settings > Company** and can be tried again without choosing the file anew.
- **Between opening stock files the screen lists what is already loaded,** with the total cost for those who see costs, and puts the last file's date in with one press; the date is never filled in by itself. Once a file is chosen, the help folds away, and so do the rows when none needs a look.
- **A refused cancel of a paid goods receipt names the payments to reverse first,** by number and date, newest first and at most 20, and a click opens **Payments to suppliers** on that day. No amounts are shown; who may not see payments to suppliers is told to ask a colleague who handles them. Reversing also needs `payments.reverse`. API: for a caller with `payments.out`, `409` `inventory.cancel_paid` adds `payments` (`id`, `number`, `date`) and `paymentCount`.
- **A large price setting document is shown a page at a time** (100 lines, 50 on a phone), with a search over its lines by name or code; **Save**, posting, **Fill** and **Change by %** still take every line, and pressing a fault opens its page. On a phone the number of lines, **Post and close** and **Save** stay at the foot of the screen.
- **A series cell in an opening stock file of a company without series is refused with both ways out:** leave the cell empty, or press **Change columns**, choose **Not loaded** for that column and press **Check**.

### Fixed

- **Saving a stock count with several faulty lines names each at once,** by row, with what to do, instead of stopping at the first; the list follows the rows on screen, after a save or a posting. The count stays blind. API: the save's refusal lists them in `lineFaults`, with `max` or `first` where it applies.
- **The search box over the lines of a stock count says “name or code”,** not “article”: it never searched the Artikul field. The search works as before.
- **A row of an opening stock file with a wrong code or series, or no series, and no cost names both, where a cost is needed and also when the book holds other series of the product,** in the check and in a refused load, not the cost only after the rest is corrected. A row whose quantity cannot be read names the missing series too.
- **A refused unit change names a draft or an open order marked for deletion as marked,** and tells a member limited to some warehouses at once that there are others outside them, to be removed by someone who can see them. Only that they exist is told. API: in the `uses` of `catalog.unit_in_use`, a kind has `unseen` and a document has `marked`.
- **The search of sales orders and sales invoices, and of their exports, takes at most 200 characters.** A longer text is refused (`400` `sales.query_invalid`) with what to do, and the search boxes of the journals and of the selection window stop there.
- **A short line of a sales invoice no longer offers stock that another line of the same goods takes,** above or below it. When nothing is left for the line, only **Delete line** is offered.
- **A credit note draft refused because of a closed period names its date and buyer,** until when the books are closed, and what to do. In Azerbaijani the screen and the messages say "Kredit qaiməsi".
- **A saved goods receipt keeps its date** instead of opening on today. Receipt drafts saved before the upgrade open on the day they were last saved: check the date before posting. The draft routes take `documentDate` for a receipt, `savedOn` is the draft's date, and a date in the future or before 2000 is refused.
- **Opening money and debts shows Debt, Paid and Left for each supplier;** the total is what is left. The books were right. `GET /api/payments/supplier-opening-debts` now sends `paid` and `remaining`.
- **A minus amount in a suppliers' debt file no longer names the block “What customers owe us” to a member who does not see it,** for example one without `payments.read`: the message says it cannot be entered on this screen.
- **A minus amount in a customers' debt file no longer names the block “What we owe suppliers” to a member who does not see it,** one without `inventory.cost.read` or `payments.out`: the message says to ask the administrator to enter it by hand.
- **A customer's old debt without a due date is marked Overdue** after its document date, as the home page already counts it.
- **An old-debts file row whose tax ID nobody has is refused with its name too,** not the tax ID alone, for suppliers and customers.
- **The check of a customer or supplier file treats `+994 50 …` and `050 …` as one phone in its notices,** for a row without a tax ID, and names a card of the file's own role that differs only that way (API: notice `parties.own_card_phone`, and `writtenOtherwise` on the notice's `card`). Nothing is merged. The count of rows to look at says “repeated tax ID or name”, not “repeated article”.
- **The price setting list opens from the first day of the previous quarter with no end date,** so a document dated ahead, or last December's, does not drop out of it.
- **On Month end, a balance link opens the account card for that month,** not the whole history up to the month's end.
- **The audit log names more fields and actions** in English, Azerbaijani, Ukrainian and Polish: ended sessions, worker accounts, order transfers and part invoices, advances and prices allowed below the lowest price. Ended sessions are no longer shown as “Invitation revoked”; the filter's “Revoked” option finds both.
- **After a price document is refused because its date is past, the company's date is read again,** so “Change to today” sets the new day. A window left open over midnight set yesterday.
- **The till question and the count after a lost answer.** Paying a supplier, another sum reads the tills again and asks when the till does not hold it; the same payment again is still sent without asking, and its confirmation shows no “Left in the till”. The owner's money window reads the tills again when closed, and the phone's Back on it closes that window only, not the till count under it.
- **A member without `inventory.cost.read` no longer decides for the company that a renamed cost price type's column in a price file is something else,** which made later files leave those costs out. A choice saved before the upgrade stays until someone changes the column.
- **A price file over one document says how to split it.** The limits stay: 20,000 prices and 20 price types. The load names the file’s prices, rows and price columns and what one file may hold, by rows or by price columns, together with any faulty rows. API: over these limits `POST /api/catalog/price-setting/import` answers `422` `catalog.price_file.too_large` with `size`, in place of `catalog.price_setting.invalid`; `size` also comes with `metadata.import_rows_invalid`.
- **The price template of a large catalogue comes in parts,** each as large as one load takes with every price filled; before, a template of 6,000 products was refused when loaded. API: `part` on `GET /api/catalog/price-setting/file` and the new `GET /api/catalog/price-setting/file/parts`.
- **A refused price file shows each bad row with the product’s code and name, and each fault with the column’s header.** API: the refusal’s rows carry `productCode`, `productName` and `header`.
- **One warehouse's opening stock loads in several files without false questions.** “In the book, not in the file” leaves out goods that came only from opening stock of the file's own date, and “I counted again” is asked only for opening stock of the same series, or entered without a series. A later file only adds: a wrong product or series of an earlier file of the same date is neither listed nor asked about, so cancel that document before loading the corrected file. API: `priorOpening` is no longer sent for a new series of a product opened only under other series.
- **A batch column left out of an opening stock file while series were off is asked about again** once they are on, instead of its batches being dropped with no message. While series are off, a leave-out is remembered only for a column known to be something else. A leave-out saved before the upgrade stays until the column is set under **Change columns**.
- **The screen waits up to five minutes for the load of an opening stock file,** not 30 seconds, so a large file on a busy server is not given up while it loads. Checking the file and posting keep 30 seconds. The upgrade does not change a reverse proxy in front of the program: give it a five-minute wait too (nginx: `proxy_read_timeout 300s;`), or it may still end the wait sooner.
- **The screen waits up to five minutes for the load of a debt file too,** for customers and suppliers, not 30 seconds. Checking the file keeps 30 seconds. A reverse proxy in front needs the same five-minute wait.
- **The series field of a document says what it finds and takes:** the list says when it has nothing for a typed series and ignores spaces and dashes (`2608 141` finds `P2608-141`); the one series left by what is typed is taken by Enter or Tab; the list opens upward when there is no room below and keeps clear of the pinned Save bar and a phone's keyboard; a series another line takes names that line and, where goods go out, one holding less than the line asks for is dimmed; what is left of the chosen series stays under the field (never in a stock count); with no warehouse the list says why it shows no quantities; the windows that send goods for an order and invoice it number their rows.
- **A stock count reads the counted warehouse once** for “Add everything in the warehouse”, the check before posting and the printed count sheet, instead of every product of the company. With 9,003 products and 461 rows, measured in a browser: adding everything 5.0–5.7 s → 0.16–0.23 s, the check 4.5–6.5 s → 0.16–0.21 s. New: `GET /api/inventory/stock/goods?warehouseId=` (`inventory.read` and `catalog.read`).

### Security

- **After Log out, nothing of a sale or opening stock is kept on the device.**
- **Loading a price file also needs `catalog.read` beside `catalog.write`** (`POST /api/catalog/price-setting/import` and `/import/columns`), because a bad row names the product. Every built-in role that may load prices has both; a role of your own with `catalog.write` only is refused with `403`.

## [0.1.17] - 2027-01-01

**Advances: the account that holds money taken in advance, 543, still waits for the accountant. Do not take real money in advance until the accountant says it is right.**

**Old debts and opening stock are booked against account 000, which also waits for the accountant. Do not load real company figures until the accountant has confirmed it.**

### Read before you upgrade

- **Three new database migrations, applied by the upgrade itself:** an index on the stock movements, a tighter search path for one database function and a new table for the remembered file choices. No existing data changes. Make a backup first. No new `.env` keys. Posting stock waits while the index is built: 2 to 3 seconds for 2 million movements on our test server.
- **Some own set-ups no longer start.** Outside Development the app refuses a database login that owns a table under row-level security, is a superuser or `BYPASSRLS` role, or is a member of one of these. Point `ConnectionStrings__erpcore` at `erpcore_app`. The shipped set-up is not affected. See [what the app checks](docs/self-hosting.md#database-roles-and-connection-strings).
- **Upgrading from 0.1.15 or older:** read 0.1.16 below too.
- **Going back means restoring the backup made before the upgrade.** Behind a reverse proxy, set `FORWARDED_KNOWN_NETWORK` again afterwards, or sign-in can be refused while `/health` is green. See [what is new in 0.1.17](docs/user/en/whats-new-0.1.17.md#going-back-to-0116).

### Added

- **Month end page.** **Reports > Accounting > Month end** shows the seven checks of a month, by the documents and by the journal, with the difference. The name of a check opens its report or list, and the account name opens the account card (a VAT check that adds up several accounts, as in the German chart, links each of them). Whether the month is closed shows above the table, and **Before closing** shows drafts, unfinished stock counts and what is not in the journal, with a count on each draft list link. A figure your role may not read is a dash. The money checks, 5 to 7 (`GET /api/payments/month-end`), ask `payments.read`, `payments.out` and `ledger.read`. In the first 15 days of a month it opens on the previous month, until that month is closed.
- **Suppliers load from a file**, above the supplier list, with the same template, check and result as for customers. A tax ID that belongs to the other role adds that role to the card and changes nothing else (a customer file refused such a row in 0.1.16). From an old-debts file with unknown customers or suppliers, their load opens and the debt file is checked again. API: the entity `supplier` of the record import.
- **A file with a title and a total row loads as it is** (products, customers, suppliers, prices, opening stock, old debts): the column names are looked for in the first ten rows, the rows above them and the total rows are left out and named. A subtotal with the name of a group is not recognised.
- **A file with the same columns is not asked about twice:** the choices for its columns and words are remembered for the company, per kind of file. Only a fingerprint of a column name or word is kept, never the text. A member without the cost right does not decide for others what is read as a purchase price.
- **Old debts load from the old program's own list:** a file of customers' debts or of debts to suppliers with a column the program does not know asks which is which instead of being refused. A balance column (**Saldo**) is taken for the debt only when you choose it. API: `POST /api/payments/opening-debts/import/columns` and `POST /api/payments/supplier-opening-debts/import/columns`; the check and the load take `columns`, `headerRow` and `keepTotals`.
- **A half-made sale and typed opening stock are kept on the device** and offered back after a reload or an ended session, with **Continue** and **Delete**. An entry unchanged for 30 days is removed when the app is next opened, whoever it belongs to.
- **Totals by method** of payment receipts and supplier payments for the whole chosen period, with a **Method** filter on both lists.
- **Guide pages:** [month end checks](docs/user/en/month-end-checks.md) and [moving from an old program](docs/user/en/moving-from-old-program.md).
- **API:** `GET /api/reporting/month-end`, `GET /api/payments/month-end`, `GET /api/payments/payments/totals`, `GET /api/payments/supplier-payments/totals`, two draft counts (`GET /api/sales/invoices/drafts/count`, `GET /api/inventory/documents/drafts/count`) and a `method` filter on the two payment lists (`400` `payments.method_invalid` for an unknown value). `GET /api/payments/month-end` also returns `tillsBelowZero` and `counts`. The file loads and their column looks take `headerRow` and `keepTotals`; their answers say `headerRow` and `totals`.

### Changed

- **An amount of money written `1.250` or `1,250` is not guessed.** A money box keeps the text, says what to write and saves nothing until then. The server refuses it too, with what to write instead, as a unit cost in the opening stock file, a price in the price file (also `1.125`: write `1.1250`), money taken or given back on a customer order and the opening figure of a till or the bank. API: `payments.amount_mark` and `inventory.opening_row_amount_mark` are new codes, and `catalog.price_file.price_ambiguous` covers a point as well as a comma. A money field your company added, in a product, customer or supplier file, is refused the same way (`metadata.import_amount_mark`). Quantities, percents, unit prices typed in a document and XLSX number cells are read as before. Some other money fields of the API, such as the amount of a payment, a refund or an expense, still read such a text as a fraction.
- **Saving a later closing date with work still open asks first:** **Settings > Company** lists checks with a difference, draft sales and stock documents, unfinished stock counts and documents not in the journal, and says when something could not be checked. It never refuses.
- **Goods receipt** and **Warehouse transfer** have a **Status** filter.
- **Printed reports and Month end** start with the company name, its tax number and the time of printing.
- **Shorter ways to the owner's daily work:** **Goods receipt** is under **Purchases** too; **Payments to suppliers** has **Pay** (`payments.out` and `inventory.cost.read`, not in a VAT payer company); a supplier that is not found is created from the field with its name filled in; **Today** on **Home** lists what should be in each till (`payments.out`, on a card shown with `reporting.sales` and `payments.read` to a member not limited to a shop).
- **Selling is faster:** a line short of stock says so at once, and **New sale** stands beside **Print receipt**. On a phone, one tap chooses a row and an open sale's header folds into one row.
- **Search finds words typed in any order.** Each word is looked for on its own, and all of them must be in the same field (name, code, article, tax ID or number): "boya 10" finds "Boya ağ 10 l". This holds in the product choice of a sale, the search box and the lists.
- **An invoice is found by its goods and its total:** the search of sales documents, and of the window that chooses the invoice to return, also matches the current name of a product on a line or, when the text is an amount, the exact total (`q` of `GET /api/sales/invoices`).
- **Prices and counted quantities are typed down a column:** in a price document and a stock count, **Enter** and **↓** go to the next line and **↑** to the line before. On a phone a price document shows one row per price type, and its header is shorter.
- **A new price setting document no longer has the cost list (Maya) as a column.** **Add price list** puts it back. A copied or saved document keeps its own columns.
- **A return has Post:** one confirm saves and posts, and the money-back window opens by itself when money is owed.
- **An opening stock file may name the warehouse** by code or name, and one button applies the single warehouse to every row.
- **A supplier file from an old program says more of what to do:** "Malsatanın adı" is read as the supplier's name; the customer and supplier files say that debts are not loaded from them and name **Opening money and debts**; a row written twice says to keep one; the old debts line on Home says to add customers and suppliers first.
- **The check of a customer or supplier file says more:** a row without a tax ID with the name and phone of a card of the other role names that card and says how to keep one card (nothing is merged by itself); a tax ID in a number cell is read when it has all the digits of its country, and a shorter one is refused with both counts; a **Kind** column shows what each new card will be.
- **Refusals of sales, receipts and transfers name the lines, products and documents.** On the transfer screen the general sentence still shows; the server's answer names every line.
- **The stock report's comparison with the journal is faster,** and a nightly check of the stock movements shows in `/health` as `stock_books`.
- **A cash payment to a supplier above what the till holds asks first.** A till below zero is named: its count says **Money not recorded**, and **Month end** lists it under **Before closing**.
- **A goods receipt price above the product's sale price is marked.** Nothing is blocked.
- A posted sale that still owes money has a **Take payment** button.
- The customer list under the field shows the phone number, the payment receipt of one invoice lists its goods, and the menu leaves out supplier and stock pages for users who may not change them.
- **Debt files and the start date say what to do:** a start date still to come is answered without a support code; a minus amount says to take the row out and where, if anywhere, it is entered by hand; a row with 0 is counted among the rows left out, not called empty; the first screen says your own file will do; the column table of a file load has no inner scroll.

### Fixed

- A sale paid by card or bank, or a shop's sale left on credit, stays on screen with the receipt (or the invoice), **New sale** and **Close**, as a cash sale does.
- **Give money back** starts on the way the sale was paid, an order advance included, instead of always on **Cash**.
- On a phone, a tap on a row of **Returns** opens it; a draft return opened only by tapping "—".
- The program opens in the language of the sign-up.
- A post refused because the books are closed names the invoice or the goods receipt and says what to do. The stock report's warning links to **Month end** for those who may read the journal. **Entered by** shows the name to an Accountant too, not only to an Admin.
- Cancelling a goods receipt is faster when several people do it at once.
- Two short sale lines with the same goods no longer offer the same stock twice.
- A quantity with more than 4 digits after the decimal point is refused on orders, invoices, sales from an order and returns. Before, it was priced as typed and stored rounded.
- A very large quantity, price, line total or document total is refused with its line named (`sales.amount_too_large` for amounts). A line and a document hold at most 9999999999999999.99, VAT included; a quantity and a price at most 99999999999999.9999. Also, an order saved earlier with such amounts no longer breaks the order list.
- A sales document dated after 2100-12-31 is refused (`400` `sales.date_too_far`), and a control character in a comment or a price list name is refused (`400` `sales.comment_characters`, `catalog.price_list_name_characters`). Both could answer `500` before.
- The container health check asks the port the app listens on (`ASPNETCORE_URLS`, else `ASPNETCORE_HTTP_PORTS`).
- The zero-cost warning on a stock document names the right row and the product.
- Posting a stock count lists every faulty line at once, with its row, product, series, what is wrong and what to do (API: `lineFaults`). `catalog.barcode_taken` names the product that holds the barcode (API) to a user who may read products, and says so when the product itself already has it.
- The confirmation page shows the address being confirmed, and the audit log names changes of company settings in the reader's language.
- A price document posted just after midnight takes its number's year and its past-date check from the company's time zone, not UTC.
- A sold-out sale line stays marked and named when the same press finds an empty field.
- A refused VAT rate in an import says what the file holds and which rates the company offers.
- Loading your own old-debts file no longer answers that another file is being read. When the books changed during the load and no row is wrong, the screen says that no debt was written and to press **Load** again (`409 payments.opening_file_books_changed`, before `500`).
- An opening figure of a till or the bank is shown back before it is saved, and its **Reverse** button appears by itself once the journal has the figure.
- A refused change of a product's unit (`catalog.unit_in_use`) names up to 5 documents of each kind that hold the product and says what to do (API: `uses`). They are named only with `inventory.read` or `sales.read`, within the caller's warehouses.
- The checklist bar above a screen keeps its count on one line, and a new warehouse form starts in the name box.
- On a phone the search box no longer says "(Ctrl+F)", and a sale of a company without VAT has no VAT note above the lines.

### Security

- The start-up check of the database login is stricter (see above).
- A web address inside a company name is not a link in the invitation mail.
- A web address in the seller's or the customer's name is not a link in the mail that carries an invoice.

## [0.1.16] - 2026-12-31

**Advances: the account that holds money taken in advance, 543, still waits for the accountant. Do not take real money in advance until the accountant says it is right.**

**Old debts and opening stock are booked against account 000, which also waits for the accountant. Do not load real company figures until the accountant has confirmed it.**

### Read before you upgrade

- **One new database migration, applied by the upgrade itself:** tables for till counts. Make a backup first. No new `.env` keys.
- **Upgrading from 0.1.14 or older:** read 0.1.15 below too, above all about the role `Price editor`.
- **Going back means restoring the backup made before the upgrade.** See [what is new in 0.1.16](docs/user/en/whats-new-0.1.16.md#going-back-to-0115).

### Added

- **Count the cash of a till.** **Count the drawer** is in **Day total** for anyone who may take payments, and on the **Tills** screen, which also needs the right to see money paid out (`payments.out`): type the counted sum, press **Compare**, and see whether the till is short, over or matches. No money moves and nothing is posted. Whoever counted can write the reason of a difference, once. **Counts** lists earlier counts. A member limited to shops sees every count of their own tills, whoever may see money paid out sees all, and anyone else sees their own.
- **Old debts from a file.** **Opening money and debts** loads what customers already owed, and what the company owed its suppliers, from an Excel or CSV file of up to 2,000 rows. The file is checked at once: every wrong row says what is wrong and what to do. **Load** writes all the debts or none, and shows their number and total. A customer row without a document number and date is the customer's whole debt. A supplier gets one debt: that supplier's rows are added up, and document numbers and dates are not saved.
- **A filled template for opening stock.** **Opening stock > Load from file** offers a file with a row for every active product of the kind Goods (services and products marked for deletion are left out): warehouse code, product code, name and unit are written, and the unit cost where the cost list has a price today and you may see costs. You type the quantities and any cost left empty. More than 2,000 products come in several files. With no active warehouse, the page creates **Main warehouse** (a shop) in one press.
- **A file from another program is loaded without changing it.** For products, customers, prices and opening stock, an unfamiliar column name opens a table: choose the field each column is, or **Not loaded**. For products and customers an unknown word, such as a unit, can be explained there. An opening stock file without a warehouse column takes one warehouse chosen on screen. An amount written as text with one point or comma and three digits after it is refused in the old-debts file. In an opening stock file such a cost is not refused yet: "1,250" is read as 1.25, and so is "1.250" in a price file. Write 1250, and compare the costs and prices on the check before you press Load.
- **A shopper pays only a part: the customer is chosen inside the payment window.** Under the refusal, **Choose the customer** opens the customer list, with **Create** for a new one. The typed amount stays, the window says what stays owed, and posting saves the customer, posts the sale and records the money. It is offered with `sales.write`, on an invoice not made from a customer order.
- **API:** `POST /api/payments/till-counts`, `POST /api/payments/till-counts/{id}/reason`, `GET /api/payments/till-counts`; template, check and load routes under `/api/payments/opening-debts/import` and `/api/payments/supplier-opening-debts/import`; a `columns` route for each of the other file loads. See the [API appendix](docs/user/en/api-appendix.md).

### Changed

- **Column names and short units of other programs are read** ("Malın kodu", "Adı", "Ölçü vahidi", "Alıcı", "Qalıq"; "əd", "kq", "lt", "m2"). An unknown unit is refused with what the cell holds and what can be written. A price, a debt or a barcode column is not guessed.
- **Numbers in Excel files are read as codes and tax IDs** in files of old debts, prices and opening stock. A tax ID that lost its leading zeros is found. Where a product code lost its zeros, the price or opening stock row is not loaded, and the reason names the code it may be. New products and customers with such a code or tax ID are still refused.
- **On a phone, a customer who owes opens on the debt:** the sum and the unpaid documents first, with **Take payment** and **Close** at the foot, and **Call** beside the name when there is a number.
- **On a phone, a finished sale line is one row.** A tap opens it, **✕** removes it, **Undo** puts it back, and **+ Add goods** stands under the lines.
- **A sale short of stock says so under each short line:** what is left and what is asked, with **Make it …** and **Delete line**.
- **A money window names only what is missing** and puts the cursor there. The same when a sales invoice is made from an order, and each empty quantity, cost or series of a receipt, issue, transfer or count is listed with its product.
- **The trial balance, the till list's balance in the books and the books line of the sales, stock and receivables reports read the day totals of the journal,** so they stay fast as the years add up. Where the last comparison did not find them equal, and just after a start, they read the journal as before.
- **The confirmation link and the password reset message are sent after the page has answered.** A slow or broken mail server no longer delays the page or turns sign-up into an error; the application log says which message was not sent. Forgot-password requests are counted apart from sign-in attempts.
- **An invitation's roles are checked at the moment it is saved,** and a company name with a line break or another control character is refused when the company is edited.

### Fixed

- **A debt to a supplier is no longer refused for a moment in a new company** while the company's first journal entry is being booked. Nothing was written wrongly.

### Security

- **Signing in, or accepting an invitation, in a browser where another account is still signed in signs the other account out.**
- **A company switch made at the same moment as a password reset is refused.** Before, it could leave a session that lasted up to 15 minutes.

## [0.1.15] - 2026-12-30

**If you already run a shop, read this first: after this update a seller without the role `Price editor` and without a selling limit can no longer type a price or a discount.** This holds for sellers, cashiers, shop managers and accountants. To let somebody type them again, an Admin gives that member the role `Price editor` under **Users and roles**.

**What to do first (Admin):** enter the prices of what you sell in the default price list, or give the role `Price editor` to whoever types prices. Until then sellers, cashiers, shop managers **and accountants** can sell only what the list prices, and they add or change a line only on a document dated today. See [price list on an order or invoice](docs/user/en/sales-documents.md#price-list-on-an-order-or-invoice).

**Advances: the account that holds money taken in advance, 543, still waits for the accountant. Do not take real money in advance until the accountant says it is right.**

### Read before you upgrade

- **Two new database migrations, applied by the upgrade itself.** One adds the role `Price editor` to every company, with no member in it. The other adds the company's payment term, empty, so it stays 14 days. Make a backup first. No new `.env` keys.
- **After the update every browser asks once for the password,** at its next sign-in.
- **Upgrading from 0.1.13 or older:** read 0.1.14 below too, above all about the opening cash of each till.
- **Going back means restoring the backup made before the upgrade.** See [what is new in 0.1.15](docs/user/en/whats-new-0.1.15.md#going-back-to-0114).
- **A program that uses the API:** without the right to change prices or a selling limit, an order or invoice line that is not at its list price, has a discount or names another price list is refused with `409` (`sales.price_change_not_allowed`, `sales.discount_change_not_allowed`, `sales.price_list_change_not_allowed`, `sales.price_list_missing`, `sales.price_not_in_list`). A new or changed line on a document not dated today is refused too (`sales.price_date_not_allowed`). A draft preview or a copy without tax numbers over its limit answers `429` (`sales.print_rate_limited`, `sales.print_busy`) with `Retry-After`.

### Added

- **The role `Price editor`** (`sales.price.edit`): the right to change the price, the discount and the price list of a sale. It is ticked beside another role.
- **Settings > Company > Payment term, days** says how many days after its issue date an invoice is due when no due date is typed, from 0 to 365. Before, it was always 14 days, and that date is printed on the invoice. A company that sets nothing keeps 14 days. The due date can still be changed on each document; saved drafts and issued invoices keep theirs (GH #74).
- **API:** `PUT /api/identity/company/payment-term`, and `paymentTermDays` in `GET /api/identity/company`.
- **API:** `GET /api/sales/price-rule` says at which prices the caller may sell, and with which price list a new document starts. `ledger.account_unknown` carries `account`.
- **A new product is ready to sell from one form.** A box **For selling** takes the selling price, how many you have and what you paid for one. One **Save** writes the product, its price in the default price list and its opening stock, after asking before the stock is recorded. If something stops in the middle, it says what is saved, and **Try again** writes only the rest. A new product starts as **Goods** in **Piece**. Each part needs its own right (of the ready-made roles only the Admin has them), and the stock is for companies in Azerbaijan or Ukraine. In a real company the accountant has to confirm account `000` before you record opening stock.
- **A goods receipt warns of a price far from the average cost.** Under the price of a line whose product is in stock in that warehouse, a member who may see costs has its average cost there. A price more than twice it, or under half of it, turns red, says how many times, and is repeated in the question before posting. Nothing is blocked or filled in.
- **A stock count has a search box for its list.** Once the list has two or more products, type a part of the name or of the article, with or without the letters of Azerbaijani: only the matching lines stay, and the screen says how many are shown. The quantities you typed stay. On a phone, **+ Add goods** stands under the list.
- **The stock documents can be read by everyone who may read stock,** the Accountant included: **Warehouse > Goods receipt**, **Goods issue** and **Warehouse transfer** are now in their menu. Creating and posting these documents needs `inventory.write`; receiving a transfer and confirming returned goods need `inventory.transfer.receive` instead, and costs still need `inventory.cost.read`. **Warehouse > Stock movements** has a new **Document** column with the number of what moved the goods, linked where you may open it; the number of a sales document or credit note shows only with `sales.read`. API: each item of `GET /api/inventory/movements` can carry `document`.
- **Getting ready to sell has optional lines for a company that comes from an old program or a notebook:** **Add your customers**, **Enter the old debts** and **Enter the opening money**. They are not counted and do not keep the list open. Which of them you see depends on your rights, the country and the VAT status.

### Changed

- **Typing a price or a discount on a sale needs a right** (see above). An Admin, a member with a selling limit, prices already saved on a document, posting and credit notes are not changed by this.
- **A member with a selling limit chooses only their own price list, the default one, or the one already on the document** while its customer stays the same. A member who also is a `Price editor` chooses any.
- **A new company starts on Getting ready to sell.** Until the first invoice is posted, sign-in opens **Home**, where the list is, for a member who sets the company up and may read sales, while a step is still open and the list is not closed. A screen opened from the list has a row at the top that leads back to it, and a save that finishes a step says so.
- **The shop step of Getting ready to sell makes a shop.** While the company has no active shop, a new warehouse starts with **Kind**: **Shop**, from the menu too; for a store room, choose **Warehouse**. With no warehouse at all, the step opens the new form at once. For a member who may add one, an empty warehouse list says that a shop is needed to sell.
- **A new account is confirmed with its password.** The link in the confirmation email opens a page that asks for the password chosen at sign-up, also for links already sent; whoever does not know it can reset it, which confirms the address too. A program that confirmed accounts by only opening the link must now post the password as well.
- **A goods issue and a warehouse transfer always show the stock of the warehouse the goods leave,** in the product choice and under each line's quantity, with a warning when there is none or not enough. No **Show stock** tick is needed, and nothing is blocked. For a member who may see stock. Two lines of one product are counted together under the quantity.
- **Users and roles** shows "No lowest price: can sell at any price." only at a member who really can.
- **Azerbaijani wording** of the cash, debt, report and export screens. For example, the button that takes back a payment recorded by mistake reads **Ödənişi ləğv et** (it was **Əks yazılış et**).
- **Azerbaijani wording on print:** the goods return, the price reduction and the draft preview. A document whose PDF was made before keeps its stored copy.
- **The Actions button on a document reads Entries and movements** (also renamed in Polish and Ukrainian).
- **Catalog cards, settings and the other forms that share their check show one box at the top** when they will not save, with how many places to fix and one line for each, which leads to its field. On cards such as customer, supplier and product every fault comes at once. The money windows (payment, supplier payment, money move, owner money, debt payment, expense) are not changed by this.
- **The sales invoice and the customer order show the same box** when they will not save or post, with the row and the product on each line. Short stock, refusals that point at no field and credit notes are shown as before.
- **A document list on a phone starts with its rows.** **Filter** opens a full screen with the filters, the CSV and XLSX downloads and the column chooser. At the foot **Create** stands alone until you tap a card; then **Post** or **Print** and **More** appear. A wider screen is unchanged.
- **On a phone, goods are added to a goods receipt, goods issue or warehouse transfer with one button.** A new document has no empty line: **+ Add goods** opens the product list, and after the choice the cursor is in the quantity; **✕** takes a line out. A new receipt or issue starts with the warehouse last chosen on that phone.
- **The day total opens on the drawer.** With one warehouse it is that warehouse's. With several it opens on the till last chosen on the device, or on **All** if none was chosen; under **All**, a member with `payments.out` also sees what each till holds today. On a phone the cash that should be in the till is one large figure. **Came in from sales** is now **Came in from sales and debts**, on the screen and on the printed day sheet: the figure already counted old debts paid.

### Fixed

- **A printed invoice and credit note show each VAT rate in the VAT rate column** of the totals. It stood under the discount column, where "18%" could be read as a discount. Invoices already issued keep the PDF they were stored with.
- **A missing or inactive account is named,** in your language, with who can fix it.
- **Screen readers** no longer hear the English "Dismiss" in an Azerbaijani, Polish or Ukrainian screen.
- **The customer, supplier and product lists and their new cards are headed as in the menu and the window tab.** In the box that asks before a receipt is cancelled, the second button now says **Close**; in Azerbaijani both buttons read "cancel" before.
- **Saving a sale names every wrong line at once,** each with its product and what was typed.
- **A cash refund that is too large says how much can still be given back in cash,** on an invoice or a customer order. The sum is shown only to a member who may see payments.
- **The pay window of a retail sale** refuses an amount such as "1 000" on screen, in your language.
- **The "today only" refusal** says to change the date to today; a credit note draft of an earlier day says to create a new one.
- **Stock count and money move** say which line and which field is wrong; the stock count offers only goods.
- **A printed trial balance and account card** with no period chosen say "Period: All".
- **Adding the standard price lists no longer repeats a list's name.** A list the company already has under the standard name usually becomes the standard one. Where it cannot (a default list named as the cost list, or the same name in other letters), the standard list gets a number, such as "Maya 2" in Azerbaijan. Lists that already exist keep their names.
- **The payment term and the closing date:** in **Settings > Company** the **Payment term, days** and **Books closed until** boxes no longer touch their buttons, on a phone both are tall enough for a finger, and after saving either of them **Saved.** appears.
- **Sign-up: a new company and its answer about VAT are saved together.**
- **Sign-out ends the session also when the token server does not answer.** Before, you got an error and stayed signed in.

### Security

- **Sign-in: the session limit counts from the password.**
- **The audit log hides costs from a member who may not see them.** What goods cost, on receipts, stock, transfers, sales and opening debts to suppliers, shows as `***`, on screen and in the download. Amounts of journal entries show only to a member who may read the journal.
- **The audit log hides money paid out from a member who may not see it,** such as what a supplier was paid and expenses like salaries. Of the ready-made roles, the Admin sees all of these. So does the Accountant, except in a company created before 0.1.8: there the Accountant sees `***` on amounts of money paid out.
- **Draft previews and copies without tax numbers are drawn one at a time; each company may ask for at most 60 a minute.** The PDF of an issued invoice has no limit. See [the limits](docs/self-hosting.md#invoice-previews-and-copies-without-tax-numbers).

## [0.1.14] - 2026-12-30

**Before you update, enter the opening cash of each till.** From this version a member limited to shops cannot pay more cash out of a till than the program holds in it. If the opening cash was never entered, the program may refuse although the drawer has the money. This applies to existing companies too. See [enter the opening money](docs/user/en/tills.md#enter-the-opening-money); in a real company the accountant has to confirm account `000` first.

**Advances: the account that holds money taken in advance, 543, still waits for the accountant. Do not take real money in advance until the accountant says it is right.**

### Read before you upgrade

- **Eight new database migrations, applied by the upgrade itself.** On a large database the first start takes longer: the invoice table is rewritten once, and the product table gets new columns (about 1 second per 50,000 products). Make a backup first. No new `.env` keys.
- **If two accounts share an email address,** the upgrade stops; `docker compose -f deploy/docker-compose.yml --env-file .env logs erpcore-migrate` shows the reason.
- **The `Cashier` role changes, in existing companies too.** A cashier adds a customer (no credit limit or group) and can no longer change customers or suppliers.
- **The goods of an invoice leave stock on the invoice date.** A date before today may be refused. Date a goods receipt the day the goods arrived.
- **`scripts/backup.sh` now removes old backups.** It keeps every backup of the last 7 days that have one, then the newest of 4 weeks and of 12 months. Backups made by earlier versions are not removed.
- **If you use nginx,** copy the `log_format` and `access_log` lines from [the example](docs/self-hosting.md#example-nginx-on-the-same-server), so names typed into search stay out of the log.
- **Upgrading from 0.1.12 or older:** read 0.1.13 below first.
- **Going back means restoring the backup made before the upgrade.** See [what is new in 0.1.14](docs/user/en/whats-new-0.1.14.md#going-back-to-0113).
- **A program that uses the API:** see [what is new in 0.1.14](docs/user/en/whats-new-0.1.14.md#read-before-you-upgrade).

### Added

- **A goods receipt or a transfer can be saved and posted later.** A draft is not in stock and has no number.
- **A customer's debt in one sum** on the customer's card, paid oldest document first, with one receipt for the whole sum.
- **Workers without email:** **New worker** gives a user name and a first password that the worker changes at sign-in.
- **A warning for a repeated article,** and a company setting that refuses it (off at first).
- **Today's figures by shop** on Home and on Key figures.
- **The cashier's own first screen:** Sell, Take payment and Day total.
- **The day total of a till on paper,** one A4 per till.
- **The price with VAT under each line** of an invoice and a customer order, in a company that pays VAT.
- **The supplier and the amount in the goods receipt journal** (the amount for members who may see costs).

### Changed

- **Price and stock show where you choose a product** on a sale, and in the product list.
- **A member limited to shops sees the day total of their own shop,** and the sales list has a **Payment** column.
- **In a new company** the `Cashier` role writes no expense (tick `Shop expenses` for whoever may), and the Transport, Utilities and Other articles are open to shops.
- **A company that pays no VAT** is asked for the price it paid, not for a cost without VAT.
- **Stock count:** one button adds everything in the warehouse, and the differences are shown before posting.
- **A return leads to the money:** the credit note shows its amount before saving and afterwards offers **Give money back**.
- **Search finds names typed without Azerbaijani letters.**
- **A customer order holds at most 500 lines,** like an invoice.
- **On a phone** the bar at the foot of a document is lower.
- **The warehouse card** has Save and close, Save and Close like the other cards.
- **Faster:** Key figures, the stock and receivables reports, the money lists and product search. A nightly check compares the stock balances with the movements; `/health` shows it as `stock_balances`.

### Fixed

- **A new sale shows its product line without scrolling.**
- **Short goods are said before any money is asked.** If posting would refuse the date too, the date is said instead.
- **After too many sign-in attempts the browser shows a page that says to try again later,** with **Back to sign in**, instead of raw English data.
- **A printed return or price-reduction note shows no payment due date.** A note printed before keeps its stored copy.
- **A back-dated sale moves its goods on its own date,** so a past day's stock report agrees with the ledger.
- **A saved draft invoice is not posted for a switched-off customer.**
- **Small stops of a shop day are gone:** **Enter** saves in a payment window, the cursor waits where you type next, the change to hand over stays until you close it, and a half-typed number stays.
- **Refusals name more at once and in your language:** all wrong old-debt lines, lines under a price limit and lines with an inactive product together; who has a code or a tax ID (named only to a member who may see that kind of record); many messages that were in the server's English. Some are still in English, with a code.
- **A new goods receipt or transfer can be printed right after Post.**
- **The product choice on a phone** shows the whole name, and the stock stays on the screen.
- **A refused upgrade says why** in `logs erpcore-migrate`, and a failed `--migrate` always writes its reason.

### Security

- **A member limited to shops no longer reads another shop's order number and customer** on the day total.
- **A sales order or an invoice with more than 500 lines is refused** before any product is looked up.
- **One company can run at most 8 different Key figures calculations at once.**
- **The sign-in pages have their own limit per address** (`RateLimiting:SignIn`, 30 a minute).

### Documentation

- New pages: what is new in 0.1.14 (az, en).
- The guides say how to take a customer's whole debt, add a worker without email, use the cashier's Home and answer a customer who asks to be removed.

### Known limits

- Account 543 waits for the accountant. The owner's money goes to account 002 in the Azerbaijani and Ukrainian charts until the accountant names the right one.
- The German and Polish charts are drafts: an accountant of the country still has to confirm their accounts.
- VAT rates exist for Azerbaijan, Poland, Ukraine and Germany only. Money is kept with two decimals in every currency.
- In a rare case one very large report can still stop the app. Docker then starts it again.
- A goods issue cannot be saved as a draft.
- Old debts cannot be loaded from a file. Debts to suppliers and paying a supplier are not there yet for a VAT payer. Customers' old debts are entered only by a company in Azerbaijan or Ukraine that pays no VAT, and opening stock only in Azerbaijan or Ukraine.
- ErpCore does not print a fiscal receipt.
- The screens for old debts, paying a supplier, moving money and cancelling a receipt were not fully tried by hand against a real server. Try them in a test company first.
- The Azerbaijani, Ukrainian and Polish texts have no native read.

## [0.1.13] - 2026-12-28

**Advances: the account that holds money taken in advance, 543, still waits for the accountant. Do not take real money in advance until the accountant says it is right.**

### Read before you upgrade

- **Two new database migrations, applied by the upgrade itself.** One adds the day totals of the journal and fills them from the entries that are there; posting waits until that is done (about 10 seconds for 5 years of data). One adds an index, so that cancelling a receipt stays fast. Make a backup first. No new `.env` keys.
- **If you run ErpCore on your own computer** with `scripts/local-up.sh`: invoice PDFs and the company logo made before 0.1.13 are lost at this update, and downloading such an invoice then gives an error. A server installation is not affected.
- **Upgrading from 0.1.11 or older:** read 0.1.12 below first.
- **Going back means restoring the backup made before the upgrade.** See [what is new in 0.1.13](docs/user/en/whats-new-0.1.13.md#going-back-to-0112).
- **A program that reads refusals or downloads:** see [what is new in 0.1.13](docs/user/en/whats-new-0.1.13.md#read-before-you-upgrade).

### Added

- **A first-day list on Home** shows what a new company still has to do before it can sell.
- **Change to give back** in the payment windows when a payment is taken in cash.
- **A template for the price upload,** with today's prices in it.
- **Short forms in the local start script:** `-s`, `-l`, `-r`. At a terminal `--reset` asks first.
- **A local test copy says where the email link went** and shows the command that prints it from the log.
- **A ready role for the cashier** in new companies, and one line under each ready role that says what it may do.
  The cashier sees no sales or money report and no cost.
- **Your first and last name is asked at sign-up and with an invitation.** The invitation page names the company, the
  e-mail address and the roles.
- **Print on a posted goods receipt:** an A4 sheet with two signature lines; prices only for a member who may see costs.
- **A receipt for a payment:** print it after taking money, or later from the list of payments. One A4 with two copies;
  it says that it is not a fiscal receipt.
- **A count sheet on Stocktaking:** an A4 list of the products with stock in a warehouse, with an empty box for the
  counted quantity. It shows neither the quantity in the books nor any cost.

### Changed

- **The printed invoice and credit note are a new sheet:** one row for each product in 9 pt, two signature lines, numbers
  and dates in the company's format, and the company's phone. A PDF that was already made stays as it is.
- **Sign-up asks whether the company pays VAT,** and offers every country and currency, named in Latin-script Azerbaijani on the Azerbaijani page. Products can be added only in a company of Azerbaijan, Poland, Ukraine or Germany.
- **Refusals name everything at once:** every short product of a stock document, every covered row of a goods receipt, every wrong line of a credit note or of a sale from an order, and the rows that stop the unposting of a price document.
- **The two uploads say what they need** before you choose a file.
- **A new customer or supplier starts with the company's country.**
- **The journal keeps totals per day** and checks them every night. No report reads them yet.
- **On a phone** the worker on a new sale takes one line.
- **The invoice and payment downloads are written row by row** and need far less memory.
- **A shop sells from its first day:** choosing the kind Shop for a warehouse makes its retail buyer.
- **A shop's sale on debt is asked as one:** "Post a sale on credit?", with a button that posts and takes the payment.

### Fixed

- **A printed transfer no longer shows cost prices.** Every posted transfer has a Print button. Before, Ctrl+P on an open transfer printed the screen, with unit and total cost.
- **The invoice download holds every invoice again,** up to 99,999 documents; the limit of 20,000 is gone.
- **A local installation keeps its invoice PDFs and logo at later updates.**
- **A new warehouse may leave the code empty;** the program gives it.
- **A new invoice offers to create a retail buyer for shops only.** Before, one press made any warehouse a shop.
- **On a first visit** the first press on the menu opens the page.
- **Cancelling a receipt no longer slows down as the journal grows.**
- **Phone screens and wording:** the warehouse on a new invoice has a row of its own, and several messages on receipts, price documents, warehouses and the stock report are clearer.
- **A printed report shows its grand total once, at the end,** and totals have no black band on paper.
- **The shop's expense window says why no article can be chosen** when none is open to shops.
- **The screen no longer sends an invitation limited to chosen warehouses with none ticked.**
- **Saving a new stock count with an unknown or switched-off warehouse** points at the warehouse, without the internal
  number (API).

### Documentation

- New pages: what is new in 0.1.13 (az, en) and the shop owner's week, one page to print in Azerbaijani.
- The first-day guide says where a new shop stops; the month end guide says how to close the month.
- How to get a new version of a local installation, and that a local copy sends no email.
- The printed transfer and the printed invoice are described in the guides.

### Known limits

- Account 543 waits for the accountant. The owner's money goes to account 002 in the Azerbaijani and Ukrainian charts until the accountant names the right one.
- The German and Polish charts are drafts: an accountant of the country still has to confirm their accounts.
- VAT rates exist for Azerbaijan, Poland, Ukraine and Germany only. Money is kept with two decimals in every currency.
- In a rare case one very large report can still stop the app. Docker then starts it again.
- Old debts cannot be loaded from a file. Debts to suppliers and paying a supplier are not there yet for a VAT payer.
- ErpCore does not print a fiscal receipt.
- The screens for old debts, paying a supplier, moving money and cancelling a receipt were not fully tried by hand against a real server. Try them in a test company first.
- The Azerbaijani, Ukrainian and Polish texts have no native read.

## [0.1.12] - 2026-12-27

**Advances: the account that holds money taken in advance, 543, still waits for the accountant. Do not take real money in advance until the accountant says it is right.**

### Read before you upgrade

- **Two new database migrations, applied by the upgrade itself.** One adds a table for the price history and fills it from the prices on the product cards. One adds an index to the payments table (`ix_payments_tenant_date`). Make a backup first. No new `.env` keys.
- **Upgrading from 0.1.10 or older:** read 0.1.11 below first.
- **PostgreSQL gets more shared memory:** 256 MB instead of 64 MB, set by the new `deploy/docker-compose.yml`. The database container is created again and your data stays. If you keep your own compose file, add `shm_size: 256mb` to its `postgres` service.
- **Going back means restoring the backup made before the upgrade.** See [what is new in 0.1.12](docs/user/en/whats-new-0.1.12.md#going-back-to-0111).
- **A posted price is no longer replaced.** To change a price that a posted price document set for the same product, price list and date, unpost that document first.
- **A program that uses the search API** (`GET /api/search`): a document hit is now `kind`, `id`, `number`, `date`, `name`, `reference` (before: `issueDate`, `customerId`, `buyerName`). `documents` holds more kinds, and `more` names the kinds with more than five hits.
- **A program that posts invoices** for a shop's retail buyer: the post needs the whole payment in the same request and the right `payments.write`. See [what is new in 0.1.12](docs/user/en/whats-new-0.1.12.md#read-before-you-upgrade).
- **A program that reads reports or downloads:** large ones are made one at a time. It can get `503` `app.report_busy` with `Retry-After` or `503` `app.report_too_large`. One download of the invoice list with more than 20,000 documents gets `413` `sales.invoice_export_too_large`.

### Added

- **Counter sale:** a shop takes the lines and the money from its "retail buyer" in one step. The invoice, the stock movement and the payment are saved together or not at all. An administrator creates the retail buyer under **Warehouse > Warehouses**, on the warehouse form or on a new invoice. ErpCore does not print a fiscal receipt.
- **Unpaid retail sales** are marked on the invoice and counted on **Receivables** and the day total (`GET /api/payments/unpaid-retail`).
- **Show stock** where you choose a product in a document: the quantity in the document's warehouse, and the other warehouses on the line.
- **Price history** on the product card: each price, when, who, and the price in force today.
- **Price warnings** before a price document is posted: a price below cost (for those who may see costs) and a wholesale price above the selling price.

### Changed

- **Documents and cards open in a window of their own**, and several new ones can be open at once.
- **The search box finds more:** menu items, and orders, invoices, returns and other documents by number or name. Menu names can be typed without the Azerbaijani letters.
- **On a phone** the product box of a document line opens a full-screen list.
- **A sale refused for stock says which sale:** the date, customer and warehouse of the draft (the API answer carries `issueDate`, `customerName`, `warehouseName`). A refused counter sale names its invoice, customer or warehouse.
- **Enter takes the highlighted entry** in a product, customer, warehouse or account box.
- **Refusals say what is wrong and what is allowed.** Price documents, orders, stock documents and counts, credit notes and old debts name all the wrong lines at once, and a click goes to the line. Money windows name the document or supplier and the sum. Five refusals are no longer shown in English.
- **Sales > Payment receipts** and **Cash and bank > Payments to suppliers** show 50 rows at a time. The API takes `limit` and `cursor` and answers with `Next-Cursor`; without `limit` it answers as before.
- **Reports > Stock balances** shows its rows first and the comparison with the journal after them.
- **A posted price document** leads to the next one that prices the same product.
- **A company with one active warehouse** has it filled in on a new invoice.
- **Faster:** the home page, the sales reports, Sales by product, the list of tills, and choosing and searching for a product in a large catalogue.

### Added (API only, no screen)

- `all=true` asks for the stock report and sales by customer in one answer. `reconciliation=false` leaves the journal comparison out of `GET /api/reporting/stock`; `GET /api/reporting/stock/reconciliation` answers it on its own.

### Fixed

- **A number box takes the new number instead of adding to the old one.** In 0.1.11 and earlier, when you came into a price, quantity or sum box with Tab, what you typed could be added to the old value: 25 typed over a price of 10 became 1025. **If you typed prices, quantities or sums with Tab in 0.1.11 or an earlier version, look through them once.**
- **Several large reports at once no longer stop the app.** The app makes one large report or download at a time; the others wait their turn, and the screen says so. Selling does not wait. One download of the invoice list holds at most 20,000 documents.
- **Large reports no longer fail because the database runs out of shared memory.**
- **The product list under a document line stays on the screen**, a press on a fault of a price document brings its row into view, and the list of open windows is wider.
- **A posted invoice shows "1"**, not "1,0000". The refusal of a part payment on a retail invoice names the currency.
- **On the price screen** an old refusal is cleared at the next edit, save or post.
- **Unpaid retail invoice numbers** are taller on a phone, so a tap does not open the neighbour.

### Documentation

- New pages: what is new in 0.1.12 (az, en), counter sale, and a cashier's day, one page to print in Azerbaijani. The reports guide explains waiting for a large report and "too much data". The month end page now counts payments to suppliers.
- The website erpcore.dev has a copy button at each command and a line about Windows.

### Known limits

- Account 543 waits for the accountant. The owner's money goes to account 002 in the Azerbaijani and Ukrainian charts until the accountant names the right one.
- The German and Polish charts are drafts: an accountant of the country still has to confirm their accounts.
- In a rare case one very large report can still stop the app. Docker then starts it again.
- Old debts cannot be loaded from a file. Debts to suppliers and paying a supplier are not there yet for a VAT payer.
- ErpCore does not print a fiscal receipt.
- The screens for old debts, paying a supplier, moving money and cancelling a receipt were not tried by hand in a browser. Try them in a test company first.
- The Azerbaijani, Ukrainian and Polish texts have no native read.

## [0.1.11] - 2026-12-27

**Advances: every company that pays no VAT can now take money in advance on a customer order. This needs an account for customer advances in the chart; today only the Azerbaijani chart has one. The account that holds this money, 543, still waits for the accountant. Do not take real money in advance until the accountant says it is right.**

### Read before you upgrade

- **Six new database migrations, applied by the upgrade itself.** Make a backup first. No new `.env` keys.
- **Upgrading from 0.1.9 or older:** read 0.1.10 below first.
- **Going back means restoring the backup made before the upgrade.** Once a money move, the owner's money, an old debt, a payment to a supplier or a cancelled goods receipt exists, the database refuses to roll its migration back. Before going back, see [what is new in 0.1.11](docs/user/en/whats-new-0.1.11.md#going-back-to-0110).
- **The server setting `Payments:Advances:Enabled` is gone** and does nothing. Remove it if you set it. A company that pays no VAT, and whose chart has an account for `customer_advances`, takes money in advance.
- **A program that reads payments** (the API, CSV or XLSX): the payment file has five new last columns: `Order id`, `Order number`, `Opening debt id`, `Old document number`, `Customer`. A payment of an old debt has no invoice (`invoiceId` is `null`, `openingDebtId` is set). On a row of money on an order `invoiceId` is also `null` and the kind is `advance`, `advance_refund`, `advance_undo` or `advance_refund_undo`. Add these to the net money.
- **Cash given back on an order is limited** to what is left of the cash taken on it. More needs the right to reverse payments (`409` `payments.cash_above_taken`).
- **The journal no longer reverses the entry of a stock document** (`409` `ledger.stock_entry_not_reversible`). It changed the books and left the stock and the debt to the supplier as they were.

### Added

- **Cancel a wrong goods receipt:** **Cancel document** on a posted receipt, with a reason. The goods leave stock again and the debt to the supplier goes down. It is refused, with the reason, when the books or the stock can no longer take it. A cancel cannot be undone. New right `inventory.receipt.cancel` (Admin).
- **Old debts of customers:** what customers owed on the company's start date is typed under **Cash and bank > Opening money and debts** (before: **Opening money**), and each debt can be paid in full or in part. For a company in Azerbaijan or Ukraine that is not a VAT payer.
- **Whom we owe, and paying a supplier:** **Purchases > Reports > Whom we owe**, **Pay** there and after a posted goods receipt, and the list **Cash and bank > Payments to suppliers**. What suppliers were owed on the start date is typed once per supplier. For a company that is not a VAT payer.
- **Moving money and the owner's money:** **Move money** and **Owner's money** on **Cash and bank > Tills**, each record with its own number and a reversal.
- **Money on customer orders in the lists:** payment receipts and the day total show it with the order's number, and a new tab **Money on orders** lists the orders that hold money.
- **An order's money on its invoice:** each use is shown and can be taken back; a draft invoice shows what comes from the order and what is left to pay.
- **Paid, Moved and Sold** of a customer order in the list and on the order.
- **Today's lower price** can be chosen when the goods of a paid order are sold, and **Sales > Sales at an old price** lists what was sold below the lowest price.
- **Warehouse > Send for orders:** send the goods of a customer order to its shop.
- **Stock by series** in **Reports > Stock balances** and in the product search, with a **Nothing to sell** mark.
- **New series are shown** before an opening stock file is loaded.

### Added (API only, no screen)

- **A retail buyer for each shop:** one "retail buyer" customer for each warehouse, for counter sales (`PUT` and `GET /api/parties/retail-buyers`). Its orders are accepted for its own shop only.

### Changed

- **The demo company is German and keeps its books in EUR** (`scripts/local-up.sh --seed`). `--locale pl`, `az` or `uk` picks another country. A database that already has a demo company keeps it.
- **The windows that send and sell an order's goods** are wider, and a locked field is grey. The list of sales at an old price shows the unit's name.

### Fixed

- **`scripts/local-up.sh` says in one sentence why it cannot start:** Docker missing or not running, or port 8080 taken.
- **The first money on an order priced below the lowest price** leaves an audit entry, and money on an order that moves to another shop goes through the new shop's till.
- **The message after Take back** says that money was taken back from the invoice.
- **A reversal with no answer from the server** says so. On a phone, the choice buttons of the expense and owner's money windows are centred.
- **Whom we owe, paying and old debts:** larger buttons on a phone, a clearer refusal, and wording in Ukrainian and Polish.
- **The customer order list** no longer scrolls the whole page sideways.
- **Series:** long names no longer push buttons off a phone's screen, stock with no series is marked, and the **Nothing to sell** mark stands apart from the name.
- **German and Polish companies: opening money, the owner's money and expenses post to the journal.** Their charts now name accounts for them. A company that already has entries gets each account with its next such posting; retry the failures already listed. An account the company already has under the same code stays as it is, and the role is then set through the API only (`PUT /api/ledger/roles/{role}`).

### Documentation

- New pages (az, en): what is new in 0.1.11, old debts, paying a supplier, cancelling a goods receipt. A short **On Windows** part for the first start. The first-week page ends with a checklist to print.

### Known limits

- Account 543 waits for the accountant. The owner's money goes to account 002 in the Azerbaijani and Ukrainian charts until the accountant names the right one.
- The German and Polish charts are drafts: an accountant of the country still has to confirm their accounts.
- Old debts of customers cannot be loaded from a file, and are only for Azerbaijan and Ukraine without VAT.
- Debts to suppliers and paying a supplier are not there yet for a VAT payer.
- The one-step counter sale comes in a later release.
- The screens for old debts, paying a supplier, moving money and cancelling a receipt were not tried by hand in a browser. Try them in a test company first.
- The Windows steps were not tried on a clean Windows computer.
- The Azerbaijani, Ukrainian and Polish texts have no native read.

## [0.1.10] - 2026-12-26

### Read before you upgrade

- **New database migrations, applied by the upgrade itself.** Make a backup first.
- **A program that reads payments** (the API, CSV or XLSX): an undo is now of kind `payment_undo` or `refund_undo`, not the kind of the row it takes back. For the net money add all four kinds. Amounts and signs are as before.
- **Cash given back is limited.** On an invoice, cash is given back up to the cash taken on it. More cash also needs the right to reverse payments (`409` `payments.cash_above_taken`).
- **Two-step transfers are off** until someone ticks **Receiving must be confirmed**.
- **Advances are not open yet.** Taking money in advance on a customer order is switched off on the server. Leave it off.
- **Upgrading from 0.1.8 or older:** read 0.1.9 below first.

### Added

- **Tills and opening money:** **Cash and bank > Tills** shows the cash of each shop's till and what happened today. Under **Cash and bank > Opening money** the administrator sets the company's start date and enters once what the tills and the bank held. Once the date is set, bank and card money and goods receipts dated before it are refused, and so is cash of a till before its first day. New right `payments.opening` (Admin).
- **Stock by series:** switched on under **Settings > Company > Warehouse settings**, then per product with **Kept by series**. Document lines of such a product take a series, and a return takes back the series of its invoice line. Off by default; it cannot be switched off while a series is in stock, on the way or still to be sold on an order.
- **Goods on the way:** with **Receiving must be confirmed**, a transfer is on the way until the other warehouse receives it. The screens receive, return, confirm a return, write off (new right `inventory.transfer.writeoff`, Admin) and print. A stock count warns of goods on the way. Off by default.
- **Transfer differences and losses:** a report under **Warehouse**, with CSV and XLSX.
- **VAT status on screen:** **Settings > Company > Tax**.
- **Invoice paper with or without tax numbers:** a company of Azerbaijan that was not a VAT payer on the document's date is asked which one.
- **Prices from a file:** download today's prices as XLSX or CSV and load a price file as a draft price document.
- **Product groups in the file load** (column `Qrup`).
- **A Selling limit column** on **Settings > Users and roles**.

### Added (on screen, not open yet)

- **Money on a customer order:** take it, give it back and undo a wrong entry; posting the order's invoice uses it. It needs a company that is not a VAT payer and a server setting that is off by default.

### Added (API only, no screen)

- **Goods for a customer order** can be sent from a warehouse to the order's warehouse, with a list of the orders that wait. New right `sales.order_transfer`; in a company that already exists only Admin has it.
- **An invoice of an order with money on it keeps the order's prices** when its date changes; the customer may take today's price when it is lower. The lines sold at old prices can be listed (`GET /api/sales/old-price-sales`).
- **An order says what is paid, moved and sold**, and one order says what is left to send.
- **Stock by series in the report and the lookup:** `split=true` on `GET /api/reporting/stock` and its export; `GET /api/inventory/stock` splits its rows too.
- **`GET /api/identity/company`** also returns `countryCode`.

### Changed

- **A company that is not a VAT payer** sees no VAT on a draft invoice and an order.
- **The dashboard** counts a product as out of stock when all its quantity is in states that may not be sold.
- **The print form without tax numbers** (`?form=simple`) is only for a company of Azerbaijan; other countries are refused (`409` `sales.print_form_not_allowed`).
- **The opening stock template** calls the column "Series" (it was "Characteristic"). A file made from an earlier template still loads.
- **A new price list** cannot be named `Kod` or `Ad`, or like another list.
- **The audit record of a stock report export** says whether the split was asked for.
- **Database:** an index on stock movements by document, built once by the upgrade, and a guard on the "on the way" mark of posted stock documents.

### Fixed

- **Times are shown on the company's clock**, not on the clock of the computer.
- **The stock report** reads "Posting in progress" while a sale or return is still being written to the journal.
- **A connection lost before a file load was sent** no longer says that rows may be written.
- **On a phone,** VAT rates and the file load buttons fit the screen.

### Documentation

- New: what is new in 0.1.10 (az, en). The month-end checks of cash and bank count the opening money.

### Known limits

- Advances are not open yet. Money on an order has no printed receipt, is in no payment list or day total, and taking it back from an invoice has no screen.
- No screen yet: sending goods for an order, what an order says is paid, moved and sold, and the list of sales at old prices.
- No report on screen shows stock by series.
- A customer's old debt cannot be entered yet. Moving money between tills, the owner's own money and paying a supplier are not there yet.
- Goods counted on paper and typed in after a sale are not noticed by the stock count check.
- A goods issue and a transfer are still dated today.
- The Azerbaijani, Ukrainian and Polish texts have no native read.

## [0.1.9] - 2026-12-25

### Read before you upgrade

- **One new database migration, applied by the upgrade itself.** Make a backup first.
- **A member limited to some warehouses writes on today's date only:** a sale, a return, a posting, a payment, a refund, a shop expense, an undo and a goods receipt (`409` `sales.date_not_today`, `payments.date_not_today`, `inventory.date_not_today`). Customer orders and members without a limit are unchanged.
- **A credit note cannot be dated before its invoice** (`400` `sales.credit_note_before_invoice`).
- **The receivables reconciliation compares the report's own total with account 211,** so a payment or credit note dated before its invoice now shows as a difference.
- **`/health` may answer `Degraded`** while a posted document has no journal entry, refused postings included.
- **Upgrading from 0.1.7 or older:** read 0.1.8 below first.

### Added

- **Expenses on screen:** **Cash and bank > Expenses** and **Expense articles**; a shop manager records the own shop's expenses of today. The section bar now has six sections, so **Alt+5** is Reports and **Alt+6** Settings.
- **Load products and customers from a file, on screen:** **Load from file** above the product and customer lists, with a template and a check before anything is written.
- **A member's selling limit is set on screen:** **Settings > Users and roles**. API: `GET /api/identity/members` answers `sellingLimit` per member.
- **Documents without a journal entry** on **Reports > Posting failures** and `GET /api/ledger/unposted`. For the operator: the `/health` check `unposted_documents` and the gauge `erpcore_unposted_documents`.
- **A stock count names the unposted sales invoices and returns** of its warehouse that hold a counted product. It warns and does not refuse.
- **On screen:** the kind of a warehouse (warehouse or shop), and the number of a customer order.
- **A company that is not a VAT payer (API only):** `POST /api/sales/vat-statuses` from a date. An Azerbaijani company that is not a VAT payer on the issue date posts without a tax number. `GET /api/catalog/products/not-subject` and `POST /api/catalog/products/vat-rate` move products off "not subject to VAT".
- **A print form without tax numbers (API only):** `?form=simple` on the invoice PDF and preview, for a company of Azerbaijan that was not a VAT payer.
- **Product series on orders and invoices: server part, not switched on.** No screen or route marks a product or switches series on.
- **A customer's old debt in the ledger: server part, not used yet.** Nothing records such a debt.

### Changed

- **Settings > Company** asks before an earlier "Books closed until" date is saved.
- **A receipt, an issue or a transfer** with a quantity or unit cost of more than four decimals is refused (`400`), as opening stock already was.

### Fixed

- **A second request arriving while the sign-in token is renewed no longer signs the user out.** A reused refresh token is still refused at once.
- **After a lost answer** the expense, payment and money-back windows say that it is not known whether it was recorded.
- **`/health` no longer answers `503` once after PostgreSQL restarts.**
- **`PUT /api/catalog/vat-rates/{code}`** answers `isDefault` as the list shows it.
- **Polish:** an open posting failure reads "Otwarty".

### Documentation

- New: what is new in 0.1.9 (az, en). Month-end checks 5 and 6 compare debit minus credit.

### Known limits

- The server does not yet refuse the print form without tax numbers for a company of another country.

## [0.1.8] - 2026-12-25

### Read before you upgrade

- **New database migrations, applied by the upgrade itself.** Make a backup first.
- **Some customer orders open again.** An order marked Invoiced whose invoices no longer cover it (a quantity lowered on the invoice, or an invoice marked for deletion) is open again and reserves its unsold goods. Look through the customer orders list; mark such an order for deletion to close it. If it still has a draft invoice, post that invoice or mark it for deletion first.
- **A draft invoice made from an order before this version for another customer than the order's** is refused on save. Mark it for deletion and sell the order again; posting it unchanged is not refused, so do not post it.
- **A selling limit set through the API is now enforced** on that member's sales.
- **Prices and discounts are rounded before totals are counted** (prices to 4 decimals, discounts to 2), for everyone.
- **An opening stock file now means the start of its date.** The date starts empty and is typed.
- **Upgrading from 0.1.6 or older:** do the steps under 0.1.7 below. After the upgrade, **Retry all** on **Reports > Posting failures** posts the refused entries of a company at once. A retry keeps the date of the document, also in a closed period.

### Security

- A remembered `Idempotency-Key` belongs to the user who first sent it. Another user's repeat is `409` `idempotency.key_used`, and nothing runs. Sales, Inventory and Payments each get one migration.

### Added

- **Part of a customer order can be sold.** **Sales > Customer orders**, open the order, **Create based on > Sales invoice**: the window takes a quantity for each line. A partly sold order shows what is sold and what is open and lists its invoices. API: `POST /api/sales/orders/{id}/invoice` takes optional `lines[]` and an `Idempotency-Key`; without `lines` it invoices everything still open.
- **Retry all** on **Reports > Posting failures** posts every open failed journal entry again, the oldest first (needs `ledger.manage`). API: `POST /api/ledger/posting-failures/retry`.
- **A member can be limited to some warehouses.** An Admin chooses them on **Settings > Users and roles** (API: `PUT /api/identity/members/{id}/scope`, or in the invitation). A limited member sees and writes the sales, payment and stock documents of those warehouses only; reports, accounting, the audit log and the user list are closed to them. Stock documents, movements and counts answer within their warehouses.
- **Expenses (API only, no screen).** Record, undo and list expenses under `/api/payments/expenses`, with the company's own expense articles. A shop manager records what the own shop spent today in cash under `/api/payments/shop-expenses`. The ledger posts them; the Polish and German charts need the roles `expense_transport` and `expense_other` set first.
- **New starter role `Shop manager`** and new permissions `payments.out`, `payments.articles`, `payments.shop_expense` and `sales.price.override`. Existing companies get the role with nobody in it; of the existing roles only Admin gets the other new rights.
- **A member's selling limit is checked** (API to set it): no sale below their price list less their discount, and only with today's date (`409` `sales.price_below_minimum`, `sales.price_date_not_allowed` or `sales.price_not_in_list`). An Admin may sell below a limit, and that is written to the audit log.
- **A warehouse has a kind**, `warehouse` or `shop` (API only). It is a label, and a new last column of the warehouse CSV and XLSX list.
- **Characteristic values on a product (API only):** `/api/catalog/products/{id}/characteristics`. Nothing in the app uses them yet.
- **Product series in stock and counts: server part, not switched on.** No screen or route marks a product or switches series on.
- **Customer advances in the ledger: server part, not used yet.** Nothing records an advance.

### Changed

- **An order with an invoice not marked for deletion cannot be edited** (`409` `sales.order_has_documents`), and that invoice keeps the order's customer. An order with a draft invoice cannot be marked for deletion.
- **Each shop and warehouse can start its stock on its own day.** An opening stock file loads on any day, and only what it holds and the books do not is added. The check shows the quantity in the file, in the book, to be added and moved since. Adding to opening stock that is already there needs **I counted again**. A receipt dated before a product's latest opening stock is refused (`409` `inventory.opened_since`).
- **A company recorded as not a VAT payer** has "not subject" as its default VAT rate. No screen records the VAT status yet.

### Fixed

- **A member without the right is no longer offered what the server refuses:** Create, Copy, the deletion mark and **Post** on sales documents, including credit note drafts; forms open locked.
- **A document changed in another window is no longer posted unseen:** an invoice, an invoice made from an order, or a price setting document. The question before posting from the invoice list shows the invoice as it is now.
- **The next opening stock file asks for its date again**, and the question before loading says when the date is more than a month back.
- **Income by product** offers only price lists in the company currency for comparison.
- **Reports by product** show a negative quantity in red also in the total rows.

### Documentation

- New: what is new in 0.1.8 (az, en).

## [0.1.7] - 2026-12-25

### Read before you upgrade

- **Journal entries can be missing in every version from 0.1.0 to 0.1.6**, after a stop of the app (backup, upgrade, restart) or a replay. A very large load can meet it without a restart. Before the upgrade and before its backup, stop posting and wait until no report says **Posting in progress**, because the backup script stops the app and starts the old version again. After the upgrade, retry the refused postings, an original before its undo: `POST /api/ledger/posting-failures/{id}/retry`. Full steps are in the release notes.
- **The upgrade numbers the customer orders you already have** (a database migration), per company and order-date year, in the order they were created.
- **A stock count saved before the upgrade must be counted again** (**Counted again** on each line).

### Added

- **Income by product screen**, under Sales, Reports and in the Reports section: sales less the booked cost, or less the prices of a price list on the days of sale; by warehouse, period and product; CSV or XLSX. Needs `reporting.sales` and `inventory.cost.read`.
- **Sales by product screen**, under Sales, Reports and in the Reports section: what each product sold in a period, returns and credit notes taken off; by warehouse and product; CSV or XLSX. Needs `reporting.sales`.
- **Sales by product and Income by product (API).** `GET /api/reporting/sales-by-product` and `GET /api/reporting/income-by-product`, with `/export` as CSV or XLSX. Income by product also needs `inventory.cost.read`.
- **Customer orders have a number**, for example `SF/2026/0007`, given at the first save. The order list search finds it; the order and invoice CSV and XLSX lists have a new column for it. The screens do not show it yet.
- **A member's lowest selling price can be stored (API only):** `/api/identity/members/{membershipId}/selling-limit`. No sale is checked against it yet.
- **Posting can name the version it saw (API only):** posting an invoice, invoicing an order and posting a price document take an optional `version`; a document changed since then answers 409 and nothing is posted or created. The screens do not send it yet, so on screen a change made in another window is not noticed at posting.
- **Transfers that are sent and then received: server part, not switched on.** New right `inventory.transfer.receive`, given by the upgrade to the roles named `Sales` and `Warehouse`. Transfers behave as before. Additive database migrations.

### Changed

- **The app gets 45 seconds to stop** instead of Docker's 10 (`stop_grace_period` in `deploy/docker-compose.yml`), so that postings in hand can finish.

### Fixed

- **A document can be posted when no employee is chosen.** Posting an invoice or cancelling opening stock failed (404) for a user with no employee record, or with a role that cannot read the employee list.
- **A journal entry read back after a stop or a replay is booked**, and an already refused one can be retried. See above.
- **A short database interruption no longer leaves a document out of the journal.** The posting is tried again by itself, after 0.1, 1 and 5 seconds. A longer interruption can still leave it refused, and `/health` shows it. Postings refused before the upgrade are not retried by it: use the steps in the first section.
- **A hand reversal of a journal entry checks its date** (API). It is refused before the entry's date (`409` `ledger.reverse_date_early`) and after the later of that date and today (`400` `ledger.reverse_date_future`); a badly written date is `400` `ledger.request_invalid`, not `500`.
- **A stock count no longer books a difference the counter did not see.** The book quantity is kept from the first save of the product on the count; if the stock changed after that, posting is refused (`409` `inventory.count_moved`), the lines are marked and offer **Counted again**. A change made on an old read of the count is refused (`409` `inventory.count_stale`; the API takes `version` optionally). An additive database migration.
- **A changed customer order keeps the line rules of a new one** (`400 sales.lines_invalid`).
- **A date that is too early is now named as such.** Posting an invoice or a credit note dated before the latest posted one said "The issue date is after today". It now says that the date is earlier than the latest posted one, and gives that date. A saved credit note cannot be changed: create a new one. API: `409` `sales.issue_date_before_last` or `sales.credit_note_date_before_last`, with `lastDate`; `sales.issue_date_out_of_order` now means only a date after today.
- **A seller is told who can help.** With too little stock, a member who cannot receive goods is told to ask the warehouse keeper or an administrator. On the payment entries, a member who cannot reverse a wrong entry reads who can.

### Documentation

- New: what is new in 0.1.7 (az, en). The API appendix lists the opening-stock file routes and the product report routes. The several shops page says how the Sales and Warehouse roles see the quantity in each warehouse. Self-hosting says to check the server's clock.

## [0.1.6] - 2026-12-24

### Added

- **Price setting on screen.** **Sales > Price setting** (under **Catalogs**) lists price-setting documents and opens one as a table of products by price list: fill it from a product group, all products, the products without a price or another price list, change prices by percent, then save, post, unpost, copy into a new draft or delete a draft. Posting needs `catalog.prices.post` (Admin only by default). **Settings > Prices** holds the switch that lets a document carry a past date. In Azerbaijani a price list is now called **Qiymət növü**.
- **A posted invoice holds the price document it priced from.** While a posted invoice took its price from a price-setting document, that document cannot be unposted (`409 catalog.price_setting.in_use`, naming up to 10 invoices to a member who may read sales; under a shop limit, only those of the member's shops). Drafts, orders and credit notes never block. Invoices posted before the upgrade do not block. One additive migration (Sales): two nullable columns on the order and invoice lines.
- **A goods receipt names its supplier.** A new receipt takes the **Supplier**, the **Supplier's document number** (64 characters) and a **Comment** (500); a goods issue takes a **Comment**. The form asks for the supplier; the API still takes a receipt without one. The supplier's name is copied onto the receipt at posting. The comment of a posted stock document cannot be changed. One additive migration (Inventory).
- **Opening stock from a file, on screen.** **Warehouse > Documents > Opening stock > Load from file** (`inventory.opening`): download the template, choose an `.xlsx` or `.csv` file (at most 2,000 rows and 2 MB) and a date; the file is checked at once and nothing is written, then **Load** posts one document per warehouse, all or nothing.
- **API: fill a price-setting document.** `GET /api/catalog/price-setting/fill` and `GET /api/catalog/price-setting/current-prices` (`catalog.read`, write nothing).

### Changed

- **A closed period is said under the date** when **Give money back** or **Reverse** is refused, with the day the books are closed to.
- **Database change with nothing to see on screen:** the tables and columns the stock core needs to keep goods in different states. One additive migration (Inventory); no screen or route uses it yet.

### Fixed

- **A new company outside Azerbaijan gets the price lists "Cost", "Sales" and "Wholesale".** Before, every company got "Maya", "Satış" and "Topdan". A company in Azerbaijan still gets those, and an existing company keeps its names. `GET /api/catalog/price-lists` also returns `standardKind` (`cost`, `sale`, `wholesale`, or null for a list the company added).
- **A member limited to some shops cannot undo money of another shop's till** (`403 access.out_of_scope`). A limit still cannot be saved, so nobody can meet this yet.

### Documentation

- New: what is new in 0.1.6 (az, en); English pictures for the English pages Getting started and First day.

## [0.1.5] - 2026-12-24

### Changed

- **A negative stock cost posts the right way.** With a negative average (negative stock allowed, or a value left below zero by rounding) the inventory account moved against the stock value, and such an invoice could not be credited. Stock movements, invoices and credit notes now take their sides from the sign of the cost. A sales return may carry a negative unit cost (a manual receipt still may not), a negative cost never becomes the last unit cost, and the `cost` of an invoice can be negative. Entries already posted are not changed; no migration.
- **Closing the books waits for documents being written.** Every invoice, credit note, payment, ledger reversal, stock document and count locks the company before it reads **Books closed until**, so a document written at the same moment is either refused or finished before the closing. A change of the company's settings or members waits only for the documents that were already being written. A ledger entry that arrives late keeps its document's date.
- **Azerbaijani word for posting.** **Keçir** is now **Təsdiqlə**, **Keçir və bağla** is **Təsdiqlə və bağla**, a posted document is **Təsdiqlənib**, and **Çap: Faktura** is **Çap: Qaimə**. The printed title **Hesab-faktura**, and English, Ukrainian and Polish, are unchanged. Text only.
- **A key pressed the moment a screen opens is no longer lost.** The shortcuts (**Esc**, **Ctrl+S**, **Ctrl+Enter** and the others) listen from the moment the screen is shown.
- **The employee is chosen on screen.** A sales invoice, return, goods receipt, issue, transfer, stock count, opening stock and the cancel of an opening stock name an employee: the signed-in user's own, or the last one chosen on this device, is already in place. A wide screen has an **Employee** field, a phone a row of names above the post button. A posted document shows the name, a return says **Sold by**, the invoice, stock document and count lists have an **Employee** column, and the column **Responsible** is now **Entered by**. Payment and money-back windows have no choice yet. In az, en, uk and pl.
- **Groundwork for limiting a member to some shops: sales, payments and search.** Under such a limit a member would list, export, find and open only the documents of their own shops, and another shop's document would answer `404`; a write that names another shop is refused with `403 access.out_of_scope`. A limit still cannot be saved, so nothing changes for anyone.

### Added

- **Opening stock from a file (API only).** `GET /api/inventory/opening-stock/import/template` gives an Excel template in the caller's language, `POST /api/inventory/opening-stock/import` checks a CSV or XLSX file (warehouse, product code, quantity, unit cost without VAT) and answers every problem by row without writing anything, and `POST /api/inventory/opening-stock/import/apply` posts it, one document per warehouse, all or nothing. Both need `inventory.opening`; costs are shown only with `inventory.cost.read`. A file has at most 2,000 rows (such a document can have up to 2,000 lines, a typed one still 500); a quantity below 0.00005 is refused. A file loaded twice posts nothing the second time, and a file with changed rows is refused until the old document is cancelled. The journal of a large load follows it by up to about half a minute, also for documents other companies post meanwhile. No screen yet, no migration.
- **Goods states.** **Settings > Company > Warehouse settings** lists the states goods can be in (`inventory.settings.manage`): add, rename, mark as sellable or not, deactivate; there is no delete. The built-in **New** cannot be changed. A state changes no stock yet. API: `GET /api/inventory/states` (`inventory.read`), `POST /api/inventory/states` and `PUT /api/inventory/states/{id}` (`inventory.settings.manage`). **Upgrade:** migration `AddStockStates` adds the table `inventory.stock_states` under row-level security.
- **Money back, card, the till, undo and the day total.** `POST /api/payments/refunds` gives back what a buyer is owed after a credit note, by cash, card or bank, never more than that; it is not dated in the closed period (`identity.period_closed`), and the ledger, the receivables report and the reconciliation count it. **Card** is a payment method and posts to the bank account. A cash or card payment belongs to a till: the payment window asks for it when there is more than one active warehouse, starting at the invoice's shop, and starts at **Cash**. `POST /api/payments/payments/{id}/reverse` and `POST /api/payments/refunds/{id}/reverse` (`payments.reverse`: Admin and Accountant; the refund route needs an `Idempotency-Key`) take a payment or a refund back with a date and a reason: the row stays, a row with the opposite amount is added, and the ledger books the opposite entry on that date. A payment or refund is undone once, and a payment not while money given back depends on it; **the journal no longer reverses a payment's entry by hand** (`409 ledger.reverse_payment_instead`). `GET /api/payments/day-totals` (`payments.read`) gives the day's money by method, person and till; it is not the cash in the drawer. The payment list and its export hold refunds (negative amount, `kind`) and `reversesId`, `reversedById`, `reason`. On screen (az, en, uk, pl): a posted invoice that owes the buyer has **Give money back**; **Sales > Payment receipts** has **Reverse** on a record and a **Day total** tab; the payment window has the till field. **Upgrade:** the payments and refunds tables are rewritten once and are locked while that runs; migrations `AddRefunds`, `AddPaymentReversal`, `AddRefundReversal` and, in Identity, `GrantRefundReverseAndSellerRights`, which gives the Sales role payments, money back and return credit notes and the Accountant role `payments.refund` and `payments.reverse` in every company, with an audit entry (own roles do not change).
- **Price-setting documents can be posted and unposted (API only).** `POST /api/catalog/price-setting/documents/{id}/post` and `/unpost`, right `catalog.prices.post` (Admin only by default). A post writes one price per filled cell from the document's date, keeps what a same-date row held, takes the number `PRS` of the posting day's UTC year and freezes the document. It is refused with `422` for a document with nothing to write or a date before today (`catalog.price_date_past`, unless `allowPastDates` is on), with `409 catalog.price_setting.not_draft` for a second post, and with `403 catalog.price_setting.cost_forbidden` when the document holds the cost list and the caller may not read costs. An unpost puts back what each row replaced, or removes it, and the document keeps its number; it is refused with `409 catalog.price_setting.price_changed_later` when a later document or card changed that price, and then nothing changes. An unpost does not yet check whether a posted invoice took the price; the invoice itself does not change. No migration and no screen yet.

### Documentation

- New: what is new in 0.1.5 (az, en).

## [0.1.4] - 2026-12-24

### Changed

- **Setting a price needs `catalog.prices.post`.** `PUT /api/catalog/price-lists/{id}/items` and the **Add price** button on the product card now need it, and only the Admin role holds it. The starter roles Accountant and Warehouse could set prices before and cannot after the upgrade; no screen or API changes what a role holds, so ask an Administrator to set the prices. A price is at most 99999999999999.9999 with four decimals. A `validFrom` before today (UTC) is refused with `422 catalog.price_date_past`, unless someone with `catalog.settings.manage` switches `allowPastDates` on (`GET` and `PUT /api/catalog/price-settings`; off by default). An omitted date is today.
- **Price list on sales orders and invoices, on screen.** A new order or invoice starts with the company's default price list; choosing a product fills its price for the document's date, a product with no price leaves the field empty with a note, and after a change of list or date the prices stay until **Update prices from the list** is pressed. A credit note has none.
- **A goods receipt has a date.** The form starts at the company's today and takes an earlier day, which becomes the date of the document, of its movements and of its journal entry, and the year of the number. Refused: a day after today, before 1 January 2000, or on or before the latest posted count of a received product in that warehouse (`inventory.counted_since`). A date more than 31 days back asks with its own warning. Issues and transfers are still dated today. The movement list and its export have a `Date` column.
- **Every sales and stock document names the employee who did it.** A posted sales invoice, credit note, goods receipt, issue, transfer, stock count, opening stock and the cancel of an opening stock keeps the employee's id and name. Without a choice the server uses the signed-in user's own employee; an employee of another company is refused (`400 identity.employee_unknown`) and an inactive one is refused (`409 identity.employee_inactive`). The name is copied at posting, so a later rename does not change it, and the database refuses a change after posting. No screen asks for an employee. **Upgrade:** migrations `AddEmployeeToInvoice` and `AddEmployeeToStockDocument`.
- **A company can close its books through a date.** **Settings > Company > Books closed until** (`identity.company.manage`; only a day before today; audited with the old and new value). No goods receipt, stock posting, invoice, credit note, payment or ledger reversal is then dated on that day or earlier (`400 identity.period_closed`; posting a credit note draft answers `400 sales.credit_note_period_closed`), and a draft written before cannot be posted. A sale date inside the closed period is not refused, and a retried ledger posting keeps its old date; the screen warns about unresolved ones. Nothing changes until a date is set. **Upgrade:** migration `AddTenantClosedUntil` adds one nullable column.
- **A non-payer's invoice prints no VAT.** The PDF of an invoice, a return credit note and a price credit note, and the draft preview, print one amount per line and one total for a company that is not a VAT payer: no net, rate, VAT column or VAT words. The status is the one stored on the document, so a payer's documents print as before. The preview of an invoice draft whose stored status differs from the one on its issue date answers `409 sales.vat_status_changed`, as posting does. No company can record a status yet, so nothing changes for anyone.

### Added

- **Opening stock.** **Warehouse > Documents > Opening stock** takes in the goods a company already had, with a date from 2000 to today, quantity and unit cost above zero, as document `IQ`. New permission `inventory.opening` (Admin only). Refused for a product that already moved in that warehouse, and outside Azerbaijan and Ukraine. Each line is posted against the new equity account `000` (an existing chart gets it once). It can be cancelled with reversal movements while no product of it has moved since; the document and its number stay. Do not enter real company data until your accountant has confirmed account `000`. API: `POST /api/inventory/opening-stock` and `POST /api/inventory/opening-stock/{id}/cancel`. **Upgrade:** migration `AddOpeningStock` adds the cancel columns and their guard to stock documents.
- **Price-setting drafts (API only).** `GET`, `POST`, `PUT` and `DELETE /api/catalog/price-setting/documents` keep a draft of new prices for up to 20 price lists, 5000 products and 20000 prices (reads need `catalog.read`, writes `catalog.write`). The cost list is never shown to, or touched by, a user without `inventory.cost.read`. A draft cannot be posted yet and no screen uses it. **Upgrade:** migration `AddPriceSetting` adds five tables with row-level security.

### Documentation

- New guide: opening stock (az, en). Updated: price lists on documents, receipt date, employees, books closed until.

## [0.1.3] - 2026-12-24

### Changed

- **ErpCore no longer starts with a database login that is too powerful.** The app stops with one line when the database owner's login
  (`ConnectionStrings__erpcore_migrations`) is set on it, or when it signs in as a superuser, a role that bypasses row-level security, or the owner of the ledger tables. The shipped compose file needs no change. If you run your own setup with one
  container that migrates itself, split it: first run the image with `--migrate` and both connection strings, then run the app with
  `ConnectionStrings__erpcore` only, as `erpcore_app` ([self-hosting](docs/self-hosting.md#database-roles-and-connection-strings)).
- A connection string that cannot be read now stops the start with one line that names the setting, without the database driver's message.
- **The stock value needs "see cost" (`inventory.cost.read`).** Without it, the stock report and its CSV and XLSX files show quantities but no value, total value or comparison with the journal, and **Home** has no **Stock value** card. A custom role that must keep seeing the value needs the permission. API: in `GET /api/reporting/stock` `value`, `totalValue` and `reconciliation` can be null, and in `GET /api/reporting/dashboard` `stock.value`.
- **A payment cannot be dated after the company's today.** The API answers `400 payments.date_future` and records nothing. An integration that enters payments ahead of their date must wait for the day. Payments already stored keep their date.
- **A credit note that only lowers a price needs `sales.credit_price`** as well as `sales.credit` (`403 sales.credit_price_required`), on create and on post. Returned goods are unchanged. Admin and the starter Accountant role have it; a custom role has it only after you add it.
- **Stock count differences reach the journal.** Posting a count writes one entry per line with a difference: a surplus as income, a shortage as expense, at average cost, on the count's date. **Counts posted before this change are never booked.** A company that already has a chart of accounts does not get the two new accounts and roles by itself: add two accounts, set both roles by API and retry the listed failures (see the ledger guide). Do not use a count to enter opening stock: the surplus is booked as income.
- **A used product keeps its unit.** Once a product has a stock movement, a stock count line (also a draft), a line of an open sales order or a line of a posted invoice, the server refuses a change of its unit (`catalog.unit_in_use`); create a new product instead. An invoice draft saved before a unit change does not post until it is saved again (`sales.line_unit_stale`).
- **An account added before the first posting no longer stops the standard chart.** Until a company has a journal entry, each posting adds the template accounts it is missing and maps only the roles that clearly point at them. Nothing the company made is changed.
- **Azerbaijani account names and journal texts.** A new company in Azerbaijan gets the standard accounts under their Azerbaijani names, and a new journal entry is described in Azerbaijani (for example **Satış qaiməsi**, **Mal mədaxili**). A company that has the English names has its accounts renamed once, at its next posting, where the name is still the standard English one; a chosen name is kept. Entries already posted are not changed. Other countries are unchanged. **Upgrade:** a new ledger migration adds `ledger.accounts.name_settled`.
- **A product or warehouse saved without a code gets one** from the company's code rule (`P-00001`, `A-001`). A typed code is kept. With the rule switched off the answer is `422 numbering.code_series_disabled`. A file import still needs a code in every row. The web form of a product may be left blank; a saved product cannot lose its code; the warehouse form still asks for one.
- **The refusals of an automatic code read in the app language** (az, en, uk, pl; az, uk and pl without a native read).
- **The account emails follow the page's language:** the sign-up confirmation, the password reset and the "an account already exists" note are Azerbaijani when the person used the Azerbaijani page, English otherwise.
- **Trial balance with opening and closing balances; the account card loads in pages of 100 lines.** CSV and XLSX come later.
- **Groundwork for companies that are not VAT payers (part 1 of 3).** An invoice stores the VAT status it was priced under, and posting refuses a draft priced under another status (`409 sales.vat_status_changed`). No company can record a status yet, so nothing changes for anyone. **Upgrade:** a new sales migration.
- **Groundwork for limiting a member to some shops or warehouses (server part 1; nothing to set yet).** No one can be limited in this version: saving a limit answers `409 identity.location_scope_not_available`, so nobody's access changes. A new migration adds `identity.membership_scopes` and `identity.membership_locations`.
- Azerbaijani app texts use one word per thing (text only).
- **Every company has the standard price types**: **Maya** (cost), **Satış** (the default where the company has no default list) and **Topdan** (wholesale) are made at sign-up, and for an existing company at the next start of the server. A list that already has one of these names is taken over with its prices. A default list named Maya stays an ordinary list: rename or empty it first if it holds cost prices. Any other list named Maya, or spelled differently (such as "maya"), stays visible to everyone who reads price lists: rename or empty it too. Without `inventory.cost.read` Maya does not exist on any catalog route or export (404), and the audit log shows `***` for every price. No sales order or invoice can use Maya. Adding a price list needs the new permission `catalog.prices.post` (Admin only by default); a custom role with `catalog.write` loses that until it is given. The button that made the standard lists is gone. One additive migration, `AddStandardPriceKind`.
- **Price list on sales orders and invoices, server part**: `GET /api/sales/price-lists` and `GET /api/sales/price-lists/{id}/prices` (up to 100 products on a date), both with `sales.write`. An order and an invoice keep an optional `priceListId` and answer with `priceListName`. The screens do not use it yet. Migration `AddDocumentPriceList`.
- **Lists with no button say why**: the units list says it is a fixed list, payment receipts say a payment is recorded from a posted invoice, an empty stock movements list names the documents that make a movement. Web only.

### Added

- **Employees:** **Settings > Employees** keeps the company's own list of employees (name, shop or warehouse, sign-in, active). An employee is deactivated, never deleted. API: `GET`, `POST` and `PUT /api/identity/employees`, `POST /api/identity/employees/own`. New permissions `identity.employees.read` (Admin, Accountant, Sales, Warehouse) and `identity.employees.manage` (Admin), also granted to existing companies. No document asks for an employee yet. **Upgrade:** new migrations add the table `identity.employees`.
- **Stock balances without the stock report:** a member who may read stock and the catalog but has no stock report, such as a seller, finds **Stock balances** under Sales and Warehouse: one search by name, code or barcode shows each product's quantity per warehouse, without cost or price.
- **API: stock of a list of products and a product by its barcode:** `GET /api/inventory/stock` (up to 100 products per warehouse, no cost) and `GET /api/catalog/barcodes?code=`. No new permission.

### Documentation

- New guides: first week, before you enter real data, price credit notes, database login (az, en).

## [0.1.2] - 2026-12-24

### Added

- **The invoice can be shown and shared from a phone:** the PDF opens on a screen of its own with **Share**, **Print** and **Download**. Tried in a phone-sized browser, not on a real phone. The invoice and return forms also fit a phone.
- **Stock document numbers and journals.** Every goods receipt, goods issue, warehouse transfer and posted stock count gets a number for the company and year; documents posted before the upgrade stay without one. Receipts, issues and transfers open as a list with filters. API: `GET /api/inventory/documents` and `/documents/{id}`.
- **A company time zone** (**Settings > Company**). Stock documents, journal entries, stock as of a date and report defaults use the company's date, not UTC. A sales document dated after the company's today is refused.
- **Price lists on screen:** create the standard two lists with one button, or add your own.
- **Invoice and credit note PDFs** print in Azerbaijani, Ukrainian, Polish or German by the company's country, otherwise in English, in a new layout.
- **A posted invoice says whether it is paid, part paid or still owed** (needs `payments.read`).
- **Load products and customers from an XLSX or CSV file (API only, no screen; prices are not loaded).** It checks first and saves only with `apply=true`; it needs the read and write permission of the record. API: `GET /api/metadata/records/{entity}/import/template`, `POST /api/metadata/records/{entity}/import`.
- **A warning after posting** names each stock line that went in or out at cost 0.
- **Refusals and the warning before posting read in plain words:** a refusal on a document form no longer ends in `[code · id]`; the code and trace id stand on their own small line you can select and copy for support. Too little stock says what to do next, and the warning before posting tells apart a warehouse that is short from goods only reserved for other documents (a reservation alone does not stop posting). A post refused from the Sales documents list is said the same way as from inside the document.
- **Open windows:** see them all in one list, find the ones with unsaved changes, close all at once.
- **Units in reports:** each row of the stock report and the sales analysis shows its unit, CSV and XLSX have a **Unit** column, and a total that would add different units is empty (`null` in the API).
- **The question before posting stock shows what you are posting:** a goods receipt, issue, transfer or stocktaking lists its lines, their number and the total quantity of each unit. A receipt also shows each line's amount and the total cost without VAT. A reopened stocktaking waits until its products are read. On a short screen only the list scrolls, so the totals stay in view.
- **So does the question before posting an invoice or a credit note:** it names the warehouse and lists the lines with units and amounts, their number, the total quantity of each unit and the amount. A credit note for a **Price reduction** shows each new price, with no warehouse or total quantity, since nothing moves. The amounts include VAT and are labelled as on the document.
- **The screen says why a button is off:** a line under the journal, document, address, contact person and group buttons says what to do first, and pressing a greyed button shows the reason beside it.

### Changed

- **Warehouse screens name the product and show its unit.** Stock movements, posted stock documents, stocktaking and the **Actions** window show the name with the code in grey, not the code alone. Quantities show their unit, and they and report quantities have no extra zeros. Saved sales orders and product cells in lists show the name too.
- **While you enter a stock document**, each line shows the product code and the unit, and a refusal for lack of stock names the product first.
- **The restore script is stricter.** It stops when the clone is not at the backup's version, always builds the app from the clone, and never overwrites `.env`, `certs`, `data/files` or `plugins`; the new `--set-aside` renames them first.
- **Only what works is shown:** menu items and buttons with no screen yet are hidden, and the **Cash and bank** section is gone until it has a screen.
- **Screens and PDFs read more clearly:** PDFs print unit names and words instead of codes; form labels sit next to their fields; a typed name that was not chosen is shown as not chosen; a refused sales line is named; the base currency is shown in **Settings > Company**; the stock report says what its difference means.
- **Buttons follow your rights:** Create buttons that your role does not allow are no longer offered, for example a payment receipt or a return for the Sales role. Without the right to change them, the product, customer and supplier lists offer no **Create**, **Copy** or deletion mark, the product card is locked, and customer and supplier cards have no **Copy**. **Warehouses** and **Stocktaking** offer no **Create** without `inventory.write`.
- **Stock work starts on a stock screen:** after sign-in the Warehouse role lands on **Goods receipt**, not on **Customers**.
- **Units of measure** lists the units by name, without the UN code.
- **A posted invoice tells a member who cannot make a credit note who can:** an accountant or an administrator. A posted credit note no longer carries the notice about correcting it with a credit note.
- **The stock count list's period** (and its CSV and XLSX downloads) goes by a posted count's document date, the date the list shows. A draft, and a count posted before the upgrade, go by the day they were started in the company's time zone. 0.1.1 used the start day in UTC.
- **The `inventory:` source key is reserved** on stock receipts, issues and transfers: other callers get `422 inventory.source_key_reserved`.
- **Stock costs need the new permission "see cost" (`inventory.cost.read`).** Admin, Accountant and Warehouse have it; Sales does not, and a custom role has it only after you add it. Without it, stock balances, movements, documents and exports show quantities but no cost. The places under Known limits still show cost.
- **Invoices show what the goods cost only with "see cost" (`inventory.cost.read`).** Without it, the API's invoice and credit note answers leave out
  the cost. Sales does not have the permission, and a custom role has it only after you add it.
- **Managing members who see cost.** A member who manages members but lacks this permission can no longer assign Accountant or Warehouse, or change or act on a member who already holds either.
- **Access tokens are read from the `Authorization` header only.** A client that sent one in the `access_token` query parameter or form field
  must send it in the header.

### Fixed

- **On a new goods receipt, goods issue or stock count with few lines, the product list opens whole:** it was cut off by the box of the document.
- **Reports offer only what your rights allow:** a member no longer sees a report tab, **Print** or a CSV or XLSX button that the server would refuse.
- **Close on a return started from the Returns list goes back to the list,** not to the invoice.
- **Home** says that nothing needs attention also to a member who may read only one of the two counts.
- **On a phone,** the **Saved.** message stands above the Save bar, not over it; stock document and stocktaking cards no longer show a bare line count or an empty comment; the product card's price table fits; the groups panel of a list starts folded.
- A tab scrolled almost out of the open-windows strip no longer leaves a lone close button.
- **Invoice PDFs rendered at the same moment could place text past the margin** (0.1.1 too). A stored PDF is served as it is: after upgrading, open the ones that matter and check the layout.
- The language picked on the sign-in page stays after sign-in.
- On a phone, the sales report, receivables, the stock report and the account box on the account card fit the screen.
- On a phone, a long document title keeps its date beside it.
- Saving a new product without a kind says **Kind: choose Goods or Service**, not "Goods: is required".
- **A restore no longer reports failure when `ERPCORE_PORT` holds an address** (0.1.1 did), for example `127.0.0.1:8080`: the script asks that address for `/health` and compares the row counts.
- **A backup can be taken after a failed upgrade.** `scripts/backup.sh` no longer fails when the new version could not update the database and ErpCore is down.

### Known limits

- Cost still shows in the ledger screens, the stock report, the dashboard's stock value and the audit log, to anyone allowed to open them.
- A code rule for products and warehouses can be saved through the API, but no code is assigned from it yet.
- **The 0.1.1 restore script**, which you run when you go back to 0.1.1, reports failure when `ERPCORE_PORT` holds an address, for example `127.0.0.1:8080`: it stops with `/health ... was not green after 180s` even when the app is healthy, and does not compare the row counts. The data is restored by then: do not run it again. Check `/health` at that address and compare `counts.txt` by hand.
- An invoice dated after the company's today (possible before the upgrade) stops new invoices in that series from posting until that day.
- After going back to 0.1.1, the numbers of invoices issued after the upgrade are handed out again.

### Upgrade notes

This release changes the database; the upgrade applies the changes by itself. No new setting is needed. Make a backup first ([Upgrading](docs/self-hosting.md#upgrading)).

Goods receipts, goods issues, warehouse transfers and stock counts posted before the upgrade stay without a number. They are not renumbered.

## [0.1.1] - 2026-12-22

### Added

- **Backup and restore are one command each** ([self-hosting](docs/self-hosting.md#backup)). `scripts/backup.sh` stops `erpcore-app` for the dump, starts it again however it ends, and writes one folder with the database dump, `data/files`, plugins, certificates, `.env` and row counts. `scripts/restore.sh` refuses a target that is not empty, empties the restored sessions, waits for `/health` and compares the row counts.
- **Settings > Sessions:** a company Admin sets the session lifetime in hours on the Settings page (1 to 720). It was API only in 0.1.0.
- **Create a return from the Returns list.** The **Create** button opens a picker of posted invoices and then the credit note form. An empty Returns list says how to start one.
- **Product and customer pickers in the reports.** The sales, stock and receivables report filters choose a product or customer from a list instead of typing an id or text. The CSV and XLSX links carry the same filters.
- **The product form's VAT rate is a list** of the company's enabled rates, with the company's standard rate preselected on a new product once one is set in **Settings > Company**, **Tax** tab; a new company has none. A rate that was turned off stays visible, marked "not in force", on a product that already holds it.
- **Empty screens say what to do next:** an empty list offers "Create the first one", and Home and the account card show a short hint.
- **A fuller demo company:** `scripts/local-up.sh --seed` now creates two warehouses, six customers, three suppliers, eight products, two price lists, 14 posted invoices over the last 75 days with payments and one credit note, so Home, the receivables ageing and the key figures are not empty.

### Changed

- **Posting a stock document reads as finished.** After Post on a receipt, issue or transfer, the Post button is off, not yellow with a wait cursor, and **New** is the main action. While the request is out, the screen says it is posting and ignores a second click. After 30 seconds without an answer it says the outcome is unknown. A failed post shows a reference number to quote.
- **Form errors in your language.** On record, settings, account, price, group, contact, warehouse and invitation forms, a missing or invalid value is
  named in the app's language instead of in the browser's own bubble.
- **Unit names:** invoice lines and the credit note form show the unit's name (for example "Piece") instead of its code (for example C62). The printed invoice PDF still prints the code.
- **Azerbaijani:** four messages in Studio and the decimal-number message now use « » quotation marks like the rest of the Azerbaijani text.
- **An opened customer order** shows the customer, the product names and the units, not empty fields and codes.
- **Post and close** on goods receipts, goods issues and transfers, in the same toolbar as the other documents. After posting, no post button is left.
- **The `sales:` source key is reserved:** `POST /api/inventory/receipts`, `/issues` and `/transfers` refuse a `sourceKey` that starts with `sales:` (`422 inventory.source_key_reserved`).
- **Data Protection keys:** outside Development the host logs one error at start if stored keys are unencrypted ([how to clean up](docs/self-hosting.md#data-protection-keys)). The certificate password is no longer kept on the options object.
- **Token requests:** the name of the `Authorization` scheme (`Bearer`) is read without regard to letter case, as RFC 9110 describes.

### Documentation

- [Self-hosting](docs/self-hosting.md): a new section "What leaves the installation": ErpCore has no telemetry, error reporting, update or licence check, analytics, external fonts or scripts; the installation never contacts us or any ErpCore-run server on its own. It sends data to a third party only where your administrator has set one up: a mail server (`SMTP_HOST`, required), and optionally a log collector (`OTEL_EXPORTER_OTLP_ENDPOINT`) or an AI model provider (`Ai:Provider`), both off until set. Checked by reading the code, not by a network capture.
- Self-hosting: `/Account/Login` returns 500 over plain http or behind a proxy that is not listed in `FORWARDED_KNOWN_PROXY` or `FORWARDED_KNOWN_NETWORK`. Serve HTTPS through a trusted proxy.
- [Self-hosting](docs/self-hosting.md): the commands, settings and defaults in the guide are corrected to match the deploy files.
- The README opens with a short demo, how to run it and "why ErpCore", in English, Azerbaijani, Ukrainian and Polish.
- A test now fails the build if the app or the web bundle starts to contact an outside address on its own.
- Self-hosting and the READMEs: the PFX files in `certs/` are now mode `600`, owned by user id 1654, instead of `644`. On an existing Linux install run `chmod 600 certs/*.pfx && sudo chown 1654:1654 certs/*.pfx`, restart the app and check `/health` ([OpenIddict certificates](docs/self-hosting.md#openiddict-certificates)).

### Upgrade notes

No migration and no setting is required. Note the version you run now (`git rev-parse HEAD`), get the new version, make a backup, build with `--pull`
and start again ([Upgrading](docs/self-hosting.md#upgrading)). The backup script arrives with this release, so that backup records the new version.
To go back, check out the version you noted and build again.

## [0.1.0] - 2026-12-21

First public release of the ErpCore core, under AGPLv3 with a plugin exception (see
[LICENSE-EXCEPTION.md](LICENSE-EXCEPTION.md)). ErpCore is before 1.0: expect gaps and breaking changes.

### What works

In the web app (English and Azerbaijani; the account pages follow the browser language):

- **Accounts and companies:** sign-up, email confirmation, login, password reset, accepting an invitation, company switching, and a users-and-roles
  screen to invite people, resend or revoke invitations, change a member's roles and disable a member.
- **Sign-in sessions:** disabling a member ends that person's sessions in that company only; their sessions in other companies stay. A password reset ends a person's sessions in every company. A company Admin can also end one member's sessions through the API (`POST /api/identity/members/{id}/sessions/revoke`; no screen yet). Every session also has an absolute lifetime counted from sign-in: 24 hours by default, which the company Admin can set from 1 to 720 hours through the API (`GET`/`PUT /api/identity/company/session-lifetime`; no screen yet). After that the person signs in again.
- **Catalogs:** customers, suppliers (with addresses, contacts and a second role), products and warehouses. Products have an article number and a group tree; customers and suppliers share one group tree. Lists have search and CSV/XLSX download.
- **Sales:** orders (with an optional warehouse and comment), invoices made from orders or from scratch, posting, PDF and draft preview, credit notes (goods return or price reduction), payment receipts, marking drafts for deletion, a view of how order, invoice, credit notes and payments are linked with the amount still to be paid, and **Comment** and **Responsible** columns in the journals.
- **Warehouse:** goods receipt, goods issue, transfer between warehouses and stock counts. Services have no stock: a receipt, issue or transfer of a service is refused, and so is posting a count of one.
- **Ledger:** posted documents write journal entries; trial balance, chart of accounts, the account card (one account's entries) and a list of posting failures. A new account's parent must already exist in the chart.
- **Reports:** dashboard, sales, stock balances (by warehouse or product, with **Reserved** and **Free** for today) and receivables, with CSV/XLSX export. A draft invoice warns when it asks for more than is free; nothing is blocked.
- **Settings:** company details and logo, legal details, number and date formats, VAT rates, negative stock, audit log with export.
- **Studio:** custom fields on customers, suppliers and products, with preview, apply and roll back.
- **Menu by role:** a member sees only the menu items, groups and sections their permissions allow; Admin sees all. The server checks every call whatever the menu shows.
- **Search everywhere** across customers, suppliers, products and posted sales documents. It and the list searches treat `i`, `ı`, `I` and `İ` as one letter.
- **Unsaved work:** the app asks before the menu, a company switch, another Studio entity or **Log out** drops a half-filled form.
- **Downloads follow the list:** records hidden as marked for deletion are left out of the export; customer, supplier and product exports show the group name; order and invoice exports include **Comment** and **Responsible id**.

Underneath: tenant isolation by PostgreSQL row-level security, gapless document numbers, an append-only double-entry
journal, idempotency keys on the main document commands, and plugins loaded through `ErpCore.Contracts`. ErpCore
calculates no interest of any kind ([ADR-0007](docs/adr/0007-no-riba.md)).

### Known limits

- **API only, no screen yet:** sending an invoice by email; deleting a sales order; price lists and
  barcodes (price lists can be read on screen); retrying a posting failure and journal reversal;
  mapping ledger account roles; a list of all journal entries.
- **Stock:** receipts, issues and transfers have no drafts, numbers or list. Transfers and stock-count adjustments are not
  posted to the ledger.
- **Comments:** a posted invoice's comment cannot be changed or erased, so do not put personal data in it.
- **Credit notes:** a draft cannot be changed. Only goods can be returned; a service is corrected with a price change. The form shows for each line what can still be credited and the current price.
- **Purchases, cash and bank:** there are no purchase, cash or bank documents. Their menu items are shown as
  "coming soon"; only the supplier and product lists work.
- **Languages:** the app can be used in English and Azerbaijani. Ukrainian and Polish catalogs exist but cannot be chosen yet. The invitation email is in Azerbaijani; the other account emails are in English. Some CSV/XLSX column headers are fixed English text (for example the payments export).
- **Demo data:** `scripts/local-up.sh --seed --locale az|uk|pl|de` creates a demo company of that country (`pl` is the default). There is no English or USD demo company, because no country pack bills in USD yet.
- **AI assistant:** off until the operator configures a model provider, and not yet tried with a live model. See the
  [guide](docs/ai-configurator.md).
- **MCP endpoint** (`/mcp`) has one tool, which lists the company's roles. Rules and Importing are skeletons.
- **Country data:** charts of accounts (Azerbaijan, Germany SKR03, Poland, Ukraine) are data files, not a statement of
  legal or tax compliance. The Azerbaijani chart still needs an accountant's review.
- **Plugin contracts** can change without notice until 1.0
  ([ADR-0006](docs/adr/0006-contracts-unstable-until-1-0.md)).
- **Unsaved work:** a company switch in another tab moves the open form to that company.
- **AI assistant limit:** each instance accepts at most 500 assistant proposals a day by default (`Ai__Limits__ProposalsPerInstancePerDay`).
- **Operations:** database migrations run in their own one-shot service `erpcore-migrate`, as the database owner. On a Linux host, `data/files/` must be owned by user id 1654.

### How to start

Build from source with Docker Compose. See the Quick start in [README.md](README.md): a local demo with sample data, or a
server install. A server needs about 2 GB of RAM, an SMTP server, three certificates (two for the token server, one that encrypts the session keys) and HTTPS in front of the app
([self-hosting](docs/self-hosting.md)).

### Upgrade notes

There is no earlier public release, so a new install needs no upgrade step. If you ran an earlier build of this code:

1. Back up the database, `data/files/` and `certs/`.
   Also create `certs/dataprotection.pfx` and set `DATA_PROTECTION_CERT_PASSWORD` in `.env` **before** the upgrade: the host does not start
   without it ([Data Protection keys](docs/self-hosting.md#data-protection-keys)). Stop `erpcore-app` before you upgrade.
2. Rebuild with `--pull` and start again ([Upgrading](docs/self-hosting.md#upgrading)). Migrations run at startup.
   New ones add nullable columns and new tables, with no backfill: `20261214034242_AddProductGroups`,
   `20261214040103_AddPartyGroups`, `20261214044008_AddOrderWarehouse` and
   `20261214050826_AddDocumentCommentAndCreator`.
   Also new since then: `20261215090000_EnforceAuditFunctionCustody` and the three
   `20261215...AddIdempotencySweepFunction` migrations (sales, inventory, payments).
3. Migrations now run in the one-shot service `erpcore-migrate`, and only it gets the owner's connection string. After
   upgrading, change the database owner's password and put the new value in `POSTGRES_PASSWORD` in `.env`
   ([self-hosting](docs/self-hosting.md#migrations-in-their-own-service)). With your own compose file, move
   `ConnectionStrings__erpcore_migrations` and `Database__MigrateOnStartup` to a one-shot `--migrate` service.
4. **Everyone signs in once after the upgrade.** The signed-in session now lives in the database table `identity.bff_sessions`, and the
   migration `RetireUnencryptedDataProtectionKeys` deletes the old unencrypted Data Protection keys. Email-confirmation, password-reset and
   invitation links that were not used yet must be sent again ([Upgrading](docs/self-hosting.md#upgrading)). A backup together with
   `certs/` and `.env` opens sessions: keep them apart ([Signed-in sessions](docs/self-hosting.md#signed-in-sessions)).
5. Check these behaviour changes if you use the API:
   - On sales orders, invoices and stock movements, `cursor` now means "older than".
   - `SIGNUP_ENABLED=false` in `.env` now closes sign-up; the compose file passes it as `Identity__SignUp__Enabled` (default `true`).
   - A return with a service line is refused (`sales.credit_not_goods`).
   - A credit note draft can no longer be changed (`sales.credit_note_fixed`).
   - Marking a product for deletion no longer makes it inactive.
   - Creating or updating a record without `data` answers `400 metadata.record_data_required`.
   - Creating or saving a product with a code another product already has answers `409 catalog.code_taken` (it was `400`).
   - A return credit note that names the same invoice line twice answers `400 sales.lines_invalid` (it was `500`).
   - Changing a member's roles, disabling a member, and resending or withdrawing an invitation answer `403 identity.cannot_manage_higher_member`
     when the member (or the invitation's roles) holds a permission the caller does not hold.
   - Order and invoice CSV and XLSX files end with two new columns, **Comment** and **Responsible id**.

Full list of what is ready and what is API only: [feature status](docs/status.md).
