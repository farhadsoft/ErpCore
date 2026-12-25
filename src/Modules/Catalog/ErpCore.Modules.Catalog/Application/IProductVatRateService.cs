using ErpCore.SharedKernel;

namespace ErpCore.Modules.Catalog.Application;

/// <summary>
/// The products still at "not subject to VAT" and the change of their rate (GH #89, #1191): a product keeps its rate when the company
/// becomes a VAT payer, so somebody has to see which ones carry no VAT and move them.
/// </summary>
internal interface IProductVatRateService
{
    /// <summary>One page by code of the products at "not subject", with the count of all that match the search.</summary>
    Task<Result<NotSubjectPage>> ListNotSubjectAsync(string? search, string? after, int? limit, CancellationToken cancellationToken);

    /// <summary>Moves products that are at "not subject" to another rate the company offers.</summary>
    Task<Result<VatRateChange>> ChangeAsync(VatRateChangeInput input, CancellationToken cancellationToken);
}

internal sealed record NotSubjectProduct(Guid Id, string Code, string Name, int Version);

internal sealed record NotSubjectPage(int Total, IReadOnlyList<NotSubjectProduct> Items, string? Next);

/// <summary>
/// The body of <c>POST /api/catalog/products/vat-rate</c>: either <c>products</c>, each with the version the caller saw, or
/// <c>all</c> with the list's <c>search</c> and the ids left out in <c>except</c>.
/// </summary>
internal sealed record VatRateChangeInput(
    string? VatRate,
    IReadOnlyList<SeenProduct>? Products,
    bool? All,
    string? Search,
    IReadOnlyList<Guid>? Except);

internal sealed record SeenProduct(Guid Id, int Version);

/// <summary><c>NotChanged</c>: the chosen products somebody else changed since the caller saw them.</summary>
internal sealed record VatRateChange(int Changed, IReadOnlyList<NotChangedProduct> NotChanged);

internal sealed record NotChangedProduct(Guid Id, string? Code, string? Name, string Reason);
