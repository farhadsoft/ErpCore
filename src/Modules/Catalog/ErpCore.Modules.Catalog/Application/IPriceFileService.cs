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
    /// <summary>
    /// One row per product: code, name and today's price in each price type the caller may see. Without <paramref name="part"/> every
    /// product; with it, from 1, the products of one file that loads back as one document (ERPCO-1118).
    /// </summary>
    Task<Result<PriceFileDownload>> DownloadAsync(int? part, CancellationToken cancellationToken);

    /// <summary>How many products the file has, and in how many parts they load back.</summary>
    Task<PriceFileParts> PartsAsync(CancellationToken cancellationToken);

    /// <summary>One draft holding exactly the file's prices, or a refusal that saves nothing.</summary>
    Task<Result<PriceFileLoad>> LoadAsync(byte[] content, bool isCsv, ImportChoice choice, CancellationToken cancellationToken);

    /// <summary>The columns of a file and the price type each would be; nothing is saved.</summary>
    Task<Result<ImportLook>> LookAsync(byte[] content, bool isCsv, string? language, ImportChoice choice, CancellationToken cancellationToken);
}

internal sealed record PriceFileDownload(DateOnly On, ExportTable Table);

/// <summary>The answer of the route the screen asks before it offers the template.</summary>
internal sealed record PriceFileParts(int Products, int RowsPerFile)
{
    /// <summary>One file at least: a company without products gets the headers.</summary>
    public int Files => Math.Max(1, (Products + RowsPerFile - 1) / RowsPerFile);
}

/// <summary>The draft a load made, with how many products and prices it holds.</summary>
internal sealed record PriceFileLoad(Guid Id, int Products, int Prices, int HeaderRow, IReadOnlyList<ImportTotalRow> Totals, bool Remembered);
