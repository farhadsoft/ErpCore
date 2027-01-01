# Settings: company, legal details, formats, tax, warehouse, products and sessions

## Purpose

Change the company details and logo, choose how numbers and dates look, choose the offered VAT rates, and allow or forbid negative stock (PR #285).

## Prerequisites

| Tab | To see it | To save | Starter roles that can save |
|---|---|---|---|
| **Company** | `identity.company.manage` or `identity.formats.manage` (to open Settings) | `identity.company.manage` | Admin |
| **Legal details** | `identity.company.manage` or `identity.formats.manage` (to open Settings) | `identity.company.manage` | Admin |
| **Formats** | `identity.company.manage` or `identity.formats.manage` (to open Settings) | `identity.formats.manage` | Admin |
| **Tax** | `catalog.read`, plus `identity.company.manage` or `identity.formats.manage` to open Settings | `catalog.vat.manage` | Admin |
| **Tax**, VAT registration | every member who can open Settings sees the status | `identity.company.manage` | Admin |
| **Warehouse settings** | `inventory.settings.manage` | `inventory.settings.manage` | Admin (the Accountant role has the permission but no menu item opens this page) |
| **Products** | `catalog.read`, plus `identity.company.manage` or `identity.formats.manage` to open Settings | `catalog.settings.manage` | Admin |
| **Sessions** | `identity.company.manage` | `identity.company.manage` | Admin |

## Steps

1. Open **Settings** in the section bar. In the sub-menu choose **Company** or **Formats** (each is shown only with its manage permission). The page is titled "Settings" and has up to eight tabs: **Company**, **Legal details**, **Formats**, **Tax**, **Warehouse settings**, **Prices** (see [set-prices.md](set-prices.md)), **Products** and **Sessions**. Legal details, Tax, Warehouse settings, Prices, Products and Sessions have no menu item of their own; the Sessions tab appears only for a member who holds `identity.company.manage`.
2. Change the fields of one tab. "You have unsaved changes." appears.
3. Press **Save** (or Ctrl+S) at the top of the tab. "Saved." appears. **Discard changes** puts the saved values back. Each tab saves on its own. If you switch settings tab or close the window with unsaved changes, you are asked first; another screen keeps the window as you left it.

### Company

The fields stand in two groups: **Company** (**Name**, required, **Tax ID**, and **Base currency**) and **Contact and address** (**Phone**, **Email**, **Address**, **Address, second line**, **City**, **Postal code**). These are the seller details printed on documents. Once any address box is filled, Address and City are required. The logo (PNG or JPEG, at most 512 KB) is saved as soon as you pick the file, without **Save**. **Time zone** is saved as soon as you pick it too; it decides which date is today for new documents, numbers and reports, and the screens show dates with a time (stock movements, the audit log) on its clock. The list has Asia/Baku, Europe/Kyiv, Europe/Warsaw, Europe/Berlin and UTC. **Base currency** is read-only: it is set when the company is created, and reports and the ledger use it. There is no country field.

**Payment term, days** (needs `identity.company.manage` to change) decides the due date of a new invoice when you leave **Due date** empty: the issue date plus this many days, from 0 (due on the issue date) to 365. An empty box means 14 days. It has its own button, **Save payment term**; **Saved.** appears beside it once it is stored. The due date is printed on the invoice, and you can still change it on each document (**Additional** tab). Saved drafts and issued invoices keep their dates, and a credit note is not affected.

**Books closed until** (needs `identity.company.manage` to change) is the last closed day. It has its own button, **Save closing date** (**Saved.** appears once it is stored), and takes only a day before today; **Reopen all days** clears the closing date, and an empty date box is never saved. Saving an earlier date than the stored one opens days again, so the screen asks first. Saving a later date with work still open asks first too: the question lists, with counts and links, the checks of that month with a difference, draft sales and stock documents, unfinished stock counts and documents that are not in the journal, and it says so when something could not be checked. **No** has the focus; **Yes** closes anyway. After that no document can be dated on that day or earlier: goods receipts, posting of stock documents and counts, opening stock, invoices and credit notes (also when a draft is posted), payments, refunds, money on customer orders, expenses, moves of money, the owner's money, payments to suppliers, opening money and debts, the undo of any of these and ledger reversals are refused. A credit note with no date takes the invoice's date, so give it a later one when that date is closed; a credit note draft cannot be changed, so make a new one and mark the old draft for deletion. A sale date inside the closed period is accepted when the issue date is after it. The screen warns when a ledger posting failed and is not resolved (shown to members with `ledger.read`): a retry keeps the old date.

### Legal details

Under **Legal entity** are **Legal form** (up to 50 characters) and **Second tax number** (up to 20). Under **Bank** are **IBAN** and the box **The company issues e-qaimə** (ticked for a new company). The IBAN is checked when you save; spaces are removed and letters become capitals. A refused IBAN is named as you typed it: "Not saved: The IBAN is not valid: … Compare it with the bank's document, character by character." No document prints these values yet.

### Formats

Choose **Follow each user's language** or **One format for the company**. With one format you can start from a preset and set the separators, money decimals, currency symbol and position, negative numbers, date order and the clock. A live preview shows the result: "Updates as you change; applied after you save." If money decimals are fixed, the screen warns about rounding. After saving, screens use the format without a reload.

### Tax

#### VAT registration

The card at the top says whether the company is a **VAT payer** today and since when, and what that means **On documents**. A company with nothing recorded counts as a payer. **Change status** records a new one: **VAT payer** or **Not a VAT payer**, and **From which date**, or **From the beginning (the company's first day)**. The dialog says what the change means before you save. Posted documents do not change; a draft invoice dated on or after that day has to be saved again before it can be posted.

Records are never edited or deleted. Who manages the company sees them under **History**. To correct a wrong record, save another one with the same date: the later one counts and the earlier one shows **Replaced**. A wrong *date* takes two records: the old status on the wrong date, then the right record on the right date.

A product keeps its VAT rate when the status changes. When a recorded status makes the company a VAT payer, today or from a later date, the card lists the **Products still at "not subject to VAT"**: tick them, choose the **New rate** and press **Change selected**. It needs `catalog.write` and `catalog.vat.manage`. A product another user changed meanwhile is left as it is and the screen says so. While the company is not a payer, in a country that has a "not subject" rate (Azerbaijan, Poland) the default is that rate and cannot be changed; after becoming a payer, choose a default again.

#### VAT rates

A table of the legal VAT rates: **Offered**, **Rate**, **Name**, **Category**, **Default**. Tick the rates the company offers and choose one default. The default is always offered. Each changed rate is saved by its own request.

### Warehouse settings

Under **Stock control** is one box: **Allow stock to go below zero**. The hint below it reads "When off, a document that would take stock below zero is not posted."

Under **Series** is the box **Stock by series**: see [stock by series](series.md).

Under **Transfers** is the box **Receiving must be confirmed**. While it is ticked, goods sent to another warehouse are on the way, and cannot be sold, until that warehouse receives them ([two-step transfers](stock-documents.md#transfers-in-two-steps-send-then-receive)). If transfers are on the way, a line under the box says how many.

### Products

Under **Article** is one box, **Do not let articles repeat**. It is off at first. While it is off, a repeated article only gives a warning. While it is on, the same article cannot be put on a second product: not on the card, not from a file and not through the API. Capitals, spaces at the ends and the differences between Azerbaijani letters and plain ones (ə and e, ş and s) do not count; products marked for deletion do.

The box cannot be ticked while some article is on more than one product. The screen says how many there are, lists them with links to the products, and the setting stays off. It lists at most 100 articles and 10 products of each, then says how many are not shown. Details: [products.md](products.md#a-repeated-article).

### Sessions

One box, **Session lifetime (hours)**: a sign-in ends after this many hours, however active the person is, and they sign in again. The hint under it names the lowest and highest number the server accepts (1 to 720 today). A number outside them, or text that is not a whole number, is refused and your entry stays: "Not saved: “…” is not accepted. Enter a whole number of hours from 1 to 720." The change applies at once to everyone signed in to this company.

### Employees

**Settings > Employees** is its own screen: the people who work for the company. **+ Add employee** (Ins) asks for a **Name**, a **Shop or warehouse** (or all shops), an optional **Sign-in** (the person's own login; never a shared phone's) and **Active**. Only the name is kept about a person. An employee is not deleted: untick **Active** instead. A posted sales invoice, credit note and stock document keeps the employee who did it. The screens where these documents are posted show an **Employee** field to a member with `identity.employees.read`: it starts with the name chosen last on this device, otherwise the member's own, and it can be changed before posting. A saved receipt or transfer draft starts with its own name instead ([stock documents](stock-documents.md#save-a-receipt-or-a-transfer-and-post-it-later)). On a phone the name is picked beside the post button. A member with no employee record yet is asked their name once (**Later** is possible). When no name is sent, the server uses the signed-in person's own employee record (made on first use). In the API, `employeeId` names the employee (see the [API appendix](api-appendix.md)).

## Expected result

**Save** and **Discard changes** are inactive until you change a field. The values stay after you reload the page. A new format changes how amounts and dates are shown.

## Common errors

| Message | Cause and fix |
|---|---|
| "You do not have permission to change these settings. Ask an administrator." | Your role cannot save this tab. The form locks and shows the saved values again. |
| "You do not have permission to see these settings. Ask an administrator." | Your role cannot open this tab. |

## Related pages

- [navigation.md](navigation.md)
- [not-yet-on-screen.md](not-yet-on-screen.md): members and roles
