# ADR-0013: UI redesign v1 replaces Calm Ledger

- Status: accepted
- Deciders: ErpCore maintainers (owner approval of 2026-12-14)
- Supersedes: [ADR-0010](0010-calm-ledger-visual-system.md) for colours, type, density and the app shell

## Context and Problem Statement

On 2026-12-14 the owner approved a new design for the web client: a dense desktop layout with a dark header, a yellow accent and logo 2.2. It replaces the Calm Ledger look. It has to arrive in five small pull requests (tokens and shell, journals, document form, selection window and confirm dialog, Home, report and product card) without any backend change.

## Decision Drivers

- WCAG AA in both themes, computed from the tokens.
- Self-hosted only: no CDN, no external font or script.
- Show only what works: no control or field the backend cannot back.
- Nothing reachable before the redesign is lost.

## Considered Options

1. Keep Calm Ledger and change only the logo.
2. Adopt the new design through the existing token file, one pattern per pull request.
3. Rewrite the client in one pull request.

## Decision Outcome

Chosen option: **2.**

- **Colours.** Grey paper, white surfaces, a dark header (`--chrome`), a yellow primary action (`--primary`), blue for links and the focus ring. All values are in `src/styles/tokens.css`. The design has light screens only; the dark theme is derived from it and held to the same contrast tests.
- **Font.** Inter alone (latin, latin-ext and cyrillic, committed woff2 with sha256 sums), with tabular figures for money and quantities. Source Sans 3, IBM Plex Mono and the one-glyph currency face are gone: Inter has ₼ and ₴.
- **Density.** Rows 32 and 28 px, controls 30 and 28 px; touch screens keep larger targets.
- **Shell.** Logo (opens Home) and the section menu in the header: Home and six sections. There is no catalogs section; a catalog sits in the sections that use it. A strip of open windows, a left panel for the section, and a status bar that names only the keys that work.
- **Open windows.** A window remembers where it was opened from, not what was on it. Switching or closing asks first when unsaved work would be lost. Keeping each window's state is a follow-up.

Kept from ADR-0010: the single token file and the stylelint ban on colour literals outside it, the Light / Dark / Auto choice and its storage key, no external host (tested), and no interest, fee or penalty wording or figure ([ADR-0007](0007-no-riba.md)). Number, money and date display follow [ADR-0012](0012-presentation-is-configuration.md).

### Consequences

- Good: one font family and one source of colour.
- Good: more rows fit on a screen.
- Bad: screens not yet moved to the new patterns show the new tokens in the old layout until their step merges.
- Bad: switching windows reopens the screen, so filters and scroll position are not kept.

## More Information

- Tracked on the project board as "UI redesign v1": a parent item and one item per step.
