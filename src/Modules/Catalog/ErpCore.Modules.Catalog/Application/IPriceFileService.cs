using ErpCore.Infrastructure.Export;
using ErpCore.Infrastructure.Import;
using ErpCore.SharedKernel;

namespace ErpCore.Modules.Catalog.Application;

/// <summary>
/// Prices as a file (GH #775, ERPCO-642): the download of today's prices, which is also the file to fill in, and the load of such a file
/// into one draft price document. The load writes no price: posting the draft on the price screen does, like any other draft.
/// </summary>
internal interface IPriceFileService
{
    /// <summary>One row per product: code, name and today's price in each price type the caller may see.</summary>
    Task<PriceFileDownload> DownloadAsync(CancellationToken cancellationToken);

    /// <summary>One draft holding exactly the file's prices, or a refusal that saves nothing.</summary>
    Task<Result<PriceFileLoad>> LoadAsync(byte[] content, bool isCsv, ImportChoice choice, CancellationToken cancellationToken);

    /// <summary>The columns of a file and the price type each would be; nothing is saved.</summary>
    Task<Result<ImportLook>> LookAsync(byte[] content, bool isCsv, string? language, ImportChoice choice, CancellationToken cancellationToken);
}

internal sealed record PriceFileDownload(DateOnly On, ExportTable Table);

/// <summary>The draft a load made, with how many products and prices it holds.</summary>
internal sealed record PriceFileLoad(Guid Id, int Products, int Prices, int HeaderRow, IReadOnlyList<ImportTotalRow> Totals, bool Remembered);
