# ADR-0006: Contracts are unstable until 1.0

- Status: accepted
- Deciders: ErpCore maintainers

## Context and Problem Statement

Architecture rule 10 says `ErpCore.Contracts` is versioned (`ErpCore.Contracts.V1`) and that a breaking change needs a new version namespace. That promise protects plugin authors who build against a released host. ErpCore has no 1.0 release: nothing outside this repository and the maintainers' private repository builds against the contracts yet. The module `.Contracts` projects (`ErpCore.Modules.<M>.Contracts`) are public too, but their only consumers are other modules in this repository, and they have no version namespace.

Applied literally before 1.0, the rule turns every correction into a `V2` namespace with a dead `V1` beside it. Ignored quietly, it makes a breaking change look like any other edit. The first correction to hit this was `INumberSeriesService.NextAsync`: it threw `InvalidOperationException("numbering.series_not_found")` for a missing series, while the [code conventions](../conventions/code.md) reserve exceptions for bugs and infrastructure faults and want `Result` for expected failures.

## Decision Drivers

- A public contract that breaks the error convention should be fixed while fixing is cheap.
- Plugin authors need a compatibility promise they can build against ([ADR-0004](0004-open-core-boundary.md)), but only once there is a release to build against.
- A breaking change to a contract stays a human-review change either way.

## Considered Options

1. Version from the first commit: every breaking change adds a `V<n>` namespace.
2. Unstable until 1.0: breaking changes are made in place; from 1.0 on, each one needs a new version namespace.
3. Never version: plugins build against whatever is current.

## Decision Outcome

Chosen option: **2. Contracts are unstable until 1.0; after 1.0 breaking changes need a new version namespace.**

- Before 1.0, `ErpCore.Contracts.V1` and the module `.Contracts` projects change in place. A breaking change migrates every caller, test and document in the same commit, says so in its message, and still needs human review.
- From 1.0 on, rule 10 applies as written: a breaking change adds `V<n+1>` beside the old namespace. The module `.Contracts` projects have no version namespace today; adding one is part of the 1.0 work.
- The first change made under this decision: `INumberSeriesService.NextAsync` returns `Result<string>`, and a missing series is the error `numbering.series_not_found`.

### Consequences

- Good: contracts can be corrected while there are no external consumers, without leaving dead versions behind.
- Good: the compatibility promise starts at a release, where plugin authors can hold the project to it.
- Bad: a plugin built against an earlier pre-1.0 build can break against a later one, and `ContractsVersion.Current` stays 1.0, so the plugin loader does not notice. Plugin authors rebuild against each pre-1.0 release.
- Bad: "1.0" needs a release process that does not exist yet.

## Pros and Cons of the Options

### Version from the first commit

- Good: the promise is in force from the start.
- Bad: dead `V1` types and double migrations for every caller, with no external consumer to protect.

### Unstable until 1.0

- Good and bad: see consequences above.

### Never version

- Good: no ceremony.
- Bad: plugin authors get no promise at all; contradicts the open-core boundary in ADR-0004.
