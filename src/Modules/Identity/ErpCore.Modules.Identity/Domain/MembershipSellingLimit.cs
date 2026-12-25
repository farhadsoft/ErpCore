using ErpCore.Infrastructure.Persistence;
using ErpCore.SharedKernel;

namespace ErpCore.Modules.Identity.Domain;

/// <summary>
/// The lowest price a member may sell at: a price type less a discount. No row means the member is not limited; a row without a price
/// list means the company's default list.
/// </summary>
internal sealed class MembershipSellingLimit : ITenantOwned
{
    // EF Core materializes the entity through this constructor and the private setters.
    private MembershipSellingLimit()
    {
    }

    public MembershipSellingLimit(TenantId tenantId, TenantMembershipId membershipId, Guid? priceListId, decimal maxDiscountPercent)
    {
        TenantId = tenantId;
        MembershipId = membershipId;
        Change(priceListId, maxDiscountPercent);
    }

    public TenantId TenantId { get; private set; }

    public TenantMembershipId MembershipId { get; private set; }

    /// <summary>The id of a Catalog price list; a plain value, since a module has no key into another module's table.</summary>
    public Guid? PriceListId { get; private set; }

    public decimal MaxDiscountPercent { get; private set; }

    /// <summary>0 to 100 with at most 2 decimals: a third one would be rounded by the database into another limit.</summary>
    public static bool IsValidPercent(decimal percent) => percent is >= 0m and <= 100m && decimal.Round(percent, 2) == percent;

    public void Change(Guid? priceListId, decimal maxDiscountPercent)
    {
        if (!IsValidPercent(maxDiscountPercent))
        {
            throw new ArgumentOutOfRangeException(nameof(maxDiscountPercent), maxDiscountPercent, "A discount limit is 0 to 100 with at most 2 decimals.");
        }

        PriceListId = priceListId;
        MaxDiscountPercent = maxDiscountPercent;
    }
}
