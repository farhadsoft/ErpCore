using ErpCore.SharedKernel;

namespace ErpCore.Modules.Ledger.Contracts;

/// <summary>
/// Whether the current company's chart of accounts can take what it owed a supplier before it started here. Asked before the debt is
/// recorded, for the reason <see cref="IOpeningDebtReadiness"/> gives. Read-only.
/// </summary>
public interface ISupplierOpeningReadiness
{
    /// <summary>
    /// Success, or why the entry cannot be posted: <c>ledger.role_unmapped</c> (no <c>grni</c> role, or no account for the opening
    /// balances and none the country's template could add) or <c>ledger.account_unknown</c> (a role maps to an inactive account).
    /// </summary>
    Task<Result> CheckAsync(CancellationToken cancellationToken);
}
