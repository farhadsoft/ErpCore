# Goods on the way

## Purpose

For a transfer that is sent first and received later. Between the two, the goods are **on the way**: they are in no warehouse and cannot be sold.

This happens only while the company has **Receiving must be confirmed** switched on. It is off by default. While it is off, a warehouse transfer moves the goods at once.

## Switch it on

You need the right to manage stock settings. In the starter roles the Admin can do this. The Accountant role has the right, but no menu item opens the screen for it. A member limited to warehouses does not see the tab.

1. Open **Settings > Company**, then the **Warehouse settings** tab.
2. Under **Transfers**, tick **Receiving must be confirmed**.
3. Press **Save**.

The switch is for the whole company. It acts on transfers posted while it is on. If you untick it, the transfers already on the way stay on the way. You still receive or close them. When there are such transfers, a line under the box says how many.

A warehouse with a transfer on the way cannot be deactivated.

## Who can do what

| Action | Button | Starter roles | For a limited member |
|---|---|---|---|
| See the list and open a transfer | | Admin, Accountant, Cashier, Sales, Shop manager, Warehouse | either warehouse |
| Receive | **Receive** | Admin, Sales, Shop manager, Warehouse | receiving warehouse |
| Receive what was sent back | **Receive returned goods** | Admin, Sales, Shop manager, Warehouse | sending warehouse |
| Take back what never arrived | **Return to sender** | Admin, Warehouse | sending warehouse |
| Write off as a loss | **Write off** | Admin | sending warehouse |

A member limited to some warehouses sees the transfers from or to those warehouses. The last column says which of the two must be theirs to act. A member with no limit does everything their role allows, in every warehouse.

## The list

Open **Warehouse > Goods on the way**. It shows the transfers that are sent and not yet closed, newest first. A number beside the menu item says how many there are.

| Column | Meaning |
|---|---|
| Status | **On the way**, **Difference** (partly received), **Going back** |
| Date, Number | The transfer |
| From warehouse, To warehouse | The two sides |
| On the way | The quantity still out, one total per unit |
| Age | **today**, or the number of days since the transfer |

The **Warehouse** filter finds a warehouse on either side. To open a transfer, click its number, or select the row and press **Open**. When there is nothing, the screen says **Nothing is on the way.**

## Receive a transfer

1. Open the transfer from **Goods on the way**, or from the **Warehouse transfer** journal.
2. A member of the receiving side only sees the form at once. A member who may also be on the sending side presses **Receive** first.
3. The **Arrived** boxes are filled in with what is still on the way. Until something has been received, returned or written off, that is what was sent. If everything is there, change nothing.
4. If a line differs, change **Arrived**, or press **Report a problem** on that line, and choose a **Reason**.
5. Press **Receive**. If something is short or damaged, the button reads **Receive with difference**. A line that only has extra goods does not change it. It asks no second question.

| Reason | What to enter | What happens |
|---|---|---|
| **Short** | The smaller number in **Arrived** | The rest stays on the way |
| **Wrong goods** | What arrived of the expected goods; write in the note what came instead | The expected goods stay on the way |
| **Damaged** | **Damaged quantity** (not more than arrived), then **Take into stock** or **Send back** | Taken into stock, with the damage on record; or it goes back and waits for the sender |
| **Extra** | The full number that arrived | Only the sent quantity comes into stock. The rest is noted. The sender posts a second transfer for it |

A short line needs a reason. A note is optional (at most 500 characters).

After receiving, the screen says where the goods are: in the stock of the receiving warehouse, still on the way, or going back.

If the server gives no clear answer, press the button again. The goods cannot be received twice.

## The sending side

These actions act for the sending warehouse. The goods come back, or are written off, at the cost they were sent at. None of them can be undone. **Receive returned goods** takes one note for all its lines. The **Return to sender** and **Write off** windows have no note field.

### Receive what was sent back

Use it when the receiving side chose **Send back** for damaged goods.

1. Open the transfer and press **Receive returned goods**. The form lists the lines with goods going back.
2. **Arrived** is filled in with what is coming back. Change it if less has arrived. Add a note if you want.
3. Press **Receive returned goods**. The goods are in the stock of the sending warehouse. What has not arrived is still going back.

### Return goods that never arrived

Use it for goods that are still on the way, for example goods that never left.

1. Open the transfer and press **Return to sender**.
2. **Returned** is filled in with all that is still expected. Change it if you want to take back only a part.
3. Press **Return to sender** in the window. The goods are in the stock of the sending warehouse again.

Goods that are going back are not listed here. Receive them when they arrive.

### Write off a loss

1. Open the transfer and press **Write off**.
2. **Written off** is filled in for the goods that are still expected. For goods going back it starts at 0. Enter what is lost.
3. Check **Loss (cost)**, if you may see costs.
4. Press **Write off** in the window.

The loss goes to the books as cost: Dr 701 / Cr 205.

## Print

An opened transfer of this kind has a **Print** button.

- Before anything is recorded, the sheet has the quantities sent, an empty **Arrived** column and two signature lines. Send it with the goods.
- Afterwards it shows where each quantity went, with the reasons and the history.
- It shows no cost.

There is no **Print** button while a receive form is open. A member limited to the receiving side gets the form at once. So they do not see the button when they open a transfer that still waits for them.

## Stock reports

- Goods on the way are not part of any warehouse's own quantity. The stock report shows them in their own groups.
- Without a warehouse filter they are inside the total value. With one, they are apart from the total.
- The **Stock value** card on the home page names the part on the way.

## History

An opened transfer shows the column **Sent**. **Received**, **Returned** and **Written off** appear once there is something to show in them. **On the way** appears after the first step, while the transfer is not closed. Under the lines is a **History** of each step. A closed transfer cannot be changed. It is marked **Received** if nothing was short, wrong, sent back, returned or written off. Damaged goods taken into stock, and extra goods noted, do not change this. It is marked **Closed** if any of these happened. A shortage still counts when the goods are received later.

## Transfer differences and losses

Open **Warehouse > Transfer differences and losses**. It has one row for each sent line that arrived short or damaged, was sent back or was written off, and a row of its own for goods noted as extra. It reads only.

| Column | Meaning |
|---|---|
| Document | The transfer, the day it was sent, from which warehouse to which |
| Reason and note | **Short**, **Damaged**, **Wrong goods** or **Extra**, and the note |
| Short, Damaged | What the first receipt found |
| Taken into stock, Sent back, Written off, Still open | What became of it. Short and damaged together always equal these four |
| of which never arrived | The part of **Sent back** that the sender took back without anyone sending it |
| Written off on | The day of the write-off |
| Loss (cost), Open (cost) | The cost of what was written off and of what is still open, with totals. Shown only to a member who may see costs |
| Who and when | Who first recorded the difference, and who did the last step |

Choose the period, the warehouses, a product or a reason. The period is the day the difference was first recorded. **CSV** and **XLSX** need the right to export reports. A member limited to some warehouses sees the transfers from or to them.

If no transfer had a difference in the period (for example, two-step transfers were never on), the report says **No transfer differences in this period**.

## Counting a warehouse with open transfers

The stock count form warns **This warehouse has open transfers**. It does not stop you.

1. Receive what has arrived first, then count. Otherwise the same goods may be recorded twice.
2. Do not count goods that are going back.
3. Do not count goods you sent, even if they are still on the shelf.

## How to test it in the UI

Use a test company. These actions cannot be undone. You need two warehouses and two units of a product in the first one.

1. Sign in as Admin. Open **Settings > Company**, then the **Warehouse settings** tab. Tick **Receiving must be confirmed** and press **Save**.
2. Open **Warehouse > Warehouse transfer**, press **Create** and post a transfer of two units. Open **Warehouse > Goods on the way**. Expected: the transfer is listed as **On the way**, and a number is beside the menu item.
3. Open it and press **Print**. Expected: an empty **Arrived** column, two signature lines, no cost.
4. Press **Receive**. Change **Arrived** to 1, choose the reason **Short**, and press **Receive with difference**. Expected: the mark **Difference**.
5. Press **Return to sender**, then **Return to sender** in the window. Expected: **Returned: ... The goods are in the stock of** the sending warehouse, and the mark **Closed**.
6. Post a second transfer, of one unit. Open it, press **Write off**, then **Write off** in the window. Expected: **Written off.** and the mark **Closed**.
7. Untick **Receiving must be confirmed** and save, if your company does not use it.

These steps are written from the code and have not been clicked through.

## Related pages

- [Stock documents](stock-documents.md#transfers-in-two-steps-send-then-receive)
- [Settings](settings.md)
- [Warehouses and stocktaking](stocktaking.md)
- [Series](series.md)
