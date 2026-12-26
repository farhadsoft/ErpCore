using ErpCore.SharedKernel;

namespace ErpCore.Modules.Catalog.Contracts;

/// <summary>
/// The advisory lock that keeps a company's characteristics as they are while stock is posted. A posting takes it shared before it
/// reads the switch and a product's mark; switching the company off, or marking or unmarking a product, takes it exclusive, so no
/// goods come under a value after the check that found none.
/// </summary>
public static class CharacteristicLock
{
    public static string Key(TenantId tenantId) => "catalog.characteristics:" + tenantId.Value;
}
