namespace ErpCore.Modules.Payments.Contracts;

/// <summary>
/// The expense articles every company has. A company adds its own next to them, and their codes are random. The ledger books transport to
/// its own account and every other article together.
/// </summary>
public static class ExpenseCategories
{
    public const string Rent = "rent";

    public const string Salary = "salary";

    public const string Transport = "transport";

    public const string Utilities = "utilities";

    public const string Other = "other";

    public static IReadOnlyList<string> All { get; } = [Rent, Salary, Transport, Utilities, Other];
}
