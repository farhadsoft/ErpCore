# Tills: how much cash is in each shop

## Purpose

See how much cash each till holds now and what happened in it today. Record money moved between tills and the bank, and the owner's own money. Enter once what the tills and the bank held on the day you started to work here.

Paying a supplier is on [Whom we owe](supplier-payments.md), and the tills count it.

## Who sees what

| Role | What it can do |
|---|---|
| Admin | Everything on this page |
| Accountant | Sees the tills and the opening money, moves money, records the owner's money and reverses these records, in a company created after expenses came. In an older company only Admin does: an upgrade does not give a role a new right |
| Shop manager, Sales, Cashier, Warehouse | Do not see this page |

A member who is limited to some shops sees only the tills of those shops, and no total of the company. Such a member moves money out of an own till into any till, and records the owner's money in an own till: both with today's date, and never to or from the bank. **Reverse** on a move is there only when both of its ends are own tills.

## Enter the opening money

Do this once, before you rely on the balances. Only the Admin can.

> Account `000`, the other side of each opening figure, waits for the accountant's confirmation. Do not enter real company data with opening money before that. See [Opening money in the accounts](posting-reference.md#opening-money).

1. Open **Cash and bank > Opening money and debts**. (What customers owed before you started is on the same screen: see [old debts](old-debts.md).)
2. Choose the **Start date** and press **Save**. The company keeps its money here from the start of that day. It cannot be in the future.
3. For each till type the cash that was in it, and under **Counts from** the day it starts: the start date or later. The figure is the cash at the **start** of that day, before the first sale. Zero is allowed.
4. For the **Bank** type the figure from the bank statement at the start of the start date.
5. Press **Save** next to each figure. The program shows the till, the day and the amount back to you: check them and press **Save** again.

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

**Till today** shows the day in lines: the start of the day, what came in from sales, advances from customers, what was returned, advances given back, expenses, what was paid to suppliers, transfers, the owner's money, and what is there now. A transfer into the till and money the owner put in count up; a transfer out of it and money the owner took count down. With **All shops** a transfer between two tills shows as zero. A record that was taken back lowers the line on the day it was taken back.

Below it are the cash expenses of this month from that till. **Record expense** and **Reverse** work as on the [expenses](expenses.md) page.

## Count the cash

Whoever takes payments can count the cash of one till and keep the result. No money moves and nothing is written in the journal.

1. Press **Count the drawer**: here, after you choose the shop, or in **Day total**, for today (with more than one till, choose it first in **Till**). In **Day total** the button shows also when you do not see the **Should be in the till (cash)** block: only a member limited to shops, or with the permission `payments.out`, sees that block.
2. Count the money, type the sum and press **Compare**. The program's figure is not shown before that. The typed sum is saved and cannot be changed.
3. You see what you counted, what the program expects, and **Short**, **Over** or **Matched**.
4. If there is a difference, write the reason and press **Save the reason**. It can be written once.

If the program has the till **below zero**, what you counted above it is not a surplus: it reads **Money not recorded**. Some money that came into the till is not recorded, or an expense, a payment or the opening cash is wrong. With the right to pay money out, **Record the owner's money** opens the owner's money window from here; the count itself does not change, so write the reason and then count again.

**Counts** lists the counts of the till, newest first: the sum, the difference with its reason, who counted and when. Made a mistake? Press **Count again**: it adds a new row. A member limited to shops sees every count of their own tills, whoever may see money paid out sees all, and anyone else sees their own.

A closed shop's till is not counted, and in a company with shops the cash recorded without a shop is not counted either.

## Move money

Use this when money really moves: from one till to another, from a till to the bank, or from the bank to a till.

1. Open **Cash and bank > Tills** and choose the shop the money leaves.
2. Press **Move money**.
3. Check **From** and choose **To**.
4. Type the amount and check the date. You may add a comment.
5. Press **Move**.

The window shows what each till holds now and what it would hold after. If a till would go below zero it warns you, and you can still record the move.

A move between two tills changes nothing in the accounts, because they are one cash account. A move to or from the bank goes into the journal. Nothing is sent to your bank: record the move after you have paid the money in or taken it out.

## The owner's money

Use this when the owner puts their own money into the business or takes money out of it. This is not a sale and not an expense.

1. Press **Owner's money**.
2. Choose **Put in** or **Took out**.
3. Choose the till or the bank, type the amount and check the date.
4. Press **Save**.

## The list of moves

**Moves and owner's money**, under the till, shows the records of **This month** or **Last month**. Under one shop it shows what came into or left that till. With **All shops**, **Change in the tills** and **Change in the bank** add up what these records did in the month. Older records are not on this screen.

To correct a wrong entry, press **Reverse** next to it, choose the date and write the reason. The opposite record gets the same number. If money really came back, record a new move instead. A record to or from the bank, and the owner's money, can be reversed once it is in the journal.

## Messages

| Message | What to do |
|---|---|
| **The till is below zero** | Some cash that came in is not recorded, or an expense, a move or the opening cash is wrong. Nothing is blocked for the Admin and the Accountant. A member limited to some shops cannot take more cash out of a till than the program says is in it |
| **…: the till will be below zero. You can still record it.** | Check the amount and the till the money leaves |
| **Choose two different places: the money would stay where it is.** | Change **From** or **To** |
| **The opening cash of this till is not entered** | Only recorded money is counted. Enter the opening money |
| **Not in the journal yet** | Wait a moment and refresh. If it stays, look in [posting failures](reports.md#posting-failures) |
| **Cash in the books: …** | The journal and the tills differ by the money that is not in the journal yet |

A warehouse that was switched off stays in the list, marked as closed, while it has cash records. Nothing new goes into its till: it has no **Record expense** and no **Owner's money** button, and money can only be moved out of it. In a company with shops the same is true of the cash recorded without a shop.

## Related pages

- [expenses.md](expenses.md): what the company spends
- [opening-stock.md](opening-stock.md): the goods you start with
- [posting-reference.md](posting-reference.md#opening-money): the accounts, for the accountant
- [several-shops.md](several-shops.md): shops, tills and roles
