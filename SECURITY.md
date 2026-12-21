# Security policy

## Reporting a vulnerability

Do not open a public issue or pull request for a security problem.

Report it privately with GitHub: open the **Security** tab of this repository and choose **Report a vulnerability**.

You can also report by email to the security contact address, **security@erpcore.dev**.

Please include:

- the affected component, and the version or commit,
- steps to reproduce or a proof of concept,
- the impact as you understand it.

We acknowledge a report within 5 working days.

## Coordinated disclosure

We follow a 90-day coordinated disclosure window, counted from the day we acknowledge your report. We aim to release a fix and an advisory within it, and we agree the publication date with you. If no fix is ready after 90 days, you may publish. We credit reporters who want credit.

## Supported versions

Only the latest release receives security fixes. Until the first release, only the `main` branch is supported.

## Scope

In scope: the code in this repository (API host, modules, kernel, web app, plugin loader and contracts, Docker and Compose files).

We are most interested in:

- tenant isolation: row-level security, the tenant setting on database connections, database roles,
- authentication and token issuance,
- the plugin loading path,
- the Ledger and Numbering modules.

Out of scope:

- third-party plugins and commercial modules (report these to their authors),
- installs that run the application database role as a superuser or table owner, because row-level security does not apply to such roles,
- the local test setup in `deploy/docker-compose.local.yml`, which has known passwords by design,
- attacks that need physical access or an already compromised host.

Plugins run inside the application process with full trust. Install only plugins you trust.

## Sessions after a password reset

A password reset ends every other session of the user: it revokes all their authorizations and refresh tokens in the same transaction as the new password, and the token server refuses any code or refresh token, and any login cookie, issued before the reset (security stamp check). An access token issued before the reset stays valid until it expires, at most 15 minutes; this is an accepted limit, not a vulnerability. The person who reset the password stays signed in.

## Access rules

- The business API and `/mcp` need authentication. Sign-in pages, health checks and `/api/build` (the build identifier) are open by design.
- `/mcp` accepts only a bearer token, not the browser session, and each tool acts for the company of that token.
- `/openapi` is open in Development and needs a token otherwise.

A change that weakens these rules is a security change and needs the owner's review.
