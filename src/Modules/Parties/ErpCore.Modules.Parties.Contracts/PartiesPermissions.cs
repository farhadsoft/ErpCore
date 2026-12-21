namespace ErpCore.Modules.Parties.Contracts;

/// <summary>
/// The parties permissions: reading customers and suppliers, and changing them or their addresses, contacts and roles. The generic
/// record routes over <c>customer</c> and <c>supplier</c> authorize these, not <c>metadata.records.*</c>.
/// </summary>
public static class PartiesPermissions
{
    public const string Read = "parties.read";

    public const string Write = "parties.write";

    public static IReadOnlyList<string> All { get; } = [Read, Write];
}
