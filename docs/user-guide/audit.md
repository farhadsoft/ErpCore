# Audit

## What it is for

The Audit module (`src/Modules/Audit/`) and kernel auditing helpers (`src/Kernel/ErpCore.Infrastructure/Auditing/`) keep an append-only trail of entity changes, report exports, and security events.

- **Company trail (`audit.entries`):** tenant-owned rows protected by PostgreSQL row-level security (`RlsSql.EnableFor`) and `prevent_mutation` / `protect_ledger` triggers (`src/Modules/Audit/ErpCore.Modules.Audit/Domain/AuditEntry.cs`). Readable by members holding `audit.entries.read`.
- **Global trail (`audit.global_entries`):** rows that belong to no single company (`GlobalAuditEntry.cs`, `[TenantGlobal]`), including `AppUser` entity writes, pre-company login failures and lockouts, and user-level email confirmation and password reset events. Never exposed through a tenant HTTP endpoint. `Tenant` entity writes are not here: they go to that company's own `audit.entries` (`IdentityEventAuditTests.The_company_entity_rows_stay_in_the_company_trail_not_the_global_one`).

## Feature status

| Feature | Status | Evidence |
|---|---|---|
| Automatic entity-change capture and redaction (`[Sensitive]` → `***`, `[PersonalData]` → `[personal]`) | DONE | `src/Kernel/ErpCore.Infrastructure/Auditing/AuditSaveChangesInterceptor.cs`, `AuditCapture.cs`, `src/Modules/Audit/ErpCore.Modules.Audit/Infrastructure/AuditSink.cs`; `AuditCaptureTests.cs`, `AuditAtomicityTests.cs`, `AuditedWriteTests.cs` |
| Security audit events (session, account, invitation, company) | DONE | `ConnectEndpoints.cs`, `AccountService.cs`, `BffEndpoints.cs`, `MemberAdmin.cs`, `CompanyProfileService.cs`, `IdentityAuditEvents.cs`, `AuditNetwork.cs`, `AuditTrail.cs`, `SessionAuditOptions.cs`; `SessionAuditTests.cs`, `IdentityEventAuditTests.cs`, `AuditTrailTenantTests.cs`, `AuditNetworkTests.cs`, `SessionAuditOptionsTests.cs` (PR #158, GH #115) |
| Report download audit entries | DONE | `src/Modules/Reporting/ErpCore.Modules.Reporting/Endpoints/ReportingEndpoints.cs` via `IAuditTrail.RecordAsync` |
| Read company audit entries with filters and paging | DONE | **Settings > Audit log** (`src/Web/erpcore-web/src/audit/AuditLog.tsx`, `AuditLog.test.tsx`, PR #306); `GET /api/audit/entries` (`AuditEndpoints.cs`, `AuditListTests.cs`, PR #291) |
| Export audit entries as CSV or XLSX (`GET /api/audit/entries/export`) | DONE | **CSV** / **XLSX** on the audit log screen; `AuditEndpoints.cs`, `AuditListTests.cs`; needs `audit.entries.read` |
| Audit retention (`purge`), legal holds (`hold`, `release`), and GDPR art. 17 erasure (`erase`, `erase-user`) | DONE | `20261207090000_AddAuditMaintenance.cs`, `scripts/audit-maintenance.sh`, `docs/self-hosting.md`; `AuditMaintenanceTests.cs` (GH #3) |
| 90-day network-data retention (`ip` and `userAgent` → `[erased]`), on a documented daily schedule | DONE | `20261208120000_AddAuditNetworkRetention.cs` (`audit.erase_network_before`) and `scripts/audit-maintenance.sh erase-network` (`Audit:NetworkDataRetentionDays` = `90`) (`AuditNetworkRetentionTests.cs`, PR #158, GH #115); the daily schedule is one operator-installed cron line in `docs/self-hosting.md` → "Scheduling the erasure", pinned by `NetworkRetentionScheduleTests.cs` (PR #173, GH #163 closed). The application runs no scheduler of its own |
| Values a reader may not see show as `***` in the list and the download | DONE (server; an Accountant of a company created before 0.1.8 does not see amounts of money paid out) | `AuditFieldMask.cs`, `AuditMasking.cs`, `AuditQuery.cs`; `AuditCostMaskTests.cs`, `CostPriceVisibilityTests.cs` (PRs #1720, #1724) |

## Values hidden by the reader's permissions

The log stores the real values. It hides them when they are read, from a reader without the permission (`AuditMasking.cs`).

| Shows as `***` | Permission needed | Registered in |
|---|---|---|
| Prices in every price list, sale prices too; old and new prices of price-setting documents; product card prices | `inventory.cost.read` | `CatalogModule.cs` |
| Stock costs: movements, balances, receipt and transfer drafts, transfer receipts | `inventory.cost.read` | `InventoryModule.cs` |
| Cost of a sales invoice and of its lines | `inventory.cost.read` | `SalesModule.cs` |
| Opening debt to a supplier | `inventory.cost.read` | `PaymentsModule.cs` |
| Debit and credit of journal lines; content and error text of posting failures | `ledger.read` | `LedgerModule.cs` |
| Amount of an expense, a money transfer, the owner's money or a supplier payment | `payments.out` | `PaymentsModule.cs`, `MoneyOut.cs` |

Who sees `***`:

1. Only `Admin` and `Accountant` of the ready-made roles can open the audit log. In a company created before 0.1.8 the Accountant has no `payments.out`, so they see `***` on amounts of money paid out. Everyone else of the two sees all values (`StarterRoles.cs`; `CHANGELOG.md`, 0.1.8; no migration grants `payments.out`).
2. No screen or API creates another role. `MemberEndpoints.cs` only lists roles.
3. So `***` is met by that older Accountant, or by a role made outside the program, directly in the database.

## Security events recorded (PR #158, GH #115)

Every security event serializes `changes` as a JSON array of `{ field, old, new }` items (`src/Kernel/ErpCore.Infrastructure/Auditing/AuditChanges.cs`) and includes raw `ip` (`AuthRateLimits.ClientIp`, or `"unknown"`) and `userAgent` (truncated to `256` characters, or `"unknown"`, `AuditNetwork.cs`). No security event records an email address, password, token, or invitation nonce.

| `entityType` | `action` | Table | Extra `changes` fields | Atomicity and noise rules | Source |
|---|---|---|---|---|---|
| `identity.session` | `login` | `audit.entries` (active company) | — | Fail-closed on authorization-code exchange | `ConnectEndpoints.cs` |
| `identity.session` | `token_refresh` | `audit.entries` (token's company) | — | Fail-closed; deduplicated per `(userId, tenantId)` for `Audit:RefreshDedupeSeconds` (default `300`, range `1`–`86400`); refresh rate-limit rejections write no row | `ConnectEndpoints.cs`, `SessionAuditOptions.cs` |
| `identity.session` | `company_switch` | `audit.entries` (target company) | — | Fail-closed when refresh switches `tenant_id` (`POST /bff/tenant`); not deduplicated | `ConnectEndpoints.cs` |
| `identity.session` | `refresh_denied` | `audit.entries` (token's own company; `audit.global_entries` only if token has no company) | `reason` (`invalid_grant`, `user_invalid`, `security_stamp_changed`, `membership_inactive`), optional `requestedTenantId` | Fail-closed; stays in the token's company so a caller cannot write into a foreign company; rate-limited requests write no row | `ConnectEndpoints.cs` |
| `identity.session` | `logout` | `audit.entries` (cookie's company; `audit.global_entries` if none) | — | **Fail-open** in `POST /bff/logout`: logs `LogoutAuditFailed` and finishes sign-out if the audit write fails | `BffEndpoints.cs` |
| `identity.session` | `login_failed` | `audit.global_entries` | `reason` (`identity.invalid_credentials`, `identity.locked_out`, `identity.sign_in_throttled`, `identity.email_not_confirmed`) | The page answers the same for every reason except `identity.email_not_confirmed` (given only after the right password). Unknown-email failures (`userId: null`) write at most one row per client IP every `Audit:UnknownLoginDedupeSeconds` (default `300`, range `1`–`86400`); known-account failures are never deduplicated; rate-limited requests write no row | `AccountService.cs`, `Login.cshtml.cs` |
| `identity.session` | `lockout` | `audit.global_entries` | `reason` (`identity.locked_out`) | Written on the wrong-password attempt that uses up the account's allowance (`RateLimiting:AccountFailures`, default 20 per 900 s from all client addresses); a client that used up `RateLimiting:SignInFailures` (default 5 per 900 s for one account) gets `identity.sign_in_throttled` instead and cannot lock the account alone | `AccountService.cs` |
| `identity.invitation` | `sent`, `accepted`, `revoked` | `audit.entries` (invitation's company) | `membershipId` | Written via `IAuditSink` in the same DB transaction as invite/resend, accept, or revoke | `MemberAdmin.cs`, `AccountService.cs`, `IdentityAuditEvents.cs` |
| `identity.company` | `profile_updated`, `logo_updated` | `audit.entries` (company) | `companyId` | Written via `IAuditSink` in the same DB transaction as `PUT /api/identity/company` or `PUT /api/identity/company/logo` | `CompanyProfileService.cs`, `IdentityAuditEvents.cs` |
| `identity.account` | `email_confirmed`, `password_reset` | `audit.global_entries` | — | Written via `IAuditSink` in the same DB transaction as `/Account/ConfirmEmail` or `/Account/ResetPassword` | `AccountService.cs`, `IdentityAuditEvents.cs` |

### Settings

Configured under `Audit` in `src/Host/ErpCore.Api/appsettings.json` (`SessionAuditOptions.cs`, validated at startup in `IdentityModule.cs`):

- `Audit:RefreshDedupeSeconds` — default `300` (`1` to `86400`).
- `Audit:UnknownLoginDedupeSeconds` — default `300` (`1` to `86400`).
- `Audit:NetworkDataRetentionDays` — default `90` (documents the retention cutoff; keep in step with `AUDIT_NETWORK_RETENTION_DAYS` when running `scripts/audit-maintenance.sh erase-network`).

## User workflows

### Read the audit log on screen

Role needed: `audit.entries.read` (`Admin`, `Accountant`).

1. Open **Settings > Audit log**. Result: the newest 50 entries.
2. Set filters and press **Apply**, or choose a **Period**. Result: matching entries only.
3. Press **CSV** or **XLSX**. Result: a file of all matching entries.

Details: [user page](../user/en/audit-log.md).

### 1. Read the current company's audit trail (API)

Role needed: `audit.entries.read` (granted to `Admin` via `*` and to `Accountant` in `src/Modules/Identity/ErpCore.Modules.Identity/Domain/StarterRoles.cs`).

1. Authenticate as `Admin` or `Accountant` in the target company (bearer token or browser session cookie).
2. Call `GET /api/audit/entries` with optional filters `entityType`, `entityId`, `userId`, `action`, `from` (included) and `to` (excluded), plus `cursor` and `take` (`1`–`100`, default `50`; `AuditEndpoints.cs`).
3. Result: `200 OK` with `{ items, nextCursor }`, newest first. Each item is `{ id, entityType, entityId, action, changes: [{ field, old, new }], userId, occurredAt, correlationId }`, from `audit.entries` for the current company only (enforced by PostgreSQL RLS; `AuditTrailTenantTests.cs`, `SessionAuditTests.cs`).
4. To download, call `GET /api/audit/entries/export` with the same filters and `format=csv` (default) or `xlsx`. 100,000 rows or more answers `413 reporting.export_too_large`. The download itself writes an audit entry. Field details: [API appendix](../user/en/api-appendix.md).

### 2. Erase raw IP addresses and user agents after 90 days (operator CLI)

Role needed: host operator running as `POSTGRES_USER` (migration role) via `scripts/audit-maintenance.sh` (`docs/self-hosting.md#network-data-retention`).

1. From the repository root, preview how many rows in `audit.entries` and `audit.global_entries` are older than the cutoff (`AUDIT_NETWORK_RETENTION_DAYS`, default `90`):
   ```sh
   scripts/audit-maintenance.sh erase-network
   ```
2. Apply the erasure with an explicit audit reason (optional `--tenant <company id>` narrows to one company; `--batch` defaults to `10000`):
   ```sh
   scripts/audit-maintenance.sh erase-network --apply --reason "network retention 2026-12"
   ```
3. Vacuum both audit tables so PostgreSQL reclaims old tuple versions:
   ```sh
   docker compose -f deploy/docker-compose.yml exec postgres psql -U erpcore -d erpcore -c "VACUUM audit.entries; VACUUM audit.global_entries;"
   ```
4. Result: `audit.erase_network_before` replaces `ip` and `userAgent` values older than the cutoff with `[erased]`, leaves all other fields intact, skips companies in `audit.legal_holds`, and appends an immutable `AuditRetention` row (`action = "NetworkErased"`).

### 3. Make the 90-day erasure run every day (operator cron, PR #173)

Role needed: the host operator, as the account that already runs `docker compose` for this install. That account is in the `docker` group, which is root-equivalent on the host; the line carries no password, because compose reads the secrets from `--env-file`. The application runs no scheduler, so without this line the retention policy never executes (GH #163, `docs/self-hosting.md` → "Scheduling the erasure").

1. Run workflow 2 once by hand, off-peak: the dry run, then one `--apply` run. A long backlog is erased in batches of 10 000 rows per table per call and the script loops until nothing is due, so the first run can take a while; later runs only find one day.
2. Open `crontab -e` as that account and install one line (the paths are examples):
   ```cron
   PATH=/usr/local/bin:/usr/bin:/bin
   30 3 * * * /opt/erpcore/scripts/audit-maintenance.sh erase-network --apply --reason "scheduled network retention" --env-file /opt/erpcore/.env >> "$HOME/erpcore-network-retention.log" 2>&1
   ```
   It runs daily at 03:30 host time for every company, and companies on legal hold are skipped exactly as in a manual run.
3. To change the period, put `AUDIT_NETWORK_RETENTION_DAYS=<days>` in front of the script path and set `Audit:NetworkDataRetentionDays` in `appsettings.json` to the same number, so the documented policy stays true. The line as written sets no period, so the script's default of 90 days is the policy.
4. Result each run: two lines appended to the log file, one per audit table —
   ```text
   audit.entries: N row(s) erased before <cutoff> (ip, userAgent), H company(ies) on legal hold skipped
   audit.global_entries: N row(s) erased before <cutoff> (ip, userAgent), H company(ies) on legal hold skipped
   ```
   — plus one `AuditRetention` row with `action = 'NetworkErased'`, written even when nothing was due. Its `correlation_id` is the run id, `erase-network-<UTC timestamp>-<pid>`.
5. Check that it is alive: the newest `NetworkErased` row must be less than a day old (the query is in `docs/self-hosting.md`). The redirect keeps no exit code and no cron mail is used, so that row is the alarm; if it is older than a day, the schedule did not run or it failed, and the log says why. Cron uses the host's local time, so a daylight-saving change can skip or repeat one run a year, which is harmless because a run only erases what is due.

`NetworkRetentionScheduleTests.cs` keeps the documentation honest: it asserts that the script's `AUDIT_NETWORK_RETENTION_DAYS:-90` default equals `Audit:NetworkDataRetentionDays`, that the documented block holds exactly one schedule line, that the line is daily and runs `erase-network --apply` with a non-empty `--reason` and an absolute `--env-file`, and that it carries no `--tenant`, no `--identifiers-file` and no period override, including as a crontab variable.

### 4. Subject erasure (GDPR art. 17), retention purge, and legal holds (operator CLI)

Role needed: host operator via `scripts/audit-maintenance.sh` (`docs/self-hosting.md#audit-retention-and-erasure`).

1. Put one subject identifier per line (at least 5 characters) in a `chmod 600` file and run `scripts/audit-maintenance.sh erase --tenant <company id> --identifiers-file subject.txt` (dry run), then add `--apply --reason "<reason>"` (or `erase-user --user <user id> --all-companies`). Matching tokens — including matching `ip` or `userAgent` values — become `[erased]` and one `AuditErasure` row is written.
2. To place or lift a company legal hold, run `scripts/audit-maintenance.sh hold --tenant <company id> --reason "<reason>"` or `release --tenant <company id>`.
3. To purge old rows, set `AUDIT_RETENTION_DAYS`, `AUDIT_GLOBAL_RETENTION_DAYS`, and `AUDIT_RETENTION_MODE` (`delete` or `blank`) and run `scripts/audit-maintenance.sh purge` (dry run), then add `--apply --reason "<reason>"`.

## How to test the audit log screen (PR #306)

1. Sign in as Admin and change a product's name.
2. Open **Settings > Audit log**. Expected: the newest entry is that change, with the old and new name under **Before** and **After**.
3. Choose **Action** = **Changed** and press **Apply**. Expected: only changes.
4. Press **CSV**. Expected: `audit-entries.csv` downloads and the screen stays.

## How to test it in the UI (hidden values, PRs #1720 and #1724)

Not tried in a browser. This checks that the ready-made roles still see stock costs. These steps show no `***`. An Accountant of a company created before 0.1.8 does not see amounts of money paid out; the server test `AuditCostMaskTests.cs` covers the hiding.

1. Sign in as `Admin`. Open **Warehouse > Goods receipt**, press **Create**, enter a product with a cost, and post.
2. Open **Settings > Audit log**. In **Record type**, type `StockMovement` and press **Apply**.
3. Open the newest entry. **Expected:** the unit cost and the total cost show as numbers.
4. Sign in as a member with the `Accountant` role and repeat steps 2 and 3. **Expected:** the same numbers.

## How to test it in the UI (PR #158)

These steps check the raw data with `fetch('/api/audit/entries')`; the same entries are also on the audit log screen. Opening `/api/audit/entries?entityType=identity.session&take=10` directly in a signed-in tab works too: since PR #169 the service worker's `navigateFallbackDenylist` (`src/Web/erpcore-web/src/hostPaths.ts`, used by `src/Web/erpcore-web/vite.config.ts` and pinned by `hostPaths.test.ts`) leaves every host path — `/api`, `/bff`, `/connect`, `/Account`, the callbacks, `/health`, `/mcp`, `/openapi` — to the network instead of answering with the app shell (GH #165).

1. Start the local demo stack (`README.md`):
   ```sh
   scripts/local-up.sh --seed
   ```
2. Open `http://localhost:8080/Account/Login` in Chrome, Edge, or Firefox, enter `admin@demo.example.com` and `Demo!Passw0rd#1`, and click **Sign in**. The SPA opens on the **Partnyorlar** (customer records) screen, because `App.tsx` starts with `view = 'records'` and `entity = 'customer'`; click **İdarə paneli** in the navigation if you want the dashboard.
3. Open browser DevTools → **Console** and run:
   ```js
   await (await fetch('/api/audit/entries?entityType=identity.session&take=10')).json()
   ```
   - **Expected result:** returns an object whose first item in `items` has `"entityType": "identity.session"`, `"action": "login"`, `"userId"` set to the admin's GUID, and `"changes"` containing `ip` and `userAgent` (no email, password, or token).
4. Click your user button at the top right and choose **Log out** in the menu (`src/Web/erpcore-web/src/auth/SessionBar.tsx`; before PR #201 it was a button in the session bar), sign back in on `/Account/Login` as `admin@demo.example.com` / `Demo!Passw0rd#1`, and run the same `fetch` in DevTools **Console**:
   - **Expected result:** the newest entry is the new `"login"` row and the entry immediately before it is `"action": "logout"`, both carrying `ip` and `userAgent`.
5. If signed in with an account that belongs to two active companies, open the company menu in the top bar (`src/Web/erpcore-web/src/auth/TenantSwitcher.tsx`; a dropdown in the session bar before PR #196), pick the other company, and run the same `fetch`:
   - **Expected result:** the newly selected company's trail begins with `"action": "company_switch"`.

## Limits and known gaps

- **Audit log screen filters:** the **Action** list does not offer `login_failed` or `lockout`, because those rows are only in `audit.global_entries`, which the screen does not read. Company details, logo, display format (changed, reset) and erasure events can be picked (`audit/AuditLog.tsx`, GH #324).
- **Retention holds only if the operator installs the cron line:** the application runs no scheduler, so `scripts/audit-maintenance.sh erase-network` executes only where the documented daily line from `docs/self-hosting.md` → "Scheduling the erasure" is installed (workflow 3 above; GH #163 closed by PR #173). The redirect in that line keeps no exit code and no cron mail is used, so the only alarm is the age of the newest `AuditRetention` / `NetworkErased` row. `Audit:NetworkDataRetentionDays` (`appsettings.json`) and `AUDIT_NETWORK_RETENTION_DAYS` must be changed together; `NetworkRetentionScheduleTests.cs` fails if the script default and the documented number drift apart.
- **No API endpoint for `audit.global_entries`:** global account events (`login_failed`, `lockout`, `email_confirmed`, `password_reset`) are queryable only in PostgreSQL by an operator, so no company administrator can see cross-company user activity (`IdentityEventAuditTests.cs`).
- **Database-owner tamper evidence:** triggers and role grants stop `erpcore_app`, not a PostgreSQL superuser or table owner; cryptographic hash chaining or an external WORM sink is tracked in GH #150.
- **Business tables outside audit erasure:** `erase`, `erase-network`, and `purge` touch `audit.entries` and `audit.global_entries` only; post-retention anonymisation of accounting tables is tracked in GH #153.
