# ADR-0007: ErpCore contains no riba (interest)

- Status: accepted
- Deciders: ErpCore maintainers (owner decision of 2026-12-10)

## Context and Problem Statement

The owner has ruled that ErpCore contains no riba: no interest of any kind that the system creates, computes, prints, accrues or posts. Statutes and usual ERP practice point the other way. The Azerbaijani Civil Code (Art. 449) gives a creditor default interest on overdue monetary obligations. The Ministry of Finance chart of accounts has interest accounts, for example 176, 216, 434 and 537 and the groups 40 and 50. ERPs usually offer late-payment interest on invoices, loan schedules and interest postings.

Until now the rule was written nowhere, so no plan, review or agent could check against it. Payment terms (#74) and prepayments (#72) are where such a feature would enter first.

## Decision Drivers

- The rule is permanent and ranks above any roadmap item or plan.
- It must be short enough to check in every plan and review, and testable where possible.
- A statute that grants interest is a legal fact, not an obligation on the software.
- Early-payment discounts and fixed fees are undecided and need a path to the owner.

## Considered Options

1. The rule in the agent instructions only.
2. The rule in the agent instructions, this ADR and a guard test over chart templates and code names.
3. Interest as an optional per-country feature, off by default.

## Decision Outcome

Chosen option: **2. The agent instructions, this ADR and a guard test.** The test arrives in a second pull request; until then option 1 applies.

- ErpCore never creates, computes, prints, accrues or posts interest.
- No late-payment or default interest on an invoice, a payment or a balance, and no interest line on a document or PDF.
- No interest-bearing loan, credit or instalment plan, and no payment term that carries a rate or a surcharge.
- Chart-of-accounts templates carry no interest account or role.
- A statute that grants interest (such as Civil Code Art. 449) is recorded as a legal fact only; ErpCore does not apply it.
- Early-payment discounts, fixed fees and any other charge that could be interest in disguise are flagged in the plan and decided by the owner.
- "faiz" is refused in every sense, the percent sense included (owner, 2026-12-10); labels write "%" instead, for example "ƏDV 18%" or "Endirim (%)".
- The rule covers what ErpCore ships and generates, not accounts a company creates by hand.

The rule's text is the list above; the maintainers' agent instructions, which are not part of the public tree, repeat it.

### Consequences

- Good: a short, testable rule, and no interest feature enters by accident.
- Bad: features other ERPs have (late-payment interest on invoices, loan modules, interest postings) are not offered; a company that claims statutory interest does so outside the product.
- Bad: the AZ chart template omits the official interest accounts.

## Pros and Cons of the Options

### The rule in the agent instructions only

- Good: no code, in force at once.
- Bad: nothing fails when an interest account or type slips in; the check depends entirely on plans and reviews.

### Agent instructions, ADR and a guard test

- Good: the rule is recorded with its reasons, and the test trips on interest accounts, role keys and code names.
- Bad: the test is a tripwire, not a proof: synonyms and other languages pass, and an honest word (a tax penalty) needs an owner-reviewed allow-list entry.

### Interest as an optional per-country feature, off by default

- Good: matches what other ERPs offer and what statutes allow.
- Bad: contradicts the owner's rule; the code to create, compute and post interest would ship in ErpCore even if switched off.
