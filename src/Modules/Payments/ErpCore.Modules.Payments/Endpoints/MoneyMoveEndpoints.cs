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

/// <summary>Money moved between the tills and the bank, and the owner's money. Every amount is a decimal string.</summary>
internal static class MoneyMoveEndpoints
{
    private static readonly Error AmountFormat = new("payments.amount_format", "An amount is a decimal string.");

    public static RouteGroupBuilder MapMoneyMoves(this RouteGroupBuilder group)
    {
        group.MapPost("/transfers", async (
                TransferBody body,
                HttpRequest request,
                IMoneyMoveService moves,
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

                var result = await moves.TransferAsync(
                    new TransferInput(
                        body.Date,
                        body.FromMethod,
                        body.FromWarehouseId,
                        body.FromNoShop,
                        body.ToMethod,
                        body.ToWarehouseId,
                        amount,
                        body.EmployeeId,
                        body.Comment),
                    cancellationToken);
                return result.IsSuccess ? CreatedTransfer(result.Value) : PaymentsProblems.Failure(result.Error!);
            })
            .RequirePermission(PaymentsPermissions.Out)
            .ScopeFiltered()
            .Idempotent<TransferView>("payments", CreatedTransfer)
            .WithSummary("Moves money from one till to another, or between a till and the bank")
            .WithDescription("Needs an `Idempotency-Key` header. `fromMethod` and `toMethod` are `cash` or `bank`. Cash names its till with `fromWarehouseId` or `toWarehouseId`: required when the company has several active warehouses, filled in when it has one, refused for the bank. Money may be taken from the till of an inactive warehouse, and with `fromNoShop: true` from the cash recorded without a shop, but goes to an active warehouse only. Two times the same place is `400` `payments.transfer_same_place`. `date` (yyyy-MM-dd) is not after the company's today and not before the start date of either side. The transfer gets a number of the series PK. Between a till and the bank it is posted to the ledger right after; between two tills there is nothing to post (`books` is `none`). A till may go below zero. A member limited to some warehouses takes money from an own one to any till, today only; the bank is `403` `access.out_of_scope`.");

        group.MapPost("/transfers/{id:guid}/reverse", async (
                Guid id,
                PaymentReversalBody body,
                HttpRequest request,
                IMoneyMoveService moves,
                CancellationToken cancellationToken) =>
            {
                if (PaymentsEndpoints.KeyMissing(request) is { } refused)
                {
                    return refused;
                }

                var result = await moves.ReverseTransferAsync(new ReversalInput(id, body.Date, body.Reason), cancellationToken);
                return result.IsSuccess ? CreatedTransfer(result.Value) : PaymentsProblems.Failure(result.Error!);
            })
            .RequirePermission(PaymentsPermissions.Out)
            .RequirePermission(PaymentsPermissions.Reverse)
            .ScopeFiltered()
            .Idempotent<TransferView>("payments", CreatedTransfer)
            .WithSummary("Undoes a transfer that was recorded by mistake")
            .WithDescription("Needs an `Idempotency-Key` header. Adds a second row with the same number and the opposite amount; the transfer stays. `date` (yyyy-MM-dd) is not before the transfer's and not after the company's today. `reason` is 1 to 500 characters on one line. A transfer to or from the bank is refused with 409 while it is not in the books; one between two tills never waits. A member limited to some warehouses undoes only a transfer between two own ones, dated today.");

        group.MapGet("/transfers", async (
                DateOnly? from,
                DateOnly? to,
                Guid? warehouseId,
                IMoneyMoveService moves,
                CancellationToken cancellationToken) =>
            {
                var result = await moves.ListTransfersAsync(new MoveFilter(from, to, warehouseId), cancellationToken);
                return result.IsSuccess ? Results.Ok(new { rows = result.Value.Select(Response) }) : PaymentsProblems.Failure(result.Error!);
            })
            .HeavyRead(request => request.AsksOneMonth())
            .RequirePermission(PaymentsPermissions.Out)
            .ScopeFiltered()
            .WithSummary("Lists the transfers, newest first")
            .WithDescription("`from` and `to` (yyyy-MM-dd, inclusive) bound the date; `warehouseId` keeps the transfers with that till on either side. An undo is a row with the number of its transfer and a negative amount. `books` is `posted`, `pending`, `failed` until the accountant fixes the account and retries, or `none` between two tills. A member limited to some warehouses sees the transfers with an own till on either side.");

        group.MapPost("/owner-money", async (
                OwnerMoneyBody body,
                HttpRequest request,
                IMoneyMoveService moves,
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

                var result = await moves.RecordOwnerAsync(
                    new OwnerMoneyInput(body.Date, body.Direction, body.Method, body.WarehouseId, amount, body.EmployeeId, body.Comment),
                    cancellationToken);
                return result.IsSuccess ? CreatedOwnerMoney(result.Value) : PaymentsProblems.Failure(result.Error!);
            })
            .RequirePermission(PaymentsPermissions.Out)
            .ScopeFiltered()
            .Idempotent<OwnerMoneyView>("payments", CreatedOwnerMoney)
            .WithSummary("Records money the owner put into the company or took out of it")
            .WithDescription("Needs an `Idempotency-Key` header. `direction` is `in` or `out`; `method` is `cash` or `bank`, and `warehouseId` names the till as for an expense. `date` (yyyy-MM-dd) is not after the company's today and not before the start date of the till or, for the bank, of the company. It is neither a sale nor an expense: the ledger books it against the account of the role `owner_money`. It gets a number of the series SP. A member limited to some warehouses uses an own till, today only.");

        group.MapPost("/owner-money/{id:guid}/reverse", async (
                Guid id,
                PaymentReversalBody body,
                HttpRequest request,
                IMoneyMoveService moves,
                CancellationToken cancellationToken) =>
            {
                if (PaymentsEndpoints.KeyMissing(request) is { } refused)
                {
                    return refused;
                }

                var result = await moves.ReverseOwnerAsync(new ReversalInput(id, body.Date, body.Reason), cancellationToken);
                return result.IsSuccess ? CreatedOwnerMoney(result.Value) : PaymentsProblems.Failure(result.Error!);
            })
            .RequirePermission(PaymentsPermissions.Out)
            .RequirePermission(PaymentsPermissions.Reverse)
            .ScopeFiltered()
            .Idempotent<OwnerMoneyView>("payments", CreatedOwnerMoney)
            .WithSummary("Undoes a record of the owner's money that was made by mistake")
            .WithDescription("Needs an `Idempotency-Key` header. Adds a second row with the same number and the opposite amount; the first one stays. `date` (yyyy-MM-dd) is not before the record's and not after the company's today. `reason` is 1 to 500 characters on one line. Refused with 409 while the record is not in the books. A member limited to some warehouses dates it today.");

        group.MapGet("/owner-money", async (
                DateOnly? from,
                DateOnly? to,
                Guid? warehouseId,
                IMoneyMoveService moves,
                CancellationToken cancellationToken) =>
            {
                var result = await moves.ListOwnerAsync(new MoveFilter(from, to, warehouseId), cancellationToken);
                return result.IsSuccess ? Results.Ok(new { rows = result.Value.Select(Response) }) : PaymentsProblems.Failure(result.Error!);
            })
            .HeavyRead(request => request.AsksOneMonth())
            .RequirePermission(PaymentsPermissions.Out)
            .ScopeFiltered()
            .WithSummary("Lists what the owner put in and took out, newest first")
            .WithDescription("`from` and `to` (yyyy-MM-dd, inclusive) bound the date and `warehouseId` names a till. `amount` is positive in both directions; an undo is a row with the same number and direction and a negative amount. `books` is `posted`, `pending`, or `failed` until the accountant fixes the account and retries. A member limited to some warehouses sees the rows of own tills.");

        return group;
    }

    /// <summary>The answer to a recorded transfer or undo; the idempotency key stores exactly this, inside the same transaction.</summary>
    private static IResult CreatedTransfer(TransferView transfer) => Results.Created("/api/payments/transfers", Response(transfer));

    private static IResult CreatedOwnerMoney(OwnerMoneyView money) => Results.Created("/api/payments/owner-money", Response(money));

    private static object Response(TransferView transfer) => new
    {
        id = transfer.Details.Id,
        number = transfer.Details.Number,
        date = Text(transfer.Details.Date),
        fromMethod = transfer.From.Method,
        fromWarehouseId = transfer.From.WarehouseId,
        fromWarehouseName = transfer.From.WarehouseName,
        toMethod = transfer.To.Method,
        toWarehouseId = transfer.To.WarehouseId,
        toWarehouseName = transfer.To.WarehouseName,
        amount = DecimalText.Amount(transfer.Details.Amount),
        currency = transfer.Details.Currency,
        employeeId = transfer.Details.EmployeeId,
        employeeName = transfer.Details.EmployeeName,
        comment = transfer.Details.Comment,
        reversesId = transfer.Details.ReversesId,
        reversedById = transfer.Details.ReversedById,
        reason = transfer.Details.Reason,
        books = transfer.Details.Books,
        createdAt = transfer.Details.CreatedAt,
        createdBy = transfer.Details.CreatedBy,
    };

    private static object Response(OwnerMoneyView money) => new
    {
        id = money.Details.Id,
        number = money.Details.Number,
        date = Text(money.Details.Date),
        direction = money.Direction,
        method = money.Place.Method,
        warehouseId = money.Place.WarehouseId,
        warehouseName = money.Place.WarehouseName,
        amount = DecimalText.Amount(money.Details.Amount),
        currency = money.Details.Currency,
        employeeId = money.Details.EmployeeId,
        employeeName = money.Details.EmployeeName,
        comment = money.Details.Comment,
        reversesId = money.Details.ReversesId,
        reversedById = money.Details.ReversedById,
        reason = money.Details.Reason,
        books = money.Details.Books,
        createdAt = money.Details.CreatedAt,
        createdBy = money.Details.CreatedBy,
    };

    private static string Text(DateOnly date) => date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
}

/// <summary>The body of a transfer: a positive amount as a decimal string; the service owns the rules of the other fields.</summary>
internal sealed record TransferBody(
    string? Date,
    string? FromMethod,
    string? ToMethod,
    string? Amount,
    Guid? FromWarehouseId = null,
    bool FromNoShop = false,
    Guid? ToWarehouseId = null,
    Guid? EmployeeId = null,
    string? Comment = null);

/// <summary>The body of the owner's money: a positive amount as a decimal string, whichever way it went.</summary>
internal sealed record OwnerMoneyBody(
    string? Date,
    string? Direction,
    string? Method,
    string? Amount,
    Guid? WarehouseId = null,
    Guid? EmployeeId = null,
    string? Comment = null);
