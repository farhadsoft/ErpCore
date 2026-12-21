using ErpCore.Modules.Payments.Contracts;
using ErpCore.SharedKernel;

namespace ErpCore.Modules.Payments.Application;

/// <summary>What a payment looks like to its own endpoints; amounts stay decimal until the wire layer turns them into strings.</summary>
internal sealed record PaymentView(
    Guid Id,
    Guid InvoiceId,
    DateOnly PaymentDate,
    string Method,
    decimal Amount,
    string Currency,
    DateTimeOffset CreatedAt,
    Guid? CreatedBy);

/// <summary>The body of a payment: which invoice, when, how, and how much.</summary>
internal sealed record PaymentInput(Guid InvoiceId, DateOnly PaymentDate, string Method, decimal Amount);

internal interface IPaymentsService
{
    Task<Result<PaymentView>> RecordAsync(PaymentInput input, CancellationToken cancellationToken);

    /// <summary>The payments, newest payment date first; <paramref name="from"/> and <paramref name="to"/> bound the payment date, inclusive.</summary>
    Task<Result<IReadOnlyList<PaymentView>>> ListAsync(
        Guid? invoiceId,
        CancellationToken cancellationToken,
        DateOnly? from = null,
        DateOnly? to = null);

    Task<Result<ReceivableInfo>> ReceivableAsync(Guid invoiceId, CancellationToken cancellationToken);
}
