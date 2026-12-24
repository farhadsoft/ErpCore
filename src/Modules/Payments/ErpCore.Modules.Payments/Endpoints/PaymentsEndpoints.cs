using System.Globalization;
using ErpCore.Infrastructure.Authorization;
using ErpCore.Infrastructure.Idempotency;
using ErpCore.Modules.Payments.Infrastructure;
using ErpCore.Modules.Payments.Application;
using ErpCore.Modules.Payments.Contracts;
using ErpCore.SharedKernel;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;

namespace ErpCore.Modules.Payments.Endpoints;

/// <summary>
/// The payment routes: record a payment against a posted invoice, read the payments of one invoice, and read what an invoice still
/// owes. Every amount on the wire is a decimal string.
/// </summary>
internal static class PaymentsEndpoints
{
    public static RouteGroupBuilder MapPayments(this RouteGroupBuilder group)
    {
        group.MapPost("/payments", async (PaymentBody body, IPaymentsService payments, CancellationToken cancellationToken) =>
            {
                if (!DecimalText.TryParseAmount(body.Amount, out var amount)
                    || !DateOnly.TryParseExact(body.PaymentDate, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date))
                {
                    return PaymentsProblems.Failure(new Error(
                        "payments.amount_format",
                        "An amount is a decimal string and a payment date is yyyy-MM-dd."));
                }

                var result = await payments.RecordAsync(new PaymentInput(body.InvoiceId, date, body.Method, amount), cancellationToken);
                return result.IsSuccess ? Created(result.Value) : PaymentsProblems.Failure(result.Error!);
            })
            .RequirePermission(PaymentsPermissions.Write)
            .Idempotent<PaymentView>("payments", Created)
            .WithSummary("Records a payment against a posted invoice")
            .WithDescription("An `Idempotency-Key` header makes the record repeatable: a repeat replays the first answer with Idempotent-Replay: true for 24 hours.");

        group.MapGet("/payments", async (
                Guid? invoiceId,
                DateOnly? from,
                DateOnly? to,
                IPaymentsService payments,
                CancellationToken cancellationToken) =>
            {
                var result = await payments.ListAsync(invoiceId, cancellationToken, from, to);
                return result.IsSuccess
                    ? Results.Ok(result.Value.Select(Response))
                    : PaymentsProblems.Failure(result.Error!);
            })
            .RequirePermission(PaymentsPermissions.Read)
            .WithSummary("Lists the payments of the company, newest first, optionally of one invoice")
            .WithDescription("`from` and `to` (yyyy-MM-dd, inclusive) bound the payment date.");

        group.MapGet("/receivables/{invoiceId:guid}", async (
                Guid invoiceId,
                IPaymentsService payments,
                CancellationToken cancellationToken) =>
            {
                var result = await payments.ReceivableAsync(invoiceId, cancellationToken);
                return result.IsSuccess
                    ? Results.Ok(new
                    {
                        invoiceId = result.Value.InvoiceId,
                        gross = DecimalText.Amount(result.Value.Gross.Amount),
                        credited = DecimalText.Amount(result.Value.Credited.Amount),
                        paid = DecimalText.Amount(result.Value.Paid.Amount),
                        outstanding = DecimalText.Amount(result.Value.Outstanding.Amount),
                        currency = result.Value.Gross.Currency.Code,
                    })
                    : PaymentsProblems.Failure(result.Error!);
            })
            .RequirePermission(PaymentsPermissions.Read)
            .WithSummary("Reads what one invoice still owes");

        return group;
    }

    /// <summary>The answer to a recorded payment; the idempotency key stores exactly this, inside the payment's transaction.</summary>
    private static IResult Created(PaymentView payment) => Results.Created($"/api/payments/{payment.Id}", Response(payment));

    private static object Response(PaymentView payment) => new
    {
        id = payment.Id,
        invoiceId = payment.InvoiceId,
        paymentDate = payment.PaymentDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
        method = payment.Method,
        amount = DecimalText.Amount(payment.Amount),
        currency = payment.Currency,
        createdAt = payment.CreatedAt,
        createdBy = payment.CreatedBy,
    };
}

/// <summary>The body of a payment: the amount is a decimal string, as everywhere else on the wire.</summary>
internal sealed record PaymentBody(Guid InvoiceId, string PaymentDate, string Method, string Amount);

/// <summary>Payments' RFC 7807 mapping: a missing invoice is 404, an overpayment is 409, everything else is the caller's input.</summary>
internal static class PaymentsProblems
{
    public static IResult Failure(Error error)
    {
        var status = error.Code switch
        {
            "payments.invoice_not_found" => StatusCodes.Status404NotFound,
            "payments.exceeds_outstanding" => StatusCodes.Status409Conflict,
            _ => StatusCodes.Status400BadRequest,
        };

        return Results.Problem(
            title: error.Message,
            statusCode: status,
            extensions: new Dictionary<string, object?>(error.Extensions ?? new Dictionary<string, object?>()) { ["code"] = error.Code });
    }
}
