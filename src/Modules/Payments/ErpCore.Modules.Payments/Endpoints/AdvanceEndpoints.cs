using System.Globalization;
using ErpCore.Infrastructure.Authorization;
using ErpCore.Infrastructure.HeavyReads;
using ErpCore.Infrastructure.Idempotency;
using ErpCore.Modules.Payments.Application;
using ErpCore.Modules.Payments.Contracts;
using ErpCore.SharedKernel;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;

namespace ErpCore.Modules.Payments.Endpoints;

/// <summary>The routes of money taken in advance on a customer order: take it, give it back, undo a wrong row, take it back from an invoice, read an order's money.</summary>
internal static class AdvanceEndpoints
{
    public static RouteGroupBuilder MapAdvances(this RouteGroupBuilder group)
    {
        group.MapPost("/orders/{orderId:guid}/advances", async (
                Guid orderId,
                AdvanceBody body,
                HttpRequest request,
                IAdvanceService advances,
                CancellationToken cancellationToken) =>
            {
                if (PaymentsEndpoints.KeyMissing(request) is { } refused)
                {
                    return refused;
                }

                if (!DecimalText.TryParseAmount(body.Amount, out var amount))
                {
                    return PaymentsProblems.Failure(AmountFormat);
                }

                var result = await advances.TakeAsync(
                    new AdvanceInput(orderId, body.Date, body.Method, amount, body.WarehouseId, body.EmployeeId),
                    cancellationToken);
                return result.IsSuccess ? Created(result.Value) : PaymentsProblems.Failure(result.Error!);
            })
            .RequirePermission(PaymentsPermissions.Write)
            .ScopeFiltered()
            .Idempotent<AdvanceView>("payments", Created)
            .WithSummary("Takes money in advance on a customer order")
            .WithDescription("Needs an `Idempotency-Key` header. The money is dated the company's today: leave `date` out or send today. At most `canTake` of the order can be taken: what its goods not yet on a posted invoice are worth, less the money held. `warehouseId` names the till for cash and card; without it the order's warehouse is taken. `employeeId` names the employee; without it the signed-in user's own is taken. From the first money on the order keeps its customer and warehouse, and its lines while money is held. A member limited to some warehouses who names another date gets `409` `payments.date_not_today`. Refused with 409 for a VAT payer, an order marked for deletion or without a warehouse, and while the ledger has no account for customer advances.");

        group.MapPost("/orders/{orderId:guid}/advances/refunds", async (
                Guid orderId,
                AdvanceRefundBody body,
                HttpRequest request,
                IAdvanceService advances,
                CancellationToken cancellationToken) =>
            {
                if (PaymentsEndpoints.KeyMissing(request) is { } refused)
                {
                    return refused;
                }

                if (!DecimalText.TryParseAmount(body.Amount, out var amount))
                {
                    return PaymentsProblems.Failure(AmountFormat);
                }

                var result = await advances.GiveBackAsync(
                    new AdvanceRefundInput(orderId, body.Method, amount, body.Reason, body.WarehouseId, body.EmployeeId),
                    cancellationToken);
                return result.IsSuccess ? Created(result.Value) : PaymentsProblems.Failure(result.Error!);
            })
            .RequirePermission(PaymentsPermissions.Refund)
            .ScopeFiltered()
            .Idempotent<AdvanceView>("payments", Created)
            .WithSummary("Gives advance money of a customer order back")
            .WithDescription("Needs an `Idempotency-Key` header. At most the money held on the order, dated the company's today. Cash is given back up to the cash taken on the order; more needs `payments.reverse` too, else `409` `payments.cash_above_taken`, with `most` and `currency` for who has `payments.read`. `reason` is required: 1 to 500 characters on one line. The answer is the row of the order's money: kind `refund`, amount negative.");

        group.MapPost("/advances/{id:guid}/reverse", async (
                Guid id,
                AdvanceReversalBody body,
                HttpRequest request,
                IAdvanceService advances,
                CancellationToken cancellationToken) =>
            {
                if (PaymentsEndpoints.KeyMissing(request) is { } refused)
                {
                    return refused;
                }

                var result = await advances.UndoAsync(id, body.Reason, cancellationToken);
                return result.IsSuccess ? Created(result.Value) : PaymentsProblems.Failure(result.Error!);
            })
            .RequirePermission(PaymentsPermissions.Reverse)
            .ScopeFiltered()
            .Idempotent<AdvanceView>("payments", Created)
            .WithSummary("Undoes advance money that was taken or given back by mistake")
            .WithDescription("Needs an `Idempotency-Key` header. Adds a second row with the opposite amount, dated the company's today; the first one stays. `reason` is 1 to 500 characters on one line. Money taken can be undone while the order still holds that much; undoing a give-back follows the rules of taking money. Money really returned to a buyer is a give-back, not an undo.");

        group.MapPost("/advance-applications/{id:guid}/reverse", async (
                Guid id,
                AdvanceReversalBody body,
                HttpRequest request,
                IAdvanceService advances,
                CancellationToken cancellationToken) =>
            {
                if (PaymentsEndpoints.KeyMissing(request) is { } refused)
                {
                    return refused;
                }

                var result = await advances.TakeBackAsync(id, body.Reason, cancellationToken);
                return result.IsSuccess ? TakenBack(result.Value) : PaymentsProblems.Failure(result.Error!);
            })
            .RequirePermission(PaymentsPermissions.Reverse)
            .ScopeFiltered()
            .Idempotent<AdvanceApplicationView>("payments", TakenBack)
            .WithSummary("Takes advance money back from an invoice to its customer order")
            .WithDescription("Needs an `Idempotency-Key` header. `id` is one of the order's `applications`. Adds a second row with the opposite amount, dated the company's today, or the day the money was used if that is later; the first one stays. The invoice owes the amount again and the order holds it again, so it can be given back. The invoice does not use the order's money a second time: it is paid the ordinary way. `reason` is 1 to 500 characters on one line. Refused with 409 while money given back on the invoice rests on it, and for an order marked for deletion.");

        group.MapGet("/orders/{orderId:guid}/advances", async (
                Guid orderId,
                IAdvanceService advances,
                CancellationToken cancellationToken) =>
            {
                var result = await advances.ReadAsync(orderId, cancellationToken);
                return result.IsSuccess ? Results.Ok(Response(result.Value)) : PaymentsProblems.Failure(result.Error!);
            })
            .RequirePermission(PaymentsPermissions.Read)
            .ScopeFiltered()
            .WithSummary("Reads the advance money of one customer order")
            .WithDescription("`held` is what was taken less what was given back or used on invoices; `canTake` is how much more the order's open goods allow, `0.00` for a VAT payer, an order marked for deletion or without a warehouse. `rows` are newest first: kind `received` or `refund`, the amount positive when it raised what is held. An undone row names its undo in `reversedById`, and the undo names it in `reversesId`. `applications` are the amounts posted invoices used; one taken back names its opposite row in `reversedById`.");

        group.MapGet("/advances/held", async (string? date, IPaymentsService payments, CancellationToken cancellationToken) =>
            {
                var result = await payments.HeldAsync(date, cancellationToken);
                return result.IsSuccess ? Results.Ok(Response(result.Value)) : PaymentsProblems.Failure(result.Error!);
            })
            .HeavyRead()
            .RequirePermission(PaymentsPermissions.Read)
            .ScopeFiltered()
            .WithSummary("Lists the customer orders that hold advance money at the end of a date")
            .WithDescription("`date` (yyyy-MM-dd, 2000 to 2100) is the company's today when left out. `amount` is what was taken on the order less what was given back or used on invoices, each by its own date; orders holding nothing are left out. `total` over all warehouses is the balance of the account for customer advances on that date. A member limited to some warehouses gets the orders of those only.");

        return group;
    }

    private static object Response(HeldMoney held) => new
    {
        date = Day(held.Date),
        currency = held.Currency,
        total = DecimalText.Amount(held.Orders.Sum(order => order.Amount)),
        orders = held.Orders.Select(PaymentsEndpoints.Response),
    };

    private static readonly Error AmountFormat = new("payments.amount_format", "An amount is a decimal string.");

    /// <summary>The answer to a recorded row; the idempotency key stores exactly this, inside the same transaction.</summary>
    private static IResult Created(AdvanceView row) => Results.Created($"/api/payments/orders/{row.OrderId}/advances", Response(row));

    private static IResult TakenBack(AdvanceApplicationView row) =>
        Results.Created($"/api/payments/orders/{row.OrderId}/advances", Response(row));

    private static object Response(OrderAdvancesView money) => new
    {
        orderId = money.OrderId,
        currency = money.Currency,
        held = DecimalText.Amount(money.Held),
        canTake = DecimalText.Amount(money.CanTake),
        rows = money.Rows.Select(Response),
        applications = money.Applications.Select(Response),
    };

    private static object Response(AdvanceApplicationView row) => new
    {
        id = row.Id,
        orderId = row.OrderId,
        invoiceId = row.InvoiceId,
        date = Day(row.Date),
        amount = DecimalText.Amount(row.Amount),
        reversesId = row.ReversesId,
        reversedById = row.ReversedById,
        reason = row.Reason,
        createdAt = row.CreatedAt,
        createdBy = row.CreatedBy,
    };

    private static object Response(AdvanceView row) => new
    {
        id = row.Id,
        orderId = row.OrderId,
        kind = row.Kind,
        date = Day(row.Date),
        method = row.Method,
        amount = DecimalText.Amount(row.Amount),
        currency = row.Currency,
        warehouseId = row.WarehouseId,
        reversesId = row.ReversesId,
        reversedById = row.ReversedById,
        reason = row.Reason,
        employeeId = row.EmployeeId,
        employeeName = row.EmployeeName,
        createdAt = row.CreatedAt,
        createdBy = row.CreatedBy,
    };

    private static string Day(DateOnly date) => date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
}

/// <summary>The body of money taken on an order: a positive amount as a decimal string.</summary>
internal sealed record AdvanceBody(string? Method = null, string? Amount = null, string? Date = null, Guid? WarehouseId = null, Guid? EmployeeId = null);

/// <summary>The body of money given back: it names no date, because the server writes today.</summary>
internal sealed record AdvanceRefundBody(string? Method = null, string? Amount = null, string? Reason = null, Guid? WarehouseId = null, Guid? EmployeeId = null);

/// <summary>The body of an undo, dated today by the server.</summary>
internal sealed record AdvanceReversalBody(string? Reason = null);
