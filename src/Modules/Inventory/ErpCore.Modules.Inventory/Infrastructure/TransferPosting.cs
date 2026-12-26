using System.Data.Common;
using ErpCore.Infrastructure.Tenancy;
using ErpCore.Modules.Inventory.Contracts;
using ErpCore.Modules.Inventory.Domain;
using ErpCore.SharedKernel;
using Microsoft.EntityFrameworkCore;

namespace ErpCore.Modules.Inventory.Infrastructure;

/// <summary>
/// The transfer another module posts on its own transaction: the movements by <see cref="StockPostingService"/>, the same path
/// <see cref="StockDocumentService"/> takes, and the header on a context moved onto the caller's connection, as the movements' is.
/// </summary>
internal sealed class TransferPosting(
    StockPostingService stock,
    DbContextOptions<InventoryDbContext> options,
    ITenantContext tenant) : ITransferPosting
{
    public async Task<Result<PostedTransfer>> PostAsync(
        SourcedTransfer transfer,
        DbTransaction transaction,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(transfer);
        ArgumentNullException.ThrowIfNull(transaction);

        var id = StockDocumentId.New();
        var posted = await stock.PostDocumentAsync(
            new StockPosting(
                StockMovementKinds.Transfer,
                transfer.FromWarehouseId,
                transfer.ToWarehouseId,
                transfer.Lines,
                SourceKey: null),
            id,
            StockDocumentSeries.Transfer,
            asOf: null,
            transaction,
            cancellationToken);
        if (posted.IsFailure)
        {
            return Result.Failure<PostedTransfer>(posted.Error!);
        }

        var (result, number, documentDate, postedAt, onTheWay) = posted.Value;
        var numbered = number ?? throw new InvalidOperationException("A stock document is posted with a number.");

        await using var joined = new InventoryDbContext(options);
        joined.Database.SetDbConnection(
            transaction.Connection ?? throw new ArgumentException("The transaction is not attached to a connection.", nameof(transaction)),
            contextOwnsConnection: false);
        await joined.Database.UseTransactionAsync(transaction, cancellationToken);

        // The posting refused a request without a company, so there is one here.
        joined.Documents.Add(StockDocument.CreatePosted(
            id,
            tenant.Current!.Value,
            StockMovementKinds.Transfer,
            numbered,
            documentDate,
            new WarehouseId(transfer.FromWarehouseId),
            new WarehouseId(transfer.ToWarehouseId),
            tenant.UserId,
            postedAt,
            transfer.EmployeeId,
            transfer.EmployeeName,
            supplierId: null,
            supplierName: null,
            supplierDocumentNumber: null,
            comment: null,
            onTheWay,
            transfer.Source));
        await joined.SaveChangesAsync(cancellationToken);

        return Result.Success(new PostedTransfer(id.Value, numbered, result.Events));
    }
}
