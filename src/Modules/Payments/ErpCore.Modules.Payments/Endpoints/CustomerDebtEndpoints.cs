using System.Globalization;
using ErpCore.Infrastructure.Authorization;
using ErpCore.Infrastructure.Idempotency;
using ErpCore.Modules.Payments.Application;
using ErpCore.Modules.Payments.Contracts;
using ErpCore.SharedKernel;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;

namespace ErpCore.Modules.Payments.Endpoints;

/// <summary>What a customer owes in all, and a payment of it. Every amount is a decimal string.</summary>
internal static class CustomerDebtEndpoints
{
    public static RouteGroupBuilder MapCustomerDebts(this RouteGroupBuilder group)
    {
        group.MapGet("/customers/{id:guid}/debt", async (Guid id, ICustomerDebtService debts, CancellationToken cancellationToken) =>
            {
                var result = await debts.GetAsync(id, cancellationToken);
                return result.IsSuccess ? Results.Ok(Response(result.Value)) : Failure(result.Error!);
            })
            .RequirePermission(PaymentsPermissions.Read)
            .ScopeFiltered()
            .WithSummary("Reads what one customer owes")
            .WithDescription("`total` is everything left to pay: the posted invoices of every shop and the debts from before the program. `here` is what the signed-in member may take, and `rows` what it is made of, oldest first; `kind` is `invoice` or `opening_debt`. A member limited to some warehouses gets their invoices and the old debts, and of the others (another shop's, or of no shop) only their part of `total`. An overpaid invoice is not taken off the others, and order advance money that no invoice used is not counted. `oldAdvance` is what the customer's advances from the old program still hold: it is not taken off `total`, and it is null for a member limited to some warehouses and for a retail buyer. The retail buyer of a shop (`retailBuyer`) pays each invoice from the invoice, so nothing is added up for it: `total` and `here` are 0 and `rows` is empty.");

        group.MapPost("/customers/{id:guid}/payment", async (
                Guid id,
                CustomerPaymentBody body,
                HttpRequest request,
                ICustomerDebtService debts,
                CancellationToken cancellationToken) =>
            {
                if (PaymentsEndpoints.KeyMissing(request) is { } refused)
                {
                    return refused;
                }

                if (!DecimalText.TryParseAmount(body.Amount, out var amount))
                {
                    return PaymentsProblems.Failure(PaymentInput.AmountUnreadable);
                }

                var result = await debts.PayAsync(
                    new CustomerPaymentInput(id, body.Method, amount, body.WarehouseId, body.EmployeeId),
                    cancellationToken);
                return result.IsSuccess ? Created(result.Value) : Failure(result.Error!);
            })
            .RequirePermission(PaymentsPermissions.Write)
            .ScopeFiltered()
            .Idempotent<CustomerPaymentView>("payments", Created)
            .WithSummary("Takes a payment of a customer's debt")
            .WithDescription("Needs an `Idempotency-Key` header. The amount pays what the member may take, oldest document first, as one payment of each invoice or old debt, all or none, dated the company's today. `method` is `cash`, `card` or `bank`; a member limited to some warehouses takes `cash` or `card`. `warehouseId` names the till: a limited member with one shop leaves it out, one with several names their own. More than can be taken here is refused (`409` `payments.exceeds_customer_debt`); the retail buyer of a shop is refused (`409` `payments.retail_buyer_by_invoice`). Each payment is undone like any other, at `/api/payments/payments/{id}/reverse`.");

        group.MapGet("/payments/{id:guid}/take", async (Guid id, ICustomerDebtService debts, CancellationToken cancellationToken) =>
            {
                var result = await debts.TakeOfAsync(id, cancellationToken);
                return result.IsSuccess ? Results.Ok(Response(result.Value)) : Failure(result.Error!);
            })
            .RequirePermission(PaymentsPermissions.Read)
            .ScopeFiltered()
            .WithSummary("Reads the take a payment belongs to, for its receipt")
            .WithDescription("`documents` are the payments written by the same take as this one that still stand, oldest document first, and `amount` their sum; a payment recorded by itself is a take of one. `stillOwed` is everything its customer has left to pay now. For the retail buyer of a shop `documents` is empty and `stillOwed` null. A member limited to some warehouses gets an empty `documents` when the take paid a document that member may not see, and `404` `payments.payment_not_found` for a payment that is not theirs.");

        return group;
    }

    // The customer the route names is 404 when it is not there; the same code on a line of typed old debts stays 400.
    private static IResult Failure(Error error) => error.Code == "payments.customer_not_found"
        ? Results.Problem(
            statusCode: StatusCodes.Status404NotFound,
            title: error.Message,
            extensions: new Dictionary<string, object?> { ["code"] = error.Code })
        : PaymentsProblems.Failure(error);

    private static IResult Created(CustomerPaymentView view) => Results.Created(
        $"/api/payments/customers/{view.CustomerId}/debt",
        new
        {
            customerId = view.CustomerId,
            paymentDate = view.PaymentDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
            method = view.Method,
            amount = DecimalText.Amount(view.Amount),
            currency = view.Currency,
            warehouseId = view.WarehouseId,
            rows = view.Rows.Select(row => new
            {
                id = row.PaymentId,
                kind = row.Kind,
                documentId = row.DocumentId,
                number = row.Number,
                amount = DecimalText.Amount(row.Amount),
            }),
        });

    private static object Response(PaymentTake take) => new
    {
        customerName = take.CustomerName,
        currency = take.Currency,
        amount = DecimalText.Amount(take.Amount),
        stillOwed = take.StillOwed is { } owed ? DecimalText.Amount(owed) : null,
        documents = take.Documents.Select(row => new
        {
            paymentId = row.PaymentId,
            kind = row.Kind,
            documentId = row.DocumentId,
            number = row.Number,
            amount = DecimalText.Amount(row.Amount),
        }),
    };

    private static object Response(CustomerDebt debt) => new
    {
        customerId = debt.CustomerId,
        customerName = debt.CustomerName,
        currency = debt.Currency,
        total = DecimalText.Amount(debt.Total),
        here = DecimalText.Amount(debt.Here),
        retailBuyer = debt.RetailBuyer,
        rows = debt.Rows.Select(row => new
        {
            kind = row.Kind,
            id = row.Id,
            number = row.Number,
            date = row.Date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
            remaining = DecimalText.Amount(row.Remaining),
        }),
        oldAdvance = debt.OldAdvance is { } held ? DecimalText.Amount(held) : null,
    };
}

/// <summary>The body of a payment of a customer's debt. It has no date: the server writes today.</summary>
internal sealed record CustomerPaymentBody(string Method, string Amount, Guid? WarehouseId = null, Guid? EmployeeId = null);
