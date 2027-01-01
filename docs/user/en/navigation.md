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

1. **After sign-in** you land on **Sales > Sales documents**, the [document journal](sales-documents.md), if your role may read sales. A cashier (a role that may sell and has no sales reports) lands on **Home**, with the [three buttons of the day](#the-cashiers-home). If your role may open no screen at all, you land on **Home**. Until the company has a posted invoice, a member who has the [start list](first-day.md) also lands on **Home**, where the list is, unless the list is closed or done. A screen opened from a line of the list has a row at the top, **‹ Getting ready to sell** with the count, that leads back to it. Under the seven lines there are three optional ones, for a company moving from an old program or a notebook: **Add your customers**, **Enter the old debts** and **Enter the opening money**. They are not counted and do not keep the list open. A member sees only the lines whose work they may do. For a VAT payer, **Enter the old debts** shows only once one is recorded. Customers' old debts are entered in companies in Azerbaijan and Ukraine only: in another country the line is about suppliers alone, and shows to a member who sees costs and may pay out money.

   **The menu shows only what your role may use.** An item, a group or a whole section that your permissions do not allow is not in the menu, on **Home** (section cards, most-used list, shortcut list), in the open-window tabs or in the phone menu. A member who holds the full-access permission `*` (the **Admin** role) sees every screen there is. A screen or button that is not built yet is not shown to anyone, Admin included (GH #883). Each item needs the permission its own list asks for, for example `sales.read` for Sales documents, `inventory.read` for Goods receipt, `ledger.read` for the trial balance, `identity.members.read` for Users and roles. This only hides things: the server checks every call, so a hidden screen stays closed even by address. If you lose a permission while a screen is open, the app falls back to **Home**; the item returns when the permission does (`src/Web/erpcore-web/src/navigation.ts` `visibleTo`, `visibleNavigation`; `App.tsx`; `App.permissions.test.tsx`, `navigation.test.ts`, `HomePage.test.tsx`; GH #626).

2. **Open a section.** Click it in the section bar; its first item opens. In the sub-menu click any item.

   | Section | Items |
   |---|---|
   | Sales | Sales documents, Customer orders, Payment receipts, Day total (shown to members who may see payments), Returns, Sales at an old price (shown with the right to override a price) ([sales documents](sales-documents.md)); Customers ([partners](partners.md)); Products ([products](products.md)); Price lists, [Price setting](set-prices.md#price-setting) (shown with `catalog.write`); Sales analysis, Receivables, Stock balances, Sales by product (shown with the right to see sales reports), Income by product (shown with the rights to see sales and costs) ([reports](reports.md#sales-by-product-and-income-by-product)) |
   | Purchases | Goods receipt (the same journal as under **Warehouse**); Suppliers; Products; Whom we owe (shown with the rights to pay money out and to see costs) ([paying a supplier](supplier-payments.md)) |
   | Warehouse | Goods receipt, Goods issue, Warehouse transfer, Send for orders, Goods on the way ([goods on the way](goods-on-the-way.md)), Stocktaking, Opening stock (shown with `inventory.opening` and `inventory.read`; [opening stock](opening-stock.md)), Warehouses ([warehouses and stocktaking](stocktaking.md)); Products; Units (read-only); Stock balances; Stock movements; Transfer differences and losses ([transfer differences](goods-on-the-way.md#transfer-differences-and-losses)) |
   | Cash and bank | Tills, Expenses, Payments to suppliers, Opening money and debts, Expense articles ([tills](tills.md), [expenses](expenses.md), [paying a supplier](supplier-payments.md)) |
   | Reports | Key figures ([dashboard](dashboard.md)), Sales analysis, Receivables, Stock balances, Sales by product (shown with the right to see sales reports), Income by product (shown with the rights to see sales and costs), Trial balance, Account card, Posting failures ([reports](reports.md)) |
   | Settings | **System:** Studio ([studio](studio.md)); Company, Formats ([settings](settings.md)); [Audit log](audit-log.md); Users and roles ([invitations](invitations.md)). [Employees](settings.md#employees) (shown with `identity.employees.manage`). **Accounting:** [Chart of accounts](chart-of-accounts.md); VAT rates (read-only) |

   **Home** is not a section: click it in the section bar, or the ErpCore logo. It lists the sections and functions your role may use, and beside them **Most used**: up to eight screens you open most, kept in this browser for each user. The list is kept separately for each user and company; before you open anything it says "Nothing opened yet.". **Edit** adds, to each line, buttons that move it up, move it down or remove it, and **Add a function** while there are fewer than eight. **Done** ends editing. After a change the list stays as you set it and no longer follows what you open; **Back to the automatic order** undoes that. **Today**, above the sections, shows what each shop sold today and the money it took, with a total; it is for a user with `reporting.sales` and `payments.read` who is not limited to a shop. A shop's name opens its [day total](sales-documents.md#day-total), and **Day total** opens it for all shops. While nothing is sold or taken it says "Nothing sold yet today." The other figures are under **Reports > Key figures**. A member who may pay money out (`payments.out`) also sees on the **Today** card what should be in each till in cash, with the total (at every width, the phone included); a shop’s name there opens **Cash and bank > Tills**.

   <a id="the-cashiers-home"></a>**The cashier’s Home.** A member who may sell (`sales.write`) and has no sales reports (`reporting.sales`), for example the starter role **Cashier**, has a different **Home**: the shop’s name and today’s date, then three large buttons. **Sell** opens a new sales invoice (the cursor starts on **Sell**, so **Enter** is enough). **Take payment** asks for the customer and opens the payment of their whole debt ([more](old-debts.md)); a shop’s retail buyer is not offered there. **Day total** shows today’s money of the till. A button your rights do not allow is not there. Under a line, the rest of your menu as links. The shop’s name is left out if you work in more than one warehouse. A cashier’s menu does not list **Suppliers** without the right to change partners (`parties.write`), or **Goods receipt**, **Goods issue** and **Stocktaking** without the right to change stock (`inventory.write`).

   **Open windows.** The strip under the top bar has **Home** and one tab for each screen you have opened; each tab has its own close button. Switching between tabs keeps each window as you left it: what you typed, the open record and its tab, with no question. A list or report reads its rows again when you come back to it. Closing a window with unsaved changes asks first. **Home** stays at the start of the strip; when the tabs do not fit, they scroll, the tab on screen stays in view and arrows appear for the mouse. A pencil before a name marks unsaved changes. **Windows (N)** at the end lists every open window, each with its own close button, then **Close all others** (not offered on Home) and **Close all**, which ends on Home. If any of the windows to be closed has unsaved changes, one question names them: **Close the rest**, **Close all and lose the changes**, or **Cancel**. The line at the foot of the window shows the keys that work on that screen.

   **A document in a window of its own.** An invoice, a credit note, a customer order and a warehouse document (receipt, issue, transfer, opening stock, stock count, and the opening stock file screen) open in a tab of their own, not in place of their list (`App.documentWindows.test.tsx`).
   1. Open a document from its list, from "Sales at an old price", from an order number in the payments, or from "Goods on the way" or "Transfer differences and losses". The tab is named by the document's number. A saved draft with no number yet goes by its customer or party, for example "Invoice: Demo Customer".
   2. The list stays as you left it: filters, page, selected row and the rows already loaded. Close the document (**Close**, Esc, or the tab's button) and you go back to the window it was opened from.
   3. Open the same document again and its own window is shown, with what you typed.
   4. **Create** opens a new window each time: "New invoice", "New invoice 2". A draft for the same customer twice is told apart as 2, 3. **+ Create** on a posted warehouse document opens another window and leaves the posted one open.
   5. While a document's window has unsaved changes (the pencil in its tab), its list does not post it, mark it for deletion or take a counter-sale payment for it. It shows that window and says: "its window has unsaved changes, so nothing was done from the list. Save or close it first, then try again." Opening an invoice or a transfer from an order asks nothing: the changes stay in the order's window.
   A price document (Sales > Price setting) also opens in a window of its own: from the list, when new, copied or loaded from a file, and from a link in another document or a product card. The tab is named by the document's number, or "New price setting" for a new one. A saved draft with no number is named "Prices: {date}" (`PriceSettingForm.tsx`, `windowNames.ts`). A draft deleted from the list closes its window; a draft whose window has unsaved changes is not deleted until you save or close it. A supplier's debt opens in a window of its own from **Whom we owe**, with a **Close** button in place of the back link (`App.documentWindows.test.tsx`, `PriceSetting.test.tsx`).
   A card of a customer, a supplier or a product opens in a tab of its own too (`pages/RecordCard.tsx`, `App.tsx`). The tab is named by the record. A new or copied card has its own tab, and several can be open at once. The list keeps its filters, sorting and selected row, and closing the card goes back to the window it was opened from. Each card keeps what you typed in its own window, so opening another record asks nothing. TODO(verify): money lists get their own windows later.

   **A window you are not looking at.** Its keyboard shortcuts do nothing, so a key never saves or posts a form you cannot see. A question or selection window that belongs to it waits until you return. The line at the foot shows only the window on screen. When you come back, lists and reports are read again, but not every choice inside an open form: the warehouse list of an open sales invoice is the one read when the form opened. Close the window and open it again to refresh it. **Log out** and switching the company still look at every window, so they ask even when the unsaved work is in a hidden one. Reloading the page does not keep your windows.

   What is not in the menu yet: [not-yet-on-screen.md](not-yet-on-screen.md).

**Search.** Type in **Search everywhere (Ctrl+F)** (up to 100 characters; `components/SearchBox.tsx`, `searchPlaces.ts`, `GlobalSearch.cs`). Results appear after a short pause, in groups. Each group shows at most five hits. On a phone the box says **Search everywhere**.
   1. **Menu.** From two characters, the box offers menu items whose "section > item" holds every word you typed, for example "order" offers **Sales > Customer orders**. It offers only items you can open. Azerbaijani letters may be typed without their marks: "sifaris" finds "sifariş". Press one and that screen opens.
   2. **Customers, Suppliers and Products.** These are searched from one letter. Customers and suppliers match by name or tax ID, products by code or name. A product marked for deletion is still listed, labelled **Marked for deletion**.
   3. **Documents**, from two characters. Each kind is its own group, shown without any amount:

   | Group (the menu item it opens) | Found by |
   |---|---|
   | Customer orders, Sales documents (invoices), Returns (credit notes) | the number or the customer's name; a draft of an invoice or credit note too (it shows "Draft"); a posted one also by the name printed on it |
   | Goods receipt | the number, the supplier's name or the supplier's own document number |
   | Goods issue, Warehouse transfer, Opening stock, Stocktaking | the number (a count only once it has a number and a date) |
   | Price setting | the number |
   | Payments to suppliers, Expenses, Money moves, Owner's money | the number only; a supplier payment's hit also shows the supplier's name. A member limited to some warehouses finds no supplier payments, and only the expenses of those warehouses. A member with `payments.shop_expense` but without `payments.out` finds only today's cash expenses of their own shops |

   4. A group shows only if its screen is in your menu (`searchPlaces.ts`, `navigation.ts`). Some screens need more than the right to read. **Goods receipt**, **Goods issue** and **Warehouse transfer** need `inventory.read`. **Price setting** needs `catalog.write`. **Opening stock** needs `inventory.opening` and `inventory.read`, and a member limited to some warehouses does not see it. Each kind also keeps the rule of its own list: a member limited to some warehouses finds only the documents of those warehouses (`SalesSearchQuery.cs`, `MoneySearchQuery.cs`).
   5. If a kind holds more than five hits, the last row of its group is **All in the list**. It opens the list, not a record.
   6. Move with the arrow keys and press Enter, or click. A document opens in its own window (see "A document in a window of its own" above); the card of a customer, supplier or product opens in its own window too. A payment to a supplier, an expense, a money move or the owner's money has no page of its own: its hit opens the list on the day of that record.
   7. Escape closes the list, then clears the text. With one letter and nothing found, it says "Type at least two characters to search menu items and documents." With nothing to show it says "Nothing found. You can search menu items and: …" and names the kinds you can search. If the search fails it says "The search failed: …" with **Try again**.
   8. **A text that fits more than 200 customers or suppliers** finds the documents of 200 of them, names that start with the text first. Type more of the name to reach the others (the number still finds a document).
   9. If the result would replace a record with unsaved changes in an already open window, the app shows that window and asks first.

3. **Keyboard.** In the section bar the Left and Right arrows move between sections; in the sub-menu Up and Down move between items; Home and End jump to the first and last. Enter or Space opens. **Alt+1** … **Alt+6** open a section; **Ctrl+F** goes to the search box.

4. **Switch companies.** The switcher is a **menu button in the top bar, next to the language switch**. It shows the current company's name, and a screen reader hears "Company: <name>". It opens a menu of your companies with the current one marked; the arrow keys move, Esc closes. Choosing another company reloads the app, after which all data comes from the new company; choosing the current one sends nothing. If you belong to only one company the button is not shown.

   ![](../img/navigation/02-company-switcher.png)

   A switch reloads the page; with unsaved changes the app asks first (#90).

5. **The user menu.** The button at the top right shows the first letter of your e-mail; the line at the foot of the window shows the whole address (on a phone, the **Menu** panel shows it). The button's menu starts with the theme (step 6) and ends with **"Log out"**, which returns you to the `/Account/Login` page.

   ![](../img/navigation/03-session-bar.png)

6. **The theme.** The menu section "Theme" offers ☀ **Light**, ☾ **Dark** and ◐ **Auto**. Light and Dark are remembered in the browser; **Auto** removes the stored choice and follows your operating system, without a reload. A first visit means Auto.

   ![](../img/navigation/04-dark-theme.png)

7. **The language switch.** The "Language" group next to the user button has **EN** and **AZ**. The interface changes **without reloading**, so typed text is kept, and the choice is remembered in this browser. Until you choose a language in the app, it opens in the language you chose on the account pages (from the version after 0.1.16), and if you chose none, in the browser's language. A click on the language switch of an account page wins even over an earlier choice in the app (`i18n/locale.ts` `startLocale`). Numbers, money and dates follow the language: English shows `AZN 12,480.00` and `2026-12-12`; Azerbaijani shows `12 480,00 ₼` and `12.12.2026`. An administrator can set one format for the whole company in **Settings > Formats** ([settings](settings.md)); without it the language decides. Ukrainian is not offered until a native speaker reviews its accounting words.

8. **The update banner.** If the server has been updated, a banner appears: "A new version is available — reload", or "The server was updated and this page is out of date. Save your work, then reload." The **Reload** button reloads the page. The banner does not block your work.

## On a phone

On a screen up to 600 pixels wide the layout changes; a wider screen is not touched (`styles/phone.css`, `components/PhoneMenu.tsx`).

1. The top bar holds the **Menu** button, the logo and the search box. The section bar, the window strip, the side menu and the line at the foot are hidden.
2. Press **Menu**. A panel opens over the screen with the company switcher (if you have more than one company), **Open windows (N)** (press it for the same list and the two closing buttons), **Home**, the sections (press one to open its list of items), and at the foot the language switch and the user menu. Choosing an item or a window closes the panel; closing a window with nothing unsaved keeps it open.
3. A journal shows each row as a card: the first column is the title, amounts stand apart, and the other values carry the name of their column. The search box and the **Filter** button share one row above the list. **Filter** covers the whole screen: the list's filters and, at the foot, **Export** (CSV, XLSX, **Columns**); a choice works at once. The chosen values are written above the list, with **Clear** beside them. On the opening balances **Load from file** stands beside **Filter**. Only **Create** is fixed at the foot of the screen. Tap a card and the bar adds the button that works on it (**Post** on a draft, **Print** on a posted document) and **More**; an action that is off says why in the **More** menu. A second tap on the card drops the choice, and a tap on the number still opens the document.
4. A document form shows each field under its label and each line as a card. **Post and close** and **Save** sit in a bar fixed at the foot while they are available. A sales invoice has **More** and **Close** in one row, and its other buttons are in **More**; a button that is off says why under its name. On a posted invoice the bar at the foot holds **Print: Invoice** and, when something can be made from it, **Create based on** (`documents/InvoiceToolbar.tsx`).
5. A selection window covers the whole screen.

## Empty, loading and failed screens

All lists, reports and forms use the same few states (`components/states/index.tsx`):

- **Loading:** grey bars where the rows will be. The toolbar above stays.
- **Empty list:** a short sentence, for example "No documents yet." with **Create the first one**, or, when a filter hides everything, "No documents match the chosen period and filter." with **Clear the filter**. The customer, supplier and product lists still say "No records yet.".
- **Failed read:** the reason, **Try again**, and under it **Technical details**: the error code (or `NETWORK` when no answer came back) and the time. Give both to support.
- **No permission:** "You have no access to this section", the reason and "A company administrator manages roles." On lists and the day total this screen also has **Try again**; on reports it does not.
- **Failed save:** the reason, then "What you entered is kept and the form stays open."

## Small dialog windows

Every small window (payment, price, roles, contact and address, document structure, movements, account card, stock report settings) shares one frame: a title with a close button ("Close (Esc)") and, at the foot, the main button marked **Enter** and **Cancel** marked **Esc**, with the hint "Tab next field". On a list or a tick box, Enter presses the main button. A held Enter sends only once.

## Expected result

- Each working item opens its screen. The app has no page addresses per screen: reloading the browser takes you back to the screen you saw after sign-in: **Sales > Sales documents** if you may read sales, but **Home** for a cashier and for a role that may open no screen.
- Moving to another section or item keeps the window with its unsaved changes open and asks nothing. Closing that window, or opening another record in it, asks "Changes are not saved. Do you want to leave?" first (a customer, supplier or product opens in a card window of its own, so it replaces nothing). Switching the company asks the same question; **Stay** keeps you in the current company.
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
| 403, title "Forbidden" | Your role does not carry the permission for this operation (for example the Sales role has no `metadata.definitions.manage`). The screen says so in the language of the program, for example "You do not have permission for this action." | Ask an Admin to widen the role's permissions. |
| `tenancy.membership_inactive` — "Company access denied" | Your membership in the session's company is not active. The app redirects you to sign-in. With unsaved input it keeps the page and tells you first. | Sign in again; choose another company. |
| "You no longer have access to this company. Ask its administrator, or reload the page to go on." | You chose a company you may no longer open. | Reload the page, or ask that company's administrator. |
| "The company could not be changed." | The company-switch request failed. | Try again; if it persists, sign in again. |

## Related pages

- [getting-started.md](getting-started.md) — signing in and out
- [invitations.md](invitations.md) — joining a second company
- [sales-documents.md](sales-documents.md), [dashboard.md](dashboard.md), [partners.md](partners.md), [products.md](products.md), [reports.md](reports.md), [studio.md](studio.md) — the screens
- [not-yet-on-screen.md](not-yet-on-screen.md) — features without a screen
