namespace ErpCore.Modules.Identity.Contracts;

/// <summary>
/// The lowest price a member of the current company may sell at, for the module that checks a sale. It checks no permission and says
/// nothing about rights: whether the member may go below the limit is the caller's question.
/// </summary>
public interface ISellingLimitQuery
{
    /// <summary>
    /// The limit of this user's active membership in the current company; null when it has none, or when the user is no active member
    /// of it. Read from the database on every call: a saved limit holds from the next sale.
    /// </summary>
    Task<SellingLimit?> ForUserAsync(Guid userId, CancellationToken cancellationToken);
}

/// <summary>
/// A member's limit. <paramref name="PriceListId"/> is the price list the lowest price comes from, null for the company's default list;
/// the list may be gone since it was saved. <paramref name="MaxDiscountPercent"/> is 0 to 100 with 2 decimals.
/// </summary>
public sealed record SellingLimit(Guid? PriceListId, decimal MaxDiscountPercent);
