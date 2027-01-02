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

/// <summary>What customers had paid in advance before the company started here. Every amount is a decimal string.</summary>
internal static class OpeningAdvanceEndpoints
{
    internal const string Route = "/api/payments/opening-advances";

    public static RouteGroupBuilder MapOpeningAdvances(this RouteGroupBuilder group)
    {
        group.MapGet("/opening-advances", async (Guid? customerId, IOpeningAdvanceService advances, CancellationToken cancellationToken) =>
            {
                var result = await advances.ListAsync(customerId, cancellationToken);
                return result.IsSuccess
                    ? Results.Ok(new { rows = result.Value.Select(Response) })
                    : PaymentsProblems.Failure(result.Error!);
            })
            .HeavyRead(request => request.NamesOne("customerId"))
            .RequirePermission(PaymentsPermissions.Read)
            .ScopeRefused()
            .WithSummary("Lists the old advances of customers")
            .WithDescription("Every advance that is not reversed, oldest document first; `customerId` narrows it to one customer. `amount` is a decimal string, `left` what is neither used on an invoice nor given back, and `uses` the invoices that used it and were not taken back, oldest first: `id` (what is taken back), `invoiceId`, `invoiceNumber`, `date` and `amount`. `giveBacks` is the money given back and not undone, oldest first: `id` (what is undone), `date`, `method`, `amount` (positive) and `warehouseId`, the till. `books` is `posted`, `pending`, or `failed` until the accountant fixes the account and retries. A reversed advance and the row that reversed it are not listed; the journal shows both entries. A member limited to some warehouses is refused: an old advance belongs to none.");

        group.MapPost("/opening-advances", async (
                OpeningAdvancesBody body,
                HttpRequest request,
                IOpeningAdvanceService advances,
                CancellationToken cancellationToken) =>
            {
                if (PaymentsEndpoints.KeyMissing(request) is { } refused)
                {
                    return refused;
                }

                var lines = new List<OpeningAdvanceLine>(body.Lines?.Count ?? 0);
                var unread = new LineFaults();
                for (var index = 0; index < body.Lines?.Count; index++)
                {
                    if (body.Lines[index] is { } line && DecimalText.TryParseAmount(line.Amount, out var amount))
                    {
                        lines.Add(new OpeningAdvanceLine(line.CustomerId, line.Number, line.DocumentDate, amount));
                    }
                    else if (unread.Count < LineFaults.MostUnread)
                    {
                        unread.Add(index, "amount", "payments.amount_format", "An amount is a decimal string with at most two decimals.");
                    }
                }

                if (unread.Any)
                {
                    return PaymentsProblems.Failure(unread.Refusal());
                }

                var result = await advances.RecordAsync(lines, cancellationToken);
                return result.IsSuccess ? Saved(result.Value) : PaymentsProblems.Failure(result.Error!);
            })
            .RequirePermission(PaymentsPermissions.Opening)
            .ScopeRefused()
            .Idempotent<OpeningAdvancesSaved>("payments", Saved)
            .WithSummary("Records what customers had paid in advance before the company's start date")
            .WithDescription("Needs an `Idempotency-Key` header. `lines` holds 1 to 100 advances, saved all or none: `customerId`, the `amount` above zero, and, when the old books have them, the document `number` (up to 64 characters) and `documentDate` before the start date; an advance without them is written as one old advance of the day before the start date. Each is booked on the start date, opening balances against customer advances; no till, bank or day total changes, because the money is already in the opening figures. A refusal of lines has `line` (from 1) of the first wrong one and an `errors` pointer for each wrong field; with more than one fault, `lineFaults` lists their `line`, `field` and `code`. Only for a company in Azerbaijan or Ukraine that is not a VAT payer on the start date and today (409 `payments.opening_advance_country_unsupported`, `payments.opening_advance_vat_payer`), whose chart has an account for customer advances (409 `payments.opening_advance_no_account`), and that has set its start date (`payments.start_date_missing`); 400 `identity.period_closed` while the start date is in the closed period, 409 `payments.opening_advance_duplicate` for a number already written for the customer, and 409 `payments.retail_buyer_no_advance` for the retail buyer of a shop.");

        group.MapPost("/opening-advances/{id:guid}/reverse", async (
                Guid id,
                OpeningAdvanceReversalBody body,
                HttpRequest request,
                IOpeningAdvanceService advances,
                CancellationToken cancellationToken) =>
            {
                if (PaymentsEndpoints.KeyMissing(request) is { } refused)
                {
                    return refused;
                }

                var result = await advances.ReverseAsync(id, body.Reason, cancellationToken);
                return result.IsSuccess ? Reversed(result.Value) : PaymentsProblems.Failure(result.Error!);
            })
            .RequirePermission(PaymentsPermissions.Opening)
            .ScopeRefused()
            .Idempotent<OpeningAdvanceView>("payments", Reversed)
            .WithSummary("Takes back an old advance that was typed wrong")
            .WithDescription("Needs an `Idempotency-Key` header. Adds a second row with the opposite amount and the same entry date, whatever today is; then the advance can be typed again. `reason` is 1 to 500 characters on one line and stays for good, so it should name no person. Refused with 409 `payments.opening_advance_in_use` while an invoice uses any of it or money of it was given back (undo that first; `invoices` names the invoices and `givenBackOn` the days), with 409 `payments.original_not_booked` while the advance is not in the books, and with 400 `identity.period_closed` while its date is in the closed period.");

        group.MapPost("/opening-advances/{id:guid}/uses", async (
                Guid id,
                OpeningAdvanceUseBody body,
                HttpRequest request,
                IOpeningAdvanceUses uses,
                CancellationToken cancellationToken) =>
            {
                if (PaymentsEndpoints.KeyMissing(request) is { } refused)
                {
                    return refused;
                }

                if (PaymentsProblems.AmountProblem(body.Amount, out var amount) is { } unread)
                {
                    return PaymentsProblems.Failure(unread);
                }

                var result = await uses.UseAsync(id, body.InvoiceId, amount, cancellationToken);
                return result.IsSuccess ? AdvanceEndpoints.Used(result.Value) : PaymentsProblems.Failure(result.Error!);
            })
            .RequirePermission(PaymentsPermissions.Reverse)
            .ScopeRefused()
            .Idempotent<AdvanceApplicationView>("payments", AdvanceEndpoints.Used)
            .WithSummary("Pays an invoice from an old advance of its customer")
            .WithDescription("Needs an `Idempotency-Key` header. `invoiceId` is a posted invoice of the advance's own customer (409 `payments.opening_advance_other_customer`), and `amount` at most what is left of the advance (409 `payments.opening_advance_exceeds_left`) and what the invoice still owes (409 `payments.opening_advance_exceeds_invoice`). No money moves: customer advances and receivables both go down, and no till, bank or day total changes. It is dated the company's today, or the invoice's or the advance's latest day if that is later; 400 `identity.period_closed` while that day is in the closed period. Refused with 409 `payments.original_not_booked` while the advance is not in the books. A use is taken back with `POST /advance-applications/{id}/reverse`. A member limited to some warehouses is refused.");

        group.MapPost("/opening-advances/{id:guid}/refunds", async (
                Guid id,
                AdvanceRefundBody body,
                HttpRequest request,
                IOpeningAdvanceGiveBacks giveBacks,
                CancellationToken cancellationToken) =>
            {
                if (PaymentsEndpoints.KeyMissing(request) is { } refused)
                {
                    return refused;
                }

                if (PaymentsProblems.AmountProblem(body.Amount, out var amount) is { } unread)
                {
                    return PaymentsProblems.Failure(unread);
                }

                var result = await giveBacks.GiveBackAsync(
                    new OpeningAdvanceRefundInput(id, body.Method, amount, body.Reason, body.WarehouseId, body.EmployeeId),
                    cancellationToken);
                return result.IsSuccess ? AdvanceEndpoints.Created(result.Value) : PaymentsProblems.Failure(result.Error!);
            })
            .RequirePermission(PaymentsPermissions.Refund)
            .ScopeRefused()
            .Idempotent<AdvanceView>("payments", AdvanceEndpoints.Created)
            .WithSummary("Gives an old advance back to its customer as money")
            .WithDescription("Needs an `Idempotency-Key` header. At most what is left of the advance (409 `payments.opening_advance_exceeds_left`). `method` is cash, card or bank; cash needs `payments.reverse` too, because nobody knows how the old program was paid (409 `payments.opening_advance_cash_right`). `warehouseId` names the till for cash and card; without it the company's only one is taken, and a company with several has to name it. `reason` is required: 1 to 500 characters on one line. It is dated the company's today, or the advance's latest day if that is later; 400 `identity.period_closed` while that day is in the closed period. Refused with 409 `payments.original_not_booked` while the advance is not in the books. The money leaves the till or the bank and counts in the day. The answer is kind `refund`, amount negative, with `openingAdvanceId` and no `orderId`. It is undone with `POST /advances/{id}/reverse`. A member limited to some warehouses is refused.");

        return group;
    }

    /// <summary>The answer to a saving; the idempotency key stores exactly this, inside the same transaction.</summary>
    private static IResult Saved(OpeningAdvancesSaved saved) => Results.Created(Route, new { rows = saved.Rows.Select(Response) });

    private static IResult Reversed(OpeningAdvanceView row) => Results.Created(Route, Response(row));

    private static object Response(OpeningAdvanceView advance) => new
    {
        id = advance.Id,
        customerId = advance.CustomerId,
        customerName = advance.CustomerName,
        number = advance.Number,
        documentDate = Text(advance.DocumentDate),
        entryDate = Text(advance.EntryDate),
        amount = DecimalText.Amount(advance.Amount),
        currency = advance.Currency,
        reversesId = advance.ReversesId,
        books = advance.Books,
        left = advance.Left is { } left ? DecimalText.Amount(left) : null,
        uses = (advance.Uses ?? []).Select(use => new
        {
            id = use.Id,
            invoiceId = use.InvoiceId,
            invoiceNumber = use.InvoiceNumber,
            date = Text(use.Date),
            amount = DecimalText.Amount(use.Amount),
        }),
        giveBacks = (advance.GiveBacks ?? []).Select(back => new
        {
            id = back.Id,
            date = Text(back.Date),
            method = back.Method,
            amount = DecimalText.Amount(back.Amount),
            warehouseId = back.WarehouseId,
        }),
    };

    private static string Text(DateOnly date) => date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
}

/// <summary>The body of one saving of old advances; the service owns the rules of the fields.</summary>
internal sealed record OpeningAdvancesBody(IReadOnlyList<OpeningAdvanceBody?>? Lines);

/// <summary>One old advance: the amount as a decimal string.</summary>
internal sealed record OpeningAdvanceBody(Guid CustomerId, string? Amount, string? Number = null, string? DocumentDate = null);

/// <summary>The body of a use of an old advance: the invoice it pays and the amount as a decimal string. It has no date.</summary>
internal sealed record OpeningAdvanceUseBody(Guid InvoiceId, string? Amount = null);

/// <summary>The body that takes an old advance back. It has no date: the reversal carries the advance's own.</summary>
internal sealed record OpeningAdvanceReversalBody(string? Reason);
