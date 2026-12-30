# Identity, Account Pages, and Host Browser Hardening

## What it is for

The Identity module (`src/Modules/Identity/`) and the host's account, session, and response-header pipeline (`src/Host/ErpCore.Api/Pages/Account/`, `src/Host/ErpCore.Api/Bff/`, `src/Host/ErpCore.Api/Hosting/`) handle user accounts, companies (tenants), memberships, roles, permissions, OpenIddict token issuance, the browser's cookie-backed session, Identity security audit events ([audit.md](audit.md)), and the browser hardening headers on every HTTP response.

## Feature status

| Feature | Status | Evidence |
|---|---|---|
| Company sign-up and email confirmation | DONE | `src/Host/ErpCore.Api/Pages/Account/SignUp.cshtml.cs`, `ConfirmEmail.cshtml.cs`, `ResendConfirmation.cshtml.cs`; `tests/ErpCore.IntegrationTests/Identity/SignUpTests.cs` |
| Sign-in, sign-out, lockout, and password reset | DONE | `src/Host/ErpCore.Api/Pages/Account/Login.cshtml.cs`, `ForgotPassword.cshtml.cs`, `ResetPassword.cshtml.cs`, `src/Host/ErpCore.Api/Bff/BffEndpoints.cs`; `AuthenticationTests.cs`, `RefreshAndLockoutTests.cs`, `AuthRateLimitTests.cs` |
| Browser session and company switching | DONE | `GET /bff/user`, `POST /bff/tenant` (`src/Host/ErpCore.Api/Bff/BffEndpoints.cs`), `GET /api/identity/me/tenants` (`TenantEndpoints.cs`), `src/Web/erpcore-web/src/auth/SessionBar.tsx`, `TenantSwitcher.tsx`; `TenancyTests.cs`, `SessionTicketTests.cs` |
| Session, account, invitation, and company security audit events | DONE | `ConnectEndpoints.cs`, `AccountService.cs`, `BffEndpoints.cs`, `MemberAdmin.cs`, `CompanyProfileService.cs`, `IdentityAuditEvents.cs`, `SessionAuditOptions.cs`; `SessionAuditTests.cs`, `IdentityEventAuditTests.cs` (PR #158, GH #115) |
| Baseline browser security headers (`X-Content-Type-Options: nosniff`, `Content-Security-Policy: frame-ancestors 'none'`, and Production HTTPS `Strict-Transport-Security`) | DONE | `src/Host/ErpCore.Api/Hosting/SecurityHeadersMiddleware.cs`, `src/Host/ErpCore.Api/Program.cs`, `src/Host/ErpCore.Api/appsettings.json`, `deploy/docker-compose.yml`, `.env.example`, `scripts/smoke-image.sh`; `tests/ErpCore.IntegrationTests/Auth/SecurityHeadersTests.cs`, `tests/ErpCore.IntegrationTests/Api/ProblemDetailsTests.cs` (PR #167, GH #161) |
| `Referrer-Policy: no-referrer` on every HTTP response | DONE | `src/Host/ErpCore.Api/Hosting/ReferrerPolicyMiddleware.cs`, registered first in `src/Host/ErpCore.Api/Program.cs`; `ReferrerPolicyTests.cs`, `ProblemDetailsTests.cs` (PR #162, GH #141) |
| Per-address rate limits on every anonymous account page, with the confirmation link in a bucket of its own (`auth-strict` and `auth-confirm`, 10 per 60 s each; the sign-in and own-password pages use `auth-sign-in`, 30 per 60 s) | DONE | `[EnableRateLimiting(HostRateLimiting.SignInPolicy)]` on `Login` and `OwnPassword`; `[EnableRateLimiting(HostRateLimiting.StrictPolicy)]` on `SignUp`, `ResendConfirmation`, `ForgotPassword`, `ResetPassword`, `AcceptInvitation`; `[EnableRateLimiting(HostRateLimiting.ConfirmPolicy)]` on `ConfirmEmail.cshtml.cs`; `src/Host/ErpCore.Api/Hosting/HostRateLimiting.cs`, `src/Kernel/ErpCore.Infrastructure/RateLimiting/AuthRateLimits.cs`, `RateLimiting:{Strict,SignIn,Confirm}`; `AuthRateLimitTests.cs` (PR #172, GH #160) |
| Account pages in Azerbaijani or English, following the browser's `Accept-Language` unless the reader picked a language with the switch on the page (cookie `erpcore.lang`; emails stay English). A language picked there is also the app's language after sign-in: the page leaves it for one day in `erpcore.lang.picked`, a script-readable cookie that holds only the language code, and the app stores it on the device and removes it at its next start | DONE | `src/Host/ErpCore.Api/Pages/PageText.cs`; `tests/ErpCore.IntegrationTests/Auth/AccountPageLanguageTests.cs`, `AccountPageSwitchTests.cs` |
| Workers without email: the administrator creates them with a user name (`name@123456`) and a first password, valid 7 days; the worker sets their own password at first sign-in; a forgotten one is replaced by **New first password**. At most 200 active, 30 created a day; no role that manages users or the company; the form asks for the lowest price (or **No limit**) when a ticked role can sell (`sellingLimit`, optional in the API) | DONE (not checked in a browser by Doc Writer) | `POST /api/identity/members/workers`, `/members/{id}/first-password`, `GET /members/sign-in-code` (`Endpoints/MemberEndpoints.cs`, `Infrastructure/MemberAdmin.Workers.cs`, `AccountService.Workers.cs`, `Pages/Account/Login.cshtml.cs`, `OwnPassword.cshtml.cs`, `members/NewWorkerDialog.tsx`); `WorkerSignInTests.cs`, `Members.worker.test.tsx` |
| Accepting company invitations (new and existing users) | DONE | `src/Host/ErpCore.Api/Pages/Account/AcceptInvitation.cshtml.cs`, `Invitations.cshtml.cs`; `InvitationAcceptTests.cs`, `InvitationLifecycleTests.cs` |
| Member and invitation administration (invite, resend, revoke, roles, disable) | PARTIAL | Screen **Settings > Users and roles** lists members, invites, resends, revokes, changes an active member's roles and disables a member (`members/Members.tsx`, `Members.test.tsx`, PR #417, PR #465). A disabled member cannot be enabled again (no such endpoint); roles and their permissions have no screen (`Identity/Endpoints/MemberEndpoints.cs`; `MemberAdminTests.cs`, `InvitationLifecycleTests.cs`, `IdentityEventAuditTests.cs`) |
| Selling limit of a member (a price list less a largest discount) | PARTIAL (set, changed and removed under **Settings > Users and roles**; sales documents are [checked against it](sales.md#16-lowest-selling-price-of-a-member-pr-1161); the member list shows it; saving has no version check) | `Identity/Endpoints/MemberEndpoints.cs`, `Infrastructure/MemberAdmin.cs`, `Domain/MembershipSellingLimit.cs`; `SellingLimitTests.cs`, `MembershipSellingLimitTests.cs` (PR #1149); `PriceFloorCheck.cs` (PR #1161); `members/SellingLimitDialog.tsx`, `Members.limit.test.tsx` |
| Company profile and logo | DONE | UI: **Settings > Company** (`settings/CompanyTab.tsx`, PR #285); API in `CompanyEndpoints.cs` (`CompanyProfileTests.cs`, `LogoSanitizerTests.cs`, `IdentityEventAuditTests.cs`) |
| Company payment term (due date of an invoice saved without one) | DONE (not checked in a browser) | UI: **Settings > Company** (`settings/PaymentTermSetting.tsx`); API `PUT /api/identity/company/payment-term` (`CompanyEndpoints.cs`); `PaymentTermTests.cs`, `PaymentTermMigrationTests.cs` (PR #1727) |
| Company display format (number, money, percent, date) | DONE | UI: **Settings > Formats** (`settings/FormatsTab.tsx`; screens read it through `i18n/companyFormat.tsx`, PR #285); API `GET`/`PUT /api/identity/company/display-format`, permission `identity.formats.manage` (`DisplayFormatTests.cs`, `DisplayFormatValidationTests.cs`, PR #228) |
| Company legal details (IBAN, second tax number, legal form, e-qaimə switch) | DONE (stored and edited; nothing uses them yet) | UI: **Settings > Legal details** (`settings/LegalTab.tsx`, PR #369); API `PUT /api/identity/company/legal` (PR #364, `CompanyLegalDetailsTests.cs`) |

## Browser response headers (`ReferrerPolicyMiddleware` & `SecurityHeadersMiddleware`)

Both are registered first in `src/Host/ErpCore.Api/Program.cs`, above `UseExceptionHandler()`, and both write their headers in `Response.OnStarting`. So early antiforgery `400` responses, rate-limit `429` responses, API `401`/`404` responses, account Razor Pages, static files, SPA fallback routes, and production `500` Problem Details responses (written after `UseExceptionHandler()` clears the headers) all carry them (`SecurityHeadersTests.cs`, `ReferrerPolicyTests.cs`, `ProblemDetailsTests.cs`):

1. **`Referrer-Policy: no-referrer`** — always sent (`ReferrerPolicyMiddleware.cs`), so a one-time token in a query string never leaves in a `Referer` header.
2. **`X-Content-Type-Options: nosniff`** — always sent (`SecurityHeadersMiddleware.cs`), so a browser never runs a file as a type it was not served as.
3. **`Content-Security-Policy: frame-ancestors 'none'`** — always sent, so no other site can show ErpCore in a frame (`SecurityHeadersMiddleware.cs`).
4. **`Strict-Transport-Security: max-age=<MaxAgeSeconds>`** (no `includeSubDomains`, no `preload`) — sent **only** when all four conditions hold:
   - the host environment is `Production` (never in `Development` or `Staging`);
   - `SecurityHeaders:Hsts:Enabled` (`HSTS_ENABLED` in `deploy/docker-compose.yml` and `.env.example`, default `true`) is `true`;
   - `Request.IsHttps` is `true` when the response starts: direct TLS, or `X-Forwarded-Proto: https` from a proxy listed in `ForwardedHeaders:KnownProxies` / `KnownNetworks`;
   - `Request.Host.Host` is not loopback (`localhost`, `127.0.0.1`, `[::1]`, or `::1`).

   `SecurityHeaders:Hsts:MaxAgeSeconds` (`HSTS_MAX_AGE_SECONDS`) defaults to `31536000` (one year) in `src/Host/ErpCore.Api/appsettings.json`; `0` sends `max-age=0` so browsers forget the rule, and a negative value stops the host at startup (`HostSecurityHeaders.AddHostSecurityHeaders`, `ValidateOnStart`). `app.UseHsts()` is not used: it cannot see a header the exception handler cleared. Self-hosters should read "Browser security headers" in `docs/self-hosting.md` before changing these, because a browser that has seen HSTS refuses plain `http://` for that host name until the time runs out.

## User workflows

### 1. Create a company and confirm email

Role needed: none (anonymous).

1. Open `/Account/SignUp` (`src/Host/ErpCore.Api/Pages/Account/SignUp.cshtml`).
2. Fill in **Company name**, **Country** and **Base currency** (lists; Azerbaijan and AZN are chosen), answer **Does the company pay VAT?** (nothing is chosen beforehand), fill **Tax ID** (required if it pays, at most 20 characters), **Your email** and **Password** (the rule is under the field), then click **Create account**. A company that does not pay VAT gets VAT on no document; an Azerbaijani one that does starts with 18 % as its default rate (decision 181).
3. Open the emailed `/Account/ConfirmEmail?userId=...&code=...` link (`src/Host/ErpCore.Api/Pages/Account/ConfirmEmail.cshtml.cs`). Opening it confirms nothing: enter **The password you chose at sign-up** and click **Confirm the address** (GH #1719). Somebody who does not know that password follows **I do not know that password** to the password reset (workflow 3), which also confirms the address. In `Development` with no SMTP host the message is written to the log instead of sent (`src/Kernel/ErpCore.Infrastructure/Email/LoggingEmailTransport.cs`). The page allows 10 requests per 60 seconds per client address in its own `auth-confirm` bucket and answers `429` past that (PR #172). Password tries on this page are also limited per account, 5 per 300 seconds; the password reset stays open.
4. Result: the company starts with the roles `Admin`, `Accountant`, `Cashier` (a day at the counter: `sales.read`, `sales.write`, `sales.post`, `sales.credit`, `payments.read`, `payments.write`, `payments.refund`, `parties.read`, `parties.add_customer` (adds a customer without a credit limit or group and changes none) and read access to products, stock and employee names; no report, no sending, no undoing of a payment; companies created earlier do not get it), `Sales`, `Shop manager` (everything `Sales` may do, and `payments.shop_expense`), `Shop expenses` (only `payments.shop_expense`, ticked beside `Cashier` for whom the administrator wants; companies created earlier do not get it and their `Cashier` keeps what it holds), `Warehouse`, and `Price editor` (only `sales.price.edit`: types prices and discounts on sales documents, ticked beside another role; every company gets it, also one created earlier) (`src/Modules/Identity/ErpCore.Modules.Identity/Domain/StarterRoles.cs`), the first user holds `Admin` (`*`), and confirming the email commits an atomic `identity.account` / `email_confirmed` row in `audit.global_entries` with raw `ip` and `userAgent` (`AccountService.cs`, `IdentityEventAuditTests.cs`). Every response on this route also sends `Referrer-Policy: no-referrer`, so the confirmation token in the URL never leaks in a `Referer` header (`ReferrerPolicyTests.A_link_page_sends_no_referrer`).
5. If the confirmation link was lost, open `/Account/ResendConfirmation`, enter **Email**, and click **Send the link again** (`src/Host/ErpCore.Api/Pages/Account/ResendConfirmation.cshtml`).

### 2. Sign in, switch company, and log out

Role needed: confirmed user with at least one active `tenant_memberships` row (`TenancyTests.cs`).

1. Open `/` or `/bff/login` (`src/Host/ErpCore.Api/Bff/BffEndpoints.cs`), which redirects to `/Account/Login`.
2. Enter **Email or user name** and **Password** and click **Sign in** (`src/Host/ErpCore.Api/Pages/Account/Login.cshtml`). A worker without email who types a first password is taken to **Choose your own password** before anything else (`OwnPassword.cshtml.cs`).
3. Result:
   - On success, `/connect/token` records `identity.session` / `login` in the active company's `audit.entries` (`ConnectEndpoints.cs`, `SessionAuditTests.cs`), OpenIddict issues tokens on the backchannel, the host stores them in the HttpOnly `__Host-erpcore` cookie (`src/Host/ErpCore.Api/Bff/BffAuthentication.cs`), and the SPA loads.
   - On failure before a company is chosen, `AccountService` records `identity.session` / `login_failed` (or `lockout` on the attempt that locks the account) in `audit.global_entries` with `reason` (`identity.invalid_credentials`, `identity.locked_out`, `identity.sign_in_throttled`, or `identity.email_not_confirmed`). The page shows one message for a wrong password, an unknown address and a locked or throttled account. Failed attempts are counted in memory: 5 per 900 s for one account from one client address (`RateLimiting:SignInFailures`), after which that client is refused for that account until the window ends, and 20 per 900 s for one account from all addresses (`RateLimiting:AccountFailures`), which locks the account for 15 minutes. A password reset ends the lockout and starts both counts afresh. Unknown-email failures are deduplicated per client IP for `Audit:UnknownLoginDedupeSeconds` (default `300` seconds), and rate-limited requests write no row (`AccountService.cs`, `Login.cshtml.cs`).
   - Background token refreshes (`src/Host/ErpCore.Api/Bff/BffTokenRefresher.cs`) record `identity.session` / `token_refresh` at most once per `(userId, tenantId)` every `Audit:RefreshDedupeSeconds` (default `300` seconds); a refused refresh records `refresh_denied` in the token's own company (`ConnectEndpoints.cs`).
4. If the user belongs to more than one active company (`GET /api/identity/me/tenants`), pick another company in the company menu beside the product name in the top bar (`src/Web/erpcore-web/src/auth/TenantSwitcher.tsx`; moved there by PR #229). That sends `POST /bff/tenant` with `{ "tenantId": "<guid>" }`, records `identity.session` / `company_switch` in the target company's `audit.entries`, and reloads the SPA scoped to that company. With unsaved work on screen the app first asks "Changes are not saved. Do you want to leave?" (PR #420, `TenantSwitcher.test.tsx`).
5. Click your user button at the top right and choose **Log out** in the menu (`src/Web/erpcore-web/src/auth/SessionBar.tsx`; a plain button in the session bar before PR #201). That posts to `POST /bff/logout`, revokes the refresh token at OpenIddict, records `identity.session` / `logout` (fail-open, so a database fault never blocks sign-out; `BffEndpoints.cs`), clears the cookies, and redirects to `/`.

### 3. Reset a forgotten password

Role needed: none (anonymous). A link is sent to an account that has a password or a confirmed address; using it also confirms an unconfirmed address (GH #1719).

1. Open `/Account/ForgotPassword` (`src/Host/ErpCore.Api/Pages/Account/ForgotPassword.cshtml`), enter **Email**, and click **Send a reset link**.
2. Open the emailed `/Account/ResetPassword?userId=...&code=...` link (`src/Host/ErpCore.Api/Pages/Account/ResetPassword.cshtml`).
3. Enter **New password (at least 12 characters)** and click **Save the password**.
4. Result: the password update and an `identity.account` / `password_reset` row in `audit.global_entries` commit in the same transaction before the identity session is signed in (`AccountService.cs`, `IdentityEventAuditTests.cs`). The page then shows `"The password is saved. You can sign in now."`, and **Go to sign in** opens `/Account/Login`. Every response on `/Account/ResetPassword` — `200`, a missing-antiforgery `400`, a rate-limit `429`, or an unhandled production `500` — sends `Referrer-Policy: no-referrer`, so the reset token never leaves in a `Referer` header (`ReferrerPolicyTests.cs`, `ProblemDetailsTests.cs`).

### 4. Invite a member and accept an invitation

Role needed to invite and manage: `identity.members.manage` (held by `Admin`; `src/Modules/Identity/ErpCore.Modules.Identity.Contracts/IdentityPermissions.cs`).
Role needed to list members and roles: `identity.members.read` / `identity.roles.read`.
Role needed to accept: the invited recipient (no company permission needed).

1. Call `POST /api/identity/members/invitations` with `{ "email": "<address>", "roles": ["Sales"] }` and an authenticated `Admin` session plus `X-XSRF-TOKEN` (`src/Modules/Identity/ErpCore.Modules.Identity/Endpoints/MemberEndpoints.cs`).
2. Result: returns `201 Created` with `{ "membershipId": "<guid>" }`, and commits the `Invited` membership together with an `identity.invitation` / `sent` row (`membershipId`, `ip`, `userAgent`) in `audit.entries` in one transaction (`MemberAdmin.cs`). The invitation email is valid for `Identity:Invitations:ExpiryDays` days (default `14`, range `1`–`30`; `src/Modules/Identity/ErpCore.Modules.Identity/Application/InvitationOptions.cs`).
3. **Recipient without a password:** open the emailed `/Account/AcceptInvitation?userId=...&membershipId=...&code=...` link (`src/Host/ErpCore.Api/Pages/Account/AcceptInvitation.cshtml`), fill **Choose a password (at least 12 characters)**, and click **Save the password and accept**. The password is saved, the email is confirmed, the membership moves from `Invited` to `Active`, and `identity.invitation` / `accepted` is written atomically (`AccountService.cs`, `InvitationAcceptTests.cs`). Every status code on this route (`200`, antiforgery `400`, rate-limit `429`, production `500`) sends `Referrer-Policy: no-referrer`.
4. **Recipient who already has an account:** open `/Account/Invitations` (`src/Host/ErpCore.Api/Pages/Account/Invitations.cshtml`), sign in when challenged, and click **Accept** next to the company name; the membership is activated and `identity.invitation` / `accepted` is written atomically.
5. **The same actions through the API:**
   - `GET /api/identity/members` (`identity.members.read`) — list company members and invitation statuses.
   - `GET /api/identity/members/names` (`audit.entries.read`) — id and email of active and disabled members only, for the audit log's user filter.
   - `GET /api/identity/roles` (`identity.roles.read`) — list company roles.
   - `POST /api/identity/members/{membershipId}/invitation/resend` (`identity.members.manage`) — rotate the nonce, reset expiry, send a fresh email, and write `identity.invitation` / `sent` (`204 No Content`).
   - `POST /api/identity/members/{membershipId}/invitation/revoke` (`identity.members.manage`) — mark a pending invitation `Revoked` and write `identity.invitation` / `revoked` (`204 No Content`).
   - `PUT /api/identity/members/{membershipId}/roles` with `{ "roles": [...] }` (`identity.members.manage`) — replace a member's roles.
   - `POST /api/identity/members/{membershipId}/disable` (`identity.members.manage`) — disable a member (`MembershipStatus.Disabled`). A pending invitation is refused with `409` `identity.invitation_pending`: revoke it instead. The member's signed-in sessions in this company end in the same transaction (their next request answers `401`); their sessions in other companies stay (GH #6).
   - `POST /api/identity/members/{membershipId}/sessions/revoke` (`identity.members.manage`) — end the member's signed-in sessions in this company only, without disabling them (`204`; GH #6). Same gate as disable: a membership of another company is `404`, your own is `403` `identity.cannot_revoke_own_sessions` (sign out instead), a member who holds more than you is `403`, a pending invitation is `409` `identity.invitation_pending` and a revoked one `409` `identity.invitation_revoked`. It writes `identity.session` / `revoked` with the membership id and the number of sessions ended, nothing personal. Their sessions in other companies and their refresh tokens there stay; only the user's own password reset ends every session of the user (`identity.session` / `revoked_all` in `audit.global_entries`). A lockout ends no session.

#### On screen (PR #417)

1. Open **Settings > Users and roles**. You see email, roles, status and the invitation's expiry (in the browser's time zone). Listing needs `identity.members.read`; without it the screen says you have no permission.
2. Type an email, tick roles and press **Invite**. The form is shown only to users who can read roles (`identity.roles.read`); sending needs `identity.members.manage`.
3. For a pending or expired invitation press **Resend** or **Revoke**. **Revoke** asks first.
4. Inviting an address that already has a pending invitation shows a message with a **Resend** button for it.
5. On an active member's row press **Change roles**, tick roles and press **Save**. The new list replaces the old one. Only roles whose permissions you hold are offered, plus those the member already has. **Change roles** is not shown without `identity.roles.read`.
6. Press **Disable** and confirm. The member loses access to the company.

Neither **Change roles** nor **Disable** is on your own row. Without `identity.members.manage` the screen shows no actions (`members/Members.tsx`).

### 5. View or update company profile and logo

Role needed: any signed-in member to read; `identity.company.manage` (`Admin`) to update (`src/Modules/Identity/ErpCore.Modules.Identity/Endpoints/CompanyEndpoints.cs`).

1. Call `GET /api/identity/company` to read `name`, `taxId`, `addressLine1`, `addressLine2`, `city`, `postalCode`, `email`, `phone`, `hasLogo`, `iban`, `secondTaxId`, `legalForm`, `issueEQaime`, and `baseCurrency` (the ISO 4217 code set when the company was created, for example `AZN`; read-only, no request changes it).
2. Call `PUT /api/identity/company` with JSON `{ "name", "taxId", "addressLine1", "addressLine2", "city", "postalCode", "email", "phone" }` to update the seller details printed on documents (`204 No Content`). The change and an `identity.company` / `profile_updated` row (`companyId`, `ip`, `userAgent`) commit together in `audit.entries` (`CompanyProfileService.cs`). The phone is stored on each invoice and credit note at posting and printed on it (`Sales/Infrastructure/SellerAddressSnapshot.cs`, PR #1504).
3. Call `PUT /api/identity/company/logo` with `multipart/form-data` holding one image file of at most 512 KB (`CompanyProfileService.MaxLogoBytes`). The sanitized image and an `identity.company` / `logo_updated` row commit together (`204 No Content`; `CompanyProfileTests.cs`, `LogoSanitizerTests.cs`, `IdentityEventAuditTests.cs`).
4. Read the display format with `GET /api/identity/company/display-format` (any member): `{"format": null}` until one is saved. Save it with `PUT` on the same path and `{"format": {…}}`, or clear it with `{"format": null}` (`identity.formats.manage`, `Admin`; `204`). The fields are listed in [../user/en/api-appendix.md](../user/en/api-appendix.md); an invalid value answers `400` (`identity.display_format_invalid`). Invoice and credit-note PDFs made after a save use it too ([what they print](sales.md#what-the-printed-invoice-and-credit-note-show), PR #1504).
6. **Session lifetime** (GH #6, T78-08): `GET /api/identity/company/session-lifetime` (`identity.company.manage`) answers `{ "hours": 24, "minHours": 1, "maxHours": 720 }`. A sign-in lasts at most that many hours from the moment the password was entered, however active the user is; a company switch does not restart it. Change it with `PUT` on the same path and `{ "hours": <1..720> }` (`204`); anything else, or no value, is `400` `identity.session_lifetime_invalid`, and the database refuses a value outside the bounds too. The change applies at once to this company's signed-in sessions (a lower value ends those already older) and to no other company's, and writes `identity.company` / `lifetime_updated` with the old and new value. When the lifetime ends, the session's row is deleted, the next request answers `401` and the user signs in again. The token server signs nobody in without the password once the lifetime has passed since it was typed: its login cookie keeps that time, and the host gets it as `auth_time`, so neither a visit to an account page nor a later sign-in without a password moves it (`ConnectEndpoints.cs`, `SessionLifetimeLoginTests.cs`, GH #727). The screen is **Settings > Sessions** (`settings/SessionTab.tsx`): one box, **Session lifetime (hours)**, read with the `GET` answer, whose bounds it prints in the hint and never holds itself; a refused save names what was typed and the allowed hours, in the app's language (`settings.session.invalid`, PR #1656). The tab is offered only to a member who holds `identity.company.manage`.
5. Save the legal details with `PUT /api/identity/company/legal` and `{ "iban", "secondTaxId", "legalForm", "issueEQaime" }` (`identity.company.manage`; `204`). Send all four: an empty value clears a text field, and a missing `issueEQaime` is refused. Spaces are removed from the IBAN and it is upper-cased; a wrong shape or checksum answers `400` `identity.company_invalid`. Limits: second tax number 20 characters, legal form 50. A new company issues e-qaimə by default. The audit entry holds only the last four IBAN characters (`CompanyProfileService.cs`, `Iban.cs`).
7. **Payment term** (PR #1727). Open **Settings > Company**, type the days in **Payment term, days** and press **Save payment term**. Only `identity.company.manage` (`Admin`) can change it; for others the box is greyed out (`PaymentTermSetting.tsx`). Allowed: whole days from 0 (due on the invoice date) to 365. An empty box means 14 days.
   - API: `PUT /api/identity/company/payment-term` with `{ "days": 30 }` or `{ "days": null }` (`204`). Another value, or no `days`, is `400` `identity.payment_term_invalid` (`CompanyEndpoints.cs`). `GET /api/identity/company` returns `paymentTermDays`.
   - The change and an `identity.company` / `term_updated` audit row, with the old and new value, commit together (`CompanyProfileService.cs`).
   - Result: an invoice saved without a due date is due on its date plus the term, also one made from a customer order (`Invoice.SetDates`, `SalesService.cs`). The date is printed on the invoice (`PaymentTermTests.cs`).
   - A draft saved earlier keeps its date. To apply the current term, empty **Due date** on the **Additional** tab and save. Changing only the invoice **Date** does not move the due date (`documents/draft.ts`).
   - A posted invoice never changes. A credit note always gets 14 days (`Invoice.cs`).

### 6. Set a member's selling limit

A selling limit says the lowest price a member may sell at: the price of a price list, less a largest discount. Sales orders, invoices and price credit notes are checked against it: see [Sales, lowest selling price](sales.md#16-lowest-selling-price-of-a-member-pr-1161) (PR #1161). The audit log screen lists each change.

On screen: **Settings > Users and roles**, **Selling limit** on the member's row (`members/SellingLimitDialog.tsx`, `Members.limit.test.tsx`; steps in the [user guide](../user/en/invitations.md#selling-limit-of-a-member)). The **Selling limit** column of the list shows it (`sellingLimit` of `GET /api/identity/members`). The API calls below do the same as the dialog.

Role needed to read: `identity.members.read`. Role needed to change or lift: `identity.members.manage`. Both are held by `Admin` (`StarterRoles.cs`). A member limited to locations is refused all three routes (`MemberEndpoints.cs`).

1. Take the member's `membershipId` from `GET /api/identity/members`. For the price list, take an `id` from `GET /api/catalog/price-lists`.
2. Call `PUT /api/identity/members/{membershipId}/selling-limit` with `{ "priceListId": "<guid>", "maxDiscountPercent": "5.00" }`. Result: `204`.
   - No `priceListId` (or `null`) means the company's default price list.
   - `maxDiscountPercent` is a decimal **string** from 0 to 100, with at most 2 decimals. A JSON number is refused. No value means 0: the list price itself is the lowest price.
3. Read it with `GET` on the same path. Result: `200` `{ "limited": true, "priceListId": …, "maxDiscountPercent": … }`, or `"limited": false` with both values `null`.
4. Lift it with `DELETE` on the same path. Result: `204`, also when there was no limit.

Refusals on change (`MemberAdmin.cs`, `SellingLimitTests.cs`):

| Case | Answer |
|---|---|
| Your own membership | `403` `identity.cannot_change_own_selling_limit` |
| A member with more access than you | `403` `identity.cannot_manage_higher_member` |
| The member has full access and so do you (`PUT` only; any other caller gets the `403` above) | `409` `identity.member_has_full_access` |
| A revoked invitation | `409` `identity.invitation_revoked` |
| The cost list, or a list this company does not have | `400` `identity.price_list_not_found` |
| A discount outside the rules above | `400` `identity.max_discount_invalid` |
| A member of another company, or an unknown id | `404` `identity.member_not_found` |

An invited member can be limited before the first sign-in. The limit stays when an invitation is revoked and the person is invited again. Every change is written to the audit log with the old and new values (`SellingLimitTests.cs`).

## How to test it in the UI

### Users and roles (PR #417)

1. Sign in as `Admin` and open **Settings > Users and roles**.
2. Invite a new address. Expected: "Invitation sent to …" and a row with status "Invitation pending" and an expiry time.
3. Invite the same address again. Expected: a message that it already has a pending invitation, with a **Resend** button.
4. Press **Resend**, then **Revoke** and confirm. Expected: a notice each time; the row's status becomes "Invitation revoked".

### Settings screen (PR #285)

Sign in as Admin. Tests: `src/Web/erpcore-web/src/settings/`.

1. Open **Settings > Company**, change the phone and press **Save**. Expected: "Saved."; the value stays after a reload.
2. Change the name and open another tab without saving. Expected: "Changes are not saved. Do you want to leave?"
3. Open **Formats**, choose **One format for the company**, change the decimal separator and press **Save**. Expected: amounts on other screens use it without a reload.
4. Open the **Tax** tab, change the default rate and press **Save**. Expected: the new default stays after a reload.
5. Open the **Warehouse settings** tab, tick **Allow stock to go below zero** and press **Save**. Expected: "Saved.".

### Payment term (PR #1727)

Not tried in a browser by Doc Writer. Sign in as `Admin`.

1. Open **Settings > Company**, type 30 in **Payment term, days** and press **Save payment term**. Expected: the value stays after a reload.
2. Open **Sales > Sales documents**, press **Create**, fill in the invoice and leave **Due date** on the **Additional** tab empty. Press **Save**. Expected: the due date is 30 days after **Date**.
3. Back in **Settings > Company**, type 400 and press **Save payment term**. Expected: a message that asks for whole days from 0 to 365; the term stays 30.
4. Empty the box and save. Expected: a new invoice gets 14 days, and the invoice of step 2 keeps its date.

### Legal details tab (PR #369)

1. Sign in as Admin and open **Settings**, then the **Legal details** tab.
2. Type an IBAN with a wrong check digit and press **Save**. Expected: "Not saved: The IBAN is not valid: …", naming what you typed, in the app's language, and your text stays (`settings/LegalTab.tsx`, PR #1656).
3. Type a valid IBAN with spaces and press **Save**. Expected: "Saved."; the IBAN shows without spaces, in capitals.
4. Untick **The company issues e-qaimə**, press **Save** and reload. Expected: the box stays unticked.

### Browser security headers (PR #167)

1. Start the local stack with demo seed data (`README.md`):
   ```sh
   scripts/local-up.sh --seed
   ```
2. Open Chrome, Edge, or Firefox, open DevTools (**Network** tab), and go to `http://localhost:8080/Account/Login`.
3. Click the `Login` document request and read **Response Headers**:
   - **Expected result:** HTTP `200` with `x-content-type-options: nosniff`, `content-security-policy: frame-ancestors 'none'`, and `referrer-policy: no-referrer`. `strict-transport-security` is **absent**, because the local stack runs as `Development` over plain HTTP on `localhost`.
4. Sign in as `admin@demo.example.com` / `Demo!Passw0rd#1`, then inspect `/` (the SPA shell), one static JS or CSS asset, and `/api/identity/me/tenants`:
   - **Expected result:** every response carries `x-content-type-options: nosniff` and `content-security-policy: frame-ancestors 'none'`, and none carries `strict-transport-security`.
5. Check the framing protection: open `about:blank` in another tab and run `document.body.innerHTML = '<iframe src="http://localhost:8080/Account/Login"></iframe>'` in the console.
   - **Expected result:** the browser refuses to render `/Account/Login` in the frame and reports a `frame-ancestors` violation.
6. To see HSTS itself, run the host as `Production` behind TLS with the proxy listed in `FORWARDED_KNOWN_PROXY`, and check that a public host name gets `strict-transport-security: max-age=31536000` while `localhost` does not (`SecurityHeadersTests.Production_sends_HSTS_only_over_trusted_HTTPS_to_a_public_host`). Read "Browser security headers" in `docs/self-hosting.md` first: once a browser has the header, it refuses plain `http://` for that host name until the time runs out.

### `Referrer-Policy: no-referrer` (PR #162)

1. With the same local stack, open DevTools (**Network** tab, **Preserve log** on) and go to `http://localhost:8080/Account/ForgotPassword`.
2. Type `admin@demo.example.com` into **Email** and click **Send a reset link**.
3. Read the reset link from the container log. `LoggingEmailTransport` logs `Email to <address>: <subject>` followed by the body, and `EmailTemplates.Compose` writes `intro`, a blank line, then `<action>: <link>`, so the link lands three lines below the subject. Keep the lines after the match:
   ```sh
   docker compose -f deploy/docker-compose.local.yml logs erpcore-app | grep -i -A 4 "email to"
   ```
4. Open the `/Account/ResetPassword?userId=...&code=...` URL from the log and click the `ResetPassword` document entry in **Network** → **Headers**:
   - **Expected result:** HTTP `200`, and **Response Headers** shows `referrer-policy: no-referrer`.
5. Click **Go to sign in** and inspect the `/Account/Login` request in **Network** → **Headers**:
   - **Expected result:** `/Account/Login` also returns `referrer-policy: no-referrer`, and its **Request Headers** contain **no `Referer` header**, so the `code` token in the `/Account/ResetPassword` query string was not sent.
6. Sign in as `admin@demo.example.com` / `Demo!Passw0rd#1` and inspect `/` and `/api/identity/me/tenants`:
   - **Expected result:** both carry `referrer-policy: no-referrer`.

### Confirmation-link rate limit (PR #172)

1. With the local stack running, send eleven confirmation requests from the same address:
   ```sh
   for i in $(seq 1 11); do
     curl -s -o /dev/null -w '%{http_code}\n' \
       'http://localhost:8080/Account/ConfirmEmail?userId=00000000-0000-0000-0000-000000000000&code=x'
   done
   ```
   - **Expected result:** the first ten answers are not `429` (an invalid code still reaches the page), and the eleventh is `429`. The window is fixed at 60 seconds (`RateLimiting:Confirm`), so waiting a minute clears it.
2. Check the refusal's headers with `curl -si` on a request that is over the limit:
   - **Expected result:** a `429` problem body, and — because both header middlewares run before the rate limiter — `referrer-policy: no-referrer`, `x-content-type-options: nosniff` and `content-security-policy: frame-ancestors 'none'` are present.
3. The two buckets are independent, which a browser cannot show: `AuthRateLimitTests` proves that spending the `auth-confirm` budget leaves `/Account/Login` answering normally and the other way round.

### Security audit events (PR #158)

1. With the same local stack, sign in at `http://localhost:8080/Account/Login` as `admin@demo.example.com` / `Demo!Passw0rd#1` so the SPA loads.
2. Open DevTools → **Console** and run `await (await fetch('/api/audit/entries?entityType=identity.session&take=5')).json()`:
   - **Expected result:** the first entry has `"action": "login"`, a `"userId"` matching the admin user, and `"changes"` holding `ip` and `userAgent`.
3. Click your user button at the top right, choose **Log out** in the menu, sign in again with the same credentials, and re-run that `fetch`:
   - **Expected result:** both the `"logout"` entry from ending the previous session and the new `"login"` entry appear.

## Limits and known gaps

- **The CSP covers `frame-ancestors 'none'` only:** script and style source directives with nonces, `Permissions-Policy`, and COOP/COEP are not configured yet (GH #161 scope, `docs/self-hosting.md`).
- **Members screen limits:** you cannot change roles or disable a member on screen; use the API. The screen sends an `Idempotency-Key` with Resend and Revoke, but those endpoints do not read it, so a replayed resend sends a second email (`MemberEndpoints.cs`). The audit log has a screen ([audit.md](audit.md)).
- **The confirmation link has its own 60-second budget:** `/Account/ConfirmEmail` is limited per client address by `auth-confirm` (`RateLimiting:Confirm`, 10 per 60 s), separately from the `auth-strict` bucket the other account pages use, so confirmation clicks never spend the sign-in budget and the other way round (password tries there are also limited per account, 5 per 300 s; the password reset stays open) (GH #160 closed by PR #172). Past the limit the page answers `429` with a problem body; a user who clicks a confirmation link too often waits for the window to roll over.
- **Network-data erasure depends on the operator's cron line:** raw `ip` and `userAgent` on security events become `[erased]` when `scripts/audit-maintenance.sh erase-network` runs; PR #173 documents one daily cron line for it in `docs/self-hosting.md` → "Scheduling the erasure", and the application itself runs no scheduler (GH #163 closed). An install that never installs the line never erases; the check is that the newest `AuditRetention` / `NetworkErased` row is less than a day old (see [audit.md](audit.md)).
- **Invitation limits:** one company sends invitations to at most `Identity:Invitations:PerCompanyPerDay` different addresses (default `50`) in a rolling 24 hours, and the same address at most once per `Identity:Invitations:RecipientCooldownMinutes` (default `60`); over either, invite and resend answer `429` `identity.invitation_rate_limited` and send nothing. The limits are per company only, not per instance.
- **Saving a selling limit has no version check:** of two administrators, the later save wins. Sales documents are checked against the limit (PR #1161, [sales.md](sales.md#16-lowest-selling-price-of-a-member-pr-1161)).
- **One payment term per company:** there is no term per customer (GH #74). The audit log has no translated name for the setting; it is stored as `defaultPaymentTermDays` (`CompanyProfileService.cs`).
- **A member who later gets full access keeps the stored limit:** `GET` still answers `limited: true`, but it binds nobody who holds `sales.price.override` (`PriceFloorCheck.cs`). For a caller with full access, `PUT` is refused with `409` and `DELETE` removes it; any other caller gets `403` `identity.cannot_manage_higher_member` (`MemberAdmin.cs`).
- **Products only in four countries:** sign-up accepts any country, but VAT rates exist only for AZ, PL, UA and DE (`src/Modules/Catalog/ErpCore.Modules.Catalog/Domain/VatRates.cs`). A product needs a rate of the company's country, so in any other country no product can be added (`ProductRecordProvider.cs`, `ValidateAsync`: `catalog.vat_rate_invalid`). The sign-up page says so (`src/Host/ErpCore.Api/Pages/Account/SignUp.cshtml`, `country-hint`).
- **Money keeps two decimals in every currency:** sign-up also offers currencies with three or no decimals (`src/Host/ErpCore.Api/Pages/SignUpChoices.cs`). Ledger and payment amounts are `numeric(18,2)` (`LedgerDbContext.cs`, `PaymentsDbContext.cs`), and a payment with more than two decimals is refused (`PaymentsService.cs`, `IsAmount`). Prices keep up to four decimals (`PriceSetting.cs`).
- **Closing sign-up:** `Identity:SignUp:Enabled=false` (default `true`) turns `/Account/SignUp` off: no form, a posted one is refused with `403`, and the sign-in page hides its link (`src/Host/ErpCore.Api/Hosting/SignUpSwitch.cs`).
- **Instance-wide invitation settings:** `Identity:Invitations:ExpiryDays` (default `14`, range `1`–`30`) and `Identity:Invitations:DefaultTimeZone` (default `Asia/Baku`) apply to the whole host rather than per company (GH #138).
- **Safari over plain `http://localhost`:** the OIDC correlation and nonce cookies are always `Secure`; Chrome, Edge, and Firefox accept them on `http://localhost`, whereas Safari does not (`README.md`).
