# Invitations: join a company

## Purpose

Accept an invitation from another company: either by setting your first password (a new user) or by signing in with your existing account and accepting. The screenshots show the fictitious `colleague@az-demo.example.com` (Sales role) invited to "Az Demo Trading MMC", and `admin@demo.example.com` invited to "Az Demo Trading MMC".

**Language note:** the account pages have their own **Azərbaycanca / English** switch at the foot of every page. Your choice is kept in this browser; until you choose, the pages open in Azerbaijani when the browser prefers it over English, and in English otherwise. The app's **EN / AZ** [language switch](navigation.md) does not change these pages. The other way round it does carry over (same browser). Until you choose a language in the app, the app opens in the language you chose on these pages (from the version after 0.1.16). If you have just clicked the language switch on one of these pages, the app opens in that language, even if you chose another one in the app before. This page quotes the English texts. The screenshots show the Azerbaijani pages.

**Sending an invitation:** an Admin does this on **Settings > Users and roles**: type the email address, tick the roles and press **Invite** (or Ctrl+Enter). Above the list you can narrow it by status or search by e-mail or name. A worker who has no e-mail is not invited: [you create them](#workers-who-have-no-email). The list shows each pending invitation with its expiry time (in the company's time zone) and whether it has expired. **Resend** sends a new link with a new expiry and the earlier link stops working; **Revoke** withdraws the invitation after a confirmation. Inviting an address that already has a pending invitation is refused, with a **Resend** button for it. Sending is limited: by default a company can email 50 addresses in 24 hours, and the same address once in 60 minutes (**Resend** included). Over a limit the request is refused (`429`, `identity.invitation_rate_limited`) and nothing is sent. The operator of the server can change both numbers. The invitation email itself is written in Azerbaijani, with the expiry on the Baku clock.

**Roles and access of a member:** on the same screen an Admin presses **Change roles** (or F2) on an active member's row, ticks the roles and presses **Save**; the new list replaces the old one. An Admin can give only roles whose permissions the Admin also holds. In the **Change roles** window any other role is switched off, with the reason "You cannot give a role with permissions you do not have."; if the member already holds such a role, it can be unticked. **Disable** removes the member's access to the company after a confirmation; a disabled member cannot be enabled again yet. Neither button appears on your own row, and the company always keeps at least one active administrator.

The rest of this page covers **accepting** an invitation.

## Prerequisites

- The company's Admin must have invited your email address.
- An invitation is valid for **14 days** by default (configurable between 1 and 30 days).
- If you are a new user: the invitation link itself lets you set a password and confirm the email — no separate sign-up is needed.
- If you already have an account: sign in and accept from the `/Account/Invitations` page.

## Steps

### A. New user: via the invitation link

1. **Open the link from the email** — the `/Account/AcceptInvitation` page (heading "Accept the invitation"). The page names the company, your e-mail address and the roles you are invited to, then has two fields: "Your first and last name" and "Choose a password (at least 12 characters)". The name is written on your documents; if the company already gave you one, theirs stays. An administrator who limits an invitation to some warehouses must tick at least one, or nothing is sent.

   ![](../img/invitations/01-accept-form.png)

2. **Enter your name and the password** (demo: `Demo!Passw0rd#1`) and press **"Save the password and accept"**. The heading becomes "You have joined the company", with the message "Your password is saved and you have joined the company." This does three things in one step: the password is set, the email is confirmed, the membership is activated.

   ![](../img/invitations/02-accepted.png)

3. **Press "Open ErpCore"** to go into the app. You already see the company with a signed-in session. If the invitation could not be accepted, the heading is "Invitation not accepted" and the page links to **My invitations** and **Go to sign in**.

### B. Existing user: the invitations page

4. **Sign in and open the `/Account/Invitations` page** (heading "Invitations"). The line "Invitations sent to …" names the signed-in address. Each invitation shows the company name, "invited by …" and "valid until …". With none waiting, the page says "No invitation is waiting for you." and "You will get an email when a new invitation arrives." **Back to ErpCore** returns to the app.

   ![](../img/invitations/03-invitations-list.png)

5. **Enter "Your first and last name" and press the "Accept" button.** The success message: "The invitation is accepted. The company is available at your next sign-in."

6. **Log out and sign in again** — the company enters the session and appears in the [company switcher](navigation.md).

## Expected result

- New user: password + confirmation + membership are ready in one step, and the company is accessible.
- Existing user: after accepting and signing in again, you can switch between companies.
- The role chosen by the inviter (for example Sales) is transferred to the person accepting; the permissions are the role's permissions.

## Common errors

| Code | Message on screen | Cause and fix |
|---|---|---|
| `identity.invitation_link_invalid` | "This link is no longer valid. Ask for a new invitation." | The link has expired, the invitation was revoked or already used. The page deliberately gives no detail — ask the company for a new invitation. |
| `identity.invitation_expired` | "This invitation has expired. Ask the company to send it again." | The invitation's validity has run out (14 days by default). On the invitations page such an invitation appears without an "Accept" button. |
| `identity.invitation_not_found` | "This invitation is not valid any more." | The invitation does not belong to your account or was deleted. |
| `identity.invalid_password` | "The password must have at most 128 characters." or Identity's message (for example "Passwords must be at least 12 characters.") | The password is shorter than 12 or longer than 128 characters, or lacks an upper-case letter, a lower-case letter, a digit or a symbol. |
| (rate limit, 429) | "Too many attempts. Try again later." | The account pages' limit: 10 requests per 60 seconds per address, 5 requests per 300 seconds per email. |

Note: a user who already has a password cannot use an invitation link — the link is only for users without a password (new users); an existing user follows path B.

## The Users and roles screen

Open **Settings > Users and roles**. You see the list with the `identity.members.read` permission; inviting and changing members needs `identity.members.manage` (`IdentityPermissions.cs`). Without the first, the screen says "You do not have permission to see the members of this company."

1. **Invite a user** is the box at the top: the email address, the roles and **Invite** (Ctrl+Enter). It is shown only if you may manage members and read roles.
2. The list has the columns **User**, **Roles**, **Warehouses** ([limit a member to warehouses](several-shops.md)), **Selling limit** ([below](#selling-limit-of-a-member)), **Status**, **Invitation expires** and **Actions**. If you may not manage members, there is no **Actions** column. It shows no last sign-in. A person who signs in with an e-mail is shown by the address, a worker by the user name and their name.
3. A status is **Active**, **Invitation pending**, **Invitation expired**, **Disabled** or **Invitation revoked**, each with its own icon. A legend under the list explains pending and disabled.
4. **Status** and **Search by email or name** narrow the loaded list as you choose or type. The count beside them gives the rows shown and, after it, all active members ("5 records · 3 active"). With no match you read "No users match these filters."
5. The Up and Down arrows move between rows. **F2** opens **Change roles** for the chosen row, if it is another active member.
6. Your own active row says "Your own access is not changed here".

A disabled member has no button to enable them again.

### Workers who have no email

A seller or storekeeper with no e-mail signs in with a user name. It looks like `kassir1@482915`: the 6 digits after `@` are your company's sign-in code, written under the heading (from the first worker on).

1. Press **New worker**. The button is shown if you may manage members and read roles.
2. Fill in **First and last name**, **User name** (3–32 characters: a–z, digits, dot, underscore, hyphen), the roles and the warehouses. **Cashier** is ticked to start with. When a ticked role takes money at a till or writes shop expenses, and no ticked role pays out company money, **Only chosen warehouses** is chosen; then a company’s only active warehouse is already ticked. Roles that manage users or the company cannot be given to a worker with no e-mail. When a ticked role can sell, choose the lowest price: **Price limit** with a price list and a largest discount, or **No limit**. Neither is chosen for you.
3. Press **Create the worker**. The first password is shown **only in this window**. Press **Print the slip** and give the slip to the worker. After **Close** the password cannot be seen again.
4. The worker opens the address on the slip, types the user name and the first password, and at once chooses their own (at least 10 characters; not containing their user name, and not a common password). The first password works once and is valid for 7 days after the day it was given.

The sign-in page remembers the company code on that computer, so next time `kassir1` is enough. **Forget the code** on that page undoes it.

If a worker has forgotten the password, or it has expired, press **New first password** on their row. The old password stops at once and open sign-ins are closed. The button appears only on rows where you may do this. A disabled worker cannot be brought back: if they work for you again, create a new worker with another user name.

A company can have at most 200 active workers, and at most 30 can be created in a day.

### Selling limit of a member

A selling limit is the lowest price a member may sell at: the price of a price list, less a largest discount. **Selling limit** is offered for an invited or active member, not for yourself and not for an Admin.

1. Press **Selling limit** on the member's row.
2. Choose **Limit this member’s prices**.
3. Choose the **Price list**. The first entry is the company's default list, whichever that is at the time of a sale. The cost list is not offered.
4. Enter the **Largest discount, %**, from 0 to 100 with at most two decimals. Left empty, it counts as 0. An example under the fields shows the lowest price of a product priced 100.
5. Press **Save** (Ctrl+S). The limit applies from the member's next action.

To remove a limit, open it, choose **No limit** and press **Save**.

The **Selling limit** column of the list shows each member's limit: the price list and the largest discount, **No limit**, or **No limit applies** for a member who has every permission, such as an Admin. A disabled member still shows the limit that was saved. Someone who may only view the users sees the column and has no buttons.

A member whose role may sell below the limit keeps a saved limit that is not applied, and the dialog says so. What a limited member may and may not do on an order or invoice: [members' lowest selling price](api-appendix.md#members-lowest-selling-price).

## Related pages

- [getting-started.md](getting-started.md) — creating your own account
- [account.md](account.md) — password reset
- [navigation.md](navigation.md) — switching companies
- [not-yet-on-screen.md](not-yet-on-screen.md) — managing roles and permissions
