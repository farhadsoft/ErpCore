using ErpCore.SharedKernel;

namespace ErpCore.Modules.Sales.Domain;

/// <summary>
/// The key of the advisory lock that keeps a company's VAT status still while a document is posted (GH #89). Posting takes it
/// shared before it reads the status; whoever records a status takes it exclusive, so a status never changes between check and post.
/// </summary>
internal static class VatStatusLock
{
    public static string Key(TenantId tenantId) => "sales.vat_status:" + tenantId.Value;
}
