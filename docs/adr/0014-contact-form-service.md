# ADR-0014: the site's contact form sends through our own function in AWS

- Status: accepted
- Deciders: ErpCore maintainers (owner, 2026-12-24: the form is finished completely, with Amazon SES, and no address on the page)
- Supersedes: decision D6 of the site plan (GH #191), the mail composer as the only way to write to us

## Context and Problem Statement

The public site is static. Its Contact page built a `mailto:` link, so writing to us needed a mail program on the visitor's machine
and an address on the page. The owner wants a form that sends, and no address on the page.

## Decision Drivers

- No server of the ERP and no third-party form service takes the visitor's text.
- No AWS key in the repository, in a build or with a bot: the owner deploys.
- The page keeps its strict Content-Security-Policy, with no inline script and no third-party script.
- No CAPTCHA, cookie or storage.
- Abuse must stay cheap: a hard daily limit on what can be mailed.

## Considered Options

1. Keep the mail composer and publish an address.
2. A third-party form service.
3. One small function behind an HTTP API in our AWS account, mailing with Amazon SES.

## Decision Outcome

Chosen option: **3.** `site/aws-contact/` holds one CloudFormation template, deployed by the
owner in Frankfurt.

- **Two requests.** `GET token` gives a signed, short-lived token with a proof-of-work size; `POST send` takes the token, the proof,
  the page's language, the country, the company, how to reach the visitor, the message and a hidden box that must stay empty.
- **Spam.** The proof of work (solved in a web worker), a minimum age of the token, the hidden box, one use per token, and limits per
  address and per day. The function mails the message to the owner and keeps no text of it.
- **The page.** `SITE_CONTACT_ENDPOINT` switches it at build time. Set: the send form. Not set: no request code in the bundle; with
  `SITE_CONTACT_EMAIL` the mail composer, without it one sentence that the form is not open yet. A send form without JavaScript says
  that it needs it.
- **Headers.** `customHttp.yml` must say `connect-src` with exactly the endpoint. `site/scripts/check-launch.mjs` fails the build,
  previews included, while the variable is set and the header does not name it.
- **Launch gate L6** is met by a set and valid endpoint or by an address.

### Consequences

- Good: writing to us needs a browser only, and no address is published.
- Good: nothing leaves our AWS account except the mail to the owner.
- Bad: the site now depends on a deployed stack. Switching it off takes two steps (delete the stack, remove the variable and build
  again); without the second the page keeps a button that cannot work.
- Bad: a visitor on a slow phone waits a few seconds while the proof is computed.
- The privacy page says in a few lines what happens to a message. The full privacy text is still the lawyer's (gate L5).
