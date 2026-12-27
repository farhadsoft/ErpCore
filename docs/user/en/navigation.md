# Navigation: sections, language, theme and switching companies

## Purpose

Understand the main application screen: the top bar, the section bar, the section's sub-menu, switching companies, and the light/dark/auto theme. This layout came with PRs #229, #230 and #231 (GH #213); PR #474 moved it to the new design. The images below show the company switcher, the user menu and the dark theme.

## Prerequisites

- A signed-in session ([getting-started](getting-started.md)).
- To see the company switcher you must be a member of **at least two companies** ([invitations](invitations.md)).
- Navigation itself needs no special permission; each screen has its own permission (below).

## The screen

| Part | What is in it |
|---|---|
| Top bar, left | The ErpCore logo (opens **Home**), then the section menu |
| Top bar, right | the **Search everywhere (Ctrl+F)** box, **AI assistant** (shown only with the `metadata.definitions.manage` permission; opens the **Ask AI** panel of [Studio](studio.md)), the company switcher, the **EN / AZ** language switch and the user menu |
| Section bar | **Home** and six sections: Sales, Purchases, Warehouse, Cash and bank, Reports, Settings |
| Left column | The sub-menu of the open section, in groups. **Home** has no sub-menu |

## Steps

1. **After sign-in** you land on **Sales > Sales documents**, the [document journal](sales-documents.md), if your role may read sales. If your role may open no screen at all, you land on **Home**.

   **The menu shows only what your role may use.** An item, a group or a whole section that your permissions do not allow is not in the menu, on **Home** (section cards, most-used list, shortcut list), in the open-window tabs or in the phone menu. A member who holds the full-access permission `*` (the **Admin** role) sees every screen there is. A screen or button that is not built yet is not shown to anyone, Admin included (GH #883). Each item needs the permission its own list asks for, for example `sales.read` for Sales documents, `inventory.write` and `inventory.read` for Goods receipt, `ledger.read` for the trial balance, `identity.members.read` for Users and roles. This only hides things: the server checks every call, so a hidden screen stays closed even by address. If you lose a permission while a screen is open, the app falls back to **Home**; the item returns when the permission does (`src/Web/erpcore-web/src/navigation.ts` `visibleTo`, `visibleNavigation`; `App.tsx`; `App.permissions.test.tsx`, `navigation.test.ts`, `HomePage.test.tsx`; GH #626).

2. **Open a section.** Click it in the section bar; its first item opens. In the sub-menu click any item.

   | Section | Items |
   |---|---|
   | Sales | Sales documents, Customer orders, Payment receipts, Returns, Sales at an old price (shown with the right to override a price) ([sales documents](sales-documents.md)); Customers ([partners](partners.md)); Products ([products](products.md)); Price lists, [Price setting](set-prices.md#price-setting) (shown with `catalog.write`); Sales analysis, Receivables, Stock balances ([reports](reports.md)) |
   | Purchases | Suppliers; Products; Whom we owe (shown with the rights to pay money out and to see costs) ([paying a supplier](supplier-payments.md)) |
   | Warehouse | Goods receipt, Goods issue, Warehouse transfer, Send for orders, Stocktaking, Warehouses ([warehouses and stocktaking](stocktaking.md)); Products; Units (read-only); Stock balances; Stock movements |
   | Cash and bank | Tills, Expenses, Payments to suppliers, Opening money and debts, Expense articles ([tills](tills.md), [expenses](expenses.md), [paying a supplier](supplier-payments.md)) |
   | Reports | Key figures ([dashboard](dashboard.md)), Sales analysis, Receivables, Stock balances, Trial balance, Account card, Posting failures ([reports](reports.md)) |
   | Settings | **System:** Studio ([studio](studio.md)); Company, Formats ([settings](settings.md)); [Audit log](audit-log.md); Users and roles ([invitations](invitations.md)). [Employees](settings.md#employees) (shown with `identity.employees.manage`). **Accounting:** [Chart of accounts](chart-of-accounts.md); VAT rates (read-only) |

   **Home** is not a section: click it in the section bar, or the ErpCore logo. It lists the sections and functions your role may use, and beside them **Most used**: up to eight screens you open most, kept in this browser for each user. The list is kept separately for each user and company; before you open anything it says "Nothing opened yet.". **Edit** adds, to each line, buttons that move it up, move it down or remove it, and **Add a function** while there are fewer than eight. **Done** ends editing. After a change the list stays as you set it and no longer follows what you open; **Back to the automatic order** undoes that. The figures are under **Reports > Key figures**.

   **Open windows.** The strip under the top bar has **Home** and one tab for each screen you have opened; each tab has its own close button. Switching between tabs keeps each window as you left it: what you typed, the open record and its tab, with no question. A list or report reads its rows again when you come back to it. Closing a window with unsaved changes asks first. **Home** stays at the start of the strip; when the tabs do not fit, they scroll, the tab on screen stays in view and arrows appear for the mouse. A pencil before a name marks unsaved changes. **Windows (N)** at the end lists every open window, each with its own close button, then **Close all others** (not offered on Home) and **Close all**, which ends on Home. If any of the windows to be closed has unsaved changes, one question names them: **Close the rest**, **Close all and lose the changes**, or **Cancel**. The line at the foot of the window shows the keys that work on that screen.

   **A window you are not looking at.** Its keyboard shortcuts do nothing, so a key never saves or posts a form you cannot see. A question or selection window that belongs to it waits until you return. The line at the foot shows only the window on screen. When you come back, lists and reports are read again, but not every choice inside an open form: the warehouse list of an open sales invoice is the one read when the form opened. Close the window and open it again to refresh it. **Log out** and switching the company still look at every window, so they ask even when the unsaved work is in a hidden one. Reloading the page does not keep your windows.

   What is not in the menu yet: [not-yet-on-screen.md](not-yet-on-screen.md).

**Search.** Type in **Search everywhere (Ctrl+F)** (up to 100 characters). Results appear after a short pause, grouped as **Customers**, **Suppliers**, **Products** and **Documents**, at most five of each. Customers and suppliers match by name or tax ID, products by code or name, documents by number (only documents that have a number, so no drafts). A product marked for deletion is still listed, labelled **Marked for deletion**. Move with the arrow keys and press Enter, or click: the record opens. Escape closes the list, then clears the text. You see only the kinds your role may read. With nothing to show it says "Nothing found."; if it fails, "The search failed: …" with **Try again**. If the result would replace a record with unsaved changes in an already open window, the app shows that window and asks first.

3. **Keyboard.** In the section bar the Left and Right arrows move between sections; in the sub-menu Up and Down move between items; Home and End jump to the first and last. Enter or Space opens. **Alt+1** … **Alt+6** open a section; **Ctrl+F** goes to the search box.

4. **Switch companies.** The switcher is a **menu button in the top bar, next to the language switch**. It shows the current company's name, and a screen reader hears "Company: <name>". It opens a menu of your companies with the current one marked; the arrow keys move, Esc closes. Choosing another company reloads the app, after which all data comes from the new company; choosing the current one sends nothing. If you belong to only one company the button is not shown.

   ![](../img/navigation/02-company-switcher.png)

   A switch reloads the page; with unsaved changes the app asks first (#90).

5. **The user menu.** The button at the top right shows the first letter of your e-mail; the line at the foot of the window shows the whole address (on a phone, the **Menu** panel shows it). The button's menu starts with the theme (step 6) and ends with **"Log out"**, which returns you to the `/Account/Login` page.

   ![](../img/navigation/03-session-bar.png)

6. **The theme.** The menu section "Theme" offers ☀ **Light**, ☾ **Dark** and ◐ **Auto**. Light and Dark are remembered in the browser; **Auto** removes the stored choice and follows your operating system, without a reload. A first visit means Auto.

   ![](../img/navigation/04-dark-theme.png)

7. **The language switch.** The "Language" group next to the user button has **EN** and **AZ**. The interface changes **without reloading**, so typed text is kept, and the choice is remembered in this browser. Numbers, money and dates follow the language: English shows `AZN 12,480.00` and `2026-12-12`; Azerbaijani shows `12 480,00 ₼` and `12.12.2026`. An administrator can set one format for the whole company in **Settings > Formats** ([settings](settings.md)); without it the language decides. Ukrainian is not offered until a native speaker reviews its accounting words.

8. **The update banner.** If the server has been updated, a banner appears: "A new version is available — reload", or "The server was updated and this page is out of date. Save your work, then reload." The **Reload** button reloads the page. The banner does not block your work.

## On a phone

On a screen up to 600 pixels wide the layout changes; a wider screen is not touched (`styles/phone.css`, `components/PhoneMenu.tsx`).

1. The top bar holds the **Menu** button, the logo and the search box. The section bar, the window strip, the side menu and the line at the foot are hidden.
2. Press **Menu**. A panel opens over the screen with the company switcher (if you have more than one company), **Open windows (N)** (press it for the same list and the two closing buttons), **Home**, the sections (press one to open its list of items), and at the foot the language switch and the user menu. Choosing an item or a window closes the panel; closing a window with nothing unsaved keeps it open.
3. A journal shows each row as a card: the first column is the title, amounts stand apart, and the other values carry the name of their column. The **Create** button sits fixed at the foot of the screen.
4. A document form shows each field under its label and each line as a card. **Post and close** and **Save** sit in a bar fixed at the foot while they are available. A sales invoice has **More** and **Close** in one row, and its other buttons are in **More**; a button that is off says why under its name. On a posted invoice the bar at the foot holds **Print: Invoice** and, when something can be made from it, **Create based on** (`documents/InvoiceToolbar.tsx`).
5. A selection window covers the whole screen.

## Empty, loading and failed screens

All lists, reports and forms use the same few states (`components/states/index.tsx`):

- **Loading:** grey bars where the rows will be. The toolbar above stays.
- **Empty list:** a short sentence, for example "No documents yet." with **Create the first one**, or, when a filter hides everything, "No documents match the chosen period and filter." with **Clear the filter**. The customer, supplier and product lists still say "No records yet.".
- **Failed read:** the reason, **Try again**, and under it **Technical details**: the error code (or `NETWORK` when no answer came back) and the time. Give both to support.
- **No permission:** "You have no access to this section", the reason and "A company administrator manages roles." There is no retry button.
- **Failed save:** the reason, then "What you entered is kept and the form stays open."

## Small dialog windows

Every small window (payment, price, roles, contact and address, document structure, movements, account card, stock report settings) shares one frame: a title with a close button ("Close (Esc)") and, at the foot, the main button marked **Enter** and **Cancel** marked **Esc**, with the hint "Tab next field". On a list or a tick box, Enter presses the main button. A held Enter sends only once.

## Expected result

- Each working item opens its screen. The app has no page addresses per screen: reloading the browser returns you to the first screen your role may open (**Sales > Sales documents** if you may read sales), or to **Home**.
- Moving to another section or item keeps the window with its unsaved changes open and asks nothing. Closing that window, or opening another record in it, asks "Changes are not saved. Do you want to leave?" first. Switching the company asks the same question; **Stay** keeps you in the current company.
- On a customer or supplier you have typed in, **Back** asks the same question, and on a product **Close** does. **Reload** asks "Reloading replaces what you typed with the saved record. Reload?".
- **Log out** asks too: **Stay** keeps the form, **Leave** signs you out.
- When you change the company, the data belongs to the new company.
- The theme and language choices are saved in the browser.

## If your session ends while you are typing

If you have unsaved input, the page does not jump to sign-in. It shows a message:

1. **"Your session has ended".** Press **Sign in in a new tab**, sign in, come back to this tab, press **Stay**, then **Save**.
2. **"The company changed in another tab".** Press **Switch back**, then **Save**. **Reload** shows the other company and throws the text away.
3. **"Another user signed in".** In the other tab, log out and sign in as the user who opened the form, to the same company. Come back and press **Save**. **Reload** throws the text away.
4. **"You no longer have access to this company".** The form cannot be saved. Copy what you need.

**Stay** closes the message and keeps your text. **Discard and sign in** throws the text away. A new sign-in opens your oldest company, so switch companies in the new tab if needed.

**Two tabs.** All tabs share one sign-in. If you switch company or sign in as someone else in one tab, the other tabs say so when you return to them or try to save, and send nothing until the form's company and user are back. This also shows when nothing was typed.

## Common errors

| Code / message | Meaning | Fix |
|---|---|---|
| 403, title "Forbidden" | Your role does not carry the permission for this operation (for example the Sales role has no `metadata.definitions.manage`). If the server sends no title, "Access denied" is shown. | Ask an Admin to widen the role's permissions. |
| `tenancy.membership_inactive` — "Company access denied" | Your membership in the session's company is not active. The app redirects you to sign-in. With unsaved input it keeps the page and tells you first. | Sign in again; choose another company. |
| "The company could not be changed." | The company-switch request failed. | Try again; if it persists, sign in again. |

## Related pages

- [getting-started.md](getting-started.md) — signing in and out
- [invitations.md](invitations.md) — joining a second company
- [sales-documents.md](sales-documents.md), [dashboard.md](dashboard.md), [partners.md](partners.md), [products.md](products.md), [reports.md](reports.md), [studio.md](studio.md) — the screens
- [not-yet-on-screen.md](not-yet-on-screen.md) — features without a screen
