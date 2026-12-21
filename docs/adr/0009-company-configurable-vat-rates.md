# ADR-0009: A company chooses which legal VAT rates it offers, never the rates themselves

- Status: accepted
- Deciders: ErpCore maintainers (owner approval of 2026-12-10, 11:22 Berlin, GH #177)

## Context and Problem Statement

The owner asked on 2026-12-10 that a company's tax settings let it configure its VAT rates (Azerbaijan: 18 %, 0 %, exempt, not subject) on top of the existing VAT categories. Today the rates are a static table in Catalog (`VatRates`): each row has a country, a code, a percent, a category (`Taxable`, `Exempt`, `NotSubject`), the wording the country's form prints and a validity window. Sales reads them through `IVatPolicyQuery` and finds a document line's rate by its code; a code it cannot find is the error `sales.vat_rate_unknown`. A product's `vatRate` is checked against the same table. No company can change anything about the rates.

A rate is law, not a company's preference. The Azerbaijani e-qaimə prints four fixed VAT columns (see the AZ invoicing research), so a rate a company invented would have no column to print in. Invoices, drafts and credit notes already carry rate codes, and they must keep pricing the same way after any settings change.

## Decision Drivers

- Rates, percents and categories follow the law of the company's country and come from code, not from a user.
- A settings change must never alter an existing product, draft, posted invoice or credit note.
- A company that never opens the settings keeps today's behaviour, with nothing backfilled.
- Changing the settings needs its own permission, held by Admin only by default.
- No interest of any kind ([ADR-0007](0007-no-riba.md)): switching a rate on or off is availability, not a charge.

## Considered Options

1. Keep the static table and give a company no setting.
2. Keep the legal table in code; a company switches each legal rate on or off and picks one default.
3. Move rates into a tenant table that each company edits, percents included.

## Decision Outcome

Chosen option: **2. The legal table stays in code; a company stores only availability and one default.**

- **Legal rates stay in code.** `VatRates` remains the only source of codes, percents, categories, form wording and validity. A company cannot add a code, change a percent or change a category.
- **What a company stores.** One row per company and rate code in `catalog.vat_rate_settings`: whether the rate is enabled and whether it is the company's default for a new product. A rate with no row is enabled and not the default. At most one default per company (a partial unique index), and a default must be enabled (a CHECK). The table is tenant-owned with row-level security, like every Catalog table. Rows are keyed by rate code only, which is safe because a company's country cannot change after it is created; if that ever changes, this table must carry the country too.
- **Off is not removed.** A rate that is off is still in the VAT policy, flagged `IsEnabled = false`, and Sales still finds it by code, so an old invoice, a draft and a credit note keep pricing exactly as before. Off only means the rate is not offered when a product is created or its rate is changed; renaming a product that already carries it still saves. Sales source is not changed: `VatRateDto` gains two trailing members with defaults (`IsEnabled = true`, `IsDefault = false`), so every existing six-argument construction, the Sales tests included, compiles unchanged.
- **The default is a hint.** It preselects the rate in the product form. A product's `vatRate` stays required, so the server never fills it in. A company with no default row gets no preselection.
- **Not dated.** The choice gates product edits only, so it never rewrites the history of a document.
- **API.** `GET /api/catalog/vat-rates` also returns `isEnabled` and `isDefault` and keeps the `catalog.read` permission. `PUT /api/catalog/vat-rates/{code}` with `{"isEnabled": …, "isDefault": …}` changes one rate of the company's country. The default cannot be switched off, and the last enabled rate cannot be switched off. No index or CHECK can express the last-rate rule (the count runs over the legal rates in code), so the write takes a transaction-scoped advisory lock per company (`pg_advisory_xact_lock(hashtext('catalog.vat:' || tenant id))`; deliberately not the bare company id, which the Ledger locks on every posting) before it counts and writes. Every write of one company contends on that lock, whichever codes it touches and whether or not the company has any settings rows yet, so two concurrent calls on the last two enabled rates cannot both succeed. A row lock would not do: two calls on different codes lock different rows, and a company with no rows locks nothing. Moving the default and switching the old one off are two ordered calls: set the new default first. Each change is audited.
- **Permission.** A new `catalog.vat.manage` permission (`CatalogPermissions.VatManage`). Admin holds every permission, so no starter role or Identity change is needed; no other role gets it by default.
- **Out of scope.** Company-defined codes or percents (a separate decision, after an Azerbaijani accountant confirms which are legal). Whether a company is a VAT payer: that is the VAT-payer flag of #83 and #89, and switching rates off is never a way to say "not a VAT payer". The settings screen ships later, with the A2 settings view.

### Consequences

- Good: rates stay correct by construction; a company cannot create a rate its country's form cannot print.
- Good: posted and draft documents never change when a setting changes, because nothing is filtered out of the policy.
- Good: a company with no settings rows behaves exactly as today.
- Bad: a company that needs a rate outside the legal table must wait for a code change.
- Bad: until the settings screen ships, the setting is reachable through the API only.

## Pros and Cons of the Options

### Static table, no setting

- Good: nothing to build.
- Bad: does not meet the owner's requirement; every company sees every rate, and a new product has no company default.

### Legal table in code, company availability and default

- Good: law stays in code; the company's choice is small, auditable and cannot break a document.
- Bad: one more tenant table, a migration and a new permission.

### Company-edited rate table

- Good: the most flexible.
- Bad: a company could enter a percent or category the law does not allow, the e-qaimə has no column for it, and a changed percent could reprice old documents.
