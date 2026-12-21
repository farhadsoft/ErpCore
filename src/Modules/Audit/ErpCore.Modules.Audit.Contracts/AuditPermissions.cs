namespace ErpCore.Modules.Audit.Contracts;

/// <summary>Reading the audit trail of the current company.</summary>
public static class AuditPermissions
{
    public const string EntriesRead = "audit.entries.read";

    public static IReadOnlyList<string> All { get; } = [EntriesRead];
}
