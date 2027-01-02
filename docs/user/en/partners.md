# Partners: customers and suppliers

## Purpose

Create and edit customer and supplier records and browse the list. The screenshots were taken in the AZ demo company "Nümunə Ticarət MMC" (AZN, VÖEN 1234567891) with the session of `admin@demo.example.com` (Admin); all partner data is fictitious and comes from the demo seed.

**Language note:** the form, its field labels, the buttons above the list and most refusal messages follow the **EN / AZ** switch. This page quotes the English screen. A server message with no translation stays English. The screenshots show the Azerbaijani screen.

## Prerequisites

- Permissions: `parties.read` to read, `parties.write` to create/edit. Admin, Accountant, Sales and Shop manager have both; the Warehouse role has read only.
- A **Cashier** can only add a new customer (`parties.add_customer`). The new card has no **Credit limit** and no **Group**; a saved card cannot be changed by a Cashier, who also adds no address, contact person or supplier. If the tax ID already belongs to another record, the message names it and says what to do.
- A company must be selected (the company menu in the top bar).
- For an AZ partner the VÖEN is **10 digits**; for PL the NIP (10 digits with a check digit) is validated, for UA the EDRPOU/РНОКПП, for DE the USt-IdNr.

## Steps

1. **Open Sales > Customers**. The customer catalog opens with a row of buttons and "Records: n"; in an empty company it reads "No records yet.".

   ![](../img/partners/01-customer-list.png)

2. **Press "Create".** The form is headed "New Customer". The fields are **Name**, **Kind** (Individual / Legal entity), **Tax ID** (VÖEN), **Country** (Azerbaijan, Poland, Ukraine, Germany), **Email**, **Phone** and **Credit limit** (amount + currency). The card shows the fields in columns, with fields your company added under "Additional fields". Example: `Nərgiz Bağ MMC`, Legal entity, Tax ID `4567891234`, Azerbaijan (email, phone and credit limit are optional):

   ![](../img/partners/02-customer-new.png)

3. **The wrong-VÖEN check.** If you enter 11 digits in the **Tax ID** field and press **Save**, an error appears next to the field: "The tax ID is not valid for this country.":

   ![](../img/partners/03-voen-error.png)

4. **Correct the tax ID (10 digits) and press "Save and close"** (Ctrl+Enter). The record appears in the list:

   ![](../img/partners/04-customer-saved.png)

5. **Editing.** Click a row to select it; double-click it or press Enter to open it. The card opens, headed by the partner's name, with the role and the catalog beside it. For example, change the phone and press **Save** (Ctrl+S) to stay on the card, or **Save and close** (Ctrl+Enter) to return to the list. **Close** (Esc) returns without saving and asks first if you changed something:

   ![](../img/partners/05-customer-edit.png)

6. **Suppliers.** Open **Purchases > Suppliers**. A supplier has no credit-limit field. **Add as supplier** on a customer card makes the same partner a supplier too. The screenshot shows the demo suppliers:

   ![](../img/partners/06-supplier-list.png)

7. **The buttons above the list.** **Create** (Ins) opens an empty form. **Copy** (F9) opens a new form filled from the selected record (enter a tax ID of its own). **Open** (F2) opens the selected record. Partners have no other actions. Without `parties.write` the list has no **Create** or **Copy**, and the card no **Copy**; a Cashier keeps them for customers.
8. **Archive a partner.** Open it, clear **Active** and press "Save". The row stays in the list with the **Active** column blank; it is not struck through or tagged. Tick **Active** to restore it. A new partner always starts active. A company that is both customer and supplier has one shared flag.

The list shows 25 records per page with "Previous" / "Next" buttons; clicking a column header changes the sort order.

## The partner card

Beside the name stand the role (**Customer** or **Supplier**) and the catalog ("Catalog: Customers" or "Catalog: Suppliers"). **Changes are not saved** appears for a new partner and after you type. One row of buttons serves the card:

- **Save and close** (Ctrl+Enter): saves and returns to the list.
- **Save** (Ctrl+S): saves and stays on the card.
- **Add as supplier** or **Add as customer**: for a saved partner that has only one of the two roles.
- **Copy** (F9, a saved partner): a new card filled from this one. The tax ID is copied too, so change it before saving. The copy opens in its own window with the saved values; the card you copied from stays open with anything you typed.
- **Close** (Esc): returns to the list, asking first if anything was typed.

## Addresses and contact persons

Open a saved customer or supplier: under the form are the **Addresses** and **Contact persons** tables. A new partner gets them once it is saved: press **Save** to stay on the card, or open it again from the list. Until then the card says "Save the partner to add addresses and contact persons." The **Addresses** table shows **Type**, **Address**, **City** (with the postal code), **Country** and **Primary**; **Contact persons** shows **Name**, **Position**, **Email** and **Phone**. Click or focus a row to select it. Each row is saved on its own, apart from the **Save** button of the form.

- **Add** (Ins) above **Addresses**: choose **Type** (Registered, Delivery or Billing), fill in **Street and building**, **City**, **Postal code** and **Country code** (2 letters, filled from the partner's country), then press **Save**. **Address line 2** is optional. **Primary address of this type** replaces an earlier primary address of the same type.
- **Add** (Ins) above **Contact persons**: **Name** is required; **Position**, **Email** and **Phone** are optional.
- **Edit** (F2 or Enter) and **Delete** (Del) stand above each table and act on the row you selected. **Delete** asks first. Closing a window with typed values asks too. While they are greyed, a line under the table says why: "Select a row first", or "Add an address first" / "Add a contact person first" for an empty table.

Changes need `parties.write`. Without it (for example the Warehouse role) the card and both tables are read only: there is no **Save**, **Add**, **Edit** or **Delete**.

## A customer who is also a supplier

One company stays one partner. On a saved customer press **Add as supplier** in the card's toolbar; on a saved supplier press **Add as customer**. The screen asks first, because the role cannot be removed on screen. The partner then appears in both lists, with the same addresses, contact persons and group. Changes you have not saved in the form are lost, so save them first. The button is not shown once the partner has both roles, and it needs `parties.write`.

## Counterparty groups

The **Groups** panel beside the list holds one group tree for customers and suppliers, up to 5 levels deep. Creating and changing groups needs `parties.write`; without it the group buttons are not shown. Press **All** to see the whole list, including partners without a group, or press a group to see its partners together with those of its subgroups. The search works inside the chosen group, and **CSV** and **XLSX** download what is filtered. In these files the **Group** column holds the group's name, and is empty for a partner without a group. The Up and Down arrow keys move along the tree.

The buttons at the top of the panel are icons; point at one to see its name. With **All** chosen, **Rename**, **Move** and **Delete** are greyed: "Choose a group first".

- **+ Group** creates a group under the chosen one, or at the top level when **All** is chosen. Type the name and press **Save**.
- **Rename** changes the name of the chosen group.
- **Move** puts the chosen group under another one, or at **Top level**. Its subgroups, customers and suppliers go with it.
- **Delete** removes an empty group. A group that still has subgroups, customers or suppliers (inactive ones included) is refused.

To put a partner into a group, open it, choose **Group** and press **Save**; **No group** takes it out. A new partner starts in the group being browsed. A company that is both customer and supplier has one group.

Where a sales order or an invoice asks for the customer, the selection window (opened by the button beside the field) shows the same tree: press a group, then search inside it.

## Search the list

Type in the **Search** box above the list. The list filters as you type, on the server, so all pages are searched. **Search in** picks **All fields** or one text field. `i`, `ı`, `I` and `İ` count as the same letter, and so do `e` and `ə`, `s` and `ş`, `c` and `ç`, `o` and `ö`, `u` and `ü`, `g` and `ğ`: "sefeq" finds "Şəfəq". Several words may be typed in any order: each is found anywhere in the same field, so "boya 10" finds "Boya ağ 10 l". **CSV** and **XLSX** download the filtered list. If nothing matches, the list shows "Nothing found.".

## Download the list

**CSV** and **XLSX** next to the filter download the customer or supplier list in its current sort order. You need the list's read permission and `reporting.export` (starter roles Admin and Accountant).

## Load customers from a file

**Load from file** above the **customer** list creates many customers from one file. It needs `parties.write`; without it the button is not there. Suppliers are loaded the same way: [Load suppliers from a file](#load-suppliers-from-a-file).

1. Open **Sales > Customers** and press **Load from file**.
2. Press **Template (XLSX)**. The column names and allowed values are inside; a column is added for each field your company added.
3. Fill it in: one customer in each row. Format the **Tax ID** column as text, so that leading zeros stay; a number cell is read only when it has all the digits of the country (10 in Azerbaijan). A shorter tax ID makes the row **Bad**, and the row says how many digits it has and needs. An `.xlsx` file (the first sheet) or a UTF-8 `.csv` file is accepted, at most 2 MB and 2,000 rows.
4. Press **Choose file**. The file is checked at once and **nothing is written**.
5. Read the result. The counts and the table mark every row **Bad**, **New** or **Already exists**; bad rows stand first, with the reason.
6. While one row is **Bad**, nothing can be loaded: correct the file and press **Choose another file**. **Load** is also greyed when the file has no new row.
7. Press **Load (n)** and answer **Yes**. Do not close the window while it loads. The result shows each row as **Created**, **Skipped** or **Failed**.

- In a file from another program, usual column names such as "Alıcı", "Customer name", "VOEN", "Tel." or "E-mail" are read too. An address or a debt is not loaded from this file: choose **Not loaded** for such a column in [Which column is which](products.md#which-column-is-which). Debts are loaded on the [opening money and debts](old-debts.md) page.
- An existing customer is never changed. It is recognised by country and tax ID, or without a tax ID by name and phone.
- An empty country becomes the company's country. A row with a tax ID is a legal entity, a row without one an individual, unless the file says otherwise. The check shows the kind each new card will get in the **Kind** column.
- A row without a tax ID whose name and phone are those of a supplier gets a customer card of its own; nothing is merged. The check names the supplier's card. If it is the same party, add the customer role on that card and check the file again. A phone written `+994 50 ...` in the file and `050 ...` on the card, or the other way round, counts as the same here; to keep one card, also write the phone in the file as it is on the card. If a card that already has this role differs only in that way, the check names it, and writing the phone as on that card is enough.
- Write money in a field your company added without a thousands mark: `1250` or `1250,40`. A text such as `1.250` or `1,250` can be a thousand or a fraction, so it is not guessed: the row is **Bad** and says what to write instead. The same holds in the product file. The credit limit is not loaded from a file.
- A tax ID that belongs to a supplier makes that supplier a customer too. The check marks the row **Role will be added** and names the card; only the role is added, nothing else on the card changes. A shop's retail buyer is refused.
- If the screen says that loading stopped half way, or gets no clear answer, press **Check the file again** and load the same file: written rows are skipped and the rest are added.

## Load suppliers from a file

**Load from file** above the **supplier** list (**Purchases > Suppliers**) works as for customers, with the same right `parties.write`, the same template steps and the same limits.

- The columns are **Name**, **Kind**, **Tax ID**, **Country**, **Email** and **Phone**, and the fields your company added. Names from other programs such as "Təchizatçı", "Malsatan", "Malsatanın adı", "Təchizatçının adı", "Kontragent", "Supplier" or "Vendor" are read too.
- What you owe is not loaded here: choose **Not loaded** for that column. Load it on the [opening debts to suppliers](supplier-payments.md#opening-debts-to-suppliers) page. The screen of the columns and the screen after the load say this too, with a link to **Cash and bank > Opening money and debts**, for the customer file as well.
- A tax ID that belongs to a customer makes that customer a supplier too: the row says **Role will be added**. Without a tax ID the row is a new supplier, even when a customer has the same name and phone. The check then names that customer's card; to keep one card, add the supplier role on it and check the file again. A phone written `+994 50 ...` in the file and `050 ...` on the card, or the other way round, counts as the same here; to keep one card, also write the phone in the file as it is on the card. If a card that already has this role differs only in that way, the check names it, and writing the phone as on that card is enough.

## A customer asks to be removed

ErpCore has no "remove this customer" action. A customer is never deleted, only switched off. You can overwrite the card by hand. Posted invoices and backups keep the old data. This is not legal advice: ask your accountant what must be kept.

Before you start, write down the name, tax ID, e-mail and phone of the customer and of the contact persons. Step 4 needs them.

1. **Close what is open, then check the money.** Keep this order:
   - Post the customer's draft invoices, or mark them for deletion. After step 3 a saved draft invoice is not posted unless the card is switched on again or the draft is given another customer.
   - Open **Sales > Customer orders** and choose the customer. For each open order, invoice what is still open and post that invoice, or mark the order for deletion. Before you can mark it, give back money held on it and receive goods on the way. After step 3 an open order cannot be edited or invoiced, but it keeps its goods reserved.
   - Open **Reports > Receivables** (Admin or Accountant) and choose the customer. The customer should owe nothing and have no **Credit balance**.
   - Open **Sales > Payment receipts**, tab **Money on orders**: no order of this customer should hold money.
   - If the partner is also a supplier, check **Purchases > Whom we owe**.

   Do all of this before step 2: after it, these screens show the new name.
2. **Overwrite the card** (needs `parties.write`; a Cashier cannot). Open **Sales > Customers** and the customer. Change **Name** to something neutral, for example "Removed customer 1". Empty **Tax ID**, **Email**, **Phone** and your company's additional fields that hold personal data. Press **Save**. Under **Contact persons** and **Addresses**, select each row and press **Delete**.
3. **Switch the card off.** Clear **Active** and press **Save**. Nobody can save a new order or invoice for this customer. The card stays in the list with **Active** blank. A partner that is also a supplier has one shared flag, so the supplier is switched off too.
4. **Ask your server operator to clean the change history.** The history stores names, e-mails, phones, tax IDs, addresses and document comments as `[personal]`. Other text is stored as typed, for example a reason or a custom field that is not marked as personal. The operator erases it with the old values: [Erasing a data subject](../../self-hosting.md#erasing-a-data-subject-gdpr-art-17). Each value needs at least 5 characters, so a name of four letters or fewer cannot be erased. Give the phone number as it was typed.
5. **Tell the customer what stays, and note the request.**
   - Posted invoices and credit notes keep the name, tax ID, e-mail and address as they were at posting. So do their PDF files.
   - If the partner is also a supplier, posted goods receipts and supplier payments keep the name too.
   - The list of sent invoices keeps the recipient's e-mail.
   - Comments and reasons on posted documents stay.
   - Backups keep the data as it was when they were made. Restoring a backup brings the customer back: repeat steps 2 to 4 after a restore. See [Backup](../../self-hosting.md#backup).
   - Downloaded CSV and XLSX files and sent e-mails are outside the program. Delete them by hand.

## Expected result

- Customer and supplier records appear in the list and can be edited.
- Tax IDs such as VÖEN/NIP are validated against the country's rules; a wrong number is not saved.
- The same VÖEN cannot be entered twice within the same country (the error below).
- Records are not deleted — partners are deactivated so that the names on documents remain.

## Common errors

| Code | Message on screen | Cause and fix |
|---|---|---|
| `parties.tax_id_invalid` | "The tax ID is not valid for this country." | The tax ID does not match the country's format. AZ: 10 digits. |
| `parties.tax_id_taken` (409) | "The tax ID {code} is already on “{name}”. Check the number; if it is the same company, open its card and add the missing role there." | Open the existing partner and add the missing role: [A customer who is also a supplier](#a-customer-who-is-also-a-supplier). If that partner is not active, the message says "(not active)" after the name. |
| `parties.group_not_empty` (409) | "The group is not empty: move its subgroups, customers and suppliers out first." | Move them elsewhere, then delete. |
| `parties.group_cycle` (422) | "A group cannot be moved under itself or its subgroups." | Choose another place. |
| `parties.group_too_deep` (422) | "Groups go at most 5 levels deep." | Put the group higher up. |
| `parties.group_stale` (409) | "The group changed since it was loaded; try again." | Someone else changed the group; repeat the action. |
| (form) | "Name: is required" (the field's name, then "is required"), above the fields | A required field is empty. |
| `metadata.record_invalid` (400) | "Some values are not valid; check the fields and save again."; the text next to the field says which rule failed, in your language | A value does not match the schema. |
| `metadata.record_stale` (409) | "Your changes were not saved." and, below it, "The record changed since it was loaded; reload and save again." | Someone else changed the record: refresh with the "Reload" button and save again. If you typed anything, "Reload" asks first. |
| 403 `metadata.forbidden` | "You do not have permission for this; ask an administrator." | The `parties.write` permission is missing (for example the Warehouse role). |
| (form, decimal) | "Use digits with one decimal separator (\".\" or \",\"); thousands separators are not supported." | Do not use thousands separators in the credit-limit amount. |

**Refusals in your language (PR #436):** a missing permission reads "You do not have permission for this; ask an administrator." The message beside a wrong field is translated, for example "At most 64 characters."

## Related pages

- [products.md](products.md) — products
- [studio.md](studio.md) — adding custom fields to these forms
- [navigation.md](navigation.md) — sections and permissions
- [sales-documents.md](sales-documents.md) — invoices for these customers
- [not-yet-on-screen.md](not-yet-on-screen.md), [api-appendix.md](api-appendix.md) — barcodes (`/api/catalog/*`, API-only)
