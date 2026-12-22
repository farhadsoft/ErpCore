# AI configuration assistant

The assistant turns a plain request into a proposed change to **one** entity's Studio settings. An example: "I need VIN and compatible-model fields for a car parts shop". You read the change and apply it yourself. It never writes code. It never applies anything.

It is **off** until the operator configures a model provider. Design: [ADR-0008](adr/0008-ai-configuration-assistant.md).

## What it does

It can propose these changes, and no others (`ToolVocabulary.cs`):

- add a custom field;
- change a custom field, or archive it;
- change a built-in field's label, visibility, filtering or sorting;
- change the entity's label;
- change the field order;
- change the form layout.

It cannot remove a field, read records, create an entity, or write rules, workflows or reports.

The server checks every proposal before you see it (`PatchCompiler.cs`, `PatchVerifier.cs`):

- at most 25 operations;
- a field that looks like personal data is marked personal, with a warning;
- interest-related names, labels and options are refused ([ADR-0007](adr/0007-no-riba.md));
- the same checks as the Studio preview must pass.

### How to use it in the UI

1. Sign in as Admin. The permission is `metadata.definitions.manage`, and only Admin has it among the starter roles.
2. Open **Settings > Studio** and choose the entity.
3. In **Ask AI**, write what should change. Do not paste customer data.
4. Press **Ask**.
5. Read the answer, the warnings and the preview.
6. Press **Apply change**. Nothing is saved before this.

Expected result: the new fields are on the entity, and the version history has one more version. You can roll it back there.

If no provider is configured, the panel is switched off and says so (`AskAiPanel.tsx`).

The API is described in the [API appendix](user/en/api-appendix.md#ai-configuration-proposals-apiai).

## What leaves the server

For everything else the installation can send to third parties, see [What leaves the installation](self-hosting.md#what-leaves-the-installation).

Only metadata and the masked instruction go to the provider (`PromptBuilder.cs`):

- the fixed system prompt and the list of tools;
- the entity's name, its current definition and your Studio changes to it;
- the names and labels of the other entities;
- your interface language;
- your instruction, after masking;
- in later steps of the same request, the model's own answers and the server's replies to them.

Records are **not** sent. Neither are user names, company names, IDs or tokens as such.

**Masking covers the instruction only** (`InstructionMasker.cs`). It replaces e-mail addresses, phone numbers, IBAN-like codes, URLs that contain a password, and runs of nine or more digits. It does not recognise people's names or postal addresses. It can miss unusual formats. Field labels and options are sent as they are written, so do not put personal data in them.

**The provider may be in another country.** The operator chooses it. The position on cross-border data transfer under Azerbaijani and Ukrainian law has **not** been checked. Read the provider's terms on data retention before you use it.

ErpCore stores no instruction and no answer. The log has one summary line per request that reaches the model: entity, outcome, counts, time, token counts, provider and model. It has no instruction or answer text.

## Limits

| Limit | Default | Setting |
|---|---|---|
| Instruction length | 2,000 characters | `Ai__Limits__MaxInstructionLength` |
| Model calls per request | 4 | `Ai__Limits__MaxRoundTrips` |
| Output tokens per model call | 4,000 | `Ai__Limits__MaxOutputTokens` |
| Time for one request, all calls together | 60 s | `Ai__Limits__TimeoutSeconds` |
| Requests per user, rolling hour | 10 | `Ai__Limits__ProposalsPerUserPerHour` |
| Requests per company, rolling day | 60 | `Ai__Limits__ProposalsPerCompanyPerDay` |
| Requests for all companies together, rolling day | 500 | `Ai__Limits__ProposalsPerInstancePerDay` |

Fixed limits: one request at a time per user, 25 operations per proposal, a 16 kB request body. One model call also has a fixed 60 s timeout and is never retried (`OpenAiCompatibleTransport.cs`).

Every value in the table must be greater than 0, or the app does not start.

The counters live in memory, in each app instance. See [self-hosting](self-hosting.md#ai-assistant-limits). An accepted request counts even when it then fails.

These limits bound the number of requests, not the cost. There is no token or money budget.

## Configuration

ErpCore ships one provider, `openai-compatible`: any server with the OpenAI chat completions API **and tool calls**. A plugin can add others (`IAiModelProvider`). All four settings are needed.

| Environment variable | Meaning |
|---|---|
| `Ai__Provider__Id` | `openai-compatible` |
| `Ai__Provider__Endpoint` | the API base URL, `http` or `https`; the app calls `<endpoint>/chat/completions` |
| `Ai__Provider__Model` | the model name the server knows |
| `Ai__Provider__ApiKey` | the key; required even when the server ignores it |

Rules:

- Put the key in an environment variable or a secret store. Never put it in a committed file.
- One provider serves every company on the instance. A key per company is Phase 6.2.
- `deploy/docker-compose.yml` does **not** pass these variables to the app. Add them to the app's `environment`, as below.
- Use `https`. The key goes in the `Authorization: Bearer` header of every call (`OpenAiCompatibleProvider.cs`). Over plain `http` the key and the prompt cross the network unencrypted. The app still makes the call; it only logs a warning, and only when the host is not a loopback address such as `localhost` or `127.0.0.1` (`InstanceChatClientSource.cs`).
- Redirects are not followed. Set the final URL.
- If a setting is missing or malformed, the assistant stays off and the log says why. With no `Id` at all there is no log line.

`GET /api/ai/status` shows `configured`, the provider, the model and the limits, never the key. `configured: true` means the settings are complete. It does not test the connection: a wrong key, model or host leaves the assistant on, and each request then answers `502`.

## Example: a local Ollama

With a model on your own machine, the metadata and the instruction stay on that machine.

This example has **not** been run against a live Ollama. `llama3.1` is an example name. Check that the model you choose handles tool calls.

1. Install Ollama and pull a model that supports tool calls, for example `ollama pull llama3.1`.
2. Create `deploy/docker-compose.ai.yml`:

   ```yaml
   services:
     erpcore-app:
       environment:
         Ai__Provider__Id: openai-compatible
         Ai__Provider__Endpoint: http://host.docker.internal:11434/v1
         Ai__Provider__Model: llama3.1
         Ai__Provider__ApiKey: ollama   # any non-empty text; Ollama ignores it
       extra_hosts:
         - "host.docker.internal:host-gateway"
   ```

3. Start with both files:

   ```sh
   docker compose -f deploy/docker-compose.yml -f deploy/docker-compose.ai.yml --env-file .env up --build
   ```

4. Sign in as Admin and open **Settings > Studio**. The **Ask AI** panel is switched on.

The app warns in the log about plain `http`, because `host.docker.internal` is not a loopback address. On Linux, Ollama must listen on an address the container can reach. This was not tested. Do not open that port to the network.

If you run the app outside Docker, use `http://localhost:11434/v1`.

A local model can be slow. One call that takes more than 60 s fails, and the whole request (all calls together) also has 60 s by default (`Ai__Limits__TimeoutSeconds`).

`deploy/docker-compose.ai.yml` is not git-ignored. Keep only non-secret values in it. For a hosted provider, take the key from `.env` (which is git-ignored) instead of writing it in the file:

```yaml
services:
  erpcore-app:
    environment:
      Ai__Provider__Id: openai-compatible
      Ai__Provider__Endpoint: https://api.example.com/v1
      Ai__Provider__Model: your-model
      Ai__Provider__ApiKey: ${AI_API_KEY}
```

with `AI_API_KEY=...` in `.env`, and the same `--env-file .env` start command.

## Errors

| Answer | Meaning |
|---|---|
| `409 ai.not_configured` | no provider is configured |
| `429 ai.rate_limited` | a limit was reached; `Retry-After` says how long to wait |
| `422 ai.proposal_rejected` | the model's proposal failed the checks, or it did not finish in 4 calls |
| `502 ai.provider_unavailable` | the provider did not answer, or answered with an error |

For `502`, the log holds the error type and the HTTP status only.

## Key ring note for Phase 6.2

Today ErpCore does not store a provider key. It only reads it from the configuration.

Phase 6.2 plans to store each company's key, encrypted with ASP.NET Data Protection ([ADR-0008](adr/0008-ai-configuration-assistant.md)). It is not built. Before you rely on it, know how the key ring is kept today ([Session keys](self-hosting.md#session-keys)):

- The ring is in `identity.data_protection_keys`, or in `DataProtection:KeysPath`.
- The app configures no extra encryption of the ring itself (`IdentityModule.cs`). With the default, a database backup would hold both the ring and the encrypted keys. Protect backups.
- If you lose the ring, stored keys cannot be decrypted. Companies would have to enter them again.
