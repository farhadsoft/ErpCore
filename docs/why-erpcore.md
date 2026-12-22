# Why ErpCore, compared with 1C and Odoo

ErpCore is **before 1.0**. Many business functions work through the API only, and plugin contracts can change without notice until 1.0. Read this page with that in mind. The list of what works today is in the [README](../README.md#what-works-today) and in [feature status](status.md).

This page is a short, honest comparison. Every row says where its text comes from:

- **Code or docs:** a fact about ErpCore that you can check in this repository. The file is named.
- **Project's own claim:** a statement from the comparison cards on erpcore.dev that we could not confirm on an official page. We have not re-checked these cards yet.
- **Not checked:** we have no source. Most other rows were checked against the vendors' official pages on 21 Dec 2026, as the Source column says. These rows are listed again at the end under "Claims to fact-check".

There is only an English version of this page. The repository's user guide has English and Azerbaijani pages (`docs/user/`), and no other language has a docs convention here.

## ErpCore against Odoo

| Topic | ErpCore | Odoo | Source |
|---|---|---|---|
| Licence | AGPL-3.0 with an additional permission for plugins that use only the public contracts. One open core. | Community: LGPLv3. Enterprise: the Odoo Enterprise Edition License, which needs a subscription. | ErpCore: `LICENSE`, `LICENSE-EXCEPTION.md`, [ADR-0004](adr/0004-open-core-boundary.md). Odoo: Odoo documentation (licences page) and odoo.com/pricing, checked 21 Dec 2026; version numbers are not named because the page selector shows other versions. |
| Price | Free to self-host. No price for a hosted cloud is published here. | Paid plans (Standard, Custom) are charged per user per month; a one-app plan is free. | ErpCore: README. Odoo: odoo.com/pricing, the data-inalterability and fiscal-localisation documentation pages, checked 21 Dec 2026. |
| Hosting | Your own server. A managed cloud is planned, not built. | Odoo Online, Odoo.sh or on-premise. | ErpCore: [self-hosting guide](self-hosting.md). Odoo: odoo.com/pricing, the data-inalterability and fiscal-localisation documentation pages, checked 21 Dec 2026. |
| Ledger | Journal entries are append-only. A mistake is corrected by a reversal, not by editing. | The hash lock can be switched on per journal; once on, it cannot be switched off. (The erpcore.dev comparison card also says posted entries can be reset to draft; that is not confirmed, see the end.) | ErpCore: README ("append-only double-entry journal"). Odoo: odoo.com/pricing, the data-inalterability and fiscal-localisation documentation pages, checked 21 Dec 2026. |
| Localisation | Charts of accounts for Azerbaijan, Germany (SKR03), Poland and Ukraine are data files. They are not a claim of legal or tax compliance. | Packages for DE, PL and UA; AZ is not in the documentation's list. | ErpCore: README. Odoo: odoo.com/pricing, the data-inalterability and fiscal-localisation documentation pages, checked 21 Dec 2026. |
| AI and setup | An AI configuration assistant proposes metadata patches and you apply them. It is off until the operator configures a model provider. | Studio and Agentic AI are listed under the Custom plan. | ErpCore: [AI configurator guide](ai-configurator.md). Odoo: odoo.com/pricing, the data-inalterability and fiscal-localisation documentation pages, checked 21 Dec 2026. |

## ErpCore against 1C

| Topic | ErpCore | 1C | Source |
|---|---|---|---|
| Licence | Open source, AGPL-3.0 with a plugin exception. | Proprietary. | ErpCore: `LICENSE`. 1C: 1c.ru, v8.1c.ru, 21 Dec 2026. |
| Price | Free to self-host. | Paid licences: client licences for additional workplaces, plus a separate server licence for client-server mode. | 1C: licensing FAQ (v8.1c.ru, updated 4 Aug 2026), 1c.ru and 1cfresh.com, checked 21 Dec 2026. |
| Hosting | Your own server. A managed cloud is planned, not built. | Your own server, 1C:Fresh, or rented through partners. | 1C: licensing FAQ (v8.1c.ru, updated 4 Aug 2026), 1c.ru and 1cfresh.com, checked 21 Dec 2026. |
| Ledger | Append-only; a mistake is corrected by a reversal. | Posting can be cancelled and the document posted again; a change-lock date protects closed periods. | 1C: licensing FAQ (v8.1c.ru, updated 4 Aug 2026), 1c.ru and 1cfresh.com, checked 21 Dec 2026. The ledger row is the project's own claim and not checked. |
| Localisation | Charts of accounts for Azerbaijan, Germany, Poland and Ukraine as data files. No claim of legal or tax compliance. | Versions for several CIS countries (for example Belarus and Uzbekistan). Reported: since 2026, Ukrainian state bodies, state and municipal enterprises and critical-infrastructure operators may not use 1C and BAS configurations named on the State Special Communications Service's list of banned software (Cabinet resolution No. 1335 of 22 Oct 2025). The list does not directly bind private business. Checked in secondary sources only. | Several CIS countries: 1c.ru, 21 Dec 2026. The Ukraine ban: secondary sources (DOU, dtkt.ua, sud.ua), 21 Dec 2026; the resolution and the list themselves were not read. |
| AI and setup | Metadata patches proposed by the AI assistant, applied by you. | Customised in the Configurator and with code in the 1C language; 1C:Naparnik helps write code in 1C:EDT. | Naparnik with 1C:EDT: Infostart, 28 Jul 2025 (secondary); edt.1c.ru does not mention it. |

A 1C migrator is planned as a separate plugin and is still being built. It is not part of this repository.

## What ErpCore holds to

These rows describe ErpCore only. Each can be checked in the repository.

| Topic | What is true | Source |
|---|---|---|
| Interest | ErpCore does not calculate, post or print interest of any kind. | [ADR-0007](adr/0007-no-riba.md) |
| Self-hosting | You run it on your own server with Docker Compose. | [self-hosting guide](self-hosting.md) |
| Tenant isolation | Companies are separated by PostgreSQL row-level security. | README, [architecture](architecture.md) |
| Ledger | The journal is append-only, double-entry. | README, [architecture](architecture.md) |
| Plugins | Commercial modules are not part of the Core. They load as plugins through the public contracts in `ErpCore.Contracts`. | README ("Core and plugins"), [plugin guide](plugin-guide.md) |
| Data leaving the installation | ErpCore has no telemetry, error reporting, update or licence check, analytics, external fonts or scripts; the installation never contacts us or any ErpCore-run server on its own. It sends data to a third party only where your administrator has set one up: a mail server (`SMTP_HOST`, required), and optionally a log collector (`OTEL_EXPORTER_OTLP_ENDPOINT`) or an AI model provider (`Ai:Provider`), both off until set. This was checked by reading the code, not by a network capture. | [Self-hosting guide, "What leaves the installation"](self-hosting.md#what-leaves-the-installation) |

## Where they are ahead

ErpCore is young. These are limits of ErpCore that the repository shows, and areas where we expect the two others to be ahead. The second part is **not checked**.

What the repository shows:

- **Maturity:** ErpCore is before 1.0 and in active development (README). Plugin contracts are unstable until 1.0 ([ADR-0006](adr/0006-contracts-unstable-until-1-0.md)).
- **Coverage:** purchase, cash and bank documents are not usable yet. Several functions are API-only (README, "What works today").
- **Web app languages:** English and Azerbaijani (README).
- **Localisation depth:** the charts of accounts are data files, not a claim of legal or tax compliance for any country (README). Local e-invoicing is not done.

Market opinions, not checkable on a vendor page. Not measured here:

- Odoo and 1C are older and used by more companies.
- Both have larger ecosystems of partners, add-ons and consultants.
- Both have more integrations and modules.
- Both have deeper country-specific tax and reporting rules in their supported countries.
- Both offer commercial support (visible on odoo.com/pricing and 1c.ru).

## Claims to fact-check

Checked on 21 Dec 2026 against official pages, except as listed here. Still open:

1. Odoo: that posted entries can be reset to draft (no official page found); that Studio customises without code (not read).
2. Odoo localisation for Ukraine was seen in a search result of the documentation, not opened directly; the absence of Azerbaijan from the list is not proof that none exists.
3. 1C: cancelling a posting and posting again, and the change-lock date (the 1C documentation is behind a login). "Concurrent users" is not confirmed; the official terms say "additional workplaces". Versions for Ukraine, Kazakhstan and Azerbaijan are not confirmed on official 1C pages.
4. The Ukraine ban: the resolution text (zakon.rada.gov.ua) and the list (State Special Communications Service) were not read; the date and the 1C and BAS entries rest on secondary sources. A bill (No. 13505) would phase out such software by 2030; whether it passed is unknown. This is not legal advice.
5. 1C:Naparnik with 1C:EDT rests on a news article; edt.1c.ru does not mention it.
