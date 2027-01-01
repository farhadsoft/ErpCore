# Getting started: create an account and sign in

## Purpose

Register your company in ErpCore, confirm your email address and sign in for the first time. All screenshots on this page were taken on the fictitious AZ company **"Az Demo Trading MMC"** (AZN, VÖEN 1234567890, owner@az-demo.example.com).

**Language note:** the account pages have their own **Azərbaycanca / English** switch at the foot of every page. Your choice is kept in this browser; until you choose, the pages open in Azerbaijani when the browser prefers it over English, and in English otherwise. The app's **EN / AZ** [language switch](navigation.md) does not change these pages. The other way round it does carry over (same browser). Until you choose a language in the app, the app opens in the language you chose on these pages (from the version after 0.1.16). If you have just clicked the language switch on one of these pages, the app opens in that language, even if you chose another one in the app before. This page quotes the English texts.

## Prerequisites

- No role or permission is required — sign-up is open.
- ErpCore must be running. On a Windows PC, start Docker Desktop first and follow [On Windows](../../self-hosting.md#on-windows).
- You need a company name, the country, the base currency, the answer to "Does the company pay VAT?" (with the VÖEN or other tax ID if it does), your first and last name, an email address and a password of 12 to 128 characters with an upper-case and a lower-case Latin letter, a digit and a symbol.
- The tax ID (for AZ the 10-digit VÖEN) is required if the company pays VAT and is at most 20 characters; otherwise you can leave it empty.
- In the demo setup the only password used anywhere is the public demo password from the README: `Demo!Passw0rd#1`.

## Steps

An operator can close sign-up (`Identity:SignUp:Enabled=false`). The sign-in page then has no **Create an account** link, and the sign-up page is headed "Sign-up is closed": it says the server does not take new company accounts and offers **I already have an account** and **My invitations**. Ask your company's administrator for an invitation.

1. **Open the sign-up page:** `/Account/SignUp` (heading: "Create company and account"). The empty form looks like this:

   ![](../img/en/getting-started/01-signup-empty.png)

2. **Fill in the form.** The fields and the values used in the screenshot:
   - "Company name": `Az Demo Trading MMC`
   - "Country": **Azerbaijan** (already chosen). The list holds every country: Azerbaijan, Poland, Ukraine and Germany first, then the others in alphabetical order. VAT rates are ready only for those first four. A company in any other country can be created, but it cannot add products yet. The page says so under the list: "VAT rates are ready for Azerbaijan, Poland, Ukraine and Germany. In other countries products cannot be added yet."
   - "Base currency": `AZN` (already chosen). The list holds every currency: AZN, PLN, UAH, EUR and USD first, then the others by code. It cannot be changed later. Money (totals, payments, balances) is kept with two decimal places in every currency. In a currency with three decimals, such as KWD, BHD or JOD, the third decimal cannot be used in amounts: a payment with more than two decimals is refused. Prices may have up to four decimals.
   - "Does the company pay VAT?": **Yes** or **No**; nothing is chosen beforehand. With **Yes** an Azerbaijani company starts with 18 % as its default VAT rate. With **No** VAT is added to no document.
   - "Tax ID" — the VÖEN, required if the company pays VAT, at most 20 characters: `1234567890`
   - "Your first and last name": `Leyla Aliyeva`. It is written on your documents. It becomes your employee record, so the app does not ask for it at your first document.
   - "Your email": `owner@az-demo.example.com`
   - "Password": `Demo!Passw0rd#1` (the rule is written under the field)

   ![](../img/en/getting-started/02-signup-filled.png)

3. **Press the "Create account" button.** The form is replaced by the heading "Check your email", the message "Check your email: the message holds the link that activates the account." and "The link is valid for 24 hours.", with the links **No email? Send it again** and **Back to sign in**.

   ![](../img/en/getting-started/03-signup-done.png)

4. **Open the confirmation link from the email.** The link leads to the `/Account/ConfirmEmail` page, headed "Confirm your email address". Opening it confirms nothing yet: type your password in "The password you chose at sign-up" and press **Confirm the address**. The heading becomes "Email confirmed", with the message "Your email address is confirmed. You can sign in now." and a **Sign in** button. If you do not know the password (for example, somebody else signed up with your address), press **I do not know that password** and reset it: a reset also confirms the address. If you did not sign up, do nothing. If the link no longer works, the heading is "Confirmation failed" and **Send a new link** opens the resend page. Signing in is not possible without confirmation.

   ![](../img/en/getting-started/04-email-confirmed.png)

   The demo setup has no real SMTP: messages are written to the application log and the link is taken from there. In production the email is actually sent. The link must never be shared with anyone. Opening it again after confirmation only shows that the address is confirmed.

5. **Sign in on the login page:** `/Account/Login` (heading "Sign in"). Fill in the "Email or user name" and "Password" fields and press "Sign in". A worker without email types their user name (see [invitations.md](invitations.md#workers-who-have-no-email)). The screenshot is older: it shows the field as "Email". Before you reach the SPA you pass through the `/bff/login` redirect.

   ![](../img/en/getting-started/05-login.png)

6. **The first screen.** After sign-in the app opens **Sales > Sales documents**, the [document journal](sales-documents.md), with the top bar and the section bar above it ([navigation](navigation.md)).

   ![](../img/en/getting-started/06-first-screen.png)

7. **Log out.** Click your user button at the top right (a circle with the first letter of your e-mail) and choose **"Log out"** in the menu that opens — you return to the login page. Before PR #201 "Log out" was its own button in the session bar.

   ![](../img/en/getting-started/07-logged-out.png)

## Expected result

- The company is created and you are its first **Admin** user (all permissions).
- The email is confirmed, sign-in works, and after logging out you can sign in again.
- The company has eight ready-made roles: Admin, Accountant, Cashier, Sales, Shop manager, Shop expenses, Warehouse, Price editor — more about roles on the [navigation](navigation.md) and [not-yet-on-screen](not-yet-on-screen.md) pages.

## Common errors

The table gives the English texts (in Azerbaijani the account pages show translations); the codes are the server's exact error codes.

| Code | Message on screen | Cause and fix |
|---|---|---|
| `identity.invalid_company_name` | "The company name must have 1 to 200 characters and no control characters." | The company name is longer than 200 characters. An empty field shows "Fill in the company and your account." |
| `identity.invalid_country` | "The country must be a two-letter ISO 3166 code such as PL." | The country code is not two letters (for example `AZ`). |
| `identity.invalid_currency` | "The currency must be a three-letter ISO 4217 code such as PLN." | The currency code is not three letters (for example `AZN`). |
| `identity.invalid_tax_id` | "The tax ID must have at most 20 characters." | The VÖEN field is longer than 20 characters. |
| `identity.tax_id_required` | "A company that pays VAT needs its tax ID: write it, or answer that the company does not pay VAT." | "Yes" was chosen and the tax ID is empty. |
| `identity.invalid_email` | "The email address must have 1 to 254 characters." | The email is too long. An empty field shows "Fill in the company and your account." |
| `identity.invalid_password` | "The password must have at most 128 characters." or Identity's own message (for example "Passwords must be at least 12 characters.") | The password is shorter than 12 or longer than 128 characters, or lacks an upper-case letter, a lower-case letter, a digit or a symbol. |
| `identity.email_taken` | (not shown on the page) | The address already exists: the page returns the same "Check your email…" response as for a new account, and a separate email goes to the owner of the existing account. |
| `identity.email_not_confirmed` | "Confirm your email address first: the link is in the message you received." (on the login page additionally: "You can ask for a new link below.") | The email is not confirmed; request a new link from the [account](account.md) page. |
| `identity.invalid_credentials` | "The email, user name or password is not correct, or there were too many attempts. Try again in a while. A worker asks the administrator for a new first password; with an email you can reset your password." | The email, user name or password is wrong, or there were too many failed attempts. The page gives the same answer in every case. After 5 failed attempts from one network address the account cannot be used from that address for 15 minutes; after 20 failed attempts from any addresses the account is locked for 15 minutes. Computers that share one internet connection share the address. Wait, or reset the password; a worker who signs in with a user name asks the administrator for a new first password. |
| `identity.invalid_token` | "The link is not valid any more. Ask for a new one." | The confirmation link has expired or is wrong; request a new one. |

**Rate limit (429):** the sign-in page and the page where a worker chooses a password allow **30 requests per 60 seconds** per address; the other account pages allow **10**. There is also a limit of **5 requests per 300 seconds** per email (on the sign-in page: per email or user name from one address). When the limit is reached the page returns "Too many attempts. Try again later." with status 429. Wait a minute for the address limit, and up to five minutes for the email limit.

## Related pages

- [first-day.md](first-day.md) — the first day, step by step
- [account.md](account.md) — password reset and resending the confirmation link
- [invitations.md](invitations.md) — joining via an invitation
- [navigation.md](navigation.md) — screens, navigation and switching companies
