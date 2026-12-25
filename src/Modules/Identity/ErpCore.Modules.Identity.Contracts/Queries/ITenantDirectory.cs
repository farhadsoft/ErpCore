using ErpCore.SharedKernel;

namespace ErpCore.Modules.Identity.Contracts;

/// <summary>
/// Every company of this installation, ids only. For work the app does on its own over all companies, at start or in the background,
/// never for a request: an architecture test names the only code that may use it.
/// </summary>
public interface ITenantDirectory
{
    Task<IReadOnlyList<TenantId>> ListAsync(CancellationToken cancellationToken);
}
