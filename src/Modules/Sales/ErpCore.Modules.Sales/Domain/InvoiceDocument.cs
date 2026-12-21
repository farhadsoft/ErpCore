using ErpCore.Infrastructure.Persistence;
using ErpCore.SharedKernel;

namespace ErpCore.Modules.Sales.Domain;

/// <summary>
/// The stored PDF of one posted invoice: where its bytes live, their SHA-256 and the renderer version that produced them. The row is
/// written once, in the transaction of the first download; every later serve re-hashes the file and refuses a mismatch, so an edited
/// document cannot pass for the one that was issued.
/// </summary>
internal sealed class InvoiceDocument : ITenantOwned
{
    private InvoiceDocument()
    {
        Path = string.Empty;
        Sha256 = string.Empty;
        RendererVersion = string.Empty;
    }

    public InvoiceDocumentId Id { get; private set; }

    public TenantId TenantId { get; private set; }

    public InvoiceId InvoiceId { get; private set; }

    public string Path { get; private set; }

    public string Sha256 { get; private set; }

    public string RendererVersion { get; private set; }

    public DateTimeOffset CreatedAt { get; private set; }

    public static InvoiceDocument Create(
        TenantId tenantId,
        InvoiceId invoiceId,
        string path,
        string sha256,
        string rendererVersion,
        DateTimeOffset now) =>
        new()
        {
            Id = InvoiceDocumentId.New(),
            TenantId = tenantId,
            InvoiceId = invoiceId,
            Path = path,
            Sha256 = sha256,
            RendererVersion = rendererVersion,
            CreatedAt = now,
        };
}
