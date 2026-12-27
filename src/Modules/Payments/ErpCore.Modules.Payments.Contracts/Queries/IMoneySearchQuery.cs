namespace ErpCore.Modules.Payments.Contracts;

/// <summary>
/// The rows of money paid out or moved that the global search finds by number. Each method shows what its list shows the member, their
/// locations applied before the limit, newest first; an undo repeats its row's number and is not a hit of its own.
/// </summary>
public interface IMoneySearchQuery
{
    /// <summary>
    /// Supplier payments; none for a member limited to some locations, whom the list refuses. The caller has checked <c>payments.out</c>.
    /// </summary>
    Task<IReadOnlyList<MoneySearchHit>> SupplierPaymentsAsync(string text, int limit, CancellationToken cancellationToken);

    /// <summary>Expenses. The caller has checked <c>payments.out</c>.</summary>
    Task<IReadOnlyList<MoneySearchHit>> ExpensesAsync(string text, int limit, CancellationToken cancellationToken);

    /// <summary>
    /// Today's expenses of the member's own shop, as the shop's list has them. The caller has checked <c>payments.shop_expense</c>.
    /// </summary>
    Task<IReadOnlyList<MoneySearchHit>> ShopExpensesAsync(string text, int limit, CancellationToken cancellationToken);

    /// <summary>Money moved between tills and the bank. The caller has checked <c>payments.out</c>.</summary>
    Task<IReadOnlyList<MoneySearchHit>> TransfersAsync(string text, int limit, CancellationToken cancellationToken);

    /// <summary>The owner's money in and out. The caller has checked <c>payments.out</c>.</summary>
    Task<IReadOnlyList<MoneySearchHit>> OwnerMoneyAsync(string text, int limit, CancellationToken cancellationToken);
}

/// <summary>One row of money a search found, without its amount; only a supplier payment names a supplier.</summary>
public sealed record MoneySearchHit(Guid Id, string Number, DateOnly Date, string? SupplierName = null);
