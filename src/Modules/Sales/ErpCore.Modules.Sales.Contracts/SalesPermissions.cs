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

    /// <summary>
    /// Lowering a price on a posted invoice with no goods coming back (a price credit note), on top of <see cref="Credit"/>. A return
    /// of goods does not need it.
    /// </summary>
    public const string CreditPrice = "sales.credit_price";

    /// <summary>
    /// Selling below the lowest price: a member's own limit does not bind the holder, and each such save is audited. No built-in role
    /// has it except Admin, who holds everything.
    /// </summary>
    public const string PriceOverride = "sales.price.override";

    /// <summary>
    /// Changing the price or the discount of a line, or choosing another price list (decision 36). Without it, and without a selling
    /// limit, a line is sold at its list's price. It does not lift a selling limit; <see cref="PriceOverride"/> does.
    /// </summary>
    public const string PriceEdit = "sales.price.edit";

    /// <summary>
    /// Sending the goods of a customer order to its shop by a transfer, and reading what is left to send, without prices or customers.
    /// Admin and Warehouse have it; no selling role does.
    /// </summary>
    public const string OrderTransfer = "sales.order_transfer";

    public static IReadOnlyList<string> All { get; } = [Read, Write, Post, Send, Credit, CreditPrice, PriceOverride, PriceEdit, OrderTransfer];
}
