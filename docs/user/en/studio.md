# Studio: custom fields and versions

## Purpose

Change the metadata definitions: relabel or hide a field, add a new custom field, and archive a custom field — every change is **previewed** first, then applied, and can be rolled back from the version history. The screenshots were taken in the demo company "Nümunə Ticarət MMC" with an Admin session; the example field is **"Endirim %"** (Discount %, `x_endirim`).

**Language note:** Studio follows the chosen interface language; this page quotes the English texts. The screenshots show the Azerbaijani screen.

## Prerequisites

- Permission: opening and using Studio (including reading the active overlay and version history) requires `metadata.definitions.manage` (`StudioPage.tsx:167-186` calls `/overlay` and `/versions`, both gated by `metadata.definitions.manage` in `EntityDefinitionEndpoints.cs:52-74`; only Admin has it — Accountant, Sales and Warehouse do not). `metadata.definitions.read` only allows record views (Partners, Products) to read effective entity definitions and JSON schemas; it is not enough to open Studio.
- Use the **Entity** list at the top of the Studio page to choose which entity you work on: Customer, Supplier, Product.
- The AI module's metadata changes go through the same rule: a patch that does not match the schema is not applied. Since PR #214 the assistant only ever **proposes** a patch — it writes nothing, and applying stays your action here in the Studio, with the version you read. The **Ask AI** panel beside the field table is where you ask for a change in your own words (PR #326). The **AI assistant** button in the top bar opens Studio at this panel. The panel is switched off, and says so, until the operator configures a model provider ([guide](../../ai-configurator.md)); editing by hand is not affected. When it is on: its answer is only previewed, with its reason and warnings and the note that it is not applied, and nothing changes until you press **Apply change**. Do not paste customer data into the box: your text is sent to the AI provider.

## Steps

1. **Open Settings > Studio.** With an English browser the heading is "Studio — Customer" and the version indicator reads "version 0" (the base definition, no changes yet). The table columns: **Order**, **Label** (the name on screen, edited in place: press Enter to preview it), **Code** (the field's code name), **Type**, **Required**, **Hide**, **Archive**, **Personal** (personal data), **Note** ("System" or "Changed"):

   ![](../img/studio/01-fields.png)

2. **Fill in the "Add a field" block.** Enter `endirim` in the "Field name" field — the name automatically gets the `x_` prefix and becomes `x_endirim` ("Becomes x_endirim"). Enter `Endirim %` (Discount %) in the "Label" field; choose "Number" in "Type" (for a decimal, a "Decimal places" field appears, default 2). The "Required" and "Personal data (GDPR)" options are optional:

   ![](../img/studio/02-add-field.png)

   **Choice fields.** Choose "Choice" in "Type". Under "Options", give each choice a value (what records store) and a label (what people see; left empty, the value is shown). There must be at least one option, and each value only once. Press "Add option" for another row. A value is permanent once the field is added.

   **Changing the choices later.** In the field table, press "Edit options" next to the field. You can change labels, add options and remove an option that no record holds. Stored values are read-only. Press "Preview options", then "Apply change". Removing an option that a record holds is refused, and so is rolling back to a version without it.

   **Reference fields.** Choose "Reference" in "Type" for a field that points to another record, and pick the entity under "Points to". The line below names the field its records are shown by.

3. **Press the "Preview change" button.** The server validates the patch and shows the result: the "Preview: 1 operation(s)" card lists what changes, before and after. One change is previewed at a time. This step changes nothing yet:

   ![](../img/studio/03-preview.png)

4. **Press the "Apply change" button** (or Ctrl+S) in the bar above the table. The version becomes "version 1". Now the `Endirim %` field appears in the new-customer form under **Sales > Customers**, under "Additional fields". If the app was already open, reload the page to see the field:

   ![](../img/studio/04-applied-in-form.png)

   The "Discard" button cancels the preview without applying it.

5. **The version history.** Return to Studio: the "History" table shows each version's number, what it is based on ("Based on"), when it was created and whether it is active ("Active"):

   ![](../img/studio/05-versions.png)

6. **Rolling back.** In the history, press the **"Roll back"** button on the base-definition row ("base definition", version 0) — the active version becomes 0 again and the custom field disappears from the form:

   ![](../img/studio/06-rolled-back.png)

   Rolling back does not delete data: stored values of archived/rolled-back fields remain on the record.

**Unsaved work.** If you have a previewed change that is not applied, or unfinished input, another screen keeps it in its window. If you choose another entity or close the window, you are asked "Changes are not saved. Do you want to leave?" (the entity picker since PR #298).

To test it: in **Settings > Studio** type a field name in "Add a field", then choose another entry in the **Entity** list. **Stay** keeps your input; **Leave** drops it.

## Expected result

- The custom field `x_endirim` appears in the customer form and list, and its values are saved.
- Every apply creates a new version. You can return to an earlier version. The program refuses when records hold a choice that the version does not have.
- If someone else changed the definition first, your change is not applied and the preview is cleared. An error is shown: press **Reload**, then make the change again.

## Common errors

| Code | Message on screen | Cause and fix |
|---|---|---|
| `metadata.duplicate_field` (400) | "The field name x_endirim is already taken by “Endirim %”. Give the new field another name." | A custom field with the same name already exists. If it is archived, the message says so: clear its "Archive" box to use it again. |
| `metadata.field_name_reused` (400) | "The name x_endirim belonged to a “Number” field before, and records may still hold its values, so it cannot be a “Text” field now. …" | An earlier version had this name with another type. Choose another name, or the earlier type. |
| `metadata.personal_downgrade_refused` (400) | "The field x_endirim held personal data before, so it must stay personal. …" | Tick "Personal data (GDPR)", or choose another name. If the message names a field that is already in the table, tick its "Personal" box first, then make your change again. If two fields lost the mark in a rollback, ticking one is refused because of the other: press "Roll back" in the history on the version where both were ticked. |
| `metadata.remove_refused` (400) | "A custom field cannot be removed; archive it instead: '<path>'." | A custom field cannot be removed — tick "Archive" instead. |
| `metadata.option_in_use` (400) | "Records hold the option “red” of x_colour, so it cannot be removed. Change those records first, or keep the option: press “Cancel” under the options and open them again." | A record still has that value. Change the record, or keep the option. The message also comes when you roll back to a version without the option, or add an old choice field again without it. |
| `metadata.overlay_stale` (409) | On the page: "Someone changed this entity; reload" + a "Reload" button (the server message: "The definition changed since it was loaded; reload and apply the change again.") | Someone else changed the definition; refresh with "Reload" and make the change again. |
| — | Studio is not in the menu | The `metadata.definitions.manage` permission is missing. |
| (form) | "Give the field a name: letters and digits, for example \"discount\"." | The field name is empty. |
| (form) | "The field name is too long: 51 characters with “x_”, and at most 50 fit. Shorten it." | The name, with `x_`, is longer than 50 characters. |
| (form) | "Precision is a whole number of decimal places, from 0 to 18." | The number of decimal places is not a whole number between 0 and 18. |

**The personal-data rule:** a field marked "Personal" cannot be taken back — the tooltip on it says: "Personal data cannot be taken back: once a field holds it, the audit trail keeps blanking it out (GDPR)."

**Permission example: the Sales role.** For `sales@demo.example.com` (Sales role, the demo company) the menu has no Studio item, so the screen cannot be opened.

![](../img/permissions/01-sales-studio.png)

## Related pages

- [partners.md](partners.md), [products.md](products.md) — the forms being changed
- [navigation.md](navigation.md) — sections and sub-menus
- [not-yet-on-screen.md](not-yet-on-screen.md) — what is not on screen yet
