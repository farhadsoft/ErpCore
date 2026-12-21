namespace ErpCore.Modules.Catalog.Contracts;

/// <summary>
/// The VAT policy a document uses on a date: the rates of the company's country that were valid then, and how their rounding is
/// applied. It is the one definition of the rule; Sales reads it through this contract instead of carrying its own table.
/// </summary>
public interface IVatPolicyQuery
{
    /// <summary>The policy on <paramref name="asOf"/> for the current company, or null when the company has no tenant or an unknown country.</summary>
    Task<VatPolicy?> GetAsync(DateOnly asOf, CancellationToken cancellationToken);
}

/// <summary>The VAT policy of one country on one date.</summary>
public sealed record VatPolicy(
    string Country,
    VatRoundingMode Rounding,
    int Decimals,
    MidpointRounding Midpoint,
    IReadOnlyList<VatRateDto> Rates);

/// <summary>
/// What one VAT rate means for the document. <see cref="Taxable"/> carries the rate's percent; <see cref="Exempt"/> is a supply
/// the law exempts (AZ prints it in its own column, and it is the column that needs a stated basis); <see cref="NotSubject"/> is a
/// supply outside the scope of the tax (the AZ "ƏDV-yə cəlb olunmayan" column, and every line of a company that is not a VAT payer).
/// Both zero-percent categories are kept apart on purpose: a form prints them in different columns, so folding them into one flag
/// makes the printed document wrong.
/// </summary>
public enum VatCategory
{
    Taxable,
    Exempt,
    NotSubject,
}

/// <summary>
/// One VAT rate that is valid in the policy's country on the asked date. <see cref="IsEnabled"/> and <see cref="IsDefault"/> are the
/// company's choice (ADR-0009): a switched-off rate stays in the policy, flagged, so a document that already carries it still prices;
/// the flags only gate product edits and the product form's preselection. A rate the company never configured is enabled and not
/// the default.
/// </summary>
public sealed record VatRateDto(
    string Code,
    decimal Percent,
    VatCategory Category,
    string? Label,
    DateOnly ValidFrom,
    DateOnly? ValidTo,
    bool IsEnabled = true,
    bool IsDefault = false);

/// <summary>
/// How a country rounds VAT on a document: per line, or on the totals of each rate. Poland rounds the totals per rate; the other
/// countries round every line.
/// </summary>
public enum VatRoundingMode
{
    /// <summary>Every line's VAT is rounded and the lines are summed.</summary>
    PerLine,

    /// <summary>The net amounts of one rate are summed, then the VAT of that sum is rounded once.</summary>
    PerRateTotals,
}
