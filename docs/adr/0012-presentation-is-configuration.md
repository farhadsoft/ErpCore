# ADR-0012: Presentation is configuration: the company chooses how numbers, money and dates look

- Status: accepted
- Deciders: ErpCore maintainers (owner principle of 2026-12-11, 12:51 Berlin; plan approved 2026-12-11, 14:28 Berlin, all defaults; GH #199)
- Supersedes in part: the money-display decision of [ADR-0010](0010-calm-ledger-visual-system.md) ("one shared Intl formatter", item A3 of the Calm Ledger plan)

## Context and Problem Statement

ADR-0010 decided that one shared formatter built on `Intl.NumberFormat` lays out every money amount, with the layout taken from the browser's locale data and two part overrides. On 2026-12-11 that broke in practice: desktop Chrome 158 carries no Azerbaijani locale data and does not say so. For az it prints `AZN 12,480.00` and the month `M12`, while `Intl.NumberFormat.supportedLocalesOf` still reports `az-AZ`. Any layout that comes from the browser, or from a table in code, is a choice the company cannot change.

The owner set the principle at 12:51: "The admin must be able to set this in whatever format they want. It is not a fix; this is the core logic of our system. Nothing should be fixed/hardcoded." And at 14:28, approving the plan: "The Admin chooses everything himself and can change it later. The setting is stored in one field on the company table. Only Admin can change it, every change is written to audit."

## Decision Drivers

- The Admin decides the layout of numbers, money, percents and dates; code supplies starting values only.
- Money amounts stay exact 2-dp decimal strings from the server (#77); no float, no arithmetic in the client.
- The browser's locale data is never the source of truth.
- A company that never opens the setting keeps today's display, with nothing backfilled.
- Closed choices only, no free text: no label can be typed in, and the percent sign is always `%` ([ADR-0007](0007-no-riba.md)).
- Every change is Admin-only and audited in the same transaction.

## Considered Options

1. Keep ADR-0010's Intl formatter and patch each locale that a browser lacks.
2. Hard-code one layout per UI language in the client (the pattern table on `main`, or PR2c's options A, B and C).
3. A company display format, set by the Admin from closed choices, read by one string-based formatter; the az, en and uk layouts are presets.

## Decision Outcome

Chosen option: **3. A company display format, with presets as starting values.**

- **What the Admin sets.** Number: decimal separator `,` or `.`; thousands separator none, `,`, `.`, `'` or a no-break space, never equal to the decimal separator. Money: decimals `auto` (as sent, at least 2; the default) or 0 to 4 (rounds half away from zero on screen only, with a warning); currency as symbol or code, before or after, with or without a gap; negative as true minus, hyphen or parentheses. Percent: gap or none. Date: a numeric pattern of day, month and year in any order with `.`, `/`, `-` or space, leading zeros optional, year of 4 or 2 digits; time in 24 h or 12 h.
- **Storage.** One nullable `jsonb` column `display_format` on `identity.tenants`, a full snapshot of every choice with a `version`. NULL means "follow each user's language", which is today's display. A saved snapshot never changes when a preset changes.
- **Access.** Any member reads it; writing needs the new permission `identity.formats.manage`, which only Admin holds (through `*`), so no grant migration. The company comes from the token, never from the body. The server refuses anything outside the closed choices with 400 and writes the audit event in the same transaction as the change. No per-user override in v1.
- **Presets.** en: `.` decimal, `,` group, code before with a space, true minus, `yyyy-MM-dd`, 24 h. az and uk: `,` decimal, no-break-space group, sign after with a space, true minus, `dd.MM.yyyy`, 24 h. All: decimals `auto`, no percent gap. They fill the form and are the default for a company with nothing saved. For 12480.00 AZN they print the owner's strings of 2026-12-10: en `AZN 12,480.00`, az and uk `12 480,00 ₼` (U+00A0 spaces).
- **One formatter, no Intl.** `src/Web/erpcore-web/src/i18n/format.ts` formats money, numbers, quantities, percents, dates and date-times from the format by string operations on the server's decimal string. UI code calls no `Intl`, `toLocaleString`, `toLocaleDateString`, `toLocaleTimeString` or `toFixed`; a tripwire test enforces it. Instants are shown in the company's time zone (#53): `i18n/zone.ts` holds the offsets of the zones the server offers, and the browser's zone is used only until the company's is read.
- **Reference data, not a setting.** The currency sign table (AZN ₼, UAH ₴); any other currency prints its ISO code.
- **Display only.** Exports (CSV, XLSX), wire dates and amounts and the e-qaimə formats stay machine formats. The PDF and email keep today's layout and follow the setting only when one is saved, in a later PR with its own approval.
- **Cut from v1, each on request:** currency by name, month names, first weekday, Indian grouping, time zone (#53), parsing typed input in the company format.

### Consequences

- Good: no layout in code; a company gets the display its accountants expect without a release.
- Good: exact money: the formatter never turns a decimal string into a number.
- Good: identical output in every browser, with or without locale data.
- Bad: the az, en and uk presets are maintained by us, as reference data, instead of coming from CLDR.
- Bad: display and input can differ (a company that shows `12 480,00` still types `12480.00`) until input parsing follows.
- Bad: rounding below the sent decimals can mislead, so it is opt-in and warned; stored values and documents stay exact.

## Pros and Cons of the Options

### Patch Intl

- Good: CLDR keeps most layouts.
- Bad: the result depends on the browser's data, which is missing without notice (Chrome 158, az), and the company still cannot choose.

### A layout per language in code

- Good: small and predictable.
- Bad: hard-coded; against the owner's principle.

### A company display format

- Good: the Admin decides; browser-independent; audited.
- Bad: one migration, one settings screen and a preset set to maintain.

## More Information

- Issue: GH #199. Delivered in PRs P0 (this ADR), P1 (web formatter, `Fixes #110`), P2 (storage and API), P3 (Settings, Formats tab), P4 (PDF and email, own approval).
- Outstanding until P1 (which brings the tripwire test): `src/Web/erpcore-web/src/pages/StudioPage.tsx` (`toLocaleString`) and `src/Web/erpcore-web/src/reporting/api.ts` (`toFixed(2)`, #110) still break the rule on `main`; they change in P1 only.
- Replaces the Intl core of PR2c (GH #184); PR2c ships as the home restyle on top of P1.
- Follow-up issues for other presentation still fixed in code (aging buckets, navigation order, list columns, dashboard tiles, row density, PDF paper, invitation expiry text, report default date) are listed in GH #199.
