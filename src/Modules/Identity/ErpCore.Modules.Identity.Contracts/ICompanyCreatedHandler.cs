using ErpCore.SharedKernel;

namespace ErpCore.Modules.Identity.Contracts;

/// <summary>
/// Something a module sets up for a new company. Called once by sign-up after the company is committed, outside its transaction. The
/// caller's own company is still the current one (or none is), so the handler sets the new company itself, in a scope of its own. A
/// failure is logged and does not fail the sign-up, so the handler's work must also be repaired another way, for example at start.
/// </summary>
public interface ICompanyCreatedHandler
{
    Task HandleAsync(TenantId company, CancellationToken cancellationToken);
}
