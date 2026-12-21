# Plugin guide

Plugins extend ErpCore without touching its source: country packs, migration providers, AI model providers, industry templates and accounting hooks. Commercial ErpCore modules are built this way and live in a private repository. A plugin is a .NET assembly that implements interfaces from `ErpCore.Contracts` (namespace `ErpCore.Contracts.V1`) and nothing else from ErpCore. The boundary is explained in [ADR-0004](adr/0004-open-core-boundary.md).

The core runs normally with an empty plugins folder.

## Folder layout

One subfolder per plugin, named after the plugin, containing the plugin assembly with the same name and all its dependencies:

```
plugins/
└── acme-pl-compliance/
    ├── acme-pl-compliance.dll        # the entry assembly; the host looks for <folder>/<folder>.dll
    ├── acme-pl-compliance.deps.json  # lets the host's AssemblyDependencyResolver find dependencies
    └── Some.Other.Dependency.dll
```

- Docker: `./plugins` is mounted read-only at `/plugins` (see [self-hosting](self-hosting.md)). Setting `Plugins:Path` changes the folder; the Development settings point to the repository's `plugins/` folder.
- Each plugin loads into its own `AssemblyLoadContext`, so two plugins can ship different versions of the same dependency.
- A plugin that fails to load is logged and skipped. It does not stop the host.
- Plugin content is gitignored in this repository (`plugins/.gitkeep` only).

## Writing a plugin

1. Create a class library targeting `net10.0`, named like its plugin folder (`acme-pl-compliance` gives `acme-pl-compliance.dll`).
2. Reference `ErpCore.Contracts` (and `ErpCore.SharedKernel` transitively) and nothing else from ErpCore. Do not copy those assemblies into the plugin folder: the host supplies them (see below). There is no NuGet package yet: reference the `ErpCore.Contracts` project from a checkout of this repository.
3. Implement `IErpPlugin` in a class with a public parameterless constructor, and any of the other V1 contracts you provide.
4. Publish into `plugins/<name>/` with its dependencies.

### Contracts (V1)

| Interface | Members |
|---|---|
| `IErpPlugin` | `string Id`, `string Name`, `Version Version`, `Version RequiredContractsVersion`, `void Register(IServiceCollection, IConfiguration)` |
| `ICountryCompliancePack` | `string CountryCode` (ISO 3166-1 alpha-2), `Task<Result> ValidateInvoiceAsync(InvoiceDocument, CancellationToken)`, `Task<EInvoiceSubmissionResult> SubmitEInvoiceAsync(InvoiceDocument, CancellationToken)`, `IReadOnlyList<OfficialReportDescriptor> OfficialReports`, `Task<Stream> GenerateReportAsync(string reportId, ReportParameters, CancellationToken)` |
| `IAccountingExtension` | `string Id`, `Task OnJournalPostingAsync(JournalPostingContext, CancellationToken)` |
| `IMigrationProvider` | `string SourceSystemName`, `Task<MigrationAnalysis> AnalyzeAsync(Stream, CancellationToken)`, `Task<MigrationResult> ImportAsync(Stream, MigrationOptions, CancellationToken)` |
| `IAiModelProvider` | `string ProviderId`, `IChatClient CreateChatClient(IConfiguration)` |
| `IIndustryTemplateProvider` | `IReadOnlyList<IndustryTemplateDescriptor> Templates`, `Task<Stream> OpenTemplateAsync(string templateId, CancellationToken)` |
| `ILicenseValidator` | `LicenseValidationResult Validate(string? licenseKey)` |

Supporting records (`InvoiceDocument`, `EInvoiceSubmissionResult`, `OfficialReportDescriptor`, `ReportParameters`, `JournalPostingContext`, `MigrationAnalysis`, `MigrationOptions`, `MigrationResult`, `IndustryTemplateDescriptor`, `LicenseValidationResult`) are in the same namespace; read `src/Kernel/ErpCore.Contracts/V1/` for their fields. These are all the public types of `ErpCore.Contracts.V1`, together with the static class `ContractsVersion`. `Result` and `TenantId` come from `ErpCore.SharedKernel`; `IChatClient` from `Microsoft.Extensions.AI`.

`IErpPlugin.Register` is the one entry point the loader calls. It receives the host's `IServiceCollection` and configuration: register your contract implementations there.

What the core does with each contract today:

| Contract | Used by the core |
|---|---|
| `IAiModelProvider` | Yes. The AI module picks the provider whose `ProviderId` equals `Ai:Provider:Id` (case does not matter). `CreateChatClient` receives the `Ai:Provider` section, not the whole configuration. `Ai:Provider:Model` must be set, or the assistant stays off. The core disposes the client it gets. The built-in provider is `openai-compatible`. |
| `ILicenseValidator` | No. The core registers a "community" implementation (always valid, edition `community`, no features), and nothing calls it yet. |
| `ICountryCompliancePack`, `IAccountingExtension`, `IMigrationProvider`, `IIndustryTemplateProvider` | No. You can register them, but no core code calls them yet. |

### Minimal example

```csharp
using ErpCore.Contracts.V1;
using ErpCore.SharedKernel;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace Acme.PlCompliance;

public sealed class PlPlugin : IErpPlugin
{
    public string Id => "acme.pl-compliance";
    public string Name => "Acme Poland compliance pack";
    public Version Version => new(1, 0, 0);

    // Build against the contracts version you reference; the host compares it with its own.
    public Version RequiredContractsVersion => new(1, 0);

    public void Register(IServiceCollection services, IConfiguration configuration)
        => services.AddSingleton<ICountryCompliancePack, PlCompliancePack>();
}

internal sealed class PlCompliancePack : ICountryCompliancePack
{
    public string CountryCode => "PL";

    public IReadOnlyList<OfficialReportDescriptor> OfficialReports { get; } =
        [new("jpk-v7m", "JPK_V7M")];

    public Task<Result> ValidateInvoiceAsync(InvoiceDocument invoice, CancellationToken ct)
        => Task.FromResult(Result.Success());

    public Task<EInvoiceSubmissionResult> SubmitEInvoiceAsync(InvoiceDocument invoice, CancellationToken ct)
        => Task.FromResult(new EInvoiceSubmissionResult(Accepted: false, Reference: null));

    public Task<Stream> GenerateReportAsync(string reportId, ReportParameters parameters, CancellationToken ct)
        => Task.FromResult<Stream>(new MemoryStream());
}
```

The example compiles against the current contracts in a `net10.0` class library with implicit usings and nullable enabled. Nothing calls `PlCompliancePack` yet (see the table above).

## Contract version rule

`ContractsVersion.Current` is the version the host implements (`1.0` today). The loader rejects a plugin unless both hold:

- `RequiredContractsVersion.Major == ContractsVersion.Current.Major`, and
- `RequiredContractsVersion <= ContractsVersion.Current`.

Give `RequiredContractsVersion` two parts, `new(1, 0)`. .NET treats `1.0.0` as newer than `1.0`, so the loader would reject it.

A rejected plugin is logged: `Plugin {Id} requires contracts {Required}, host provides {Current}`. A loaded plugin is logged: `Loaded plugin {Id} {Version}`.

From 1.0 on, contracts only change compatibly within a major version: existing interfaces and records do not change shape, new capabilities arrive as new types. A breaking change creates a new namespace `ErpCore.Contracts.V2` (architecture rule 10, `ContractsVersioningTests`) and raises the major version; plugins built for V1 then need a rebuild. Before 1.0 the contracts may change in place ([ADR-0006](adr/0006-contracts-unstable-until-1-0.md)): rebuild against each pre-1.0 release, because `ContractsVersion.Current` stays `1.0` and the loader cannot tell. Changes to `ErpCore.Contracts` need human review.

## AssemblyLoadContext sharing

Each plugin gets a `PluginLoadContext` with an `AssemblyDependencyResolver` pointing at its folder. Resolution for these assemblies returns `null`, so they come from the host's default context:

- `ErpCore.Contracts` and `ErpCore.SharedKernel`: types must be identical in the host and the plugin. If the plugin loaded its own copy, `plugin is IErpPlugin` would be false and `Result`, `TenantId` and the contract records would not match across the boundary.
- `Microsoft.Extensions.*` (DI, configuration, logging, AI abstractions): `IServiceCollection`, `IConfiguration` and `IChatClient` cross the boundary, so these types must be shared for the same reason.
- `System.*`.

The match is by the start of the assembly name. Other dependencies load from the plugin folder. Consequences: copies of the assemblies above in the plugin folder are ignored. A package with such a name that the host does not have will not resolve, even if you ship it. Keep the `Microsoft.Extensions.*` versions you compile against compatible with the host's. Plugins are not collectible: they cannot be unloaded without restarting the host.

Plugins run in the host process with full trust. Install only plugins you trust.

## Licensing

A plugin that interacts with ErpCore only through `ErpCore.Contracts` (and the `ErpCore.SharedKernel` types they expose) may be licensed under any license, under the additional permission and conditions in [LICENSE-EXCEPTION.md](../LICENSE-EXCEPTION.md). A plugin that references module implementations, `ErpCore.Infrastructure` or other internals, or reads or writes ErpCore database schemas directly, is a modified version and falls under the AGPLv3 ([LICENSE](../LICENSE)). Contributions to the core need the [CLA](../CLA.md).
