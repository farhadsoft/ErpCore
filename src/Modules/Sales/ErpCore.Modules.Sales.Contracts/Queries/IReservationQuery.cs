namespace ErpCore.Modules.Sales.Contracts;

/// <summary>
/// The goods the open sales documents hold back today, for the stock availability report: no other module reads the
/// <c>sales</c> schema itself (architecture rule 3). Reservations are computed from the documents, never stored.
/// </summary>
public interface IReservationQuery
{
    /// <summary>
    /// The quantities reserved now in the current company, one row per warehouse and goods product: the lines of draft orders that
    /// are not marked for deletion, by the order's warehouse, and the lines of draft invoices made from an order that are not marked,
    /// by the invoice's warehouse. Services never reserve. A null <see cref="ReservationInfo.WarehouseId"/> is an order that names no
    /// warehouse.
    /// </summary>
    Task<IReadOnlyList<ReservationInfo>> ReservedAsync(CancellationToken cancellationToken);
}

/// <summary>One warehouse's reserved quantity of one goods product; the warehouse is null for orders that name none.</summary>
public sealed record ReservationInfo(Guid? WarehouseId, Guid ProductId, decimal Quantity);
