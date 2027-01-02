using ErpCore.Infrastructure.Authorization;
using ErpCore.Infrastructure.HeavyReads;
using ErpCore.Modules.Identity.Contracts;
using ErpCore.Modules.Ledger.Contracts;
using ErpCore.Modules.Payments.Application;
using ErpCore.Modules.Payments.Contracts;
using ErpCore.SharedKernel;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;

namespace ErpCore.Modules.Payments.Endpoints;

/// <summary>The money part of the month end page; <c>GET /api/reporting/month-end</c> has the other checks.</summary>
internal static class MonthEndEndpoints
{
    public static RouteGroupBuilder MapMonthEnd(this RouteGroupBuilder group)
    {
        group.MapGet("/month-end", async (
                string? month,
                ITenantProfileQuery profiles,
                IClock clock,
                IMonthEndMoneyQuery money,
                CancellationToken cancellationToken) =>
            {
                if (CalendarMonth.Read(month, await profiles.TodayAsync(clock, cancellationToken)) is not { } asked)
                {
                    return PaymentsProblems.Failure(new Error("payments.month_invalid", CalendarMonth.Expected));
                }

                var result = await money.ReadAsync(asked, cancellationToken);
                return result.IsSuccess ? Results.Ok(Response(result.Value)) : PaymentsProblems.Failure(result.Error!);
            })
            .HeavyRead()
            .RequirePermission(PaymentsPermissions.Read)
            .RequirePermission(PaymentsPermissions.Out)
            // The answer holds the journal's own figures, as the other half of the page does.
            .RequirePermission(LedgerPermissions.Read)
            .ScopeRefused()
            .WithSummary("Compares the month's money with the journal: cash, bank and cards, and money customers paid in advance")
            .WithDescription("`month` is yyyy-MM; without it the company's current month. `checks` holds numbers 5 (`cash`), 6 (`bank`, cards included) and 7 (`orderMoney`). `documents` of 5 and 6 is all money dated in the month: receipts, refunds, money on orders, expenses, payments to suppliers, transfers, the owner's money and opening money, each with its sign and with its undo; 7 is what the orders hold at the end of the last day, with the advances from the old program. `journal` is the account's movement in the month, for 7 its balance. `difference` is `documents` - `journal`; a document that is not in the journal yet shows there. `tillsBelowZero` holds the tills with less than nothing in them at the end of the last day. `counts.total` is how many till counts the month has, `counts.differing` those whose `counted` is not the `expected` figure, newest first, each with its `reason` when one was given.");
        return group;
    }

    private static object Response(MonthEndMoney view) => new
    {
        month = view.Month.ToString(),
        from = view.Month.First,
        to = view.Month.Last,
        currency = view.Currency,
        checks = view.Checks.Select(check => new
        {
            number = check.Number,
            key = check.Key,
            documents = DecimalText.Amount(check.Documents),
            journal = DecimalText.Amount(check.Journal),
            difference = DecimalText.Amount(check.Difference),
            matches = check.Matches,
        }),
        tillsBelowZero = view.TillsBelowZero.Select(till => new
        {
            warehouseId = till.WarehouseId,
            warehouseName = till.WarehouseName,
            balance = DecimalText.Amount(till.Balance),
        }),
        counts = new
        {
            total = view.Counts.Total,
            differing = view.Counts.Differing.Select(count => new
            {
                id = count.Id,
                warehouseId = count.WarehouseId,
                warehouseName = count.WarehouseName,
                date = count.Date,
                counted = DecimalText.Amount(count.Counted),
                expected = DecimalText.Amount(count.Expected),
                difference = DecimalText.Amount(count.Difference),
                reason = count.Reason,
            }),
        },
    };
}
