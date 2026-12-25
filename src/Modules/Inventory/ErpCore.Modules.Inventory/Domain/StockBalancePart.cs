using ErpCore.Infrastructure.Persistence;
using ErpCore.SharedKernel;

namespace ErpCore.Modules.Inventory.Domain;

/// <summary>
/// How much of one balance is of one characteristic (a series, say) and in one goods state (plan 58). It holds a quantity only: the cost stays on the <see cref="StockBalance"/>,
/// one average per product. A balance with no part rows is all New and without a characteristic; the first posting that names another
/// state or a characteristic makes a New part with the whole balance, and from then on the parts add up to the balance. Written only under the balance row's lock.
/// </summary>
internal sealed class StockBalancePart : ITenantOwned
{
    private StockBalancePart()
    {
    }

    public StockBalancePartId Id { get; private set; }

    public TenantId TenantId { get; private set; }

    public WarehouseId WarehouseId { get; private set; }

    public Guid ProductId { get; private set; }

    /// <summary>New is <see cref="StockStateId.BuiltInNew"/> here, never empty, so the unique index holds it once.</summary>
    public StockStateId StateId { get; private set; }

    /// <summary>The value of the product's characteristic, kept in Catalog; empty is goods without one, held once too.</summary>
    public Guid? CharacteristicId { get; private set; }

    public decimal Quantity { get; private set; }

    public static StockBalancePart Create(StockBalance balance, Guid? characteristicId, StockStateId stateId, decimal quantity) =>
        new()
        {
            Id = StockBalancePartId.New(),
            TenantId = balance.TenantId,
            WarehouseId = balance.WarehouseId,
            ProductId = balance.ProductId,
            StateId = stateId,
            CharacteristicId = characteristicId,
            Quantity = quantity,
        };

    public void Add(decimal quantity) => Quantity += quantity;
}
