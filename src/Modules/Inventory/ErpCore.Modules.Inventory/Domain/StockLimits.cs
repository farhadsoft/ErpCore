using System.Globalization;
using ErpCore.SharedKernel;

namespace ErpCore.Modules.Inventory.Domain;

/// <summary>
/// The bounds a posting or a count is checked against where it enters, so input the columns cannot hold answers 400 with
/// the field to fix, never a database error and a 500, and one request cannot lock the balances of an unbounded number of products.
/// Each refusal is <c>inventory.posting_invalid</c> with the field's pointer and a <c>limit</c> extension: the <c>rule</c> broken
/// (<c>source_key_length</c>, <c>line_count</c> or <c>amount_range</c>) and the <c>max</c> it names, as text.
/// </summary>
internal static class StockLimits
{
    /// <summary>The <c>source_key varchar(100)</c> column.</summary>
    public const int SourceKeyLength = 100;

    /// <summary>The <c>supplier_name varchar(200)</c> column, as long as a contact's name.</summary>
    public const int SupplierNameLength = 200;

    /// <summary>The <c>supplier_document_number varchar(64)</c> column.</summary>
    public const int SupplierDocumentNumberLength = 64;

    /// <summary>The <c>comment varchar(500)</c> column.</summary>
    public const int CommentLength = 500;

    /// <summary>A typed value of a characteristic, as long as the catalog keeps one.</summary>
    public const int CharacteristicLength = 100;

    /// <summary>Lines per posting and per count; the same cap an invoice has.</summary>
    public const int Lines = 500;

    /// <summary>The most unposted sales documents the question before a count is posted names; the rest are only counted.</summary>
    public const int UnpostedNamed = 20;

    /// <summary>
    /// Rows of one opening stock file, and so the lines of an opening document made from one; a larger warehouse is loaded as several files.
    /// A typed request stays at <see cref="Lines"/>. 10,000 were measured at 10 to 20 seconds a load, 2,000 at 3 to 9.
    /// </summary>
    public const int OpeningFileLines = 2_000;

    /// <summary>The largest quantity or unit cost a <c>numeric(18,4)</c> column holds.</summary>
    public const decimal Amount = 99_999_999_999_999.9999m;

    /// <summary>The largest movement cost a <c>numeric(18,2)</c> column holds.</summary>
    public const decimal Total = 9_999_999_999_999_999.99m;

    /// <summary>
    /// The largest unit cost of a draft, and the most its quantities may come to together. The two multiplied stay below
    /// <see cref="Total"/>, so a draft is never refused for its cost: whoever may not see the cost typed on it could find it from which
    /// quantities are refused. Asked of what is typed, never of a cost kept from before.
    /// </summary>
    public const decimal DraftAmount = 99_999_999m;

    public static string DraftAmountText { get; } = Format(DraftAmount);

    public static Error SourceKeyTooLong() =>
        Refusal($"A source key is at most {SourceKeyLength} characters.", "/sourceKey", "source_key_length", SourceKeyLength);

    public static Error TooManyLines() =>
        Refusal($"A document has at most {Lines} lines.", "/lines", "line_count", Lines);

    public static Error OutOfRange(string field) =>
        Refusal($"The value is larger than {Format(Amount)}.", field, "amount_range", Amount);

    public static Error CostOutOfRange(string field) =>
        Refusal($"The quantity times the unit cost is larger than {Format(Total)}.", field, "amount_range", Total);

    public static Error BalanceOutOfRange() =>
        Refusal($"The stock this leaves is larger than {Format(Amount)} units or {Format(Total)} in cost.", "/lines", "amount_range", Amount);

    public static bool InRange(decimal value) => Math.Abs(value) <= Amount;

    private static Error Refusal(string message, string field, string rule, decimal max) =>
        new(
            "inventory.posting_invalid",
            message,
            new Dictionary<string, IReadOnlyList<string>> { [field] = [message] },
            new Dictionary<string, object?> { ["limit"] = new Dictionary<string, string> { ["rule"] = rule, ["max"] = Format(max) } });

    private static string Format(decimal value) => value.ToString(CultureInfo.InvariantCulture);
}
