using ErpCore.SharedKernel;

namespace ErpCore.Modules.Ledger.Contracts;

/// <summary>
/// Whether the current company's chart of accounts can take an opening stock entry, asked before the stock is posted: the ledger posts
/// from an event, after the fact, so a chart it already knows it cannot use is better refused than left as a failed posting. Read-only.
/// </summary>
public interface IOpeningStockReadiness
{
    /// <summary>
    /// Success, or why the entry cannot be posted: <c>ledger.role_unmapped</c> (the chart has no <c>inventory</c> role, or its
    /// opening-balance account's code is already used for something else) or <c>ledger.account_unknown</c> (a role the entry needs maps
    /// to an inactive account). Until the company has a journal entry, the chart is judged with the template merged in, as its first
    /// posting will leave it.
    /// </summary>
    Task<Result> CheckAsync(CancellationToken cancellationToken);
}
