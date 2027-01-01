using ErpCore.Infrastructure.Authorization;
using System.Net;
using ErpCore.Infrastructure.Email;
using ErpCore.Infrastructure.Tenancy;
using ErpCore.Modules.Identity.Contracts;
using ErpCore.Modules.Sales.Application;
using ErpCore.Modules.Sales.Domain;
using ErpCore.SharedKernel;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace ErpCore.Modules.Sales.Infrastructure;

/// <summary>
/// Sends a posted document to the buyer's snapshot address. Both the acting member and the company owner must have confirmed their
/// mail, the recipient is never taken from the request, and the caps are checked under one advisory lock per company so parallel
/// requests cannot slip past them: three sends per invoice per day, a rolling hour per company, and a database-counted daily cap
/// for the whole instance. The attempt is recorded (<c>queued</c>) and committed before the transport is called, so a slow or failing
/// SMTP server neither holds the lock nor loses the attempt: it is marked <c>sent</c> or <c>failed</c> afterwards, and both count.
/// </summary>
internal sealed partial class InvoiceSender(
    SalesDbContext db,
    IInvoiceDocuments documents,
    IEmailConfirmationQuery confirmations,
    IEmailTransport email,
    ITenantContext tenant,
    IOptions<SendOptions> options,
    IClock clock,
    ILogger<InvoiceSender> log,
    IDataScope dataScope) : IInvoiceSender
{
    private const int PerInvoicePerDay = 3;

    public async Task<Result> SendAsync(Guid invoiceId, CancellationToken cancellationToken)
    {
        var id = new InvoiceId(invoiceId);
        var invoice = await db.Invoices.AsNoTracking().FirstOrDefaultAsync(entity => entity.Id == id, cancellationToken);
        if (invoice is null || !await dataScope.SeesAsync(invoice.WarehouseId, cancellationToken))
        {
            return Result.Failure(new Error("sales.invoice_not_found", $"No invoice has the id {invoiceId}."));
        }

        if (invoice.Status != InvoiceStatus.Posted || invoice.Number is null)
        {
            return Result.Failure(new Error("sales.invoice_not_posted", "A draft cannot be sent; post the invoice first."));
        }

        if (invoice.BuyerEmail is not { Length: > 0 } recipient)
        {
            return Result.Failure(new Error(
                "sales.recipient_missing",
                "The invoice carries no buyer email; add one to the customer and post the invoice again."));
        }

        var (senderConfirmed, ownerConfirmed) = await confirmations.AreConfirmedAsync(
            invoice.TenantId,
            tenant.UserId ?? Guid.Empty,
            cancellationToken);
        if (!senderConfirmed)
        {
            return Result.Failure(new Error("sales.sender_unconfirmed", "Confirm your own email address before sending documents."));
        }

        if (!ownerConfirmed)
        {
            return Result.Failure(new Error(
                "sales.owner_unconfirmed",
                "The company owner has not confirmed their email address; a document cannot leave in the company's name yet."));
        }

        // Rendering may write the stored document; it must finish before this method's own transaction opens.
        var pdf = await documents.GetPdfAsync(invoiceId, InvoicePrintForm.Full, cancellationToken);
        if (pdf.IsFailure)
        {
            return Result.Failure(pdf.Error!);
        }

        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);

        // One send at a time per company: the caps below are only true under this lock.
        await db.Database.ExecuteSqlAsync(
            $"SELECT pg_advisory_xact_lock(hashtext({"sales.send:" + invoice.TenantId.Value}))",
            cancellationToken);

        var now = clock.UtcNow;
        var dayStart = new DateTimeOffset(now.UtcDateTime.Date, TimeSpan.Zero);
        var hourAgo = now.AddHours(-1);

        if (await db.InvoiceDeliveries.CountAsync(delivery => delivery.InvoiceId == id && delivery.SentAt >= dayStart, cancellationToken)
            >= PerInvoicePerDay)
        {
            return RateLimited($"Invoice {invoice.Number} was already sent {PerInvoicePerDay} times today.");
        }

        if (await db.InvoiceDeliveries.CountAsync(delivery => delivery.SentAt >= hourAgo, cancellationToken)
            >= options.Value.PerTenantPerHour)
        {
            return RateLimited($"The company reached its {options.Value.PerTenantPerHour} sends per hour.");
        }

        var instanceSends = await db.Database
            .SqlQuery<long>($"SELECT sales.instance_sends_since({dayStart}) AS \"Value\"")
            .SingleAsync(cancellationToken);
        if (instanceSends >= options.Value.GlobalDailyCap)
        {
            return RateLimited($"The instance reached its {options.Value.GlobalDailyCap} sends per day.");
        }

        var delivery = InvoiceDelivery.Create(
            invoice.TenantId,
            invoice.Id,
            recipient,
            tenant.UserId,
            now,
            "queued",
            providerMessageId: null);
        db.InvoiceDeliveries.Add(delivery);
        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);

        // The lock and the connection are released before the network call: a hanging SMTP server must not block the company's
        // other sends, and a transport failure must leave the attempt behind for the caps to count.
        try
        {
            await email.SendAsync(Message(invoice, recipient, pdf.Value), cancellationToken);
            delivery.MarkSent();
        }
        catch
        {
            delivery.MarkFailed();
            await db.SaveChangesAsync(CancellationToken.None);
            throw;
        }

        await db.SaveChangesAsync(cancellationToken);
        LogSent(log, invoice.Number, invoice.Id.Value);
        return Result.Success();
    }

    /// <summary>Both names are typed by the company that sends, so neither may bring a web address into the mail (ERPCO-1001).</summary>
    internal static EmailMessage Message(Invoice invoice, string recipient, InvoiceFile pdf)
    {
        var buyerName = MailText.WithoutWebAddress(invoice.BuyerName ?? "customer");
        var sellerName = invoice.SellerName is { } name ? MailText.WithoutWebAddress(name) : null;
        var buyer = WebUtility.HtmlEncode(buyerName);
        var seller = WebUtility.HtmlEncode(sellerName ?? "the seller");
        var number = invoice.Number!;
        var amount = invoice.GrossAmount.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture);
        return new EmailMessage(
            recipient,
            $"Invoice {number} from {sellerName ?? "ErpCore"}",
            $"Dear {buyerName},\r\n\r\n"
            + $"Please find invoice {number} for {amount} {invoice.Currency} attached.\r\n\r\n"
            + $"{sellerName ?? "The seller"}",
            $"<p>Dear {buyer},</p><p>Please find invoice <strong>{number}</strong> for {amount} {invoice.Currency} attached.</p><p>{seller}</p>",
            [new EmailAttachment(pdf.FileName, "application/pdf", pdf.Content)]);
    }

    private static Result RateLimited(string message) =>
        Result.Failure(new Error("sales.send_rate_limited", message));

    [LoggerMessage(Level = LogLevel.Information, Message = "Invoice {Number} ({InvoiceId}) was sent to its buyer")]
    private static partial void LogSent(ILogger logger, string number, Guid invoiceId);
}
