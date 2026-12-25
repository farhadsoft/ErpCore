using ErpCore.SharedKernel;

namespace ErpCore.Modules.Sales.Application;

/// <summary>What a caller gets for a posted document: the exact bytes that were issued and the name a browser saves them under.</summary>
internal sealed record InvoiceFile(byte[] Content, string FileName);

/// <summary>
/// The two print forms of a document (decision 101). <see cref="Simple"/> leaves out the tax number of the seller and of the buyer,
/// and only a document of a company that was not a VAT payer has it.
/// </summary>
internal enum InvoicePrintForm
{
    Full,
    Simple,
}

/// <summary>The stored PDF of a posted invoice, rendered on first demand and served from storage afterwards.</summary>
internal interface IInvoiceDocuments
{
    /// <summary>The full form is the stored file; the simple one is rendered from the posted copy on each call and never stored.</summary>
    Task<Result<InvoiceFile>> GetPdfAsync(Guid invoiceId, InvoicePrintForm form, CancellationToken cancellationToken);

    /// <summary>A draft rendered in the posted layout with a draft watermark and no number; fresh each call, never stored.</summary>
    Task<Result<InvoiceFile>> GetDraftPreviewAsync(Guid invoiceId, InvoicePrintForm form, CancellationToken cancellationToken);
}

/// <summary>Sends the stored PDF of a posted invoice to the buyer's snapshot address, subject to the confirmation and rate limits.</summary>
internal interface IInvoiceSender
{
    Task<Result> SendAsync(Guid invoiceId, CancellationToken cancellationToken);
}

/// <summary>
/// The caps that keep an invoice mail loop from becoming an outage. Both are per instance window here; the instance-wide daily cap is
/// counted in the database (<c>sales.instance_sends_since</c>) so a second container still sees the first one's sends.
/// </summary>
internal sealed class SendOptions
{
    public const string Section = "Sales:Send";

    /// <summary>How many documents one company may send in any rolling hour.</summary>
    public int PerTenantPerHour { get; set; } = 20;

    /// <summary>How many documents all companies may send in one UTC day.</summary>
    public int GlobalDailyCap { get; set; } = 500;
}
