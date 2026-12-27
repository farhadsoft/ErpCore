namespace ErpCore.Modules.Payments.Contracts;

/// <summary>How money moves: the one list of payment methods, and the one place that says which of them has a till.</summary>
public static class PaymentMethods
{
    public const string Cash = "cash";

    public const string Card = "card";

    public const string Bank = "bank";

    /// <summary>The methods of a payment and a refund.</summary>
    public static IReadOnlyList<string> All { get; } = [Cash, Card, Bank];

    /// <summary>The methods of an expense.</summary>
    public static IReadOnlyList<string> OfExpenses { get; } = [Cash, Bank];

    /// <summary>Where opening money lies: in a till or in the bank. A card has no balance of its own.</summary>
    public static IReadOnlyList<string> OfOpenings { get; } = [Cash, Bank];

    /// <summary>Between what a transfer moves money, and where the owner's money goes: a till or the bank.</summary>
    public static IReadOnlyList<string> OfMoves { get; } = [Cash, Bank];

    /// <summary>True when the money goes through a shop's till; the bank belongs to the whole company.</summary>
    public static bool HasTill(string method) => method != Bank;
}
