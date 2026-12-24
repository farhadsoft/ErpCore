namespace ErpCore.Modules.Payments.Contracts;

/// <summary>The payments the company records against its invoices, and the money it gives back.</summary>
public static class PaymentsPermissions
{
    public const string Read = "payments.read";

    public const string Write = "payments.write";

    /// <summary>Give money back to a buyer the invoice owes.</summary>
    public const string Refund = "payments.refund";

    /// <summary>Undo a payment or a refund that was recorded by mistake.</summary>
    public const string Reverse = "payments.reverse";

    public static IReadOnlyList<string> All { get; } = [Read, Write, Refund, Reverse];
}
