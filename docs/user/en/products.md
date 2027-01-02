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

2. **Press Create** (Ins). The card is headed "New Product". **Goods** and **Piece** are already chosen, and the price and the stock can be typed here too (see [Price and stock of a new product](#price-and-stock-of-a-new-product)). The fields are **Code**, **Article** (optional: the vendor's number, up to 64 characters, the list search finds it; see [A repeated article](#a-repeated-article)), **Name**, **Group** (once the company has groups), **Kind** (Goods / Service), **Unit** (Piece, Kilogram, Gram, Litre, Metre, Square metre, Hour, Day, Set, Kilometre, Box, Pack, Roll), **VAT rate** and **Active**. The card shows them in columns, without section headings. Example: code `MHS-001`, name `Çay dəsti` (tea set), kind Goods, unit Piece, VAT rate "ƏDV 18%" (VAT 18%), Active checked:

   ![](../img/products/02-form.png)

3. **The VAT rate is a list** of the rates your company offers; you cannot type one. A new product starts on the company's **default** rate. A new Azerbaijani company starts with 18 % if it said at sign-up that it pays VAT. An Azerbaijani or Polish company that said it does not starts with "not subject to VAT". Otherwise the box opens empty: choose a rate in **Settings > Company**, on the **Tax** tab.

4. **Check the rate and press "Save and close".** The product appears in the list (**Save** alone saves and stays on the card):

   ![](../img/products/04-saved.png)

5. **Editing.** Click a row to select it; double-click it or press Enter to open the product card; change a value and save.
6. **Copy and Mark for deletion.** **Copy** opens a new form filled from the selected product, with an empty code and an empty article. **Mark for deletion** puts the tag "Marked for deletion" on the selected product and strikes it through. **Remove deletion mark** takes it off. Nothing is deleted, and the mark does not change **Active**. The **Show records marked for deletion** box hides or shows marked products. To retire a product without the mark, clear **Active** in the form.

## The product card

The card shows names and codes, then kind, unit, VAT rate and **Active**, then the group and the company's own fields. **Changes are not saved** beside the name marks a new record or one with changes. Its buttons:

- **Save and close** (Ctrl+Enter): saves and returns to the list.
- **Save** (Ctrl+S): saves and stays on the card.
- **Copy** (F9, a saved product): a new card filled from this one, with an empty code and an empty article.
- **Close** (Esc): returns to the list, asking first if anything was typed.

**Prices** lists the price in force today in each price list, without VAT, with its currency and start date. For a company that is not a VAT payer today the screen says instead that the price is what the buyer pays. **Add price** (Ins) asks for the price list, the price (up to 4 decimals) and the date it applies from. It needs `catalog.prices.post`, a saved product and at least one price list.

## Price and stock of a new product

A new product starts as **Goods** in **Piece**; change either if it is not so. The box **For selling** takes what you need to sell it at once. All of it may stay empty.

- **Selling price** goes into the default price list and applies from today. For a VAT payer the prices are typed without VAT.
- **How many you have** and **You paid** (for one unit) are typed together. The stock goes to your warehouse; with more than one, choose the **Warehouse**.

With a quantity typed, **Save** first shows the product, the stock and its cost and asks "Record the stock?". **No** saves nothing. **Yes** saves the product, then the price, then the stock, as one opening stock document for this product. The stock enters the warehouse and the accounts at once and cannot be edited. While the product is not sold yet, the document can be cancelled in **Warehouse > Opening stock** and entered again.

If something stops in the middle, the card stays open and says what is saved, what is not and why. **Try again** writes only what is missing, so the stock is never written twice.

The price needs `catalog.prices.post`. The stock needs `inventory.opening` and `inventory.read`, and a company in Azerbaijan or Ukraine. Without the right, that part is not shown. A service has no stock boxes, and a copy keeps the kind and unit of its product.

### How to test it in the UI

1. Open **Sales > Products** and press **Create**. Expected: **Goods** and **Piece** are chosen.
2. Type a name, choose the VAT rate, type 2.50 in **Selling price**, 20 in **How many you have** and 1.60 in **You paid**. Press **Save**. Expected: the question shows the cost 32.00.
3. Press **No**. Expected: nothing is saved. Press **Save** again, then **Yes**. Expected: "Saved.", and **Prices** shows 2.50 from today.
4. Open **Warehouse > Opening stock**. Expected: one document with 20 of this product.

## A repeated article

ErpCore tells you when another product already has the article you type. Articles are compared without capitals, without spaces at the ends and without the differences between Azerbaijani letters and plain ones (ə and e, ş and s). Products marked for deletion count, and are shown as "(marked for deletion)".

With the company setting **Do not let articles repeat** off (the starting state), you are warned and may save:

1. Type the article on the product card and leave the box. "Another product already has this article:" appears under it, with the code and name of up to three products, then "and {n} more". On the card each name is a link that opens that product.
2. Press **Save**. If you typed a new or changed article, the dialog "This article is already used" asks first.
3. Press **Save anyway** to save, or **Go back** to change the article. A product saved with its article unchanged is not asked about.

With the setting on, the save is refused: "The article "{article}" is already on: {products}. Type another article, or leave this field empty." A product whose article was already repeated before is still saved while you leave the article as it is.

The same warning shows when you create a product from inside a document.

To switch the setting on (Admin): open **Settings**, tab **Products**, tick **Do not let articles repeat** and press **Save**. While some article is on more than one product the setting stays off. The screen lists those articles with their products. Give the products different articles, then try again. See [settings.md](settings.md#products).

### How to test it in the UI

1. Open a product, type `ab-1` in **Article** and save.
2. Press **Create**, type a name, type `AB-1` in **Article** and click another box. Expected: the warning names the first product.
3. Press **Save**. Expected: the dialog "This article is already used". Press **Go back**: nothing is saved.
4. Open **Settings**, tab **Products**, tick **Do not let articles repeat** and press **Save**. Expected: the setting is saved (no article is doubled yet).
5. Back on the new product press **Save**. Expected: the refusal under **Article**, and no new product.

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

Where a document asks for a product, the selection window (opened by the button beside the field) shows the same tree: press a group, then search inside it. On an invoice or order line, while you type, the short list under the field shows code, name and unit. **Enter** takes the highlighted row of that list. If you leave the box instead, what you typed is taken only when it is the whole name or code of one product.

## The list buttons

Above the list are **Create** (Ins), **Copy** (F9), **Open** (F2) and **Mark for deletion** (Del). The last three need a selected row, whose name is shown beside them ("Selected: …"). Marking asks for confirmation first; removing the mark does not. Without `catalog.write` the list has no **Create**, **Copy** or **Mark for deletion**, and the card opens read only, with no **Save**, **Copy** or **Add price**.

## Price and stock in the list

The product list shows two more columns for the page on screen, before **Active**:

- **Price with VAT** (**Price** for a company that is not a VAT payer): what the buyer pays today by the company's default price list. The line above the list names that list. A product the list does not price says "no price". It needs `sales.write`.
- **In stock · …**: the quantity in your shop if you are limited to one warehouse, otherwise the total of your warehouses. A service shows "Service". It needs `inventory.read`.

No cost price is shown. These two columns are not in the **CSV** and **XLSX** files.

## Search the list

Type in the **Search** box above the list. The list filters as you type, on the server, so all pages are searched. **Search in** picks **All fields** or one text field. `i`, `ı`, `I` and `İ` count as the same letter, and so do `e` and `ə`, `s` and `ş`, `c` and `ç`, `o` and `ö`, `u` and `ü`, `g` and `ğ`: "sefeq" finds "Şəfəq". Several words may be typed in any order: each is found anywhere in the same field, so "boya 10" finds "Boya ağ 10 l". **CSV** and **XLSX** download the filtered list. If nothing matches, the list shows "Nothing found.".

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

- **A file from another program.** Its columns need no new names: usual ones such as "Malın kodu", "Adı", "Nomenklatura", "Qrup adı", "Ölçü vahidi", "Product code" or "Category" are read too, and a unit may be short: "əd", "kq", "qr", "lt", "m", "m2", "pcs", "box", "pack", "roll". A title above the column names and a total row may stay in the file. A column whose meaning is not certain (a price, a stock figure, a barcode) is never guessed: the window asks about it, see [Which column is which](#which-column-is-which).
- A row with a unit, or another choice, that is not in the list is **Bad**. The reason shows what the cell holds and what it may hold: "In the file: … You can write: Piece, …".
- A row whose article another product already has is marked with a warning, "This article is already on: {products}.", and so is an article on two rows of the file, "This article is also in row {rows} of the file." With **Do not let articles repeat** off these rows still load. With it on they are **Bad**, so nothing loads until you give each row its own article or leave the cell empty.
- An existing product is never changed. It is recognised by its **Code**, so loading the same file again creates nothing twice. A row may say that the product there is inactive or marked for deletion.
- An empty unit becomes "Piece", an empty kind "Goods", an empty VAT rate the company's default. A company without a default VAT rate must choose one on the **Tax** tab of **Settings > Company** or fill in the column.
- **Kept by series.** The column **Kept by series** marks a new product as its card does (see [Stock by series](series.md#mark-a-product)): write `yes` or `no`; an empty cell means no. `yes` is for goods only, and only while **Stock by series** is on under **Settings > Warehouse settings**; otherwise the row is **Bad** and says what to do. A product that is already there keeps its mark: if the file says something else, its row says "Not changed: a file does not change a product that is already there. Change this on the product’s card."
- If the screen says that loading stopped half way, or gets no clear answer, press **Check the file again** and load the same file: written rows are skipped and the rest are added.

### Which column is which

The same table serves the product, customer, price, opening stock and old debt files. The file itself is never changed.

- It opens when the program does not know a column name. For products, customers and suppliers it also opens when the file has a word that is none of a choice's values, such as an unknown unit. After a check of those three files, of opening stock or of old debts, **Change columns** opens it.
- Each row shows the name **In your file**, its first values, and **In ErpCore**: choose the field, or **Not loaded**. Where two fields or two columns fit, nothing is chosen for you.
- Under **Words in your file** say what a word means, for example which unit "dənə" is.
- Everything that still has to be decided is listed under the table. **Check (rows: n)** works once the list is empty. For a price file the button is **Load**.
- **Remembered for the next file.** What you chose for a column or a word is remembered for the company when you check the file (for a price file, when you load it), **Not loaded** too. The next file of the same kind with that column name is read the same way, whoever loads it, and the window says "Columns and words are read as chosen for an earlier file." To change a choice, press **Change columns** and choose again: the last choice counts. Products, customers, suppliers, prices, opening stock, customers' debts and debts to suppliers each remember their own. The row with the column names is not remembered.
- **Suggested.** Where the program only supposes what a column is, for example that "Artikul" is the code because the file has no code column, it chooses the field and says "Suggested by the column’s name. Check it before you go on."
- **A title above the column names.** The program looks for the column names in the first 10 rows of the file and says which row it took: "Row with the column names: 3. The 2 rows above it are not loaded." If that is the wrong row, press **Pick another row** and choose it. Choices made for the columns of the other row are dropped.
- **Total rows.** A row that has only a word such as "Cəmi", "Yekun" or "Total" and figures is not loaded, and the window names it. If it is a real row, clear the tick and it is loaded. In a customer or supplier file only the last row can be a total. A subtotal with the name of a group is not recognised: delete that row from the file.
- The check and the result show under **Rows left out** or **Not loaded** which rows were not read. Row numbers are those of the file.

## Expected result

- The product appears in the list; its code must be unique.
- **The code can be left empty.** The save gives the next code of the company's code rule (on by default), and a code you type is kept. If the rule was switched off through the API (see [API appendix](api-appendix.md)), the code is required. The code of a saved product cannot be cleared. A new warehouse may leave its code empty too. A file import still needs a code in every row.
- **The unit of a used product cannot change.** A product is used once it has a stock movement, a line of a stock count (a draft too), a line of a draft goods receipt or transfer, a line of an open sales order or a line of a posted invoice. Saving with the same unit still works. To free the unit, remove the product from the draft or open order that holds it. Otherwise create a new product.
- The VAT rate and the unit of measure are validated: a wrong value is not saved, and the error is shown next to the field.
- A product that is inactive or marked for deletion cannot be put on a new sales order or invoice. A new product is always created active.

## Common errors

| Code | Message on screen | Cause and fix |
|---|---|---|
| `catalog.vat_rate_invalid` (400) | "The VAT rate is not valid." | The rate is not in the country's table. AZ: 18, 0, zw, np. |
| `catalog.vat_rate_disabled` | "The company does not offer this VAT rate; choose another one or switch it on." | The rate is switched off on the **Tax** tab of **Settings > Company**. |
| `catalog.unit_invalid` (400) | "The unit of measure is not valid." | The unit was not chosen from the list. When a file is loaded, the units you can write stand beside the reason. |
| `catalog.unit_in_use` (400) | "This product is on stock movements, counts, orders or posted documents, so its unit cannot change. If only a draft (a stock count, a goods receipt or a transfer) or an open order holds it, remove it there; otherwise create a new product for the new unit." | The unit of a used product cannot change. Remove the product from the draft or open order that holds it, or create a new product. |
| `numbering.code_series_disabled` (422) | "Codes are not given automatically here; type a code." | The code was left empty, but the company's code rule is off. Type a code. |
| `numbering.series_busy` (409) | "Another save is taking a code in this catalog; try again." | Another save was taking a code at the same time. Save again. |
| `catalog.code_series_exhausted` (409) | "The next codes are all taken; type a code, or have the start number or the number of digits raised." | The rule has no free code left. Change the rule or type a code. |
| `catalog.code_taken` (409) | "The code {code} is already on the product “{name}”. Type another code." | Choose a different code. A product marked for deletion also keeps its code; the message then says "(marked for deletion)" after its name. |
| `catalog.group_not_empty` (409) | "The group is not empty: move its subgroups and products out first." | Move the products and subgroups elsewhere, then delete. |
| `catalog.group_cycle` (422) | "A group cannot be moved under itself or its subgroups." | Choose another place. |
| `catalog.group_too_deep` (422) | "Groups go at most 5 levels deep." | Put the group higher up. |
| `catalog.group_stale` (409) | "The group changed since it was loaded; try again." | Someone else changed the group; repeat the action. |
| `catalog.article_taken` (409) | "The article "{article}" is already on: {products}. Type another article, or leave this field empty." | **Do not let articles repeat** is on. Use another article or clear the box. |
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
