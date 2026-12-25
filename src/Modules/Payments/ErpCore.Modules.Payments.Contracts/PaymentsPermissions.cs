namespace ErpCore.Modules.Payments.Contracts;

/// <summary>The payments the company records against its invoices, the money it gives back, and the money it pays out.</summary>
public static class PaymentsPermissions
{
    public const string Read = "payments.read";

    public const string Write = "payments.write";

    /// <summary>Give money back to a buyer the invoice owes.</summary>
    public const string Refund = "payments.refund";

    /// <summary>Undo a payment, a refund or money paid out that was recorded by mistake.</summary>
    public const string Reverse = "payments.reverse";

    /// <summary>
    /// Read and record money paid out. <see cref="Read"/> never opens a money-out row: the list of expenses holds salaries, and a seller
    /// reads payments.
    /// </summary>
    public const string Out = "payments.out";

    /// <summary>
    /// Record what the member's own shop spent from its till today, on the articles opened for the shops, and see those rows. A shop
    /// manager has it instead of <see cref="Out"/>, which also shows rent and salaries; an ordinary seller has neither.
    /// </summary>
    public const string ShopExpense = "payments.shop_expense";

    /// <summary>Keep the list of expense articles. In no starter role: only the administrator has it, through <c>*</c>.</summary>
    public const string Articles = "payments.articles";

    /// <summary>Record the balances a company starts with. In no starter role: the administrator gives it on purpose.</summary>
    public const string Opening = "payments.opening";

    public static IReadOnlyList<string> All { get; } = [Read, Write, Refund, Reverse, Out, ShopExpense, Articles, Opening];
}
