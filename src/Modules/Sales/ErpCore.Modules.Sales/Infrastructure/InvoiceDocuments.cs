using ErpCore.Infrastructure.Authorization;
using System.Security.Cryptography;
using System.Text.Json;
using ErpCore.Infrastructure.Storage;
using ErpCore.Modules.Catalog.Contracts;
using ErpCore.Modules.Identity.Contracts;
using ErpCore.Modules.Parties.Contracts;
using ErpCore.Modules.Sales.Application;
using ErpCore.Modules.Sales.Domain;
using ErpCore.Modules.Sales.Infrastructure.Pdf;
using ErpCore.SharedKernel;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace ErpCore.Modules.Sales.Infrastructure;

/// <summary>
/// The posted document's PDF, rendered once and served from storage afterwards. The first download holds an advisory lock on the
/// invoice, adopts a file an earlier attempt left behind or renders a new one, records its SHA-256 in the same transaction and only
/// then commits; every serve re-hashes the bytes, so a tampered file is an integrity error, never a plausible invoice.
/// </summary>
internal sealed partial class InvoiceDocuments(
    SalesDbContext db,
    IFileStorage storage,
    ITenantProfileQuery profiles,
    IPartyQuery parties,
    IVatStatusReader vatStatuses,
    IClock clock,
    ILogger<InvoiceDocuments> log,
    IDataScope dataScope,
    UnissuedPaperGate unissued) : IInvoiceDocuments
{
    private static readonly JsonSerializerOptions Json = new() { PropertyNameCaseInsensitive = true };

    public async Task<Result<InvoiceFile>> GetPdfAsync(Guid invoiceId, InvoicePrintForm form, CancellationToken cancellationToken)
    {
        var id = new InvoiceId(invoiceId);
        var invoice = await db.Invoices.AsNoTracking().FirstOrDefaultAsync(entity => entity.Id == id, cancellationToken);
        if (invoice is null || !await dataScope.SeesAsync(invoice.WarehouseId, cancellationToken))
        {
            return Result.Failure<InvoiceFile>(new Error(
                "sales.invoice_not_found",
                $"No invoice has the id {invoiceId}."));
        }

        if (invoice.Status != InvoiceStatus.Posted || invoice.Number is null)
        {
            return Result.Failure<InvoiceFile>(new Error(
                "sales.invoice_not_posted",
                "A draft has no document; post the invoice first."));
        }

        var baseName = invoice.Number.Replace('/', '-');
        if (form == InvoicePrintForm.Simple)
        {
            return await SimpleAsync(invoice, baseName, cancellationToken);
        }

        var fileName = baseName + ".pdf";

        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);

        // One first render per invoice: a second download waits here and then sees the row instead of rendering and overwriting.
        await db.Database.ExecuteSqlAsync(
            $"SELECT pg_advisory_xact_lock(hashtext({"sales.document:" + invoiceId}))",
            cancellationToken);

        var document = await db.InvoiceDocuments.AsNoTracking()
            .FirstOrDefaultAsync(entity => entity.InvoiceId == id, cancellationToken);

        byte[] content;
        if (document is null)
        {
            var profile = await profiles.GetCurrentAsync(cancellationToken);
            var labels = InvoiceLabels.For(profile?.CountryCode);
            var path = $"tenants/{invoice.TenantId.Value:N}/invoices/{invoice.Id.Value:N}.pdf";
            var adopted = await TryReadAsync(path, cancellationToken);
            if (adopted is null)
            {
                content = await RenderAsync(invoice, Seller(invoice), Buyer(invoice), profile, labels, isDraft: false, cancellationToken);
                await using var source = new MemoryStream(content, writable: false);
                await storage.SaveAsync(path, source, cancellationToken);
            }
            else
            {
                // An earlier attempt saved the file but its transaction rolled back: adopt those bytes instead of re-rendering.
                content = adopted;
            }

            db.InvoiceDocuments.Add(InvoiceDocument.Create(
                invoice.TenantId,
                invoice.Id,
                path,
                Hash(content),
                InvoicePdfRenderer.VersionFor(labels),
                clock.UtcNow));
            await db.SaveChangesAsync(cancellationToken);
        }
        else
        {
            var stored = await TryReadAsync(document.Path, cancellationToken);
            if (stored is null)
            {
                return Result.Failure<InvoiceFile>(Integrity(invoiceId, "the stored file is missing"));
            }

            content = stored;
        }

        await transaction.CommitAsync(cancellationToken);

        var expected = document?.Sha256;
        if (expected is not null && !string.Equals(Hash(content), expected, StringComparison.Ordinal))
        {
            return Result.Failure<InvoiceFile>(Integrity(invoiceId, "the stored bytes do not match the recorded SHA-256"));
        }

        return Result.Success(new InvoiceFile(content, fileName));
    }

    /// <summary>
    /// The posted copy without the two tax numbers, rendered now: it writes no document row and no file, so the issued document and
    /// its hash stay the full form.
    /// </summary>
    private async Task<Result<InvoiceFile>> SimpleAsync(Invoice invoice, string baseName, CancellationToken cancellationToken)
    {
        var profile = await profiles.GetCurrentAsync(cancellationToken);
        if (SimpleRefusal(invoice, profile?.CountryCode) is { } refusal)
        {
            return Result.Failure<InvoiceFile>(refusal);
        }

        var entered = await unissued.EnterAsync(invoice.TenantId, cancellationToken);
        if (entered.IsFailure)
        {
            return Result.Failure<InvoiceFile>(entered.Error!);
        }

        using var turn = entered.Value;
        var content = await RenderAsync(
            invoice,
            Seller(invoice) with { TaxId = null },
            Buyer(invoice) with { TaxId = null },
            profile,
            InvoiceLabels.For(profile?.CountryCode),
            isDraft: false,
            cancellationToken);
        return Result.Success(new InvoiceFile(content, baseName + "-simple.pdf"));
    }

    public async Task<Result<InvoiceFile>> GetDraftPreviewAsync(
        Guid invoiceId,
        InvoicePrintForm form,
        CancellationToken cancellationToken)
    {
        var id = new InvoiceId(invoiceId);
        var invoice = await db.Invoices.AsNoTracking().FirstOrDefaultAsync(entity => entity.Id == id, cancellationToken);
        if (invoice is null || !await dataScope.SeesAsync(invoice.WarehouseId, cancellationToken))
        {
            return Result.Failure<InvoiceFile>(new Error(
                "sales.invoice_not_found",
                $"No invoice has the id {invoiceId}."));
        }

        if (!invoice.IsDraft)
        {
            return Result.Failure<InvoiceFile>(new Error(
                "sales.invoice_posted",
                "A posted invoice has its issued document; download its PDF instead of a preview."));
        }

        // The rule posting applies (GH #89): a draft priced under the other status would print VAT wrongly. A credit note keeps its
        // invoice's treatment, so it is never refused. No lock: nothing is written, and posting checks again.
        if (invoice.Kind == InvoiceKind.Invoice
            && invoice.IsVatPayer != await vatStatuses.IsPayerOnAsync(invoice.IssueDate, cancellationToken))
        {
            return Result.Failure<InvoiceFile>(new Error(
                "sales.vat_status_changed",
                "VAT status changed, open and save the document."));
        }

        var profile = await profiles.GetCurrentAsync(cancellationToken);
        if (form == InvoicePrintForm.Simple && SimpleRefusal(invoice, profile?.CountryCode) is { } refusal)
        {
            return Result.Failure<InvoiceFile>(refusal);
        }

        // A draft has no snapshot yet: it prints the customer and the company as they are now, which is what posting would freeze.
        var buyer = await parties.GetAsync(invoice.CustomerId, cancellationToken);
        var seller = new DocumentParty(profile?.Name, profile?.TaxId, AddressLines(
            profile?.Address?.Line1,
            profile?.Address?.Line2,
            profile?.Address is { } company ? Postal(company.PostalCode, company.City) : null,
            null), profile?.Phone);
        var buyerParty = new DocumentParty(buyer?.Name, buyer?.TaxId, AddressLines(
            buyer?.Address?.Line1,
            buyer?.Address?.Line2,
            buyer?.Address is { } address ? Postal(address.PostalCode, address.City) : null,
            buyer?.Address?.Country));

        if (form == InvoicePrintForm.Simple)
        {
            seller = seller with { TaxId = null };
            buyerParty = buyerParty with { TaxId = null };
        }

        // After every check, so that a refused request takes no turn.
        var entered = await unissued.EnterAsync(invoice.TenantId, cancellationToken);
        if (entered.IsFailure)
        {
            return Result.Failure<InvoiceFile>(entered.Error!);
        }

        using var turn = entered.Value;

        // Rendered fresh on every request and never written to storage or the document table: only posting issues a document.
        var labels = InvoiceLabels.For(profile?.CountryCode);
        var content = await RenderAsync(invoice, seller, buyerParty, profile, labels, isDraft: true, cancellationToken);
        return Result.Success(new InvoiceFile(content, labels.DraftWatermark + ".pdf"));
    }

    /// <summary>The bytes of the stored file, or null when nothing is stored at that key yet.</summary>
    private async Task<byte[]?> TryReadAsync(string path, CancellationToken cancellationToken)
    {
        try
        {
            await using var stream = await storage.OpenReadAsync(path, cancellationToken);
            using var buffer = new MemoryStream();
            await stream.CopyToAsync(buffer, cancellationToken);
            return buffer.ToArray();
        }
        catch (Exception exception) when (exception is FileNotFoundException or DirectoryNotFoundException)
        {
            // Nothing has been stored at this key yet: the tenant directory itself may not exist before the first render.
            return null;
        }
    }

    private async Task<byte[]> RenderAsync(
        Invoice invoice,
        DocumentParty seller,
        DocumentParty buyer,
        TenantProfile? profile,
        InvoiceLabels labels,
        bool isDraft,
        CancellationToken cancellationToken)
    {
        var lines = await db.InvoiceLines.AsNoTracking()
            .Where(line => line.InvoiceId == invoice.Id)
            .OrderBy(line => line.LineNo)
            .ToListAsync(cancellationToken);

        string? correctedNumber = null;
        if (invoice.CorrectsInvoiceId is { } correctedId)
        {
            correctedNumber = await db.Invoices.AsNoTracking()
                .Where(entity => entity.Id == correctedId)
                .Select(entity => entity.Number)
                .FirstOrDefaultAsync(cancellationToken);
        }

        var model = new InvoiceDocumentModel(
            labels,
            invoice.IsPriceChange ? labels.PriceCreditTitle
                : invoice.Kind == InvoiceKind.CreditNote ? labels.ReturnCreditTitle
                : labels.InvoiceTitle,
            isDraft ? string.Empty : invoice.Number!,
            invoice.IssueDate,
            invoice.SaleDate,
            // A credit note (a return or a lower price) asks for no payment, so it prints no payment term.
            invoice.Kind == InvoiceKind.CreditNote ? null : invoice.DueDate,
            correctedNumber,
            invoice.Currency,
            invoice.PostedAt?.UtcDateTime ?? clock.UtcNow.UtcDateTime,
            seller,
            buyer,
            lines.Select(line => new InvoiceLineModel(
                line.LineNo,
                line.ProductName,
                line.Quantity,
                line.UnitCode,
                line.UnitPrice,
                line.DiscountPercent,
                line.NetAmount,
                line.VatPercent,
                line.VatCategory,
                line.VatAmount,
                line.GrossAmount,
                line.NewUnitPrice,
                line.CharacteristicText)).ToList(),
            // One row per rate code, not per percent: PL zero-rated (0) and exempt (zw) are both 0 % and must never print as one row,
            // or the printed exempt-sales total would not reconcile with the table (art. 106e ust. 1 pkt 13 and 19).
            lines.GroupBy(line => new { line.VatRateCode, line.VatPercent, line.VatCategory })
                .OrderBy(group => group.Key.VatPercent)
                .ThenBy(group => group.Key.VatRateCode, StringComparer.Ordinal)
                .Select(group => new VatSummaryModel(
                    group.Key.VatPercent,
                    group.Key.VatCategory,
                    group.Sum(line => line.NetAmount),
                    group.Sum(line => line.VatAmount)))
                .ToList(),
            invoice.NetAmount,
            invoice.VatAmount,
            invoice.GrossAmount,
            // A draft's exempt total is not stored yet: it is the same sum posting computes (Q14). A posted document prints only
            // what posting stored, as before.
            isDraft
                ? lines.Where(line => line.VatCategory == VatCategory.Exempt).Sum(line => line.NetAmount)
                : invoice.ExemptAmount ?? 0m,
            invoice.ExemptionBasis,
            invoice.IsVatPayer,
            isDraft,
            profile?.DisplayFormat);

        return InvoicePdfRenderer.Render(model, await LogoAsync(profile, cancellationToken));
    }

    private async Task<byte[]?> LogoAsync(TenantProfile? profile, CancellationToken cancellationToken)
    {
        if (profile?.LogoPath is not { Length: > 0 } path)
        {
            return null;
        }

        var logo = await TryReadAsync(path, cancellationToken);
        if (logo is null)
        {
            // A missing logo is not a reason to withhold the document: it renders without it, and the operator sees why.
            LogMissingLogo(log, path);
        }

        return logo;
    }

    private static DocumentParty Seller(Invoice invoice)
    {
        var address = Parse<SellerAddressSnapshot>(invoice.SellerAddress);
        return new DocumentParty(invoice.SellerName, invoice.SellerTaxId, AddressLines(
            address?.Line1,
            address?.Line2,
            address?.City is { } city ? Postal(address.PostalCode, city) : null,
            null), address?.Phone);
    }

    private static DocumentParty Buyer(Invoice invoice)
    {
        var address = Parse<PartyAddressInfo>(invoice.BuyerAddress);
        return new DocumentParty(invoice.BuyerName, invoice.BuyerTaxId, AddressLines(
            address?.Line1,
            address?.Line2,
            address is null ? null : Postal(address.PostalCode, address.City),
            address?.Country));
    }

    private static List<string> AddressLines(params string?[] parts) =>
        parts.Where(part => !string.IsNullOrWhiteSpace(part)).Select(part => part!.Trim()).ToList();

    private static string? Postal(string? postalCode, string city) =>
        string.IsNullOrWhiteSpace(postalCode) ? city : $"{postalCode.Trim()} {city.Trim()}";

    /// <summary>The snapshot is our own JSON, but an older row or a hand edit must not turn a download into a crash.</summary>
    private static T? Parse<T>(string? json)
        where T : class
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return null;
        }

        try
        {
            return JsonSerializer.Deserialize<T>(json, Json);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static string Hash(byte[] content) => Convert.ToHexStringLower(SHA256.HashData(content));

    [LoggerMessage(Level = LogLevel.Warning, Message = "The company logo at {Path} is missing; the invoice is rendered without it")]
    private static partial void LogMissingLogo(ILogger logger, string path);

    /// <summary>
    /// The simple form belongs to a company of Azerbaijan only (decision 154), and there to a document issued while it was not a VAT
    /// payer: the flag is the document's own, never today's status (decision 101). Null: the form is allowed.
    /// </summary>
    private static Error? SimpleRefusal(Invoice invoice, string? countryCode)
    {
        var reason = countryCode != "AZ" ? "Only a company of Azerbaijan prints a document without the tax numbers."
            : invoice.IsVatPayer ? "A document with VAT is printed with the tax numbers."
            : null;
        return reason is null ? null : new Error("sales.print_form_not_allowed", reason);
    }

    private static Error Integrity(Guid invoiceId, string reason) =>
        new("sales.document_integrity", $"The stored document of invoice {invoiceId} failed its integrity check: {reason}.");
}
