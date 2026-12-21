namespace ErpCore.Modules.Payments.Contracts;

/// <summary>The payments the company records against its invoices.</summary>
public static class PaymentsPermissions
{
    public const string Read = "payments.read";

    public const string Write = "payments.write";

    public static IReadOnlyList<string> All { get; } = [Read, Write];
}
