# Price-only credit notes: who may make one

This page is for people at the till or in the office, and for the Admin.

Lowering a price on a posted invoice, with no goods coming back, needs its own permission. This is the **Price reduction** type of credit note. A goods return does not need the new permission. How to make a credit note: [Returns](sales-documents.md#returns-credit-notes).

## Who may make one

| Role | Goods return | Price reduction |
|---|---|---|
| Admin | yes | yes |
| Accountant | yes | yes |
| Sales | yes | no |
| Shop manager | yes | no |
| Cashier | yes | no |
| Warehouse | no | no |

Creating and posting need the same permission. Posting also needs the usual permission to post.

**After the upgrade:** the upgrade adds this permission to the role named Accountant. Admin already holds every permission. So with the built-in roles nobody's work changes.

## Who gives the right

You cannot give this permission on its own: the program has no screen that changes what a role may do. The permission comes with the role.

1. The Admin opens **Settings > Users and roles**.
2. On the member's line, press **Change roles**.
3. Tick **Accountant** and press **Save**.
4. The member waits about a minute and reloads the page.

**Note:** the **Accountant** role gives all of an accountant's permissions, not only this one. You cannot change your own roles.

## What a person without the right sees

The **Warehouse** role does not see sales documents at all, so no credit note is offered to it.

A role of your own that can read sales documents but has no credit note right:

1. On a posted invoice, **Create based on** has no credit note item, for goods or for services. No form opens, so nothing is refused on save.
2. The posted invoice shows this notice: "A posted document cannot be changed; correct it with a credit note. An accountant or an administrator can create one."

The **Sales**, **Shop manager** and **Cashier** roles, and anyone else who may make credit notes but not price ones:

- makes goods returns only;
- is not offered a credit note on an invoice of services only;
- does not get the **Post** and **Post and close** buttons on a price-reduction draft that someone else saved.

Through the API, the attempt is refused with `403` and the code `sales.credit_price_required`: "Lowering a price on a posted invoice needs a separate permission. A return of goods does not."

**What to do:** if a price must go down, ask the accountant or the Admin. Do not record a goods return instead: a return changes the stock.
