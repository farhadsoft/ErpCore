# Expenses: what the company spends

## Purpose

Record money the company spends, from a till or from the bank: rent, transport, utilities and so on. See the total of each category, and take back an expense recorded by mistake.

Counting a till is not here yet. Paying a supplier is on [Whom we owe](supplier-payments.md). Moving money between tills and the bank is on [Tills](tills.md#move-money). What each till holds is under [Tills](tills.md).

## Who sees what

| Role | What it can do |
|---|---|
| Admin | Everything on this page |
| Accountant | Records expenses and takes them back, in a company created after this screen came. In an older company only Admin can: an upgrade does not give a role a new right |
| Shop manager, Shop expenses (and Cashier in a company created before version 0.1.14) | Records what the own shop spent today, in cash. Sees today's cash expenses of that shop, [not all of them](#expenses-of-a-shop) |
| Sales, Warehouse | Do not see expenses |

## Record an expense

1. Open **Cash and bank > Expenses**. The list shows this month.
2. Press **+ Record expense** or **Ins**.
3. Under **What was it spent on?** choose one. Nothing is chosen for you.
4. Choose the **Shop** whose till pays. The field is shown only when there is more than one, and not for the bank.
5. Enter the **Amount**.
6. Under **Paid from** choose **Till (cash)** or **Bank**. The **Date** is today; you can enter an earlier one, but not in a closed month.
7. If you like, add a **Comment**. Do not write personal data there.
8. Press **Save**. The window shows what was recorded. **Record another expense** keeps the shop and the date.

If the window says **It is not known whether it was recorded**, the connection broke before the answer came. The window then shows the last expenses of that date. If yours is there, close the window. If not, press **Save** again without changing anything: it is not recorded twice.

The journal entry follows a moment later. Until then the row says **Not in the journal yet**. If it says **Posting failed**, the Admin or the Accountant finds the reason in [posting failures](reports.md#posting-failures).

## Read the list

Choose the period, the shop, the category, and till or bank. Above the table is the total of each category and of all rows of your choice, not only of the page. If some of these expenses are not in the journal, a line under the totals says how many and how much. An expense that was taken back stays in the list, and its opposite row makes the total right.

## Take back a wrong expense

An expense is not changed or deleted.

1. Click the row and press **Reverse**.
2. Check the date and write the reason.
3. Press **Reverse**. A second row with the opposite amount is added.

The button does nothing for a row that is already reversed, for the opposite row itself, and for an expense that is not in the journal yet; it says why. In a shop, tell the Admin or the Accountant: they do it.

## Expenses of a shop

A **Shop manager**, or a member with the role **Shop expenses**, opens the same **Cash and bank > Expenses** and sees only today's cash expenses of the own shop. The list has the articles open to shops, and what the member recorded themselves. An expense the office recorded under another article, such as a salary, is not on it, even when it was paid from that till. The window asks what it was spent on, the amount and a comment. The money is always cash from the own shop's till, dated today. Salaries are never offered. A member limited to warehouses cannot write more than the program says is in that till (the message names the till and what it holds); enter a smaller amount or ask the accountant.

For this the Admin does two things:

1. Gives the member the role **Shop manager**, or ticks **Shop expenses** beside **Cashier**, and limits them to their shop, under **Settings > Users and roles** ([several shops](several-shops.md)). In a company created before version 0.1.14 the role **Cashier** still records shop expenses by itself.
2. Checks which articles the shops may use, as below. A new company starts with three open.

With no article open to shops, the window says so and **Save** is switched off.

## Expense articles

The Admin opens **Cash and bank > Expense articles**. Every company has five: Rent, Salary, Transport, Utilities and Other.

- **New expense article** adds your own, for example "Advertising". In the books it goes to the same account as Other.
- Click a name to change it. **Shops may use it** offers the article to shop managers.
- Switch **In use** off for an article you no longer need. It is not offered for new expenses and can be switched on again. Nothing is deleted.
- The names of the five cannot be changed.

In a new company **Transport**, **Utilities** and **Other** are open to shops from the first day, so a shop can record what it pays from its till at once. **Rent** and **Salary** are not: the office pays them, and a shop sees only what is open. You can open **Rent**; **Salary** can never be opened. A company signed up before keeps the settings it has.

## Related pages

- [posting-reference.md](posting-reference.md#expense): the accounts, for the accountant
- [several-shops.md](several-shops.md): shops, tills and roles
