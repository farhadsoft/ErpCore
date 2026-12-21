# ADR-0010: Calm Ledger is the visual system of the web client

- Status: superseded by [ADR-0013](0013-ui-redesign-v1.md) (2026-12-14) for colours, type, density and the app shell; the rules ADR-0013 lists as kept still hold
- Deciders: ErpCore maintainers (owner approval of 2026-12-10, 16:20 and 17:31 Berlin, GH #184)
- Supersedes: §4 (tokens and typography) and, for the screens listed below, §7 (rollout) of the A2 UX redesign plan
- Superseded in part by: [ADR-0012](0012-presentation-is-configuration.md) (2026-12-11): the money display (Intl formatter) below

## Context and Problem Statement

The A2 look (Xəzər blue `#1D5FA8`, Inter, rows 48/36) was built for the Azerbaijani-language screens from the 2026-12-01 design. On 2026-12-10 the owner approved a new direction, "Calm Ledger", exported from Claude Design as 28 files. It needs fixed rules before any code lands: which tokens and fonts ship, how money is shown, what the design shows that the backend cannot back, and how the old styles are retired without one large rewrite.

The client renders money strings from the server and never computes money or VAT. ErpCore contains no riba ([ADR-0007](0007-no-riba.md)). The app is self-hosted, so nothing may load from a third-party host.

## Decision Drivers

- Money figures must be exact, aligned and readable in az, en and later uk.
- Self-hosted only: no CDN, no Google Fonts, no external script.
- WCAG AA in both themes, computed from the tokens.
- Small, revertible PRs, one screen at a time (14 PRs, PR0a to PR7b, tracked in GH #184).
- No control or claim the backend cannot back.

## Considered Options

1. Keep the A2 look and polish it.
2. Adopt Calm Ledger through a token layer, screen by screen, with an alias layer for the old names.
3. Adopt Calm Ledger in one rewrite of `index.css` and every page.

## Decision Outcome

Chosen option: **2. Calm Ledger through tokens, screen by screen.**

- **Tokens.** One file, `src/styles/tokens.css`, holds about 45 tokens: paper, surface, sunken, rules, three inks, accent `#0B5D4B` on paper `#F3F5EF`, red, amber, focus and overlay, each with a full dark value under `[data-theme='dark']`; type scale 13 to 36 px; spacing 4 to 64 px; radius 2/4/8; rows 40 and 32, control 36, touch 44. Colour literals live only in that file: stylelint bans hex today, and PR1 extends the ban to `rgb()`, `rgba()` and `hsl()` outside `tokens.css`, which carries the scoped exemption (its overlay and elevations need `rgba()`). The ban on `text-transform: uppercase` stays. A final total sits on a double rule (`3px double`).
- **Themes.** Light, Dark and Auto. The existing `erpcore.theme` key stays; an absent key means Auto.
- **Fonts.** Source Sans 3 (variable; the file spans weights 200 to 900, the interface uses 400 to 700) for the interface and IBM Plex Mono (400, 500, 600, tabular numerals) for every money figure, quantity and code; latin, latin-ext and cyrillic subsets, committed as woff2 with a README of sha256 sums (no npm font packages), loaded lazily by `unicode-range`. Licence OFL-1.1.
- **The ₼ face.** Neither font has U+20BC. A one-glyph subset of the repo's Inter 4.001 (1,148 B after PR1 dropped its layout tables; OFL) ships as a separate currency face so ₼ never falls back to whatever the device has.
- **Alias layer.** PR1 maps each old colour name (`--bg`, `--fg`, `--accent`, `--success`, `--warning`, `--error` and the rest) to a Calm Ledger token. Each PR ports its own classes and deletes the old rule in the same PR. PR7b deletes the aliases, and a test enforces it.
- **Money display (owner, 2026-12-10). Superseded in part by [ADR-0012](0012-presentation-is-configuration.md) on 2026-12-11:** the layout is a company display format read by one string-based formatter with no Intl; the strings for 12480.00 AZN below stay, as the output of the en, az and uk presets, and so do the Plex Mono figure and the separate currency slot. The original text, kept for the record: the owner's words, 16:20: "locale-based money via one Intl formatter"; 17:31: "money formatting locale-based through ONE shared Intl formatter (az: 12 480,00 ₼, en: AZN 12,480.00, uk: 12 480,00 ₼)". So:
  - One formatter in `src/i18n/format.ts`, built on `Intl.NumberFormat`, formats every money amount and the quantity and percentage figures. It replaces the mechanism of today's `format.ts`, an explicit pattern table split and grouped by string slicing.
  - The server's decimal string goes into Intl as a string, read as an exact decimal: never `Number` or `parseFloat`, no arithmetic, no rounding. Fraction digits are the larger of the string's decimals and the currency's own digits.
  - Locale tags: `en`, `az-AZ`, `uk-UA`. `currencyDisplay` is `symbol` in en and az and `narrowSymbol` in uk (uk has no symbol for AZN otherwise).
  - Exactly two part overrides: the minus prints as U+2212 in every locale, and in az the group separator is a no-break space instead of CLDR's dot.
  - The display the old header documented for az (`1 234,56 ₼`, no-break-space grouping) is kept as the owner's choice. The acceptance strings for 12480.00 AZN are en `AZN 12,480.00`, az `12 480,00 ₼`, uk `12 480,00 ₼` (the spaces are U+00A0).
  - Sign and figure render in Plex Mono, the currency in its own slot in the interface font, in Intl's order for the locale. Dates are not part of this decision.
- **Aging (owner, 2026-12-10).** The Home card "Unpaid by age" shows the API's buckets as day ranges only (not yet due, 1–30, 31–60, 61–90, over 90 days, credit balance, total), with the server's amounts. No interest, fee, penalty or surcharge wording or figure, and no client-side sums.
- **Navigation.** The app keeps its real 11 navigation items. The design's list (Payments, Ledger, Orders, merged Customers and Suppliers) is adopted only when those screens exist.
- **Locales.** en and az in every PR; uk from PR2b, hidden until a native review. Azerbaijani and Ukrainian accounting terms pass a review before the PRs that contain them merge.
- **Left out by design.** Topbar search and jump; sidebar sync status; company currency and city line; user name and role; recent-activity feed; per-rate totals on the invoice; ledger preview in the post dialog; invoice editor and credit-note form; legal form, VAT registration and IBAN fields; language switch, show-password and decline-invitation on the auth pages; offline draft sync; access-request email. Each gets its own follow-up issue.
- **No CDN.** Nothing is loaded from an external host: a test scans `index.html`, the CSS and `public/` for `http(s)://` (the built bundle is not scanned; it carries inert URL strings from libraries, such as React's error links, that are never fetched). The design files' Google Fonts and `support.js` loads, the `.erp` wrapper and the mock data are never ported.

### Consequences

- Good: one source of colour and size; dark mode and contrast follow from the tokens.
- Good: money stays exact (no float), with one formatter for every screen and locale (the formatter itself is now ADR-0012's).
- Good: each PR is small and revertible; the alias layer keeps unported screens working.
- Bad: two styling vocabularies coexist until PR7b.
- Bad: about 221 KB of fonts on disk (220,980 B in 13 files) instead of one 352 KB Inter file; a heavy az page loads about 177 KB.
- Bad (superseded by ADR-0012: other currencies keep their ISO code): money strings change on screen for EUR and USD in en and az (glyphs instead of ISO codes); PR2c lists them.
- Bad (superseded by ADR-0012: no Intl, so no ICU dependence): the format follows the browser's ICU data apart from the two overrides; a CI test fails if `en`, `az-AZ` or `uk-UA` is missing.

## Pros and Cons of the Options

### Keep the A2 look

- Good: no churn.
- Bad: does not meet the owner's approved direction; money figures stay in a proportional font.

### Tokens, screen by screen

- Good: shippable at every step; reviewed one locked money screen at a time.
- Bad: 14 PRs and a temporary alias layer.

### One rewrite

- Good: no intermediate state.
- Bad: one very large diff over locked money display; hard to review and to revert.

## More Information

- Issue: GH #184 (folds in #108, #109, #110, #111; keeps the #90 guard).
- ADR number 0009 is reserved for the VAT rates decision (GH #177), which had not merged when this ADR was written. It has since merged as [ADR-0009](0009-company-configurable-vat-rates.md) (PR #194, 2026-12-11): the legal rates stay in code and a company only switches them on or off and picks one default.
