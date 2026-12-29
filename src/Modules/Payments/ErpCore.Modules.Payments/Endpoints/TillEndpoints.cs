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

/// <summary>What is in the tills, and what the company started with. Every amount is a decimal string.</summary>
internal static class TillEndpoints
{
    public static RouteGroupBuilder MapTills(this RouteGroupBuilder group)
    {
        group.MapGet("/tills", async (ITillService tills, CancellationToken cancellationToken) =>
            {
                var result = await tills.ListAsync(cancellationToken);
                return result.IsSuccess ? Results.Ok(Response(result.Value)) : PaymentsProblems.Failure(result.Error!);
            })
            .RequirePermission(PaymentsPermissions.Out)
            .ScopeFiltered()
            .WithSummary("Lists the tills with the cash in each")
            .WithDescription("One row per active warehouse, per inactive one that has cash rows, and one with no `warehouseId` for cash recorded without a shop. `balance` may be below zero. `startDate` is null until the till's opening cash is entered; `hasMoney` is false for a till nothing was ever recorded in. `total` is the sum of the rows and `bookBalance` the ledger's cash account; they differ while a row is not in the books yet. A member limited to locations sees their own tills and null for both.");

        group.MapGet("/tills/today", async (
                Guid? warehouseId,
                bool? noShop,
                ITillService tills,
                CancellationToken cancellationToken) =>
            {
                if (warehouseId is not null && noShop == true)
                {
                    return PaymentsProblems.Failure(new Error("payments.till_invalid", "Name a shop or ask for the cash without one, not both."));
                }

                var result = await tills.TodayAsync(new TillChoice(warehouseId, noShop == true), cancellationToken);
                return result.IsSuccess ? Results.Ok(Response(result.Value)) : PaymentsProblems.Failure(result.Error!);
            })
            .RequirePermission(PaymentsPermissions.Out)
            .ScopeFiltered()
            .WithSummary("Shows what happened in a till today")
            .WithDescription("`warehouseId` names the till, `noShop=true` the cash recorded without a shop; without either it is all tills together. The day is the company's today. `start` holds an opening dated today; `now` is `start` + `sales` - `returned` + `advancesIn` - `advancesBack` - `expenses` - `supplierPayments` + `transfers` + `ownerMoney`; the last two are what came in less what went out, so they may be below zero. Each figure is net of what was undone. `waiting` counts the rows the ledger has no entry for and what they do to the till. A member limited to locations names one of their own, else 403 access.out_of_scope.");

        group.MapGet("/openings", async (IOpeningService openings, CancellationToken cancellationToken) =>
            {
                var result = await openings.ReadAsync(cancellationToken);
                return result.IsSuccess
                    ? Results.Ok(new
                    {
                        startDate = Text(result.Value.StartDate),
                        currency = result.Value.Currency,
                        rows = result.Value.Rows.Select(Response),
                    })
                    : PaymentsProblems.Failure(result.Error!);
            })
            .RequirePermission(PaymentsPermissions.Out)
            .ScopeRefused()
            .WithSummary("Shows the company's start date and its opening cash and bank money")
            .WithDescription("`startDate` is null until it is set. A row that takes another back names it in `reversesId` and has a negative amount. `books` is `posted`, `pending`, or `failed` until the accountant fixes the account and retries.");

        group.MapPut("/openings/start-date", async (StartDateBody body, IOpeningService openings, CancellationToken cancellationToken) =>
            {
                var result = await openings.SetStartAsync(body.Date, cancellationToken);
                return result.IsSuccess ? Results.Ok(new { startDate = Text(result.Value) }) : PaymentsProblems.Failure(result.Error!);
            })
            .RequirePermission(PaymentsPermissions.Opening)
            .ScopeRefused()
            .WithSummary("Sets the day from whose start the company keeps its bank, cards and supplier debts here")
            .WithDescription("`date` (yyyy-MM-dd) is not after the company's today. Refused with 409 `payments.start_has_earlier_rows`, with `earliest`, while bank or card money, cash without a shop or a goods receipt is dated before it, and with 409 `payments.start_date_in_use` while an opening figure or an old debt that is not reversed relies on the date that is set. Afterwards nothing of these is accepted with an earlier date (`payments.before_start_date`).");

        group.MapPost("/openings", async (
                OpeningBody body,
                HttpRequest request,
                IOpeningService openings,
                CancellationToken cancellationToken) =>
            {
                if (PaymentsEndpoints.KeyMissing(request) is { } refused)
                {
                    return refused;
                }

                if (!DecimalText.TryParseAmount(body.Amount, out var amount))
                {
                    return PaymentsProblems.Failure(new Error("payments.amount_format", "An amount is a decimal string."));
                }

                var result = await openings.RecordAsync(new OpeningInput(body.Method, amount, body.Date, body.WarehouseId), cancellationToken);
                return result.IsSuccess ? Created(result.Value) : PaymentsProblems.Failure(result.Error!);
            })
            .RequirePermission(PaymentsPermissions.Opening)
            .ScopeRefused()
            .Idempotent<OpeningView>("payments", Created)
            .WithSummary("Records the cash a till, or the money the bank account, starts with")
            .WithDescription("Needs an `Idempotency-Key` header and the company's start date (409 `payments.start_date_missing`). `method` is `cash` or `bank`; `amount` is zero or more. Cash names the till with `warehouseId`, as an expense does, and the day it starts with `date` (yyyy-MM-dd): not before the company's start date, not after today, and with no cash of that till dated earlier (409 `payments.start_has_earlier_rows`, or `payments.till_earlier_than_company` when that cash is dated before the company's start date, which then has to move first). The bank, and cash in a company without a warehouse, take the company's start date. A second figure is refused with 409 `payments.opening_exists` until the first is reversed. A figure above zero is posted to the ledger right after.");

        group.MapPost("/openings/{id:guid}/reverse", async (
                Guid id,
                OpeningReversalBody body,
                HttpRequest request,
                IOpeningService openings,
                CancellationToken cancellationToken) =>
            {
                if (PaymentsEndpoints.KeyMissing(request) is { } refused)
                {
                    return refused;
                }

                var result = await openings.ReverseAsync(id, body.Reason, cancellationToken);
                return result.IsSuccess ? Created(result.Value) : PaymentsProblems.Failure(result.Error!);
            })
            .RequirePermission(PaymentsPermissions.Opening)
            .ScopeRefused()
            .Idempotent<OpeningView>("payments", Created)
            .WithSummary("Takes back an opening figure that is wrong")
            .WithDescription("Needs an `Idempotency-Key` header. Adds a second row with the opposite amount and the same date, whatever today is; then the figure can be entered again. `reason` is 1 to 500 characters on one line. Refused with 409 while the figure is not in the books, and with 400 `identity.period_closed` while its date is in the closed period.");

        return group;
    }

    private static string? Text(DateOnly? date) => date?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    private static object Response(TillList list) => new
    {
        rows = list.Rows.Select(till => new
        {
            warehouseId = till.WarehouseId,
            name = till.Name,
            active = till.Active,
            startDate = Text(till.StartDate),
            balance = DecimalText.Amount(till.Balance),
            hasMoney = till.HasMoney,
        }),
        total = list.Total is { } total ? DecimalText.Amount(total) : null,
        bookBalance = list.BookBalance is { } book ? DecimalText.Amount(book) : null,
        currency = list.Currency,
    };

    internal static object Response(TillDay day) => new
    {
        date = Text(day.Date),
        start = DecimalText.Amount(day.Start),
        sales = DecimalText.Amount(day.Sales),
        returned = DecimalText.Amount(day.Returned),
        advancesIn = DecimalText.Amount(day.AdvancesIn),
        advancesBack = DecimalText.Amount(day.AdvancesBack),
        expenses = DecimalText.Amount(day.Expenses),
        transfers = DecimalText.Amount(day.Transfers),
        ownerMoney = DecimalText.Amount(day.OwnerMoney),
        supplierPayments = DecimalText.Amount(day.SupplierPayments),
        now = DecimalText.Amount(day.Now),
        waiting = new { count = day.WaitingCount, amount = DecimalText.Amount(day.WaitingAmount) },
        currency = day.Currency,
    };

    /// <summary>The answer to a recorded figure or its reversal; the idempotency key stores exactly this, inside the same transaction.</summary>
    private static IResult Created(OpeningView opening) => Results.Created("/api/payments/openings", Response(opening));

    private static object Response(OpeningView opening) => new
    {
        id = opening.Id,
        method = opening.Method,
        warehouseId = opening.WarehouseId,
        warehouseName = opening.WarehouseName,
        date = Text(opening.Date),
        amount = DecimalText.Amount(opening.Amount),
        currency = opening.Currency,
        reversesId = opening.ReversesId,
        reversedById = opening.ReversedById,
        reason = opening.Reason,
        books = opening.Books,
        createdAt = opening.CreatedAt,
        createdBy = opening.CreatedBy,
    };
}

/// <summary>The body of the company's start date.</summary>
internal sealed record StartDateBody(string? Date);

/// <summary>The body of an opening figure: zero or more as a decimal string; the service owns the rules of the other fields.</summary>
internal sealed record OpeningBody(string? Method, string? Amount, string? Date = null, Guid? WarehouseId = null);

/// <summary>The body that takes an opening figure back. It has no date: the reversal carries the figure's own.</summary>
internal sealed record OpeningReversalBody(string? Reason);
