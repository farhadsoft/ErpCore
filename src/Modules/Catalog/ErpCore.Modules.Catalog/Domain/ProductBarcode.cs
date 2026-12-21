using ErpCore.Infrastructure.Persistence;
using ErpCore.SharedKernel;

namespace ErpCore.Modules.Catalog.Domain;

/// <summary>One barcode of a product. Its code is unique inside the company, so a scan finds exactly one product.</summary>
internal sealed class ProductBarcode : ITenantOwned
{
    private ProductBarcode()
    {
        Code = string.Empty;
        Kind = BarcodeKinds.Ean13;
    }

    public ProductBarcodeId Id { get; private set; }

    public TenantId TenantId { get; private set; }

    public ProductId ProductId { get; private set; }

    public string Code { get; private set; }

    public string Kind { get; private set; }

    public static ProductBarcode Create(TenantId tenantId, ProductId productId, string code, string kind) =>
        new()
        {
            Id = ProductBarcodeId.New(),
            TenantId = tenantId,
            ProductId = productId,
            Code = code.Trim(),
            Kind = kind,
        };
}
