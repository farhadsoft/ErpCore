# Web Shell: Navigation, Theme, Language and Fonts

## What it is for

The React SPA shell (`src/Web/erpcore-web/`) around every screen: the top bar (product name, company switcher, language switch, user menu with the theme choice and Log out), the section bar, the active section's sub-menu, the update banner, and the palette and typefaces the whole app is painted with.

Since Calm Ledger **PR1** (PR #189, GH #184, [ADR-0010](../adr/0010-calm-ledger-visual-system.md)) the shell owns the design tokens (`src/styles/tokens.css`), the self-hosted fonts (`src/styles/fonts.css`, `public/fonts/`) and a Light/Dark/Auto theme. **PR2a** (PR #196) rebuilt the sidebar: the brand mark, the company menu under it, a 20 px line icon on every item, and every label moved into the `az`/`en` catalogs. **PR2b** (PR #201) added the top bar — a language switch that changes the UI language with no reload, and a user menu that now holds the theme choice and Log out. The other screens were not rewritten: `src/index.css` maps every old token name onto a new one (the **alias layer**), so the whole app repaints with no selector or layout change. PR2c to PR7b port the screens one at a time, and PR7b deletes the aliases.

Since PR #229 (GH #213) the PR2a sidebar is gone. The shell is a top bar, a bar of seven sections and, under the active section, a sub-menu in groups. PR #230 added the document and catalog journal, and PR #231 the sales invoice form (both in [sales.md](sales.md)). After sign-in the app opens **Sales > Sales documents**; there is still no router.

Since **UI redesign v1, step 1** ([ADR-0013](../adr/0013-ui-redesign-v1.md)) the colours, typeface (Inter, three self-hosted subsets), top bar and menu follow the new design: a section bar with **Home** and six sections (**Cash and bank** was hidden under GH #883 until it had a screen; it has Tills, Expenses, Payments to suppliers, Opening money and debts and Expense articles now; the **Catalogs** section is gone; its lists moved under Sales, Purchases, Warehouse and Settings), a strip of open windows, a status bar with the keys that work on the screen, and Alt+1…6 / Ctrl+F. A window tab does not keep the screen's state. Passages below that name Calm Ledger colours or fonts describe the earlier look.

## Feature status

| Feature | Status | Evidence |
|---|---|---|
| SPA shell: a section bar (Home, Sales, Purchases, Warehouse, Cash and bank, Reports, Settings) and the active section's sub-menu | DONE (PR #229) | `src/navigation.ts` (`SECTIONS`, `LANDING`), `src/App.tsx`, `src/components/SectionBar.tsx`, `SideNav.tsx`, `arrowKeys.ts`; `App.test.tsx` (9 tests), `SectionBar.test.tsx` (5), `SideNav.test.tsx` (7) |
| What has no screen or action yet is not shown, to any role; a control that is off because of the document's state stays, with its reason | DONE (GH #883) | `src/navigation.ts` (an item without a `dest` is not listed), `src/components/Soon.tsx` (off, with a reason); `navigation.test.ts`, `readyOnly.test.ts`, `App.test.tsx` |
| Top bar: logo (opens Home), section menu, search box (Ctrl+F), **AI assistant** button, company switcher, language switch and user menu | DONE (PR #201; rebuilt by PR #229 and UI redesign step 1; button live since PR #336) | `src/components/TopBar.tsx`, `TopBar.test.tsx`. The "Entity" picker is gone from the bar; Studio carries its own **Entity** / **Obyekt** choice (`App.tsx`) |
| Open-window tabs and the status bar with the keys that work on the screen; Alt+1…6 opens a section (in a text field a key that types a character is left to the field) | DONE (UI redesign step 1) | `components/WindowStrip.tsx`, `windows.ts`, `StatusBar.tsx`, `shellKeys.ts`; `App.shell.test.tsx`, `SectionBar.test.tsx`. A tab does not keep its screen's state |
| Language switch: change the UI language with no reload | DONE (PR #201) | A react-aria `ToggleButtonGroup` (`.seg`, single selection, `disallowEmptySelection`) of one button per **offered** locale, showing `EN` / `AZ` and named by each language's own endonym (`LOCALE_NAMES`), `lang` per button, group label `topbar.language`. `src/i18n/LocaleProvider.tsx` (new) keeps the language as state around the one `IntlProvider`, so a choice re-renders the tree without a reload or a lost form, sets `document.documentElement.lang`, stores the choice in `localStorage['erpcore.locale']`, keeps the current language if a catalog fails to load, and ignores an out-of-order response after two quick clicks. `TopBar.test.tsx` (`re-renders the app in Azerbaijani, keeps the choice and sets the page language`, `makes dates and money follow the chosen language`, `keeps the current language when the catalog cannot be loaded`, `moves between languages with the arrow keys`) |
| **AI assistant** button opens **Settings > Studio** with the focus in the Ask AI panel; shown only to a user with `metadata.definitions.manage` (PR #336) | DONE | `TopBar.tsx`, `App.tsx`, `App.assistant.test.tsx`; [guide](../ai-configurator.md) |
| **Reports** page text from the `az`/`en`/`uk` catalogs; banner amounts use the company number layout (PR #342) | DONE (column headers inside CSV/XLSX files stay English) | `pages/ReportsPage.tsx`, `ReportsPage.test.tsx` |
| Company switcher as a menu button, beside the product name in the top bar | DONE (PR #196; moved by PR #229) | `src/auth/TenantSwitcher.tsx`: react-aria `MenuTrigger` (`Button` + `Popover` + `Menu`, single selection). Nothing is rendered for one company or none; errors use `role="alert"`; disabled while pending; `POST /bff/tenant` with `{"tenantId"}`, reload on 204 only. `src/auth/TenantSwitcher.test.tsx` |
| Theme choice **Light / Dark / Auto**, now inside the user menu | DONE (PR #189; moved by PR #201) | `src/auth/SessionBar.tsx`: a `MenuSection` labelled `theme.label` with `selectionMode="single"`, `disallowEmptySelection`, `selectedKeys=[themeChoice]` and the three items ☀ ☾ ◐, followed by a separator and `user.signOut`. The sidebar's `ToggleButtonGroup` and the `.theme-toggle`/`.theme-choice` classes are gone from `src/`. The behaviour is unchanged — `src/theme.ts` was not touched: `TopBar.test.tsx` (`reports the chosen theme`) |
| Choice remembered in the browser; Auto follows the OS live | DONE (PR #189) | `localStorage['erpcore.theme']` (`THEME_STORAGE_KEY`), `storeChoice` (Auto **removes** the key), `watchSystemTheme` on the `matchMedia` change event; `theme.test.ts` (`stores a fixed choice under the key and removes the key for Auto`, `reports each flip of the system preference until unsubscribed`) |
| No light flash on load: the theme is painted before the first frame | DONE (PR #189) | the inline script in `index.html` sets `data-theme` **and** `color-scheme`; `theme.test.ts` → `index.html and theme.ts agree` (`uses the same storage key`, `uses the same media query and sets color-scheme`) |
| Shell strings from the `en`/`az` catalogs: theme, sections and sub-menu, company, language and the user menu | DONE (PR #189, #196, #201, #229; closes GH #109) | `src/locales/{az,en}.json`; `SideNav.test.tsx` (`has every label of every item and section in all three catalogs, and unique item ids`), `SectionBar.test.tsx`, `TopBar.test.tsx`, and `i18n.test.ts`, which requires **every** catalog to have exactly the English key set, none empty, with every ICU placeholder kept |
| Design colour tokens, WCAG AA in both themes | DONE (UI redesign step 1) | `src/styles/tokens.css` — the only **stylesheet** with colour literals, enforced by stylelint; `theme.ts`, the two `theme-color` metas and the manifest repeat `--chrome` / `--paper`, held to the tokens by `theme.test.ts` |
| Colour literals banned outside the token file | DONE (PR #189) | `stylelint.config.js`: `color-no-hex` plus `function-disallowed-list: ['rgb','rgba','hsl','hsla']`, with one override for `src/styles/tokens.css`; `npm run lint:css` |
| Self-hosted Inter, no CDN, including ₼ and ₴ | DONE (UI redesign step 1) | `src/styles/fonts.css`, `public/fonts/` (latin, latin-ext and cyrillic WOFF2, 152,312 B; source and sha256 in `public/fonts/README.md`); `styles/fonts.test.ts`, `styles/external.test.ts` |
| Nothing loads from a third-party host (the self-hosting guarantee) | DONE, widened by PR #193 | `src/styles/external.test.ts` scans **67 files** at `f95cb35` — `index.html`, `vite.config.ts`, every `.ts`/`.tsx` under `src/`, the stylesheets and `public/` — and fails on any absolute `http(s)://` or protocol-relative `//host/…` reference (70 tests: one per file plus three that pin the detector, the localhost allowance and the file list). Only the 21 test files and `vite.config.ts` may name `http://localhost[:port]`, because the jsdom origin and the dev proxy never ship. Before PR #193 the scan covered 6 files and no TypeScript, so a CDN script in a `.tsx` file would have passed; the files PR #196 and PR #201 added were picked up with no edit to the guard, which is the point of it |
| Screens repainted individually | PARTIAL: the shell, the journal and the invoice form are new (PRs #229 to #231); the other screens are still painted through the alias layer | GH #213 (later layers), GH #184 |
| Alias layer for the pre-Calm-Ledger token names | PARTIAL by design | `src/index.css` (`--bg`→`--paper`, `--success`→`--accent`, `--warning*`→`--amber*`, `--error`→`--red`, …); PR2b touched none of it, only removing the `.app-header` and `.session` rules that moved to `components.css`. Deleted in PR7b, which a test will enforce |
| Money, percent and date display | DONE: one shared formatter; the company setting is applied (PR #285) | `src/i18n/format.ts`, `displayFormat.tsx` (PR #217, ADR-0012), `companyFormat.tsx` loads `GET /api/identity/company/display-format` for the current company; without a saved format the language preset applies ([identity.md](identity.md)) |
| Ukrainian (`uk`) catalog | PARTIAL — scaffolded, hidden | `src/locales/uk.json` exists with exactly the English key set and loads on demand (`i18n.test.ts`: `loads the Ukrainian catalog on demand`), but `OFFERED_LOCALES` is `['en','az']`, so no browser preference or stored value can select it; `SUPPORTED_LOCALES` keeps all three. Showing it is adding `'uk'` to `OFFERED_LOCALES` after a native review of its accounting words (GH #184 decision D5) |
| Polish (`pl`) catalog | PARTIAL — scaffolded, hidden | `src/locales/pl.json` has exactly the English key set and loads on demand (`i18n.test.ts`: `loads the Polish catalog on demand, and keeps it hidden`), and the `pl` display-format preset prints `12 480,00 zł`. The strings are a draft marked **needs native review**; `OFFERED_LOCALES` stays `['en','az']`, so no browser preference or stored value can select it. Showing it is adding `'pl'` to `OFFERED_LOCALES` after a native review of its accounting words |
| PWA manifest colours | PARTIAL | `vite.config.ts`: `theme_color` is the header colour `#2B2B2F` and `background_color` the light paper `#E9E9E4`; a manifest holds one colour, so a dark-theme install still shows a light splash for a moment (GH #108 stays open) |
| Font caching in the service worker | DONE (PR #189) | `vite.config.ts` `runtimeCaching`: `/fonts/` → `CacheFirst`, cache `erpcore-fonts-v1`, max 32 entries, `200` only; fonts are not precached, so nobody downloads Cyrillic they never draw |

## User workflows

### 1. Choose the theme (UI)

Role needed: any signed-in user. The choice belongs to the **browser**, not to the account or the company — it is stored in `localStorage['erpcore.theme']` (`src/theme.ts`), so the same user can be light on one machine and dark on another, and switching companies does not change it.

1. Sign in at `/Account/Login`; the SPA shell opens.
2. In the **top bar**, at the right, click the user button — your e-mail with its first letter in a circle. A menu opens.
3. Its first section is named **Theme** (az **Tema**) and holds three choices: ☀ **Light** / **İşıq**, ☾ **Dark** / **Qaranlıq**, ◐ **Auto** / **Avtomatik**. The current one is marked. (Before PR2b this group sat at the bottom of the left panel.)
4. Click a choice. Result: `applyTheme` writes `data-theme` **and** `color-scheme` on `<html>`, every screen repaints at once, and the choice is stored — except **Auto**, which removes the key. The menu **closes** on the click (react-aria's default for a menu item; `SessionBar.tsx` sets no `closeOnSelect`), so open it again to change the theme once more.
5. With **Auto** the app follows the operating system, live: changing the OS appearance repaints the app without a reload (`watchSystemTheme`; `App.tsx` subscribes once).
6. Reload the page. Result: the inline script in `index.html` paints your stored choice before the stylesheet's first frame, so a dark-theme user never sees a light flash.
7. A first visit with no stored key means **Auto** — a user who never chose keeps following the system.
8. Keyboard and screen reader: the theme section is a single-selection react-aria `MenuSection` with `disallowEmptySelection`, so the arrow keys move through the whole menu, one theme is always selected, and Esc returns focus to the user button.
9. If storage is blocked (private mode, cookies off), the app degrades to **Auto** instead of failing: `initialChoice` catches the throw (`theme.test.ts` → `falls back to Auto when storage is blocked (cookies off, private mode)`).

### 2. Change the language (UI)

Role needed: any signed-in user. Like the theme, the language belongs to the **browser** (`localStorage['erpcore.locale']`), not to the account — a per-user server setting is #83 step 4 and does not exist yet.

1. In the top bar, next to the user button, find the segmented group labelled **Language** (az **Dil**) with two choices: **EN** and **AZ**.
2. Click the other one. Result: the whole interface re-renders in that language **without a reload** — navigation, top bar, buttons and every catalog string — so a half-filled form is not lost. `<html lang>` follows, so a screen reader switches pronunciation.
3. Each choice is named in its own language for assistive technology (`English`, `Azərbaycan dili`) and carries `lang`, so it is announced correctly whatever the UI language is.
4. Reload the page: the choice is kept (`erpcore.locale`). A first visit resolves the language from the stored choice, then the company, then the browser's preferences, then English (`resolveLocale`); `az-AZ`, `az` and `AZ` all count as Azerbaijani, and a language the app does not offer is ignored rather than half-applied.
5. Unless the company has saved its own format (**Settings > Formats**), numbers, money and dates follow the preset of the language: Azerbaijani groups with a no-break space, uses a comma decimal, puts the sign after the amount and prints `dd.MM.yyyy`; English prints `AZN 12,480.00` and `yyyy-MM-dd`.
6. Ukrainian and Polish are **not offered**: `uk.json` and `pl.json` ship and load on demand, but `OFFERED_LOCALES` is `['en','az']`, so neither can be chosen until a native speaker reviews its accounting words.
7. If a catalog fails to load (a network blip, or a replaced build), the current language stays — no half-translated screen — and you can pick again.

### 3. Fonts (no user action)

1. Nothing is fetched from a third-party host: the fonts are committed WOFF2 files served by the app itself under `/fonts/`, and `styles/external.test.ts` fails the test run on any `http(s)` or protocol-relative `//host/…` URL in any of the 67 files it scans — `index.html`, `vite.config.ts`, every `.ts`/`.tsx` under `src/`, the stylesheets and `public/`. Since PR #193 that includes comments in shipped code, so an upstream citation belongs in a `.md` file (`.md` and `.txt` are not scanned).
2. Inter is split into latin, latin-ext and cyrillic files and selected by `unicode-range`, so an Azerbaijani page downloads only the subsets it draws — never Cyrillic.
3. Inter itself carries ₼ and ₴, so no separate currency face is loaded.
4. If a font file fails to load, `font-display: swap` and the system stack after it keep the text readable.

### 4. Switch company (UI)

Role needed: an active member of **at least two** companies — with one company or none the control is not rendered at all (`src/auth/TenantSwitcher.tsx`).

1. Look in the top bar, left of the language switch: a button showing the current company's name with an up-and-down chevron. Its accessible name is "Şirkət: <ad>" / "Company: <name>" (`shell.company` in the catalogs).
2. Click it, or focus it and press Enter/Space. Result: a menu opens under the button listing your companies, with the current one marked.
3. Move between the companies with the arrow keys; press Esc to close, which returns focus to the button.
4. Choose another company. Result: `POST /bff/tenant` with `{"tenantId": …}`; on `204` the app reloads and every screen shows the new company's data (row-level security). The button is disabled while the request is in flight.
5. Choose the company you are already in: nothing is sent.
6. On failure: a `403` shows "You no longer have access to this company. Ask its administrator, or reload the page to go on." (`shell.company.switchForbidden`), any other failure shows "The company could not be changed.", and a failure to load the company list says why in the app's language (`TenantSwitcher.tsx`, PR #1661) — each as `role="alert"`, in place of the control.
7. With unsaved work on screen, choosing another company asks "Changes are not saved. Do you want to leave?" before anything is sent. **Stay** keeps the form and the current company; **Leave** switches and reloads. If you type while the switch is in flight, the question comes before the reload, and **Stay** switches the session back (`TenantSwitcher.tsx`, `TenantSwitcher.test.tsx`, PR #420, GH #90).

### 5. Reload and Back on a record ask first (UI)

Role needed: the permission of the record (for example `catalog.write` to save a product).

1. Open a customer, supplier or product and type in it.
2. Press **Back** (on a product, **Close**). Result: "Changes are not saved. Do you want to leave?" with **Stay** and **Leave**.
3. When a save was refused because someone else changed the record, press **Reload**. Result: "Reloading replaces what you typed with the saved record. Reload?" with **Stay** and **Reload**.
4. With nothing typed, both buttons act at once.

Code: `src/pages/EntityPage.tsx`, `EntityPage.test.tsx` (PR #429, GH #418).

### 6. The session ends while a form holds typed input (UI)

1. A request is refused because the session is over, the company access is gone, or the security token no longer fits (the app then asks who is signed in). With nothing typed, the app goes to sign-in as before.
2. With typed input, the page stays and a dialog opens. A changed company or user (rule 5) opens it with or without typed input:

   | Dialog title | What to do |
   |---|---|
   | "Your session has ended" | Press **Sign in in a new tab**, sign in, come back, press **Stay**, then save. |
   | "The company changed in another tab" | Press **Switch back**, then save. **Reload** drops the input. |
   | "Another user signed in" | In the other tab, log out and sign in as the page's user to the same company, then come back and save. **Reload** drops the input. |
   | "You no longer have access to this company" | The form cannot be saved. Copy what you need. |

3. **Stay** closes the dialog and keeps the form. **Discard and sign in** drops the input and goes to sign-in.
4. Until the same user and company are signed in again, the form's requests are not sent. A new sign-in lands in the user's oldest company. If the form belongs to another company, switch to it in the other tab.
5. A company switch or another sign-in in a different tab is checked when the window gets the focus, when the tab is shown, when another tab of this browser announces it, and before every request that changes data. The page sends nothing for another company or user (GH #434). **Gap:** the check and the save are two requests, so a switch between them is not caught; only a server check could close that. Not tried in a browser.

Code: `src/auth/sessionHold.ts`, `SessionNotice.tsx`, `apiFetch.ts`; `SessionNotice.test.tsx`, `SessionSwitch.test.tsx`, `App.unsaved.test.tsx` (PR #431, GH #419). Not tried in a browser.

### How to test it in the UI (PRs #429 and #431)

1. Open one product in two tabs. Save a change in tab A. In tab B type something, press **Save**, then **Reload**. **Expected:** the question; **Stay** keeps the text.
2. Start a new invoice and type. In a second tab choose **Log out**. In the first tab press **Save**. **Expected:** "Your session has ended"; the form keeps its text.
3. Press **Sign in in a new tab**, sign in with the same user, come back, press **Stay**, then **Save**. **Expected:** the draft is saved.

### 7. Refusals on a record page in the app language

PR #436 (GH #356) words them in the app language:

1. A missing permission on a record or its export answers `403` with the code `metadata.forbidden` and the permission name. The page says "You do not have permission for this; ask an administrator." in Azerbaijani or English.
2. A wrong value (`metadata.record_invalid`) is worded beside its field by the broken rule, for example "At most 64 characters." (az "Ən çox 64 simvol."). The problem carries `fieldRules`; `errors` keeps the server's English.
3. A rule the web app does not know keeps the server's words, and so does a refusal with no sentence in the app. A lost connection reads "The server did not answer." (`i18n/plainReason.ts`, PR #1661).
4. Ukrainian texts are in the catalog too, but Ukrainian is still not offered in the app.

## How to test the search box (PR #293)

1. Sign in as Admin and type two letters of a customer name in **Search everywhere (Ctrl+F)**. Expected: results grouped by kind, at most five each.
2. Press the Down arrow and Enter. Expected: the record's form opens.
3. Type text that matches nothing. Expected: "Nothing found."

Code: `src/components/SearchBox.tsx`, `App.search.test.tsx`.

## How to test it in the UI (top bar, section bar and sub-menu, PRs #201 and #229)

1. Start the demo stack (`scripts/local-up.sh --seed`) and sign in at `http://localhost:8080/Account/Login` as `admin@demo.example.com` / `Demo!Passw0rd#1`.
2. Look at the screen you land on.
   - **Expected result:** **Sales** is the current section and **Sales documents** the open item. The top bar holds the ErpCore logo, the section menu, the search box, the **AI assistant** button, **EN**/**AZ** and the user button. There is no company button on the seeded stack, because the admin belongs to one company only.
3. Click the sections one by one: **Purchases**, **Warehouse**, **Cash and bank**, **Reports**, **Settings**.
   - **Expected result:** each shows its own sub-menu and opens its first item.
4. Click **Cash and bank** in the section bar.
   - **Expected result:** the sub-menu lists **Tills**, **Expenses**, **Payments to suppliers**, **Opening money and debts** and **Expense articles**, and the status bar says Alt+1…6.
5. Open **Purchases**.
   - **Expected result:** the sub-menu lists **Suppliers**, **Products** and, under **Reports**, **Whom we owe** only. No item or button says "Coming soon" (az **Tezliklə**).
6. Use the arrow keys in the section bar (left and right) and in the sub-menu (up and down), then Enter.
   - **Expected result:** focus moves, and Enter opens the item.
7. Click **Home**, or the ErpCore logo.
   - **Expected result:** the list of sections and functions opens, with **Most used** beside it, and **Home** is current. Above the sections, **Today** shows today by shop (see "today by shop on Home" below). The other figures are under **Reports > Key figures**.
8. Click **AZ** with DevTools → **Network** open and something typed into a field.
   - **Expected result:** every label changes language with no reload, the typed text stays, `document.documentElement.lang` becomes `az`, and `localStorage.getItem('erpcore.locale')` is `"az"`. Money and dates change to the Azerbaijani preset.
9. Open the user menu, then press Esc.
   - **Expected result:** the first section is **Theme** (☀ Light, ☾ Dark, ◐ Auto, exactly one marked), then **Log out**; Esc closes the menu and returns focus to the button.
10. With a user who belongs to two companies, click the company button beside the language switch and choose the other company.
    - **Expected result:** one `POST /bff/tenant` answered `204`, then a reload with the other company's data. Choosing the current company sends nothing.
11. Start a new invoice, type something, choose the other company, press **Stay** (PR #420).
    - **Expected result:** the form and the company are unchanged and nothing is sent. Choose it again and press **Leave**: the app switches and reloads.
12. Narrow the window below 900 px.
    - **Expected result:** the sub-menu and the content stack in one column. This is read from `styles/components.css`, not measured in a browser.

## How to test it in the UI (today by shop on Home, PR #1649)

**Home** shows **Today** (az **Bu gün**) above the sections: what each shop sold today, the money that came in, and the total. You need `reporting.sales` and `payments.read`, and you must not be limited to a shop (`home/TodayCard.tsx`).

1. Start the demo stack (`scripts/local-up.sh --seed`) and sign in at `http://localhost:8080/Account/Login` as `admin@demo.example.com` / `Demo!Passw0rd#1`.
2. Click **Home**.
   - **Expected result:** the **Today** card stands above the sections. With no sale or money today it says "Nothing sold yet today."
3. Post a sales invoice dated today from one warehouse, and take a payment for it into that shop's till. Click **Home** again.
   - **Expected result:** a row for the shop, with **Sales** and **Money in**, and a **Total** row. **Sales** carries VAT in a company that pays VAT; the line under the table says so.
4. Click the shop's name.
   - **Expected result:** **Sales > Payment receipts** opens on the **Day total** tab, set to that shop.
5. Click **Home**, then **Day total →** on the card.
   - **Expected result:** **Sales > Day total** opens.
6. Sign in as a member who is limited to a shop, or who lacks one of the two rights.
   - **Expected result:** **Home** has no **Today** card. The **Cashier** starter role has its own Home, without this card.

- **Sales** is posted invoices dated today, less returns and price reductions. **Money in** is cash, card and bank, less money given back. "No shop" is what was recorded without one.
- The card reads `GET /api/reporting/dashboard/day` on its own, so the rest of Home does not wait for it. If the read fails, the card says "Today's figures could not be read." and offers a retry (`TodayCard.test.tsx`).
- The server needs both rights (`ReportingEndpoints.cs`, `PermissionMatrixTests.cs`) and refuses a member limited to a shop (`LocationScopeTable.cs`). The figures match the **Today by shop** part of **Key figures** (`HomeShopsDayTests.cs`).

## How to test it in the UI (messages in your language, PRs #1656 and #1661)

Not tried in a browser. The texts below are the English screen; with **AZ** they are Azerbaijani.

1. Open **Settings > Chart of accounts**, press **Create**, type a code that is already in the list and a name, and press **Save**. **Expected:** "The code … already belongs to the account “…”. Enter another code.", and **Code** is marked (`ledger/ChartOfAccounts.tsx`).
2. Open **Settings > Company**, then the **Sessions** tab. Type `0` and press **Save**. **Expected:** "Not saved: “0” is not accepted. Enter a whole number of hours from 1 to 720." (`settings/SessionTab.tsx`).
3. Open **Settings > Users and roles** and invite an address that is already a member. **Expected:** "“…” already belongs to this company. Look for it in the list." with the address you typed (`members/Members.tsx`).
4. Open **Sales > Sales by product**, stop the API, then change the period. **Expected:** "The report could not be loaded: The server did not answer." (`reporting/failureReason.ts`).

A refusal the app has no sentence for still shows the server's English title and its code (`i18n/useProblemTitle.ts`). Studio now words the usual refusals of a change made by hand (PR #1668, `studio/refusal.ts`). Since PR #1671 this also covers a refused rollback, an assistant's change with several operations and an old choice field added again. A proposal the server refuses before showing it still gives the reason in English in the **Ask AI** panel (`studio/AskAiPanel.tsx`).

PR #1681 added sentences for fourteen more refusals in az, en, pl and uk (`refusal.*` and `record.refusal.parties.write_contended` in `locales/en.json`; test `i18n/useProblemTitle.test.tsx`). Each says what is wrong and what to do:

1. Ledger: `write_contended`, `entry_not_found`, `posting_failure_not_found`, `opening_not_reversible`.
2. Inventory: `not_found`, `transfer_needs_document`.
3. Sales: `invoice_not_found`, `order_not_found`, `comment_invalid`, `due_date_invalid`, `document_integrity`, `print_form_not_allowed`.
4. Payments: `advance_date_today`.
5. Parties: `write_contended`.

How to test one of them (not tried in a browser):

1. Open **Sales > Sales documents** and press **Create**. Choose a customer, a warehouse and one product.
2. On the **Additional** tab, set **Due date** to a day before the invoice **Date**. Press **Save**.
3. **Expected:** "The due date cannot be before the document’s date. Change the due date." (`sales.due_date_invalid`, `Invoice.SetDates`). Nothing is saved.

## How to test it in the UI (refusals name who has the code, PR #1659)

Not tried in a browser. The texts are the English screen. Sign in as an Admin.

1. Open **Sales > Products** and note the code of one product. Press **Create**, type that code and a new name, and save. **Expected:** "The code … is already on the product “…”. Type another code." (`i18n/holderText.ts`).
2. Open **Warehouse > Warehouses**, press **Create**, type the code of an existing warehouse and a new name, and save. **Expected:** "The code … is already on the warehouse “…”. Type another code." under **Code** (`inventory/WarehouseForm.tsx`).
3. Open **Sales > Customers**. Create a customer with **Country** set to Azerbaijan and a 10-digit **Tax ID**, and save. Create a second one with the same number. **Expected:** "The tax ID … is already on “…”. Check the number; if it is the same company, open its card and add the missing role there."
4. Create two new products with **Kind** **Service** and the unit **Piece**. Goods without stock would stop **Post** at "not enough stock" first. Make a sales invoice with both and press **Save**, not **Post**. Change both products to **Kilogram**. Open the draft, press **Post** and confirm. **Expected:** both lines are listed with "the unit changed from “Piece” to “Kilogram”", and both **Quantity** boxes are marked (`documents/postRefusal.ts`, `ProductUnitChangeTests.cs`).
5. Open that draft again, change each quantity and press **Save**. Untick **Active** on both products. Open the draft, change a quantity and press **Save**. **Expected:** "Correct the lines listed below.", with both lines (`documents/InvoiceForm.tsx`, `refusalWords.test.tsx`).

## How to test it in the UI (Studio says why a change was refused, PRs #1668 and #1671)

Not tried in a browser. The texts are the English screen. Sign in as an Admin and use a test company. A support reference in square brackets may follow a message.

1. Open **Settings > Studio** and keep **Entity** on **Customer**. Under "Add a field", type the **Field name** `discount` and keep the type **Text**. Press **Preview change**, then **Apply change**.
2. Add `discount` once more and press **Preview change**. **Expected:** "The field name x_discount is already taken by “discount”. Give the new field another name." (`studio/refusal.ts`, `OverlayChangeService.cs`).
3. Type a **Field name** of 49 letters and press **Preview change**. **Expected:** "The field name is too long: 51 characters with “x_”, and at most 50 fit. Shorten it." Nothing is sent to the server (`StudioPage.test.tsx`).
4. Add a field `colour` of type **Choice** with the options `red` and `blue`, preview and apply. Under **Sales > Customers**, save a customer with `red` chosen.
5. Back in Studio, press **Edit options** on `x_colour`, remove `red`, press **Preview options**. **Expected:** "Records hold the option “red” of x_colour, so it cannot be removed. Change those records first, or keep the option: press “Cancel” under the options and open them again." (`OverlayChangeService.cs`, `EnumOptionsInUseTests.cs`).
6. Press **Cancel** under the options and open **Edit options** again. Add `green`, press **Preview options**, then **Apply change**. Save a customer with `green` chosen. In **History**, press **Roll back** on the version made just before you added `green`. **Expected:** "Records hold the option “green” of x_colour, so it cannot be removed. To go back to that version, change those records first." (`studio/refusal.ts`, `EnumOptionsInUseTests.cs`).
7. Add a field `size` of type **Number**, preview and apply. Roll back to the version made just before it. Add `size` again as **Text** and press **Preview change**. **Expected:** "The name x_size belonged to a “Number” field before, and records may still hold its values, so it cannot be a “Text” field now. Give the new field another name, or choose the type “Number”." (`studio/refusal.ts`, `FieldNamePermanenceTests.cs`).

## How to test it in the UI (Light/Dark/Auto theme and self-hosted fonts, PR #189)

1. Start the demo stack (`scripts/local-up.sh --seed`), open `http://localhost:8080/Account/Login` in Chrome, Edge or Firefox, and sign in as `admin@demo.example.com` / `Demo!Passw0rd#1`.
2. Open the **user menu** in the top bar — the button showing your e-mail.
   - **Expected result:** its first section is labelled **Tema** (az) or **Theme** (en) and holds three items — ☀ **İşıq**, ☾ **Qaranlıq**, ◐ **Avtomatik** — with the current one marked. The arrow keys move through the menu and one theme is always selected. (PR #189 put this group at the bottom of the left panel; PR #201 moved it into this menu, and the `.theme-toggle`/`.theme-choice` classes no longer exist.)
3. Click ☾ **Qaranlıq** / **Dark**, then in DevTools → **Console** run `getComputedStyle(document.body).backgroundColor` and `getComputedStyle(document.documentElement).colorScheme`.
   - **Expected result:** `rgb(22, 22, 24)` (the dark `--paper`) and `dark`; the whole app — nav, tables, badges, dialogs, native scrollbars and inputs — repaints. `localStorage.getItem('erpcore.theme')` is `"dark"`.
4. Click ☀ **İşıq** / **Light**.
   - **Expected result:** `rgb(233, 233, 228)` and `light`; the stored key is `"light"`. Text stays readable: the pairs the app paints are checked against WCAG AA from the tokens themselves (`theme.test.ts` → `token contrast`), not every possible combination of colour tokens.
5. Click ◐ **Avtomatik** / **Auto**, then change the operating system's appearance (macOS: System Settings → Appearance; Windows: Settings → Personalisation → Colors).
   - **Expected result:** the app repaints **without a reload**, and DevTools → **Application** → **Local storage** shows `erpcore.theme` **removed** — an absent key means Auto.
6. Reload with Auto active and a dark OS.
   - **Expected result:** the first frame is already dark (no light flash), because the inline script in `index.html` paints before the stylesheet.
7. Open DevTools → **Network**, filter by `fonts`, and reload.
   - **Expected result:** only same-origin `/fonts/*.woff2` requests — `inter-latin-wght-normal.woff2` (preloaded), the other Inter subsets the page draws, and no request to any external host; no Cyrillic file on an az or en page. `document.fonts.check('16px "Inter"')` returns `true`.
8. Check the manat sign (the demo company is EUR, so draw ₼ in a probe element with `document.body.append('₼ 12 480,00')`).
   - **Expected result:** the ₼ glyph renders from Inter at the weight of the surrounding text.
9. Optional, installed PWA: open the manifest (DevTools → **Application** → **Manifest**).
   - **Expected result:** `theme_color` is `#2B2B2F` and `background_color` is `#E9E9E4`. The browser chrome follows the scheme through the two `theme-color` metas in `index.html`; the splash of a dark-theme install is light for a moment, which is a known limit (GH #108).

## Limits and known gaps

- **`scripts/docs-screenshots.sh` does not run to the end.** PR #201 removed the `.session` element as well as `.theme-toggle`, and `scripts/docs-screenshots.sh` still depends on both: `logout()` clicks `.session form button` (`:141`), `login()` waits for `.session span` (`:136`), and `capture_navigation` resizes `.session select` (`:298`, `:300`). Under `set -euo pipefail` (`:17`) the run therefore dies inside `capture_getting_started`, at its `logout` call (`:234` → `:141`), so `capture_navigation` (`:267`) is never entered and the `.theme-toggle` clicks at `:302`/`:304` never run: no mislabelled dark-theme image is produced, the run simply stops and no image is changed by it. Logging out also has no button to click any more — the form is `hidden` and is submitted with `requestSubmit()` from the menu item (`src/auth/SessionBar.tsx:52`, form at `:95-96`). Fixing this means rewriting the script's login, logout, company-switcher and theme steps for the top bar and the sidebar's company menu; since PR #229 the script's sidebar steps need a rewrite too. That belongs to GH #184, not to the docs.
- **Two styling vocabularies coexist** until PR7b: some stylesheets still use the old token names through the alias layer in `src/index.css`, so a rule that hard-codes one of those names has not moved to the new names yet.
- **Narrow screens are not verified:** below 900 px the sub-menu and content stack in one column and wide tables can overflow. No 390 px browser pass over the new shell has been done.
- **One display format per company, not per user.** Without a saved company format, money and dates follow the language.
- **Localisation is incomplete:** the az word **Avtomatik** is new and waits for AZ review, and the design's alternative az words were deliberately **not** applied — *Ana səhifə* for İdarə paneli, *Studiya* for Studio, *Parametrlər* for Ayarlar — and PR #229 took its section and item words from the layer-1 mockup instead. The company switcher's fixed failure text ("The company could not be changed.") is still English in every locale, because it lives inside `switchTo` and translating it is a follow-up. Ukrainian now ships (`src/locales/uk.json`, exactly the English key set) but stays hidden until a native speaker reviews its accounting words: `OFFERED_LOCALES` is `['en','az']`, and `i18n.test.ts` pins that, so offering it is a deliberate one-line change.
- **Every catalog is held to the English one** (GH #109, closed by PR #196; tightened by PR #201): `i18n.test.ts` requires `az` and `uk` to have **exactly** the English key set — so a key in one catalog and not another fails in either direction — with no empty value, and to keep every ICU placeholder of the English text (`{name}`, `{email}`). `SideNav.test.tsx` → `has every label of every item and section in all three catalogs, and unique item ids` adds the menu labels. What no test covers is translation *quality*: a wrong but non-empty string passes.
- **Unsaved work, other paths:** **Log out** in the same tab asks before it drops a half-filled form (PR #440). Switching **language** re-renders in place, so typed text is kept.
- **No browser end-to-end tests yet:** Playwright arrives as PR0b (decision D1), after PR1. The proofs above are unit/integration tests in `vitest` plus a manual browser pass.
- **A bare `dotnet run` without a web build** serves no `/fonts`, so the app falls back to the system stack.
- **Fonts are cached `CacheFirst` under one name** (`erpcore-fonts-v1`): a changed font file must ship under a new file name or a new cache name, because the served files never change under one name.
