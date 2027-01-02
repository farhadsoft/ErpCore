using ErpCore.SharedKernel;

namespace ErpCore.Modules.Payments.Application;

/// <summary>One line of a saving: what the company already owed this supplier.</summary>
internal sealed record SupplierOpeningDebtLine(Guid SupplierId, decimal Amount);

/// <summary>An opening debt, or the row that takes one back, which carries the amount negative.</summary>
internal sealed record SupplierOpeningDebtView(
    Guid Id, Guid SupplierId, string SupplierName, DateOnly EntryDate, decimal Amount, string Currency, Guid? ReversesId, string Books);

/// <summary>An opening debt as the list shows it: <paramref name="Paid"/> is what the payments to the supplier have closed of it.</summary>
internal sealed record SupplierOpeningDebtListed(SupplierOpeningDebtView Debt, decimal Paid);

/// <summary>The answer to a saving: every row of it.</summary>
internal sealed record SupplierOpeningDebtsSaved(IReadOnlyList<SupplierOpeningDebtView> Rows);

/// <summary>What the company owed its suppliers on its start date.</summary>
internal interface ISupplierOpeningDebtService
{
    Task<Result<IReadOnlyList<SupplierOpeningDebtListed>>> ListAsync(CancellationToken cancellationToken);

    Task<Result<SupplierOpeningDebtsSaved>> RecordAsync(IReadOnlyList<SupplierOpeningDebtLine> lines, CancellationToken cancellationToken);

    /// <summary>The same saving for a file, with more suppliers; <paramref name="answer"/> makes what the retry key keeps and what is returned.</summary>
    Task<Result<T>> RecordFileAsync<T>(
        IReadOnlyList<SupplierOpeningDebtLine> lines, Func<SupplierOpeningDebtsSaved, T> answer, CancellationToken cancellationToken)
        where T : class;

    /// <summary>Whether the company can write these debts now, and with what: the rules a saving asks before its lines.</summary>
    Task<Result<OpeningDebtTerms>> TermsAsync(CancellationToken cancellationToken);

    /// <summary>What these suppliers were owed on the start date, of those that have it written.</summary>
    Task<IReadOnlyDictionary<Guid, decimal>> StandingAsync(IReadOnlyCollection<Guid> suppliers, CancellationToken cancellationToken);

    Task<Result<SupplierOpeningDebtView>> ReverseAsync(Guid id, string? reason, CancellationToken cancellationToken);
}
