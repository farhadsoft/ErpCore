namespace ErpCore.Modules.Payments.Application;

/// <summary>Which amounts the books of this module hold.</summary>
internal static class MoneyAmounts
{
    /// <summary>The largest amount a payment, a refund, an expense or a debt may have: what a numeric(18,2) column holds.</summary>
    public const decimal Max = 9_999_999_999_999_999.99m;

    /// <summary>True for an amount above zero, with at most two decimals and not above what a row can hold.</summary>
    public static bool IsAmount(decimal amount) => amount is > 0m and <= Max && decimal.Round(amount, 2) == amount;
}
