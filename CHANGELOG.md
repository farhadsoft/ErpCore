# Changelog

Notable user-visible, operational and security changes.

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
