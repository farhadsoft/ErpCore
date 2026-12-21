using ErpCore.SharedKernel;

namespace ErpCore.Contracts.V1;

public sealed record MigrationAnalysis(IReadOnlyList<string> DetectedEntities);

public sealed record MigrationOptions(TenantId TenantId);

public sealed record MigrationResult(bool Succeeded, int ImportedRecords);

/// <summary>Imports data from another system (for example 1C) into a tenant.</summary>
public interface IMigrationProvider
{
    string SourceSystemName { get; }

    Task<MigrationAnalysis> AnalyzeAsync(Stream source, CancellationToken cancellationToken);

    Task<MigrationResult> ImportAsync(Stream source, MigrationOptions options, CancellationToken cancellationToken);
}
