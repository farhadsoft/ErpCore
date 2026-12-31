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

/// <summary>The counts of the tills (decision 208). Every amount is a decimal string.</summary>
internal static class TillCountEndpoints
{
    /// <summary>The rows of a page when the request does not say.</summary>
    private const int PageSize = 50;

    public static RouteGroupBuilder MapTillCounts(this RouteGroupBuilder group)
    {
        group.MapPost("/till-counts", async (
                TillCountBody body,
                HttpRequest request,
                ITillCountService counts,
                CancellationToken cancellationToken) =>
            {
                if (PaymentsEndpoints.KeyMissing(request) is { } refused)
                {
                    return refused;
                }

                var result = await counts.CountAsync(body.WarehouseId, body.Counted, cancellationToken);
                return result.IsSuccess ? Created(result.Value) : PaymentsProblems.Failure(result.Error!);
            })
            .RequirePermission(PaymentsPermissions.Write)
            .ScopeFiltered()
            .Idempotent<TillCountView>("payments", Created)
            .WithSummary("Saves the cash a person counted in a till beside what the program says is in it")
            .WithDescription("Needs an `Idempotency-Key` header. `warehouseId` names the till, an active warehouse; it may be left out when there is only one, or none. `counted` is zero or more. `expected` is what the till holds at this moment, as `GET /api/payments/tills` says, and `difference` is `counted` - `expected`; the date is the company's today. No money moves and nothing is posted to the ledger. A count is never changed or deleted: count again. A member limited to locations counts their own tills only.");

        group.MapPost("/till-counts/{id:guid}/reason", async (
                Guid id,
                TillCountReasonBody body,
                HttpRequest request,
                ITillCountService counts,
                CancellationToken cancellationToken) =>
            {
                if (PaymentsEndpoints.KeyMissing(request) is { } refused)
                {
                    return refused;
                }

                var result = await counts.GiveReasonAsync(id, body.Reason, cancellationToken);
                return result.IsSuccess ? Created(result.Value) : PaymentsProblems.Failure(result.Error!);
            })
            .RequirePermission(PaymentsPermissions.Write)
            .ScopeFiltered()
            .Idempotent<TillCountView>("payments", Created)
            .WithSummary("Says why a count and the program differ")
            .WithDescription("Needs an `Idempotency-Key` header. `reason` is 1 to 500 characters on one line. Only the person who counted may give it (403 `payments.count_not_yours`), once (409 `payments.count_reason_exists`), and only where there is a difference (409 `payments.count_matches`).");

        group.MapGet("/till-counts", async (
                Guid? warehouseId,
                int? limit,
                string? cursor,
                HttpContext http,
                ITillCountService counts,
                CancellationToken cancellationToken) =>
            {
                if (!PaymentsEndpoints.TryReadCursor(cursor, out var after))
                {
                    return PaymentsProblems.Failure(PaymentsEndpoints.CursorInvalid);
                }

                var page = await counts.ListAsync(
                    warehouseId, Math.Clamp(limit ?? PageSize, 1, PaymentsEndpoints.PageLimit), after, cancellationToken);
                if (page.IsFailure)
                {
                    return PaymentsProblems.Failure(page.Error!);
                }

                if (page.Value.Next is { } next)
                {
                    http.Response.Headers["Next-Cursor"] = PaymentsEndpoints.Cursor(next);
                }

                return Results.Ok(new { rows = page.Value.Rows.Select(Response) });
            })
            .RequirePermission(PaymentsPermissions.Read)
            .ScopeFiltered()
            .WithSummary("Lists the counts of the tills, newest first")
            .WithDescription("`warehouseId` names one till. A member limited to locations sees every count of their own tills, and whoever has `payments.out` every count of the company; anyone else sees the counts they made themselves. `reason` is null until it is given, and `canGiveReason` is true for the person who counted while a difference has none. The list comes in pages of `limit` rows (1-500, 50 when left out): pass the `Next-Cursor` response header back as `cursor`; the last page has none. A cursor that cannot be read is refused (`400` `payments.cursor_invalid`).");

        return group;
    }

    /// <summary>The answer to a count or its reason; the idempotency key stores exactly this, inside the same transaction.</summary>
    private static IResult Created(TillCountView count) => Results.Created("/api/payments/till-counts", Response(count));

    private static object Response(TillCountView count) => new
    {
        id = count.Id,
        warehouseId = count.WarehouseId,
        warehouseName = count.WarehouseName,
        date = count.Date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
        counted = DecimalText.Amount(count.Counted),
        expected = DecimalText.Amount(count.Expected),
        difference = DecimalText.Amount(count.Difference),
        currency = count.Currency,
        reason = count.Reason,
        canGiveReason = count.CanGiveReason,
        createdAt = count.CreatedAt,
        createdBy = count.CreatedBy,
    };
}

/// <summary>The body of a count: the sum as a decimal string. What the program expects is never taken from the caller.</summary>
internal sealed record TillCountBody(Guid? WarehouseId = null, string? Counted = null);

/// <summary>The body of the reason of a count.</summary>
internal sealed record TillCountReasonBody(string? Reason = null);
