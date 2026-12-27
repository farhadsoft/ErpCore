using ErpCore.Infrastructure.Persistence;
using ErpCore.SharedKernel;

namespace ErpCore.Modules.Catalog.Domain;

/// <summary>
/// One price set by hand on the product card, kept as history (decision 172): <see cref="PriceListItem"/> holds only the price in force
/// and is overwritten. Never changed or deleted. The rows copied from before the table existed have no time and no person.
/// </summary>
internal sealed class ProductCardPrice : ITenantOwned
{
    private ProductCardPrice()
    {
    }

    public ProductCardPriceId Id { get; private set; }

    public TenantId TenantId { get; private set; }

    public PriceListId PriceListId { get; private set; }

    public ProductId ProductId { get; private set; }

    public DateOnly ValidFrom { get; private set; }

    public decimal UnitPrice { get; private set; }

    public DateTimeOffset? SetAt { get; private set; }

    public Guid? SetBy { get; private set; }

    public static ProductCardPrice Create(PriceListItem item, DateTimeOffset now, Guid? userId) =>
        new()
        {
            Id = ProductCardPriceId.New(),
            TenantId = item.TenantId,
            PriceListId = item.PriceListId,
            ProductId = item.ProductId,
            ValidFrom = item.ValidFrom,
            UnitPrice = item.UnitPrice,
            SetAt = now,
            SetBy = userId,
        };
}
