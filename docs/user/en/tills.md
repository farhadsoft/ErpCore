# Tills: how much cash is in each shop

## Purpose

See how much cash each till holds now and what happened in it today. Enter once what the tills and the bank held on the day you started to work here.

Moving money between tills, the owner's own money and paying a supplier are not here yet.

## Who sees what

| Role | What it can do |
|---|---|
| Admin | Everything on this page |
| Accountant | Sees the tills and the opening money, in a company created after expenses came. In an older company only Admin does: an upgrade does not give a role a new right |
| Shop manager, Sales, Warehouse | Do not see this page |

A member who is limited to some shops sees only the tills of those shops, and no total of the company.

## Enter the opening money

Do this once, before you rely on the balances. Only the Admin can.

1. Open **Cash and bank > Opening money**.
2. Choose the **Start date** and press **Save**. The company keeps its money here from the start of that day. It cannot be in the future.
3. For each till type the cash that was in it, and under **Counts from** the day it starts: the start date or later. The figure is the cash at the **start** of that day, before the first sale. Zero is allowed.
4. For the **Bank** type the figure from the bank statement at the start of the start date.
5. Press **Save** next to each figure.

After that:

- No goods receipt and no bank or card money is accepted with a date before the start date, and no cash of a till before the day that till starts.
- If something is already recorded with an earlier date, the start date is refused and the message names the day. Choose that day or an earlier one.
- If a till has cash recorded before the company's start date, its opening cash is refused and the message names the day. Undo that cash first, with a date before the day the till starts: an undo dated later does not help.
- The start date can be changed only while no figure uses it.

### Correct a wrong figure

1. Press **Reverse** next to the figure and write the reason.
2. The opposite record gets the same date as the figure. Enter the right figure.

**Reverse** appears once the figure is in the journal. If the date of the figure is in a closed month, move the closing date back first ([month end](month-end.md)).

## Read a till

1. Open **Cash and bank > Tills**.
2. Choose the **Shop**. With **All shops** you see the total and each till. The choice is shown only when there is more than one.

**In the till** is the opening cash, plus the cash that came in, minus the cash that went out, whatever its date. Card and bank money is not in a till. An advance a customer paid in cash is.

**Till today** shows the day in lines: the start of the day, what came in from sales, advances from customers, what was returned, advances given back, expenses, and what is there now. A record that was taken back lowers the line on the day it was taken back.

Below it are the cash expenses of this month from that till. **Record expense** and **Reverse** work as on the [expenses](expenses.md) page.

## Messages

| Message | What to do |
|---|---|
| **The till is below zero** | Some cash that came in is not recorded, or an expense or the opening cash is wrong. Nothing is blocked |
| **The opening cash of this till is not entered** | Only recorded money is counted. Enter the opening money |
| **Not in the journal yet** | Wait a moment and refresh. If it stays, look in [posting failures](reports.md#posting-failures) |
| **Cash in the books: …** | The journal and the tills differ by the money that is not in the journal yet |

A warehouse that was switched off stays in the list, marked as closed, while it has cash records. Nothing new goes into its till.

## Related pages

- [expenses.md](expenses.md): what the company spends
- [opening-stock.md](opening-stock.md): the goods you start with
- [posting-reference.md](posting-reference.md#opening-money): the accounts, for the accountant
- [several-shops.md](several-shops.md): shops, tills and roles
