# ADR-0003: Metadata-driven configuration; AI generates metadata only

- Status: accepted
- Deciders: ErpCore maintainers

## Context and Problem Statement

Small businesses in different countries and industries need different fields, forms, rules and charts of accounts. Forking code per customer does not scale, and an AI assistant that edits code in a running ERP is a security and correctness risk (a generated bug in posting logic corrupts accounting data). We need customisation that is safe to apply, reviewable and reversible, and that an LLM can drive without being trusted.

## Decision Drivers

- Customer-specific configuration without recompiling or redeploying.
- AI assistance with bring-your-own-key, provider-agnostic.
- Anything an LLM proposes must be machine-validated before it takes effect.
- Accounting integrity: no floating-point money, no generated executable logic near the ledger.
- The same definitions must drive the backend, the API and the web renderer.

## Considered Options

1. Hand-written code per entity and form; customisation by forking or plugins only.
2. Metadata-driven: entities, fields, forms and rules are JSON documents validated by JSON Schema; AI may only propose changes to those documents.
3. Metadata-driven plus AI-generated code or scripts for custom logic.

## Decision Outcome

Chosen option: **2, metadata-driven; AI generates metadata only.**

- Definitions are JSON (stored as JSONB) validated against schemas in `schemas/` (`entity-definition`, `rule-definition`, `chart-of-accounts`, `industry-template`), JSON Schema 2020-12. The entity schema allows field types `string`, `text`, `number`, `money`, `date`, `boolean`, `reference`, `enum`; there is no `float` or `double`, which keeps rule 5 intact at the metadata level.
- The web app renders forms from the definitions (plain JSX, no form library).
- The `Ai` module exposes `IConfigurationAssistant.ProposeAsync(instruction, currentDefinition, ct)`, which returns a `MetadataPatchProposal` (a JSON Patch plus rationale). The model is reached through `Microsoft.Extensions.AI` (`IChatClient`, BYOK; providers can be supplied by plugins through `IAiModelProvider`).
- A proposed patch is applied to a copy, the result is validated against the schema through `IMetadataValidator` (in `Metadata.Contracts`), and only a valid result is accepted. An invalid patch is rejected and the original definition is untouched.
- AI never generates, compiles or executes code. Rules are data (`trigger → condition → action` in the `Rules` module's JSON format), not scripts.
- The scaffold ships a fake assistant (always proposes adding a `phone` field). The real `IChatClient`-backed assistant is out of scope of the scaffold. *Superseded 2026-12-11:* PR #214 deleted `FakeConfigurationAssistant` and `MetadataPatchApplier` and shipped the real `ConfigurationAssistant`, which only proposes a verified patch; no provider is configured by default, so an unconfigured deployment answers `ai.not_configured` and no fake answers in production. See [ADR-0008](0008-ai-configuration-assistant.md).

### Consequences

- Good: AI output has a small, checkable surface; failures are rejected rather than executed.
- Good: configuration is data, so it can be diffed, versioned, exported and shipped as industry templates.
- Good: one definition serves API, validation and UI.
- Bad: logic that does not fit the rule format requires a plugin (compiled code written by a human), not a prompt.
- Bad: schema validation proves shape, not meaning; a valid patch can still be a poor business decision, so applying AI changes should go through user confirmation in the Studio UI (not built in the scaffold).
- Bad: the metadata formats become a compatibility surface that needs versioning (`schemas/`).

## Pros and Cons of the Options

### Hand-written per customer

- Good: full control, simplest runtime.
- Bad: cost per customer; no path for non-developers.

### Metadata-driven, AI metadata only

- Good and bad: see consequences above.

### AI-generated code

- Good: unlimited flexibility.
- Bad: unreviewable behaviour change in an accounting system; sandboxing and supply-chain risk; conflicts with the reviewed-contracts model of the plugin boundary.
