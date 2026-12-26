# Products: goods and services

## Purpose

Create and edit product and service records: code, article, group, name, kind, unit of measure and VAT rate. The screenshots were taken in the demo company "Nümunə Ticarət MMC" (AZN) with the session of `admin@demo.example.com` (Admin); the data is fictitious.

**Language note:** the form, its field labels and most refusal messages follow the **EN / AZ** switch. This page quotes the English screen. A server message with no translation stays English. The screenshots show the Azerbaijani screen.

## Prerequisites

- Permissions: `catalog.read` to read, `catalog.write` to create/edit (setting a price needs `catalog.prices.post`, Admin only). Admin, Accountant and Warehouse have `catalog.read` and `catalog.write` (`StarterRoles.cs:28-81`); **the Sales role has only `catalog.read`** — writing is refused (the screenshot below).
- The VAT rate must be one of the legal rates of the company's country that the company has not switched off (an Admin can do that on the **Tax** tab of **Settings > Company**, see [settings.md](settings.md); a product that uses such a rate is refused with `catalog.vat_rate_disabled`). For AZ: `18`, `0`, `zw` (VAT-exempt), `np` (not subject to VAT). For PL: `23`, `8`, `5`, `0`, `zw`, `np`. The rates are a fixed table in the code — a company cannot add its own rates.

## Steps

1. **Open Sales > Products** (also under Purchases and Warehouse). The product catalog opens with a row of buttons.

   ![](../img/products/01-list.png)

2. **Press Create** (Ins). The card is headed "New Product". The fields are **Code**, **Article** (optional: the vendor's number, up to 64 characters, need not be unique; the list search finds it), **Name**, **Group** (once the company has groups), **Kind** (Goods / Service), **Unit** (Piece, Kilogram, Gram, Litre, Metre, Square metre, Hour, Day, Set, Kilometre), **VAT rate** and **Active**. The card shows them in columns, without section headings. Example: code `MHS-001`, name `Çay dəsti` (tea set), kind Goods, unit Piece, VAT rate "ƏDV 18%" (VAT 18%), Active checked:

   ![](../img/products/02-form.png)

3. **The VAT rate is a list** of the rates your company offers; you cannot type one. A new product starts on the company's **default** rate. A new company has none yet, so the box opens empty: choose one in **Settings > Company**, on the **Tax** tab.

4. **Check the rate and press "Save and close".** The product appears in the list (**Save** alone saves and stays on the card):

   ![](../img/products/04-saved.png)

5. **Editing.** Click a row to select it; double-click it or press Enter to open the product card; change a value and save.
6. **Copy and Mark for deletion.** **Copy** opens a new form filled from the selected product, with an empty code. **Mark for deletion** puts the tag "Marked for deletion" on the selected product and strikes it through. **Remove deletion mark** takes it off. Nothing is deleted, and the mark does not change **Active**. The **Show records marked for deletion** box hides or shows marked products. To retire a product without the mark, clear **Active** in the form.

## The product card

The card shows names and codes, then kind, unit, VAT rate and **Active**, then the group and the company's own fields. **Changes are not saved** beside the name marks a new record or one with changes. Its buttons:

- **Save and close** (Ctrl+Enter): saves and returns to the list.
- **Save** (Ctrl+S): saves and stays on the card.
- **Copy** (F9, a saved product): a new card filled from this one, with an empty code.
- **Close** (Esc): returns to the list, asking first if anything was typed.

**Prices** lists the price in force today in each price list, without VAT, with its currency and start date. For a company that is not a VAT payer today the screen says instead that the price is what the buyer pays. **Add price** (Ins) asks for the price list, the price (up to 4 decimals) and the date it applies from. It needs `catalog.prices.post`, a saved product and at least one price list.

## Product groups

The **Groups** panel beside the list holds the company's group tree, up to 5 levels deep. Press **All** to see every product, including those without a group, or press a group to see its products together with those of its subgroups. The search works inside the chosen group, and **CSV** and **XLSX** download what is filtered. In these files the **Group** column holds the group's name, and is empty for a product without a group. The Up and Down arrow keys move along the tree.

The buttons at the top of the panel are icons; point at one to see its name.

- **+ Group** creates a group under the chosen one, or at the top level when **All** is chosen. Type the name and press **Save**.
- **Rename** changes the name of the chosen group.
- **Move** puts the chosen group under another one, or at **Top level**. Its subgroups and products go with it.
- **Delete** removes an empty group. A group that still has subgroups or products is refused.

These buttons need the `catalog.write` permission.

To put a product into a group, open it, choose **Group** and press **Save**; **No group** takes it out. A new product starts in the group being browsed.

When products are loaded from a file, the **Group** column names each new product's group: a name, or the whole path with ` / ` between the names (`Cables / Copper`). A group that is not there is created; a product the company already has stays where it is. The list download writes only the group's own name, so put the path back before loading such a file into another company.

Where a document asks for a product, the selection window (opened by the button beside the field) shows the same tree: press a group, then search inside it. On an invoice or order line, while you type, the short list under the field shows code, name and unit. A typed product is chosen only when it is the whole name or code.

## The list buttons

Above the list are **Create** (Ins), **Copy** (F9), **Open** (F2) and **Mark for deletion** (Del). The last three need a selected row, whose name is shown beside them ("Selected: …"). Marking asks for confirmation first; removing the mark does not. Without `catalog.write` the list has no **Create**, **Copy** or **Mark for deletion**, and the card opens read only, with no **Save**, **Copy** or **Add price**.

## Search the list

Type in the **Search** box above the list. The list filters as you type, on the server, so all pages are searched. **Search in** picks **All fields** or one text field. `i`, `ı`, `I` and `İ` count as the same letter. **CSV** and **XLSX** download the filtered list. If nothing matches, the list shows "Nothing found.".

## Download the list

**CSV** and **XLSX** next to the filter download the list in its current sort order. Records marked for deletion are in the file only while **Show records marked for deletion** is ticked. You need the list's read permission and `reporting.export` (starter roles Admin and Accountant).

## Load products from a file

**Load from file** above the list creates many products from one file. It needs `catalog.write`; without it the button is not there. Prices are not loaded.

1. Open **Sales > Products** and press **Load from file**.
2. Press **Template (XLSX)**. The column names and allowed values are inside; a column is added for each field your company added.
3. Fill it in: one product in each row, **Code** in every row. An `.xlsx` file (the first sheet) or a UTF-8 `.csv` file is accepted, at most 2 MB and 2,000 rows.
4. Press **Choose file**. The file is checked at once and **nothing is written**.
5. Read the result. The counts and the table mark every row **Bad**, **New** or **Already exists**; bad rows stand first, with the reason. If the file names product groups the company does not have, they are listed under **Groups that will be created** (after the load, **Groups created**); see [Product groups](#product-groups).
6. While one row is **Bad**, nothing can be loaded: correct the file and press **Choose another file**. **Load** is also greyed when the file has no new row. The reason is written beside the button.
7. Press **Load (n)** and answer **Yes**. Do not close the window while it loads. The result shows each row as **Created**, **Skipped** or **Failed**.

- An existing product is never changed. It is recognised by its **Code**, so loading the same file again creates nothing twice. A row may say that the product there is inactive or marked for deletion.
- An empty unit becomes "Piece", an empty kind "Goods", an empty VAT rate the company's default. A company without a default VAT rate must choose one on the **Tax** tab of **Settings > Company** or fill in the column.
- If the screen says that loading stopped half way, or gets no clear answer, press **Check the file again** and load the same file: written rows are skipped and the rest are added.

## Expected result

- The product appears in the list; its code must be unique.
- **The code can be left empty.** The save gives the next code of the company's code rule (on by default), and a code you type is kept. If the rule was switched off through the API (see [API appendix](api-appendix.md)), the code is required. The code of a saved product cannot be cleared. A warehouse form still asks for its code. A file import still needs a code in every row.
- **The unit of a used product cannot change.** A product is used once it has a stock movement, a line of a stock count (a draft too), a line of an open sales order or a line of a posted invoice. Saving with the same unit still works. To free the unit, remove the product from the draft count or open order that holds it. Otherwise create a new product.
- The VAT rate and the unit of measure are validated: a wrong value is not saved, and the error is shown next to the field.
- A product that is inactive or marked for deletion cannot be put on a new sales order or invoice. A new product is always created active.

## Common errors

| Code | Message on screen | Cause and fix |
|---|---|---|
| `catalog.vat_rate_invalid` (400) | "The VAT rate is not valid." | The rate is not in the country's table. AZ: 18, 0, zw, np. |
| `catalog.vat_rate_disabled` | "The company does not offer this VAT rate; choose another one or switch it on." | The rate is switched off on the **Tax** tab of **Settings > Company**. |
| `catalog.unit_invalid` (400) | "The unit of measure is not valid." | The unit was not chosen from the list. |
| `catalog.unit_in_use` (400) | "This product is on stock movements, counts, orders or posted documents, so its unit cannot change. If only a draft count or an open order holds it, remove it there; otherwise create a new product for the new unit." | The unit of a used product cannot change. Remove the product from the draft count or open order that holds it, or create a new product. |
| `numbering.code_series_disabled` (422) | "Codes are not given automatically here; type a code." | The code was left empty, but the company's code rule is off. Type a code. |
| `numbering.series_busy` (409) | "Another save is taking a code in this catalog; try again." | Another save was taking a code at the same time. Save again. |
| `catalog.code_series_exhausted` (409) | "The next codes are all taken; type a code, or have the start number or the number of digits raised." | The rule has no free code left. Change the rule or type a code. |
| `catalog.code_taken` (409) | "Another product already has this code." | Choose a different code. |
| `catalog.group_not_empty` (409) | "The group is not empty: move its subgroups and products out first." | Move the products and subgroups elsewhere, then delete. |
| `catalog.group_cycle` (422) | "A group cannot be moved under itself or its subgroups." | Choose another place. |
| `catalog.group_too_deep` (422) | "Groups go at most 5 levels deep." | Put the group higher up. |
| `catalog.group_stale` (409) | "The group changed since it was loaded; try again." | Someone else changed the group; repeat the action. |
| (form) | "Name: is required" (the field's name, then "is required"), above the fields | A required field is empty. |
| (form) | "Kind: choose Goods or Service" | Neither **Goods** nor **Service** is chosen. |
| `metadata.record_stale` (409) | "Your changes were not saved." and, below it, "The record changed since it was loaded; reload and save again." | Someone else changed the record; refresh with "Reload". If you typed anything, "Reload" asks first. |
| 403 `metadata.forbidden` | "You do not have permission for this; ask an administrator." | The `catalog.write` permission is missing. |

**Refusals in your language (PR #436):** a missing permission reads "You do not have permission for this; ask an administrator." The message beside a wrong field is translated, for example "At most 64 characters."

**Permission example — the Sales role.** The demo company's user `sales@demo.example.com` (Sales role) can read the product list but not change it: the `catalog.write` permission is missing. The list offers no **Create**, **Copy** or **Mark for deletion**, the card opens read only, and the server refuses a write with 403. The picture below was taken before these buttons were removed:

![](../img/permissions/02-sales-records.png)

## Related pages

- [partners.md](partners.md) — customers and suppliers
- [studio.md](studio.md) — custom fields on the product form
- [reports.md](reports.md) — the sales and stock reports
- [not-yet-on-screen.md](not-yet-on-screen.md) — barcodes (API)
