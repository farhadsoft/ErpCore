namespace ErpCore.Modules.Ledger.Contracts;

/// <summary>Where opening balances can be entered: named once, for every module that enters one.</summary>
public static class OpeningBalanceCountries
{
    /// <summary>The countries whose chart template has the opening-balance account.</summary>
    public static IReadOnlyList<string> All { get; } = ["AZ", "UA"];
}
