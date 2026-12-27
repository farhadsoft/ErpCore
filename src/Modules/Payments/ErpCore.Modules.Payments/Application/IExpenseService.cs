using ErpCore.SharedKernel;

namespace ErpCore.Modules.Payments.Application;

/// <summary>Whether the ledger has a row of money: it posts after the answer, and may refuse until the accountant maps an account.</summary>
internal static class BookStates
{
    public const string Pending = "pending";

    public const string Posted = "posted";

    public const string Failed = "failed";

    /// <summary>Nothing to post: cash moved between two tills leaves the cash account as it was.</summary>
    public const string None = "none";
}

/// <summary>The body of an expense, as the request sent it. The date, category, method and comment have their rules in the service.</summary>
internal sealed record ExpenseInput(
    string? Date,
    string? Category,
    string? Method,
    decimal Amount,
    Guid? WarehouseId = null,
    Guid? EmployeeId = null,
    string? Comment = null);

/// <summary>What a shop's manager sends: the day is today and the money is the till's cash, so neither is asked.</summary>
internal sealed record ShopExpenseInput(
    string? Category,
    decimal Amount,
    Guid? WarehouseId = null,
    Guid? EmployeeId = null,
    string? Comment = null);

/// <summary>What the expense list is narrowed to; every part is optional and the dates are inclusive.</summary>
internal sealed record ExpenseFilter(DateOnly? From, DateOnly? To, Guid? WarehouseId, string? Category, string? Method);

/// <summary>
/// One expense or its undo, as its endpoints show it. The amount of an expense is positive and that of an undo negative, so a reader that
/// adds the column gets what was spent. An undone row names its undo in <see cref="ReversedById"/>.
/// </summary>
internal sealed record ExpenseView(
    Guid Id,
    string Number,
    DateOnly Date,
    string Category,
    string? CategoryName,
    string Method,
    decimal Amount,
    string Currency,
    Guid? WarehouseId,
    string? WarehouseName,
    Guid EmployeeId,
    string EmployeeName,
    string? Comment,
    Guid? ReversesId,
    Guid? ReversedById,
    string? Reason,
    string Books,
    DateTimeOffset CreatedAt,
    Guid CreatedBy);

/// <summary>What was spent on one article; the name is today's, null for the five every company has.</summary>
internal sealed record ExpenseTotal(string Category, string? CategoryName, decimal Amount);

/// <summary>The expenses of a filter, newest first, with what was spent per category and in all.</summary>
internal sealed record ExpenseList(
    IReadOnlyList<ExpenseView> Rows,
    IReadOnlyList<ExpenseTotal> Totals,
    decimal Total,
    string Currency);

/// <summary>Money the company spends: recorded once, taken back by a second row, never edited.</summary>
internal interface IExpenseService
{
    Task<Result<ExpenseView>> RecordAsync(ExpenseInput input, CancellationToken cancellationToken);

    /// <summary>Takes a wrongly recorded expense back with a second row, once its original is in the books.</summary>
    Task<Result<ExpenseView>> ReverseAsync(ReversalInput input, CancellationToken cancellationToken);

    Task<Result<ExpenseList>> ListAsync(ExpenseFilter filter, CancellationToken cancellationToken);

    /// <summary>Records what the member's own shop paid from its till today, on an article opened for the shops.</summary>
    Task<Result<ExpenseView>> RecordAtShopAsync(ShopExpenseInput input, CancellationToken cancellationToken);

    /// <summary>Today's cash expenses of the member's own shops on the articles opened for the shops, undos included.</summary>
    Task<Result<ExpenseList>> ListAtShopAsync(CancellationToken cancellationToken);
}
