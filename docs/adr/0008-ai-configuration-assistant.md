# ADR-0008: The AI configuration assistant proposes overlay patches through typed tools

- Status: accepted
- Deciders: ErpCore maintainers (owner approval of 2026-12-10, GH #179)

## Context and Problem Statement

ROADMAP Phase 6.1 asks for an assistant that turns a plain-language request ("I need VIN and compatible-model fields for a car parts shop") into a change the admin approves. [ADR-0003](0003-metadata-driven-ai-metadata-only.md) already decided that AI produces metadata only, never code. It did not decide how a model is allowed to express a change, what it may see, where its key comes from, or how much it may be used.

The Studio (ROADMAP 3.2 and 3.5) already gives a company a safe write path for its overlay: a JSON Patch checked by `PatchGuard`, `MetadataLimits` and schema validation, a preview with a diff, an Apply that sends the version it read, append-only versions and rollback. The Ai module today has a fake assistant, a patch applier and no way to read an overlay *(the state when this ADR was written; PRs #185, #190 and #214 replaced all three — the reader and previewer contracts, the compiler and verifier, and the real `ConfigurationAssistant`, with the fake and the applier deleted)*. A model's output is untrusted, the admin's instruction and every existing label are untrusted, and a provider key is a secret that must never reach a log, an error or a response.

## Decision Drivers

- The model is never trusted: safety must not depend on it following its prompt.
- A human approves every change through the Studio's existing preview and Apply; nothing is applied automatically.
- The model sees configuration, never business records or other companies' data.
- The provider is replaceable (open-core boundary, [ADR-0004](0004-open-core-boundary.md)) and a later phase moves keys to each company (bring your own key).
- Use is bounded per user and per company, because each call costs money.
- No interest of any kind (ADR-0007, GH #176).

## Considered Options

1. The model writes a raw JSON Patch, which is validated before it is shown.
2. The model may only call a short list of typed tools; our code compiles the calls into a patch, checks it with the Studio's own guard and returns it as a proposal.
3. The model edits the overlay directly through the Metadata API with an auto-apply switch.

## Decision Outcome

Chosen option: **2. Typed tools as the only vocabulary; code builds and checks the patch; the admin applies it in Studio.**

- **Tools are the only vocabulary.** `add_custom_field`, `change_custom_field`, `configure_base_field`, `set_entity_label`, `set_field_order` and `set_form_layout`. No tool removes anything, touches `source`, takes a raw path or value, reads records, calls a URL or runs code. A compiler in plain code resolves names to indexes, refuses unknown or colliding names and parameters, caps a proposal at 25 operations, marks personal-looking fields `personal: true` with a warning, and refuses interest terms (the GH #176 list, every Azerbaijani "faiz" form included, the bare word too: no percent exemption, owner 2026-12-10; labels write "(%)", as in "Endirim (%)").
- **No AI write path.** The Ai module reads definitions and previews patches through two additive `Metadata.Contracts` interfaces (a reader and a previewer) and has no apply call. The previewer runs the Studio's `PatchGuard`, `MetadataLimits` and schema validation and writes nothing. Apply is the Studio's existing locked append with the version the admin read; history and rollback are unchanged.
- **Stateless proposals.** Nothing is stored in 6.1: no prompt, no answer, no table, no migration. AI origin appears only in a log line with entity name, counts, latency, token counts and provider and model ids, never text.
- **What the model receives.** A fixed, versioned, snapshot-tested system prompt, the entity's effective definition and active overlay, the names and labels of other entities, the tool schemas and the admin's instruction after masking (e-mail addresses, phone numbers, IBAN-like codes, URLs with credentials and long digit runs are replaced). Never records, other companies' data, user or company names, ids, tax ids or tokens.
- **Provider seam.** One internal seam returns a chat client (`IChatClient`, `Microsoft.Extensions.AI`) or nothing. 6.1 reads it from the instance's `Ai:Provider` section and resolves the existing `IAiModelProvider` from `ErpCore.Contracts.V1` by id. Core ships one provider, `openai-compatible` (OpenAI, Azure OpenAI or a local server with the same API); others arrive as plugins. No provider configured means the feature is off; the fake assistant never answers in production.
- **Key handling.** The key comes only from user-secrets or an environment variable, lives in a redacting wrapper, and never appears in a log, an exception message, a problem detail or the status response. Provider errors are logged as type and status only. The provider client makes one attempt with a 60-second timeout and no retry, so a long completion is not cut off or billed twice.
- **Limits.** Permission `metadata.definitions.manage`. Per user 10 proposals per rolling hour and one in flight; per company 60 per rolling day; instruction 2,000 characters; at most four model round-trips, 25 operations, 4,000 output tokens and 60 seconds; temperature 0. Configured in `Ai:Limits` and counted in memory per instance, so a second instance doubles the allowance.
- **Hand-over to 6.2.** Phase 6.2 puts a per-company source in front of the same seam: the company's key encrypted with Data Protection under a per-company purpose, write-only through the API, shown only as its last four characters, decrypted per request into the configuration handed to the same `IAiModelProvider.CreateChatClient`. `ErpCore.Contracts.V1` does not change. A company-supplied endpoint URL is an SSRF risk that 6.2 must close. A separate `ai.configure` permission also arrives with 6.2.
- **Contracts.** `IConfigurationAssistant` in `Ai.Contracts` changes in place to take a request and return `Result<MetadataPatchProposal>` with a base version and warnings, as [ADR-0006](0006-contracts-unstable-until-1-0.md) allows before 1.0.

### Consequences

- Good: an injected or confused model can at most propose allowed overlay operations, which code re-checks and a human approves on a rendered diff.
- Good: no new write path, table or migration; the Studio's history and rollback cover AI-made changes too.
- Good: the provider and, later, the key source are swappable without touching the public contracts.
- Bad: the assistant cannot create entities, rules, workflows or reports (out of scope for 6.1).
- Bad: masking is best effort; a customer value pasted into the instruction in an unusual format can still reach the provider, so the panel tells the admin not to paste customer data.
- Bad: in-memory limits are per instance (they reset on restart and are not shared across replicas; see [self-hosting](../self-hosting.md#ai-assistant-limits)), and AI origin is not recorded on the overlay version.
- Bad: a foreign provider receives metadata and the masked instruction; that is the operator's and company's choice, and the cross-border position in Azerbaijan and Ukraine is not yet checked.

## Pros and Cons of the Options

### The model writes a raw JSON Patch

- Good: no tool layer to maintain; the model can express any guard-allowed change.
- Bad: the model chooses paths and indexes itself, so pointer tricks, wrong indexes and `source` edits rely on validation alone, and error messages are harder to feed back.

### Typed tools, compiled and checked by code

- Good: a small, testable vocabulary; fail-safe rules (personal data, interest, caps) live in code, not in the prompt.
- Bad: every new kind of change needs a new tool and compiler case.

### Direct edits with auto-apply

- Good: fewest steps for the admin.
- Bad: gives the model a write path, removes the human approval and contradicts ADR-0003.
