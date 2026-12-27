using ErpCore.SharedKernel;

namespace ErpCore.Modules.Payments.Contracts;

/// <summary>
/// The advisory lock everything that lowers what a company owes one supplier, or decides from it, is written under: a payment, its
/// reversal, an opening debt and its reversal. Each reads what is owed only after taking it. Whoever takes the company's closing date
/// lock as well takes that one first, and several suppliers are locked in the order of their ids.
/// </summary>
public static class SupplierDebtLock
{
    public static string Key(TenantId tenantId, Guid supplierId) => $"supplier_debt:{tenantId.Value}:{supplierId}";
}
