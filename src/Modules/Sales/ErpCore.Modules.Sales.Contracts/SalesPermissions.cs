namespace ErpCore.Modules.Sales.Contracts;

/// <summary>
/// Reading sales: the order and invoice lists, one document, its lines and its PDF. Writing covers draft orders and invoices and the
/// credit note that corrects a posted invoice. Posting is the separate, audited step that gives the document a number, moves stock
/// and publishes the event the ledger posts from.
/// </summary>
public static class SalesPermissions
{
    public const string Read = "sales.read";

    public const string Write = "sales.write";

    public const string Post = "sales.post";

    /// <summary>Sending a posted document to the buyer by email: the one action that leaves the system in the company's name.</summary>
    public const string Send = "sales.send";

    /// <summary>Issuing and posting a credit note (Q16-B): money out of the company, so separate from writing and posting invoices.</summary>
    public const string Credit = "sales.credit";

    public static IReadOnlyList<string> All { get; } = [Read, Write, Post, Send, Credit];
}
