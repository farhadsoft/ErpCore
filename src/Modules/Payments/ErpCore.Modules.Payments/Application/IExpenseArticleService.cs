using ErpCore.SharedKernel;

namespace ErpCore.Modules.Payments.Application;

/// <summary>One article of the company's list. <see cref="Name"/> is null for the five every company has.</summary>
internal sealed record ExpenseArticleView(Guid Id, string Code, string? Name, bool BuiltIn, bool Active, bool ForShops);

/// <summary>A changed article, whole: a missing part is refused, so a rename never brings a retired article back.</summary>
internal sealed record ExpenseArticleChange(Guid Id, string? Name, bool? Active, bool? ForShops);

/// <summary>The list of what the company spends money on. Articles are added, renamed, retired and brought back, never deleted.</summary>
internal interface IExpenseArticleService
{
    /// <summary>Every article, retired ones included: the five first, then the company's own by name.</summary>
    Task<IReadOnlyList<ExpenseArticleView>> ListAsync(CancellationToken cancellationToken);

    /// <summary>The active articles the shops may use, in the order of the list.</summary>
    Task<IReadOnlyList<ExpenseArticleView>> ListForShopsAsync(CancellationToken cancellationToken);

    Task<Result<ExpenseArticleView>> AddAsync(string? name, bool forShops, CancellationToken cancellationToken);

    Task<Result<ExpenseArticleView>> ChangeAsync(ExpenseArticleChange change, CancellationToken cancellationToken);
}
