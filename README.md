# ErpCore

[English](README.md) · [Azərbaycan](README.az.md) · [Українська](README.uk.md) · [Polski](README.pl.md)

[![CI](https://github.com/farhadsoft/ErpCore/actions/workflows/ci.yml/badge.svg)](https://github.com/farhadsoft/ErpCore/actions/workflows/ci.yml) [![Release](https://img.shields.io/github/v/release/farhadsoft/ErpCore)](https://github.com/farhadsoft/ErpCore/releases) [![License: AGPL-3.0 with plugin exception](https://img.shields.io/badge/license-AGPL--3.0%20%2B%20plugin%20exception-blue)](LICENSE)

**ErpCore is an open-source, metadata-driven ERP for small and medium businesses, built on .NET 10, PostgreSQL 17 and React, and licensed AGPL-3.0 with a plugin exception.**

<p align="center"><img src="docs/assets/hero.gif" alt="Screen recording of the ErpCore web app: from an invoice to the ledger" width="800"></p>

## Run it on your computer

You need Git, Docker with Compose v2, and bash. No certificates and no mail server are needed.

```sh
git clone https://github.com/farhadsoft/ErpCore.git
cd ErpCore
scripts/local-up.sh --seed
```

Port 8080 must be free. Then open <http://localhost:8080> in Chrome, Edge or Firefox. The script builds the image from the source, starts it with PostgreSQL and creates a demo company with made-up data. Sign in as `admin@demo.example.com` with the password `Demo!Passw0rd#1`. The first build is the slow part: [Quick start](#quick-start) gives the time of one test and the other accounts.

[Why ErpCore, compared with 1C and Odoo](docs/why-erpcore.md)

ErpCore is a metadata-driven ERP for small and medium businesses. It is a .NET 10 modular monolith on PostgreSQL 17 with a React web app. Tenants are isolated by PostgreSQL row-level security, documents get gapless numbers, and the ledger is an append-only double-entry journal.

**Status: before 1.0, in active development.** Some business functions work through the API only and have no screen yet. Plugin contracts can change without notice until 1.0.

## What works today

**In the web app** (languages: English and Azerbaijani; the account pages follow the browser language). The full list is in the [changelog](CHANGELOG.md).

- **Accounts and companies:** sign-up, email confirmation, login, password reset, accepting an invitation, company switching. A users-and-roles screen invites people, resends or revokes invitations, changes a member's roles and disables a member. A worker with no email address can be added with a user name and a first password.
- **Catalogs:** customers, suppliers (addresses, contacts), products with groups, units and warehouses. Lists have search and CSV/XLSX download. Products and customers can be loaded from a file.
- **Sales:** orders, invoices (from an order or from scratch), posting, PDF, price lists and price setting (also from a file), returns (credit notes) with money back, and marking a draft for deletion.
- **Money:** taking a payment (also a customer's whole debt), payment receipts and the day total, tills and money transfers, expenses, supplier payments and what you owe suppliers, opening money and old debts. Supplier payments, supplier debts and old debts are only for a company that pays no VAT; customers' old debts only in Azerbaijan and Ukraine.
- **Warehouse:** goods receipt, goods issue, transfer between warehouses, stock counts and opening stock (also from a file; only in Azerbaijan and Ukraine).
- **Ledger:** journal entries written by posted documents, trial balance, chart of accounts, account card and a list of posting failures.
- **Reports:** dashboard, sales, stock balances and receivables, with CSV/XLSX export. Also sales and income by product, stock movements and transfer differences.
- **Settings:** company details and logo, number and date formats, VAT rates, negative stock, and the audit log with export.
- **Studio:** custom fields on customers, suppliers and products, with preview, apply and roll back.
- **Menu by role:** a member sees only what their permissions allow. The server checks every call whatever the menu shows.
- **Search** across customers, suppliers, products and posted sales documents.

Screens that are not built yet are not shown in the menu.

**Through the API only:**

- Deleting a sales order.
- Sending a posted invoice by email.
- Adding barcodes to products.
- Journal reversal and mapping ledger account roles.
- Retrying one posting failure (the screen retries all of them).
- Ending a member's signed-in sessions.
- The rule for automatic product and warehouse codes.

**Not usable yet:**

- AI configuration assistant. It is off until the operator configures a model provider; see [the guide](docs/ai-configurator.md).
- MCP endpoint (`/mcp`): it has one tool, which lists the company's roles.
- Rules and Importing modules: skeletons.
- Purchase documents, supplier orders and returns to suppliers; cash orders, bank accounts and bank statements.

Charts of accounts are included for Azerbaijan, Germany (SKR03), Poland and Ukraine, and industry templates for retail and services. These are data files. They are not a claim of legal or tax compliance for any country.

ErpCore does not calculate, post or print interest of any kind ([ADR-0007](docs/adr/0007-no-riba.md)).

## Screenshots

Made-up demo data: the customers, products and documents do not exist. Each picture follows your light or dark theme; select it for the 2x file.

<a href="docs/assets/screenshots/ui-v1-sales-journal-light@2x.png">
  <picture>
    <source media="(prefers-color-scheme: dark)" srcset="docs/assets/screenshots/ui-v1-sales-journal-dark.png 1x, docs/assets/screenshots/ui-v1-sales-journal-dark@2x.png 2x">
    <source media="(prefers-color-scheme: light)" srcset="docs/assets/screenshots/ui-v1-sales-journal-light.png 1x, docs/assets/screenshots/ui-v1-sales-journal-light@2x.png 2x">
    <img alt="Sales journal with a list of posted and draft invoices and their totals" src="docs/assets/screenshots/ui-v1-sales-journal-light.png">
  </picture>
</a>

<a href="docs/assets/screenshots/ui-v1-invoice-form-light@2x.png">
  <picture>
    <source media="(prefers-color-scheme: dark)" srcset="docs/assets/screenshots/ui-v1-invoice-form-dark.png 1x, docs/assets/screenshots/ui-v1-invoice-form-dark@2x.png 2x">
    <source media="(prefers-color-scheme: light)" srcset="docs/assets/screenshots/ui-v1-invoice-form-light.png 1x, docs/assets/screenshots/ui-v1-invoice-form-light@2x.png 2x">
    <img alt="Draft sales invoice with four product lines, VAT and totals" src="docs/assets/screenshots/ui-v1-invoice-form-light.png">
  </picture>
</a>

<a href="docs/assets/screenshots/ui-v1-home-light@2x.png">
  <picture>
    <source media="(prefers-color-scheme: dark)" srcset="docs/assets/screenshots/ui-v1-home-dark.png 1x, docs/assets/screenshots/ui-v1-home-dark@2x.png 2x">
    <source media="(prefers-color-scheme: light)" srcset="docs/assets/screenshots/ui-v1-home-light.png 1x, docs/assets/screenshots/ui-v1-home-light@2x.png 2x">
    <img alt="Home page with every section, its functions and the most used ones" src="docs/assets/screenshots/ui-v1-home-light.png">
  </picture>
</a>

<a href="docs/assets/screenshots/ui-v1-stock-light@2x.png">
  <picture>
    <source media="(prefers-color-scheme: dark)" srcset="docs/assets/screenshots/ui-v1-stock-dark.png 1x, docs/assets/screenshots/ui-v1-stock-dark@2x.png 2x">
    <source media="(prefers-color-scheme: light)" srcset="docs/assets/screenshots/ui-v1-stock-light.png 1x, docs/assets/screenshots/ui-v1-stock-light@2x.png 2x">
    <img alt="Stock balances report by warehouse and product, with quantities, values and CSV and XLSX export" src="docs/assets/screenshots/ui-v1-stock-light.png">
  </picture>
</a>

<a href="docs/assets/screenshots/ui-v1-product-card-light@2x.png">
  <picture>
    <source media="(prefers-color-scheme: dark)" srcset="docs/assets/screenshots/ui-v1-product-card-dark.png 1x, docs/assets/screenshots/ui-v1-product-card-dark@2x.png 2x">
    <source media="(prefers-color-scheme: light)" srcset="docs/assets/screenshots/ui-v1-product-card-light.png 1x, docs/assets/screenshots/ui-v1-product-card-light@2x.png 2x">
    <img alt="Product card with its fields and the price in force in each price list" src="docs/assets/screenshots/ui-v1-product-card-light.png">
  </picture>
</a>

### More screens

Each has a light and a dark file next to it (`-light`, `-dark`, and `@2x`); Studio has the light one for now. The sign-in, sign-up and reset pages come in Azerbaijani and English (`ui-v1-account-*`).

- [Members of the company and their roles, with pending invitations](docs/assets/screenshots/ui-v1-members-light@2x.png)
- [Audit log filtered by record type, with the changed fields of one entry](docs/assets/screenshots/ui-v1-audit-log-light@2x.png)
- [Company settings: name, tax number and contact details](docs/assets/screenshots/ui-v1-settings-light@2x.png)
- [Key figures: sales, receivables and stock at a glance](docs/assets/screenshots/ui-v1-key-figures-light@2x.png)
- [Customer catalog with groups and a list of records](docs/assets/screenshots/ui-v1-catalog-list-light@2x.png)
- [Customer card with credit limit, addresses and contact persons](docs/assets/screenshots/ui-v1-partner-card-light@2x.png)
- [A journal with no documents yet and the first action offered](docs/assets/screenshots/ui-v1-empty-state-light@2x.png)
- [Studio, the place where a customer entity is configured](docs/assets/screenshots/ui-v1-studio-light@2x.png)

### Logo

<img alt="ErpCore logo on a light background" src="docs/assets/screenshots/ui-v1-logo-light.png" width="360"> <img alt="ErpCore logo on a dark background" src="docs/assets/screenshots/ui-v1-logo-dark.png" width="360">

## Quick start

You need Git, Docker with Compose v2, and bash; a server install also needs OpenSSL, to create the certificates. It is about five minutes of your own work. The first build takes longer: 13 minutes in one test without build cache (Docker Desktop, 8 CPUs, 8 GB of memory, base images already downloaded).

### Try it on your computer, with demo data

No certificates and no mail server are needed. Run this in the folder of your clone:

```sh
scripts/local-up.sh --seed
```

The script builds the image, starts it with PostgreSQL and creates a demo company (Germany, EUR). Port 8080 must be free. Open <http://localhost:8080> in Chrome, Edge or Firefox. Safari does not work with this local setup.

For a demo company in Azerbaijan, Ukraine or Poland, add `--locale az`, `uk` or `pl` to the first run:

```sh
scripts/local-up.sh --seed --locale az
```

If the demo company already exists, add `--reset` too. It deletes the local database.

Short forms: `-s` is `--seed`, `-l` is `--locale`, `-r` is `--reset`. At a terminal, `--reset` asks you to type `yes` before it deletes the database; `--yes` (`-y`) skips the question.

| Account | Role |
|---|---|
| `admin@demo.example.com` | company administrator |
| `sales@demo.example.com` | Sales |

Password for both: `Demo!Passw0rd#1`.

The demo invoices are dated up to 75 days back. Early in a month, move the From date of the sales report earlier to see them.

```sh
scripts/local-down.sh        # stop
scripts/local-down.sh -v     # stop and delete the database and the files
```

#### Get a new version

Run this in the folder of your clone:

```sh
git pull
scripts/local-up.sh
```

The data in the database stays: the program updates the database itself. Files made before 0.1.13 (invoice PDFs, logo) are lost at this update. The first start after an update takes a few minutes, because the program is built again. For a server installation, see [Upgrading](docs/self-hosting.md#upgrading): make a backup first.

If `git pull` stops with `Your local changes to the following files would be overwritten by merge`, you changed a file of ErpCore by hand. Run `git stash`, then `git pull` again. Your change is put aside, not deleted: `git stash list` shows it.

This setup is for local testing only. It runs in Development mode with known passwords and writes emails to the container log.

### On Windows

**What was tried:** a first user followed these instructions on Windows without this part. The start failed with `failed to connect to the docker API at npipe:////./pipe/dockerDesktopLinuxEngine`, because Docker Desktop was not running. A second try (the owner's report) hit the WSL case in step 2, then it ran. 16 GB of memory with other heavy programs open is tight for the first build: close them first. On 26 December 2026 the owner ran the whole path on Windows and it worked.

1. Install Docker Desktop and start it. Wait until it says "Engine running". While it does not, `scripts/local-up.sh` stops and says `local-up: Docker is not running`.
2. Install Git for Windows and open **Git Bash** from the Start menu. Run the next commands there. `scripts/local-up.sh` is a bash script. In PowerShell the word `bash` may start WSL (a separate Linux) instead of Git Bash. If Docker does not answer there, the script stops and says `local-up: this is the Linux bash of WSL and Docker does not answer in it`. If you stay in PowerShell, call Git Bash by its full path: `& "C:\Program Files\Git\bin\bash.exe" scripts/local-up.sh --seed --locale az`.
3. Clone the code and start it:

   ```sh
   git clone https://github.com/farhadsoft/ErpCore.git
   cd ErpCore
   scripts/local-up.sh --seed --locale az
   ```

4. Open <http://localhost:8080> in Chrome, Edge or Firefox. A local copy sends no email: the link from sign-up, "resend" and "forgot password" is in the log. This command prints the newest one:

   ```sh
   docker compose -f deploy/docker-compose.local.yml logs erpcore-app | awk '/: http.*\/Account\//{link=$NF} END{print link}'
   ```
5. To get a new version later, run in Git Bash, in the ErpCore folder:

   ```sh
   git pull
   scripts/local-up.sh
   ```

   If `git pull` refuses because you changed files by hand, run `git stash`, then `git pull` again. Files made before 0.1.13 (invoice PDFs, logo) are lost at this update.

### Run it on a server

You also need about 2 GB of RAM, an SMTP server, and HTTPS in front of the app (a reverse proxy).

1. Create the settings file:

   ```sh
   cp .env.example .env
   ```

2. Edit `.env`. Use letters and digits in passwords and secrets (`openssl rand -hex 32` gives a good one).
   - Passwords: `POSTGRES_PASSWORD`, `ERPCORE_APP_PASSWORD`, `OPENIDDICT_SIGNING_CERT_PASSWORD`, `OPENIDDICT_ENCRYPTION_CERT_PASSWORD`, `DATA_PROTECTION_CERT_PASSWORD`.
   - `BFF_CLIENT_SECRET`: at least 32 random characters.
   - Mail: `EMAIL_FROM`, `SMTP_HOST`, `SMTP_PORT`, `SMTP_USERNAME`, `SMTP_PASSWORD`.
   - `ERPCORE_PUBLIC_URL`: the `https://` address people will open.
   - Reverse proxy: `FORWARDED_KNOWN_PROXY` or `FORWARDED_KNOWN_NETWORK`. See [Public URL and the reverse proxy](docs/self-hosting.md#public-url-and-the-reverse-proxy).

3. Create the two certificates of the token server and the certificate that encrypts the session keys:

   ```sh
   set -a; . ./.env; set +a
   mkdir -p certs

   openssl req -x509 -newkey rsa:2048 -sha256 -days 730 -nodes -subj "/CN=ErpCore signing" \
     -addext "keyUsage=critical,digitalSignature" -keyout signing.key -out signing.crt
   openssl pkcs12 -export -inkey signing.key -in signing.crt -out certs/signing.pfx \
     -passout pass:"$OPENIDDICT_SIGNING_CERT_PASSWORD"

   openssl req -x509 -newkey rsa:2048 -sha256 -days 730 -nodes -subj "/CN=ErpCore encryption" \
     -addext "keyUsage=critical,keyEncipherment" -keyout encryption.key -out encryption.crt
   openssl pkcs12 -export -inkey encryption.key -in encryption.crt -out certs/encryption.pfx \
     -passout pass:"$OPENIDDICT_ENCRYPTION_CERT_PASSWORD"

   openssl req -x509 -newkey rsa:2048 -sha256 -days 730 -nodes -subj "/CN=ErpCore data protection" \
     -addext "keyUsage=critical,keyEncipherment" -keyout dataprotection.key -out dataprotection.crt
   openssl pkcs12 -export -inkey dataprotection.key -in dataprotection.crt -out certs/dataprotection.pfx \
     -passout pass:"$DATA_PROTECTION_CERT_PASSWORD"

   chmod 600 certs/*.pfx
   rm signing.key signing.crt encryption.key encryption.crt dataprotection.key dataprotection.crt
   ```

4. On a Linux host, give the app's user (id 1654) the certificate files and the folder for uploaded files:

   ```sh
   sudo chown 1654:1654 certs/*.pfx
   sudo chown -R 1654:1654 data/files
   ```

   After these commands only root and user id 1654, which the app runs as, can read the certificate files. Each PFX takes its password from `.env`: set your own before you create the file, because changing `.env` later does not change the file's password. Keep `.env` and `certs/` out of backups you share.

5. Build and start:

   ```sh
   docker compose -f deploy/docker-compose.yml --env-file .env up -d --build
   ```

6. Check that it is healthy: `curl http://localhost:8080/health` (use your `ERPCORE_PORT` if you changed it).
7. Point your reverse proxy at that port. Open your `https://` address at `/Account/SignUp`, create your company, and confirm the address with the link sent by email.

Backups, upgrades and every setting: [docs/self-hosting.md](docs/self-hosting.md).

## Development

You need the .NET SDK 10.0.400 (see `global.json`), Node 22, and Docker or a local PostgreSQL 17. See [CONTRIBUTING.md](CONTRIBUTING.md).

## Project layout

```
src/Host/      API host, plugin loader, Aspire host
src/Kernel/    shared kernel, public plugin contracts, infrastructure
src/Modules/   one folder per module, each with its own database schema
src/Web/       React + TypeScript web app
tests/         architecture, integration and module tests
schemas/       JSON Schemas for metadata, rules and templates
templates/     charts of accounts and industry templates
deploy/        Dockerfile, Compose files, PostgreSQL init scripts
plugins/       plugin folders, one per plugin
```

## Core and plugins

This repository is the Core. Commercial modules, such as country compliance packs, managed AI and a 1C migrator, are not part of it. They are kept in a separate private repository and load as plugins through the public contracts in `ErpCore.Contracts`. The Core runs without any plugin. Anyone can write a plugin: see the [plugin guide](docs/plugin-guide.md).

**The contracts are unstable until 1.0** ([ADR-0006](docs/adr/0006-contracts-unstable-until-1-0.md)). Rebuild your plugin for every pre-1.0 release. The loader cannot detect this kind of break.

## This repository is a read-only mirror

The code is published here from a private repository, one snapshot per release. Pull requests are not merged here directly. See [CONTRIBUTING.md](CONTRIBUTING.md).

## Documentation

- [Architecture](docs/architecture.md)
- [Self-hosting](docs/self-hosting.md)
- [Plugin guide](docs/plugin-guide.md)
- [User guide](docs/user/README.md) (Azerbaijani and English)
- [Feature status](docs/status.md) (Azerbaijani, with an English summary)
- [Roadmap](ROADMAP.md)
- [Changelog](CHANGELOG.md)
- [Decision records](docs/adr)

## Security

Do not report vulnerabilities in public issues. See [SECURITY.md](SECURITY.md).

## Code of conduct

See [CODE_OF_CONDUCT.md](CODE_OF_CONDUCT.md).

## License

[GNU AGPLv3](LICENSE), with an additional permission for plugins that use only the public contracts ([LICENSE-EXCEPTION.md](LICENSE-EXCEPTION.md)). See [ADR-0004](docs/adr/0004-open-core-boundary.md).
