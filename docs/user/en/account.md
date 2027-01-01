# Account: password reset and email confirmation

## Purpose

Reset a forgotten password and resend the confirmation email if it never arrived. The screenshots were taken on `owner@az-demo.example.com`, the owner of the company "Az Demo Trading MMC".

**Language note:** the account pages have their own **Azərbaycanca / English** switch at the foot of every page. Your choice is kept in this browser; until you choose, the pages open in Azerbaijani when the browser prefers it over English, and in English otherwise. The app's **EN / AZ** [language switch](navigation.md) does not change these pages. The other way round it does carry over (same browser). Until you choose a language in the app, the app opens in the language you chose on these pages (from the version after 0.1.16). If you have just clicked the language switch on one of these pages, the app opens in that language, even if you chose another one in the app before. The e-mails of sign-up confirmation, resent confirmation, password reset and "account already exists" are in Azerbaijani when you used the Azerbaijani page, and in English otherwise; invitations and invoice PDFs are not changed by this. The Azerbaijani mail text has no native read. This page quotes the English texts. The screenshots show the Azerbaijani pages.

## Prerequisites

- No role or permission is required.
- Password reset works for an account that has a password, confirmed or not; using the reset link also **confirms** the address. A person who was only invited sets the first password with the invitation link.
- The account pages have a rate limit: 10 requests per 60 seconds per address (the sign-in page: 30), 5 requests per 300 seconds per email (see below). The confirmation link `/Account/ConfirmEmail` has its own 10-per-60-seconds bucket (`auth-confirm`, PR #172), so confirming an email never spends the sign-in budget and the other way round.

**Workers who sign in with a user name** have no email, so these steps are not for them. A worker who forgot the password asks the administrator to press **New first password** (see [invitations.md](invitations.md#workers-who-have-no-email)). The "Reset your password" page says the same.

## Steps

### Resetting the password

1. **Open the `/Account/ForgotPassword` page** (heading "Reset your password"). Enter your address in the "Email" field:

   ![](../img/account/01-forgot-password.png)

2. **Press the "Send a reset link" button.** The heading becomes "Link sent", with "The link is valid for 24 hours." under the message. The response is always the same: "If that address belongs to an account, a reset link is on its way." This is deliberate: the page does not reveal which addresses exist.

3. **Open the link from the email** — the `/Account/ResetPassword` page (heading "New password"). Enter the new password in the "New password (at least 12 characters)" field (demo: `Demo!Passw0rd#1`):

   ![](../img/account/02-reset-password.png)

4. **Press the "Save the password" button.** Success: the heading "Password changed" and "The password is saved. You can sign in now." Press **Go to sign in** to open the login page.

### Resending the confirmation email

5. **Open the `/Account/ResendConfirmation` page** (heading "Resend the confirmation email"). Fill in the "Email" field:

   ![](../img/account/03-resend-confirmation.png)

6. **Press the "Send the link again" button.** The heading becomes "Message sent". The response: "If that address belongs to an account that still needs confirming, a new link is on its way." An earlier link still works until it expires (24 hours).

## Expected result

- Sign-in works with the new password; the old password is no longer accepted.
- The confirmation link is renewed; you can confirm (with the password chosen at sign-up) as in step 4 of [getting-started](getting-started.md).
- In the demo setup messages are written to the application log (no real SMTP); links are never printed or shown in a screenshot.

## Common errors

| Code | Message on screen | Cause and fix |
|---|---|---|
| `identity.invalid_password` | "The password must have at most 128 characters." or Identity's message (for example "Passwords must be at least 12 characters.") | The password is shorter than 12 or longer than 128 characters, or lacks an upper-case letter, a lower-case letter, a digit or a symbol. |
| `identity.invalid_token` | "The link is not valid any more. Ask for a new one." | The link has expired or is wrong. A reset link that was already used also shows this. Request a new link. |
| `identity.not_the_sign_up_password` | "That is not the password chosen at sign-up. If you do not know it, reset the password." | The confirmation page asks for the password typed at sign-up. Type it, or reset the password. |
| (no code) | "The link is incomplete." | A part of the link is missing (`userId`, or on the confirmation page `code`) — it was not copied in full. |
| (no code) | "Enter your email address." | The email field was submitted empty. |
| (rate limit, 429) | "Too many attempts. Try again later." | The limit of 10 requests per 60 seconds per address or 5 requests per 300 seconds per email is reached. Wait a minute for the address limit, and up to five minutes for the email limit. |

Note: `identity.email_taken` is an internal code — signing up with an existing address shows no error; the page gives the standard "Check your email…" response and an email goes to the account's owner.

## Related pages

- [getting-started.md](getting-started.md) — sign-up, confirmation and sign-in
- [invitations.md](invitations.md) — setting the first password via an invitation link
- [navigation.md](navigation.md) — logging out through the user menu, the language switch and the theme
