using ErpCore.SharedKernel;

namespace ErpCore.Modules.Payments.Application;

/// <summary>One old debt as it is typed.</summary>
internal sealed record OpeningDebtLine(Guid CustomerId, string? Number, string? DocumentDate, decimal Amount, string? DueDate = null);

/// <summary>One old debt that stands, or the row just written; the row that takes a debt back has a negative amount.</summary>
internal sealed record OpeningDebtView(
    Guid Id,
    Guid CustomerId,
    string CustomerName,
    string Number,
    DateOnly DocumentDate,
    DateOnly? DueDate,
    DateOnly EntryDate,
    decimal Amount,
    decimal Paid,
    decimal Remaining,
    string Currency,
    Guid? ReversesId,
    string Books);

/// <summary>What one saving wrote, in the order it was typed.</summary>
internal sealed record OpeningDebtsSaved(IReadOnlyList<OpeningDebtView> Rows);

/// <summary>The start date the debts are booked on, the company's currency and its country.</summary>
internal sealed record OpeningDebtTerms(DateOnly Start, Currency Currency, string Country);

/// <summary>One old debt that is written and not taken back.</summary>
internal sealed record StandingOldDebt(Guid CustomerId, string Number, decimal Amount);

/// <summary>
/// The debts customers had before the company started to keep its books here. They are typed in batches, all or none; a wrong one is
/// taken back and typed again.
/// </summary>
internal interface IOpeningDebtService
{
    /// <summary>Every debt that is not taken back, of one customer or of all.</summary>
    Task<Result<IReadOnlyList<OpeningDebtView>>> ListAsync(Guid? customerId, CancellationToken cancellationToken);

    Task<Result<OpeningDebtsSaved>> RecordAsync(IReadOnlyList<OpeningDebtLine> lines, CancellationToken cancellationToken);

    /// <summary>
    /// The same saving for the rows of a file: more of them, and no customer ends with both one total and separate documents.
    /// <paramref name="answer"/> makes what the retry key keeps, and what is returned.
    /// </summary>
    Task<Result<T>> RecordFileAsync<T>(
        IReadOnlyList<OpeningDebtLine> lines, Func<OpeningDebtsSaved, T> answer, CancellationToken cancellationToken)
        where T : class;

    /// <summary>Whether the company can write old debts now, and with what: the rules a saving asks before its lines.</summary>
    Task<Result<OpeningDebtTerms>> TermsAsync(CancellationToken cancellationToken);

    /// <summary>The debts of these customers that are not taken back.</summary>
    Task<IReadOnlyList<StandingOldDebt>> StandingAsync(IReadOnlyCollection<Guid> customers, CancellationToken cancellationToken);

    Task<Result<OpeningDebtView>> ReverseAsync(Guid id, string? reason, CancellationToken cancellationToken);
}
