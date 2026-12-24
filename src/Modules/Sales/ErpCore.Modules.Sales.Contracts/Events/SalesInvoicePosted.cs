using ErpCore.SharedKernel;

namespace ErpCore.Modules.Sales.Contracts;

/// <summary>
/// Published in the same transaction that posted the invoice: the ledger posts the journal entry from this, so it carries the money
/// per VAT rate, the cost of the goods the invoice moved, and the buyer. The credit note mirrors them.
/// Every amount is positive except <see cref="CostOfGoods"/>, which is negative when the goods left below a negative average cost.
/// </summary>
public sealed record SalesInvoicePosted(
    Guid InvoiceId,
    TenantId TenantId,
    string Number,
    DateOnly IssueDate,
    Guid CustomerId,
    Money Net,
    Money Vat,
    Money Gross,
    IReadOnlyList<SalesPostingLine> Lines,
    Money CostOfGoods,
    Guid? ActorUserId) : ICompanyEvent;

/// <summary>Published in the same transaction that posted the credit note; <see cref="InvoiceId"/> is the corrected invoice.</summary>
public sealed record SalesCreditNotePosted(
    Guid CreditNoteId,
    Guid InvoiceId,
    TenantId TenantId,
    string Number,
    DateOnly IssueDate,
    Guid CustomerId,
    Money Net,
    Money Vat,
    Money Gross,
    IReadOnlyList<SalesPostingLine> Lines,
    Money CostOfGoods,
    Guid? ActorUserId) : ICompanyEvent;

/// <summary>One posting line's money, aggregated per product kind and VAT rate: what the ledger needs to pick its revenue accounts.</summary>
public sealed record SalesPostingLine(string ProductKind, string VatRateCode, Money Net, Money Vat);
