using ErpCore.Infrastructure.Persistence;
using ErpCore.SharedKernel;
using Microsoft.AspNetCore.Identity;

namespace ErpCore.Modules.Sales.Domain;

/// <summary>
/// One attempt to send a posted document to its buyer. The caps count these rows, so an attempt that was refused before sending
/// leaves none: the row means the transport accepted the message. Rows are never deleted (<c>TablePrivileges.NoDelete</c>).
/// </summary>
internal sealed class InvoiceDelivery : ITenantOwned
{
    private InvoiceDelivery()
    {
        Recipient = string.Empty;
        Status = string.Empty;
    }

    public InvoiceDeliveryId Id { get; private set; }

    public TenantId TenantId { get; private set; }

    public InvoiceId InvoiceId { get; private set; }

    /// <summary>The buyer snapshot's address the message went to. Personal data, blanked by the audit trail.</summary>
    [PersonalData]
    public string Recipient { get; private set; }

    /// <summary>The member who sent it; null only when the transport was driven without a user (never through the API).</summary>
    public Guid? SentBy { get; private set; }

    public DateTimeOffset SentAt { get; private set; }

    /// <summary>What the transport reported: <c>sent</c> for a message it accepted.</summary>
    public string Status { get; private set; }

    /// <summary>The provider's own id, when the transport has one; the SMTP transport has none.</summary>
    public string? ProviderMessageId { get; private set; }

    public static InvoiceDelivery Create(
        TenantId tenantId,
        InvoiceId invoiceId,
        string recipient,
        Guid? sentBy,
        DateTimeOffset sentAt,
        string status,
        string? providerMessageId) =>
        new()
        {
            Id = InvoiceDeliveryId.New(),
            TenantId = tenantId,
            InvoiceId = invoiceId,
            Recipient = recipient,
            SentBy = sentBy,
            SentAt = sentAt,
            Status = status,
            ProviderMessageId = providerMessageId,
        };

    /// <summary>The transport accepted the message.</summary>
    public void MarkSent() => Status = "sent";

    /// <summary>The transport refused it; the row stays, because the attempt counts against the caps.</summary>
    public void MarkFailed() => Status = "failed";
}
