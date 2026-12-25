using ErpCore.SharedKernel;

namespace ErpCore.Modules.Ledger.Contracts;

/// <summary>
/// Whether the current company's chart of accounts has an account for customer advances, asked before the money is recorded: the ledger
/// posts from an event, after the fact, so a chart it already knows it cannot use is better refused than left as a failed posting.
/// Read-only.
/// </summary>
public interface ICustomerAdvanceReadiness
{
    /// <summary>
    /// Success, or why an advance cannot be posted: <c>ledger.role_unmapped</c> (no account is mapped to <c>customer_advances</c> and the
    /// ledger cannot add the template's: the template has none, or its code is already the company's own account) or
    /// <c>ledger.account_unknown</c> (the role maps to an inactive account). The other accounts of the entry are not checked. Until the
    /// company has a journal entry, the chart is judged with the template merged in, as its first posting will leave it.
    /// </summary>
    Task<Result> CheckAsync(CancellationToken cancellationToken);
}
