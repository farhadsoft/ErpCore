using System.Globalization;
using ErpCore.Infrastructure.Authorization;
using ErpCore.Modules.Identity.Contracts;
using ErpCore.Modules.Payments.Application;
using ErpCore.Modules.Payments.Contracts;
using ErpCore.Modules.Payments.Infrastructure;
using ErpCore.SharedKernel;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;

namespace ErpCore.Modules.Payments.Endpoints;

/// <summary>
/// The end of a shop's day (decision 183). A member limited to shops reads their own shops only, whatever the address names.
/// </summary>
internal static class ShopDayEndpoints
{
    /// <summary>The most invoices one balance request names; a longer list of addresses would not fit a request line.</summary>
    private const int BalanceLimit = 100;

    private static readonly Error TooManyInvoices = new(
        "payments.too_many_invoices",
        $"Name at most {BalanceLimit} invoices at once: split the list and ask again.");

    private static readonly Error TillNeedsShop = new(
        DataScopeMiddleware.OutOfScopeCode,
        "The till of a day is shown to a member limited to that shop. Ask an administrator for the right to money paid out.");

    public static RouteGroupBuilder MapShopDay(this RouteGroupBuilder group)
    {
        group.MapGet("/day-totals/unpaid", async (
                string? date,
                Guid warehouseId,
                IShopDayQuery day,
                CancellationToken cancellationToken) =>
            {
                var result = await day.SoldUnpaidAsync(date, warehouseId, cancellationToken);
                return result.IsSuccess
                    ? Results.Ok(new
                    {
                        date = result.Value.Date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                        totals = result.Value.Totals.Select(total => new
                        {
                            amount = DecimalText.Amount(total.Amount),
                            currency = total.Currency.Code,
                        }),
                        invoices = result.Value.Invoices.Select(invoice => new
                        {
                            invoiceId = invoice.InvoiceId,
                            number = invoice.Number,
                            customerId = invoice.CustomerId,
                            customerName = invoice.CustomerName,
                            amount = DecimalText.Amount(invoice.Amount.Amount),
                            outstanding = DecimalText.Amount(invoice.Outstanding),
                            currency = invoice.Amount.Currency.Code,
                        }),
                    })
                    : PaymentsProblems.Failure(result.Error!);
            })
            .RequirePermission(PaymentsPermissions.Read)
            .ScopeFiltered()
            .WithSummary("Lists what one shop sold on a date and has not been paid")
            .WithDescription("The posted invoices of the shop `warehouseId` dated `date` (yyyy-MM-dd, the company's today when left out) that owe money now, to any customer, with `totals` of what is left in each currency. A member limited to locations names one of their own, else 403 access.out_of_scope.");

        group.MapGet("/day-totals/till", async (
                Guid warehouseId,
                HttpContext context,
                IAuthorizationService authorization,
                IDataScope dataScope,
                ITillService tills,
                CancellationToken cancellationToken) =>
            {
                // Money paid out is shown here as sums only, to the member who closes this shop's till; the rows stay behind `payments.out`.
                if (!(await dataScope.GetAsync(cancellationToken)).IsRestricted
                    && !await authorization.HasPermissionAsync(context.User, PaymentsPermissions.Out))
                {
                    return PaymentsProblems.Failure(TillNeedsShop);
                }

                var result = await tills.TodayAsync(new TillChoice(warehouseId, NoShop: false), cancellationToken);
                return result.IsSuccess ? Results.Ok(TillEndpoints.Response(result.Value)) : PaymentsProblems.Failure(result.Error!);
            })
            .RequirePermission(PaymentsPermissions.Read)
            .ScopeFiltered()
            .WithSummary("Shows what should be in one shop's till today")
            .WithDescription("The figures of `GET /tills/today` for one shop, for the member limited to it who closes the day. A member limited to locations names one of their own, else 403 access.out_of_scope; a member not limited needs `payments.out`.");

        group.MapGet("/receivables", async (
                [FromQuery] Guid[] invoiceId,
                IShopDayQuery day,
                CancellationToken cancellationToken) =>
            {
                if (invoiceId.Length > BalanceLimit)
                {
                    return PaymentsProblems.Failure(TooManyInvoices);
                }

                var balances = await day.BalancesAsync(invoiceId, cancellationToken);
                return Results.Ok(balances.Select(balance => new
                {
                    invoiceId = balance.InvoiceId,
                    gross = DecimalText.Amount(balance.Gross.Amount),
                    credited = DecimalText.Amount(balance.Credited),
                    paid = DecimalText.Amount(balance.Paid),
                    outstanding = DecimalText.Amount(balance.Outstanding),
                    currency = balance.Gross.Currency.Code,
                }));
            })
            .RequirePermission(PaymentsPermissions.Read)
            .ScopeFiltered()
            .WithSummary("Reads what several invoices still owe, in one request")
            .WithDescription("`invoiceId` once per invoice, at most 100. A draft, a credit note, an unknown id and an invoice of a shop outside the member's locations are left out of the answer.");

        return group;
    }
}
