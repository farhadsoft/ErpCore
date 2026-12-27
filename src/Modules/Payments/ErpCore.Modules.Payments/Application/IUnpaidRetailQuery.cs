namespace ErpCore.Modules.Payments.Application;

/// <summary>The unpaid sales to the retail buyers of the shops.</summary>
internal interface IUnpaidRetailQuery
{
    /// <summary>
    /// Every posted invoice of a shop's retail buyer that owes money today, by number; <paramref name="warehouseId"/> keeps the
    /// invoices of one shop.
    /// </summary>
    Task<UnpaidRetail> ListAsync(Guid? warehouseId, CancellationToken cancellationToken);
}

/// <summary>The unpaid invoices and what they owe together, in the company's base currency.</summary>
internal sealed record UnpaidRetail(string Currency, decimal Total, IReadOnlyList<UnpaidRetailInvoice> Invoices);

internal sealed record UnpaidRetailInvoice(Guid InvoiceId, string Number, decimal Outstanding);
