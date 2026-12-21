namespace ErpCore.Modules.Ledger.Contracts;

/// <summary>
/// Reading the books: the chart, the roles it maps, the trial balance, an account's card and one entry. Managing covers the chart and
/// the role overrides, reversing an entry, and retrying a posting the ledger refused.
/// </summary>
public static class LedgerPermissions
{
    public const string Read = "ledger.read";

    public const string Manage = "ledger.manage";

    public static IReadOnlyList<string> All { get; } = [Read, Manage];
}
