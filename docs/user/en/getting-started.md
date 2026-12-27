# Getting started: create an account and sign in

## Purpose

Register your company in ErpCore, confirm your email address and sign in for the first time. All screenshots on this page were taken on the fictitious AZ company **"Az Demo Trading MMC"** (AZN, VÖEN 1234567890, owner@az-demo.example.com).

**Language note:** the account pages have their own **Azərbaycanca / English** switch at the foot of every page. Your choice is kept in this browser; until you choose, the pages open in Azerbaijani when the browser prefers it over English, and in English otherwise. The app's **EN / AZ** [language switch](navigation.md) does not change these pages. This page quotes the English texts.

## Prerequisites

- No role or permission is required — sign-up is open.
- ErpCore must be running. On a Windows PC, start Docker Desktop first and follow [On Windows](../../self-hosting.md#on-windows).
- You need a company name, a country code (ISO 3166, for example `AZ`), a base currency (ISO 4217, for example `AZN`), an email address and a password of 12 to 128 characters with an upper-case and a lower-case Latin letter, a digit and a symbol.
- The tax ID is optional; for AZ you can enter a 10-digit VÖEN.
- In the demo setup the only password used anywhere is the public demo password from the README: `Demo!Passw0rd#1`.

## Steps

An operator can close sign-up (`Identity:SignUp:Enabled=false`). The sign-in page then has no **Create an account** link, and the sign-up page is headed "Sign-up is closed": it says the server does not take new company accounts and offers **I already have an account** and **My invitations**. Ask your company's administrator for an invitation.

1. **Open the sign-up page:** `/Account/SignUp` (heading: "Create company and account"). The empty form looks like this:

   ![](../img/en/getting-started/01-signup-empty.png)

2. **Fill in the form.** The fields and the values used in the screenshot:
   - "Company name": `Az Demo Trading MMC`
   - "Country (ISO 3166, e.g. PL)": `AZ`
   - "Base currency (ISO 4217, e.g. PLN)": `AZN`
   - "Tax ID (optional)" — the VÖEN: `1234567890`
   - "Your email": `owner@az-demo.example.com`
   - "Password (at least 12 characters)": `Demo!Passw0rd#1`

   ![](../img/en/getting-started/02-signup-filled.png)

3. **Press the "Create account" button.** The form is replaced by the heading "Check your email", the message "Check your email: the message holds the link that activates the account." and "The link is valid for 24 hours.", with the links **No email? Send it again** and **Back to sign in**.

   ![](../img/en/getting-started/03-signup-done.png)

4. **Open the confirmation link from the email.** The link leads to the `/Account/ConfirmEmail` page and shows the heading "Email confirmed", the message "Your email address is confirmed. You can sign in now." and a **Sign in** button. If the link does not work, the heading is "Confirmation failed" and **Send a new link** opens the resend page. Signing in is not possible without confirmation.

   ![](../img/en/getting-started/04-email-confirmed.png)

   The demo setup has no real SMTP: messages are written to the application log and the link is taken from there. In production the email is actually sent. The link must never be shared with anyone. Opening it again after confirmation only shows that the address is confirmed.

5. **Sign in on the login page:** `/Account/Login` (heading "Sign in"). Fill in the "Email" and "Password" fields and press "Sign in". Before you reach the SPA you pass through the `/bff/login` redirect.

   ![](../img/en/getting-started/05-login.png)

6. **The first screen.** After sign-in the app opens **Sales > Sales documents**, the [document journal](sales-documents.md), with the top bar and the section bar above it ([navigation](navigation.md)).

   ![](../img/en/getting-started/06-first-screen.png)

7. **Log out.** Click your user button at the top right (a circle with the first letter of your e-mail) and choose **"Log out"** in the menu that opens — you return to the login page. Before PR #201 "Log out" was its own button in the session bar.

   ![](../img/en/getting-started/07-logged-out.png)

## Expected result

- The company is created and you are its first **Admin** user (all permissions).
- The email is confirmed, sign-in works, and after logging out you can sign in again.
- The company has five ready-made roles: Admin, Accountant, Sales, Shop manager, Warehouse — more about roles on the [navigation](navigation.md) and [not-yet-on-screen](not-yet-on-screen.md) pages.

## Common errors

The table gives the English texts (in Azerbaijani the account pages show translations); the codes are the server's exact error codes.

| Code | Message on screen | Cause and fix |
|---|---|---|
| `identity.invalid_company_name` | "The company name must have 1 to 200 characters and no control characters." | The company name is longer than 200 characters. An empty field shows "Fill in the company and your account." |
| `identity.invalid_country` | "The country must be a two-letter ISO 3166 code such as PL." | The country code is not two letters (for example `AZ`). |
| `identity.invalid_currency` | "The currency must be a three-letter ISO 4217 code such as PLN." | The currency code is not three letters (for example `AZN`). |
| `identity.invalid_tax_id` | "The tax ID must have at most 50 characters." | The VÖEN field is longer than 50 characters. |
| `identity.invalid_email` | "The email address must have 1 to 254 characters." | The email is too long. An empty field shows "Fill in the company and your account." |
| `identity.invalid_password` | "The password must have at most 128 characters." or Identity's own message (for example "Passwords must be at least 12 characters.") | The password is shorter than 12 or longer than 128 characters, or lacks an upper-case letter, a lower-case letter, a digit or a symbol. |
| `identity.email_taken` | (not shown on the page) | The address already exists: the page returns the same "Check your email…" response as for a new account, and a separate email goes to the owner of the existing account. |
| `identity.email_not_confirmed` | "Confirm your email address first: the link is in the message you received." (on the login page additionally: "You can ask for a new link below.") | The email is not confirmed; request a new link from the [account](account.md) page. |
| `identity.invalid_credentials` | "The email address or the password is not correct, or there were too many attempts. Try again later or reset your password." | The email or the password is wrong, or there were too many failed attempts. The page gives the same answer in every case. After 5 failed attempts from one device the account cannot be used from that device for 15 minutes; after 20 failed attempts from any devices the account is locked for 15 minutes. Wait, or reset the password. |
| `identity.invalid_token` | "The link is not valid any more. Ask for a new one." | The confirmation link has expired or is wrong; request a new one. |

**Rate limit (429):** the account pages allow **10 requests per 60 seconds** per address and **5 requests per 300 seconds** per email. When the limit is reached the page returns "Too many attempts. Try again later." with status 429. Wait a minute.

## Related pages

- [first-day.md](first-day.md) — the first day, step by step
- [account.md](account.md) — password reset and resending the confirmation link
- [invitations.md](invitations.md) — joining via an invitation
- [navigation.md](navigation.md) — screens, navigation and switching companies
