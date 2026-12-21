using ErpCore.SharedKernel;

namespace ErpCore.Modules.Identity.Application;

/// <summary>
/// The current company's display format (ADR-0012): how its screens print numbers, money and dates. Null means "follow each
/// user's language", which is what a company that never saved one gets. The company is always the token's, never the request's.
/// </summary>
internal interface IDisplayFormat
{
    /// <summary>The saved format as canonical JSON, or a null value when the company saved none.</summary>
    Task<Result<string?>> GetAsync(CancellationToken cancellationToken);

    /// <summary>
    /// Checks the raw request body (<c>{ "format": {...} | null }</c>, at most <see cref="MaxBodyBytes"/>) against the closed choices,
    /// then saves the snapshot, or clears it on null, in the same transaction as its audit event.
    /// </summary>
    Task<Result> SetAsync(ReadOnlyMemory<byte> body, CancellationToken cancellationToken);

    /// <summary>The largest body accepted: a full snapshot is about 250 bytes.</summary>
    public const int MaxBodyBytes = 1024;
}
