using ErpCore.SharedKernel;

namespace ErpCore.Modules.Payments.Application;

/// <summary>What a customer owes in all, and taking a payment of it (ERPCO-802, ERPCO-803, decision 191).</summary>
internal interface ICustomerDebtService
{
    Task<Result<CustomerDebt>> GetAsync(Guid customerId, CancellationToken cancellationToken);

    Task<Result<CustomerPaymentView>> PayAsync(CustomerPaymentInput input, CancellationToken cancellationToken);

    /// <summary>The take a payment belongs to, for its receipt (ERPCO-843, decision 198).</summary>
    Task<Result<PaymentTake>> TakeOfAsync(Guid paymentId, CancellationToken cancellationToken);
}

/// <summary>
/// What one take paid and what its customer still owes in all. <paramref name="Documents"/> holds the payments of the take that still
/// stand, oldest document first, and <paramref name="Amount"/> is their sum. It is empty, and the sum 0, for a shop's retail buyer and for a
/// member who may not see every document of the take, and then there is no name either: each payment has the receipt of its own document only.
/// </summary>
internal sealed record PaymentTake(
    string? CustomerName,
    string Currency,
    decimal Amount,
    IReadOnlyList<CustomerPaymentRow> Documents,
    decimal? StillOwed);

/// <summary>
/// <paramref name="Total"/> is everything the customer has left to pay, of every shop and from before the program.
/// <paramref name="Here"/> is what this member may take, and <paramref name="Rows"/> what it is made of, oldest first. Of the invoices not taken
/// here (another shop's, or of no shop) only their part of the total is told: no number, id or shop. A shop's retail buyer is not added up: all is 0 and empty.
/// <paramref name="OldAdvance"/> is what the customer's advances from the old program still hold, never taken off the total; null for a
/// member limited to some shops, because they belong to none.
/// </summary>
internal sealed record CustomerDebt(
    Guid CustomerId,
    string CustomerName,
    string Currency,
    decimal Total,
    decimal Here,
    bool RetailBuyer,
    IReadOnlyList<CustomerDebtRow> Rows,
    decimal? OldAdvance = null);

/// <summary>One thing still owed: an invoice (<c>invoice</c>) or a debt from before the program (<c>opening_debt</c>).</summary>
internal sealed record CustomerDebtRow(string Kind, Guid Id, string Number, DateOnly Date, decimal Remaining);

/// <summary>A payment of a customer's debt. It has no date: the server writes the company's today.</summary>
internal sealed record CustomerPaymentInput(Guid CustomerId, string Method, decimal Amount, Guid? WarehouseId = null, Guid? EmployeeId = null);

/// <summary>What one take wrote: one payment for each document it paid, oldest first.</summary>
internal sealed record CustomerPaymentView(
    Guid CustomerId,
    DateOnly PaymentDate,
    string Method,
    decimal Amount,
    string Currency,
    Guid? WarehouseId,
    IReadOnlyList<CustomerPaymentRow> Rows);

internal sealed record CustomerPaymentRow(Guid PaymentId, string Kind, Guid DocumentId, string Number, decimal Amount);
