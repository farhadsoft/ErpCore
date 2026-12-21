# ADR-0004: Open-core boundary

- Status: accepted
- Deciders: ErpCore maintainers

## Context and Problem Statement

ErpCore must be genuinely open source and self-hostable, while the project needs a sustainable business: managed hosting (erpcore.cloud), country packs (e-invoicing, official reports), managed AI, a 1C migrator and licensing. We need a licence and a technical boundary that keeps the core open, discourages closed forks of the core, and still lets commercial and third-party extensions be proprietary.

## Decision Drivers

- The core, including its multi-tenant and accounting logic, stays open and usable by anyone.
- A competitor must not be able to offer a closed hosted fork of the core (network use counts).
- Commercial modules must be able to use a different licence.
- The plugin surface must be stable, explicit and small.
- The project owner needs the right to relicense contributions for commercial editions.

## Considered Options

1. Permissive licence (MIT or Apache-2.0) for everything.
2. AGPLv3 for the core with an additional permission (section 7) for plugins that use only the public contracts; commercial modules in a private repository.
3. Source-available licence (BSL or similar).
4. Fully closed commercial product.

## Decision Outcome

Chosen option: **2, AGPLv3 + plugin exception, public versioned contracts, commercial modules in a private repository, contributions under a CLA.**

- **Licence:** [LICENSE](../../LICENSE) (AGPLv3). [LICENSE-EXCEPTION.md](../../LICENSE-EXCEPTION.md) grants an additional permission under section 7: a plugin that interacts with ErpCore only through `ErpCore.Contracts` (and the `ErpCore.SharedKernel` types they expose) may use any licence.
- **Boundary:** `ErpCore.Contracts` is the only plugin surface. It is public, versioned (`ErpCore.Contracts.V1`, rule 10), contains interfaces and small records only, and is loaded into plugins through a shared `AssemblyLoadContext` ([plugin guide](../plugin-guide.md)). Plugins are rejected when the major contracts version differs or is newer than the host's.
- **What stays in the core:** the 14 modules, tenancy, ledger, numbering, metadata and the Studio, REST/OpenAPI, the web app, self-hosting, a no-op "community" `ILicenseValidator`, BYOK AI through `IChatClient`.
- **What is commercial (separate private repo, not in this repository):** country packs (`ICountryCompliancePack`), managed AI, the 1C migrator (`IMigrationProvider`), licensing, managed hosting at erpcore.cloud. They implement the public contracts and load from `/plugins`.
- **CLA:** every contributor signs the [CLA](../../CLA.md). Status 2026-12-18: signing is not open and no signing bot exists yet; see CLA.md. It lets the project owner distribute contributions under the AGPLv3 with the exception and under commercial licences, while contributors keep their copyright. The CLA names Farhad Mammadov as the project owner.
- **Enforcement:** modules cannot see each other's internals (rules 1 to 4), and plugins cannot see module internals by licence and by loader design; the `ErpCore.Contracts` tests pin the versioned namespace.

### Consequences

- Good: network-copyleft keeps hosted forks of the core open; the exception keeps commercial plugins possible.
- Good: a small, versioned contracts assembly is a manageable compatibility promise.
- Good: self-hosters get a complete core, with no feature locked behind the cloud except country packs, managed AI and the 1C migrator.
- Bad: AGPLv3 deters some companies, and the exception has not been reviewed by a lawyer.
- Bad: the CLA adds friction to contributions.
- Bad: the contracts must stay backward compatible within a major version, which slows changes to the plugin surface; changes there require human review.
- Bad: country-specific compliance is not in the open core, so open-source users in those countries need to write or buy a pack.

## Pros and Cons of the Options

### Permissive licence

- Good: maximum adoption.
- Bad: nothing stops a hosted closed fork of the core.

### AGPLv3 + plugin exception

- Good and bad: see consequences above.

### Source-available

- Good: protects hosting revenue.
- Bad: not open source; conflicts with the project goals and community expectations.

### Fully closed

- Good: full control.
- Bad: no community, no self-hosting trust.
