using ErpCore.Infrastructure.Persistence;
using ErpCore.SharedKernel;

namespace ErpCore.Modules.Inventory.Domain;

/// <summary>
/// One posted stock movement. The row is append-only: the table grants the runtime role no UPDATE or DELETE, and
/// <c>RlsSql.PreventMutation</c> refuses both to every role, so this type has no way to change after <see cref="Create"/>.
/// <see cref="Quantity"/> and <see cref="TotalCost"/> are signed the same way: positive into the warehouse, negative out of it. The
/// total cost is always the base currency's amount.
/// </summary>
internal sealed class StockMovement : ITenantOwned
{
    private StockMovement()
    {
        Kind = string.Empty;
    }

    public StockMovementId Id { get; private set; }

    public TenantId TenantId { get; private set; }

    public Guid DocumentId { get; private set; }

    public int LineNo { get; private set; }

    public string Kind { get; private set; }

    public WarehouseId WarehouseId { get; private set; }

    public Guid ProductId { get; private set; }

    public decimal Quantity { get; private set; }

    public decimal UnitCost { get; private set; }

    public decimal TotalCost { get; private set; }

    public DateTimeOffset OccurredAt { get; private set; }

    /// <summary>
    /// The company's calendar date of the movement (GH #53): the date of its document and of its journal entry. Empty on a movement
    /// recorded before the column existed, whose date is the UTC date of <see cref="OccurredAt"/>.
    /// </summary>
    public DateOnly? MovementDate { get; private set; }

    /// <summary>The idempotency key of the posting that created the movement, if the caller gave one.</summary>
    public string? SourceKey { get; private set; }

    public Guid? CreatedBy { get; private set; }

    /// <summary>The goods state the quantity came from or went to (plan 58); empty means New.</summary>
    public StockStateId? StateId { get; private set; }

    /// <summary>The value of the product's characteristic the movement is of (plan 58); empty means none.</summary>
    public Guid? CharacteristicId { get; private set; }

    public static StockMovement Create(
        TenantId tenantId,
        Guid documentId,
        int lineNo,
        string kind,
        WarehouseId warehouseId,
        Guid productId,
        decimal quantity,
        decimal unitCost,
        decimal totalCost,
        DateTimeOffset occurredAt,
        DateOnly movementDate,
        string? sourceKey,
        Guid? userId,
        StockStateId? stateId = null,
        Guid? characteristicId = null) =>
        new()
        {
            Id = StockMovementId.New(),
            TenantId = tenantId,
            DocumentId = documentId,
            LineNo = lineNo,
            Kind = kind,
            WarehouseId = warehouseId,
            ProductId = productId,
            Quantity = quantity,
            UnitCost = unitCost,
            TotalCost = totalCost,
            OccurredAt = occurredAt,
            MovementDate = movementDate,
            SourceKey = sourceKey,
            CreatedBy = userId,
            StateId = stateId,
            CharacteristicId = characteristicId,
        };
}

/// <summary>
/// The materialized balance of one product in one warehouse. It is derived from the movements and saved through EF in the same
/// transaction as them, under a row lock, so two concurrent postings cannot both read the same quantity and sell it twice.
/// </summary>
internal sealed class StockBalance : ITenantOwned
{
    private StockBalance()
    {
    }

    /// <summary>A balance with nothing in it, for a check that reads stock never moved; it is not saved.</summary>
    public static StockBalance Empty(TenantId tenantId, WarehouseId warehouseId, Guid productId) =>
        new() { Id = new(Guid.CreateVersion7()), TenantId = tenantId, WarehouseId = warehouseId, ProductId = productId };

    public StockBalanceId Id { get; private set; }

    public TenantId TenantId { get; private set; }

    public WarehouseId WarehouseId { get; private set; }

    public Guid ProductId { get; private set; }

    public decimal Quantity { get; private set; }

    public decimal TotalCost { get; private set; }

    public decimal LastUnitCost { get; private set; }

    /// <summary>The state the costing works on.</summary>
    public StockBalanceState State => new(Quantity, TotalCost, LastUnitCost);

    /// <summary>Writes the state the costing produced; only the posting service calls it.</summary>
    public void Apply(StockBalanceState state)
    {
        Quantity = state.Quantity;
        TotalCost = state.TotalCost;
        LastUnitCost = state.LastUnitCost;
    }
}

/// <summary>
/// The company's inventory settings, one row per company. A company without a row uses the defaults: negative stock is refused.
/// </summary>
internal sealed class InventorySettings : ITenantOwned
{
    private InventorySettings()
    {
    }

    public InventorySettingsId Id { get; private set; }

    public TenantId TenantId { get; private set; }

    public bool AllowNegativeStock { get; private set; }

    /// <summary>
    /// Whether a transfer is received in a second step: posting it only takes the goods out of the source, and they are on the way
    /// until the receiving side records what arrived. Off by default; documents already on the way stay so when it is turned off.
    /// </summary>
    public bool RequireTransferReceipt { get; private set; }

    /// <summary>
    /// The company switch "Goods have states" (plan 58), off by default. No route sets it yet: it ships with the screens (plan 58, PR S4).
    /// </summary>
    public bool UseStates { get; private set; }

    /// <summary>
    /// The company switch "Goods have characteristics" (plan 58, part B), off by default. It is not switched off while stock is kept
    /// under a value or an unfinished order still has something to sell of one.
    /// </summary>
    public bool UseCharacteristics { get; private set; }

    public static InventorySettings Create(TenantId tenantId, bool allowNegativeStock) =>
        new()
        {
            Id = InventorySettingsId.New(),
            TenantId = tenantId,
            AllowNegativeStock = allowNegativeStock,
        };

    public void Set(bool allowNegativeStock) => AllowNegativeStock = allowNegativeStock;

    public void SetTransferReceipt(bool required) => RequireTransferReceipt = required;

    public void SetCharacteristics(bool use) => UseCharacteristics = use;
}
