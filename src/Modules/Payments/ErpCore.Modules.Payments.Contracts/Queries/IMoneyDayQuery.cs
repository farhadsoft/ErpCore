namespace ErpCore.Modules.Payments.Contracts;

/// <summary>The money of buyers that came in on a day, for the home page.</summary>
public interface IMoneyDayQuery
{
    /// <summary>
    /// Per shop, what buyers paid and gave in advance by cash, card and bank dated <paramref name="day"/>, less what was given back, undos
    /// counted on their own date: the result of the day total of that shop. A null shop is the money recorded without one. A shop
    /// without a row that day is not in the list. All in the company's base currency.
    /// </summary>
    Task<IReadOnlyList<ShopMoney>> ReceivedByShopAsync(DateOnly day, CancellationToken cancellationToken);
}

/// <summary>What one shop took on a day; below zero when more was given back.</summary>
public sealed record ShopMoney(Guid? WarehouseId, decimal Amount);
