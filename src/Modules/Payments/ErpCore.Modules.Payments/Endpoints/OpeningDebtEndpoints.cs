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

/// <summary>The debts customers had before the company started here. Every amount is a decimal string.</summary>
internal static class OpeningDebtEndpoints
{
    public static RouteGroupBuilder MapOpeningDebts(this RouteGroupBuilder group)
    {
        group.MapGet("/opening-debts", async (Guid? customerId, IOpeningDebtService debts, CancellationToken cancellationToken) =>
            {
                var result = await debts.ListAsync(customerId, cancellationToken);
                return result.IsSuccess
                    ? Results.Ok(new { rows = result.Value.Select(Response) })
                    : PaymentsProblems.Failure(result.Error!);
            })
            // One customer's debts are small: the window that takes a payment reads them.
            .HeavyRead(request => request.NamesOne("customerId"))
            .RequirePermission(PaymentsPermissions.Read)
            .ScopeRefused()
            .WithSummary("Lists the old debts of customers")
            .WithDescription("Every debt that is not reversed, oldest document first; `customerId` narrows it to one customer. `paid` and `remaining` are decimal strings. `books` is `posted`, `pending`, or `failed` until the accountant fixes the account and retries. A reversed debt and the row that reversed it are not listed; the journal shows both entries.");

        group.MapPost("/opening-debts", async (
                OpeningDebtsBody body,
                HttpRequest request,
                IOpeningDebtService debts,
                CancellationToken cancellationToken) =>
            {
                if (PaymentsEndpoints.KeyMissing(request) is { } refused)
                {
                    return refused;
                }

                var lines = new List<OpeningDebtLine>(body.Lines?.Count ?? 0);
                var unread = new LineFaults();
                for (var index = 0; index < body.Lines?.Count; index++)
                {
                    if (body.Lines[index] is { } line && DecimalText.TryParseAmount(line.Amount, out var amount))
                    {
                        lines.Add(new OpeningDebtLine(line.CustomerId, line.Number, line.DocumentDate, amount, line.DueDate));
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

                var result = await debts.RecordAsync(lines, cancellationToken);
                return result.IsSuccess ? Saved(result.Value) : PaymentsProblems.Failure(result.Error!);
            })
            .RequirePermission(PaymentsPermissions.Opening)
            .ScopeRefused()
            .Idempotent<OpeningDebtsSaved>("payments", Saved)
            .WithSummary("Records what customers already owed on the company's start date")
            .WithDescription("Needs an `Idempotency-Key` header. `lines` holds 1 to 100 debts, saved all or none: `customerId`, the old document `number` (up to 64 characters), `documentDate` before the start date, an optional `dueDate` not before it, and the unpaid `amount` above zero. Each is booked on the start date, receivables against opening balances; sales figures do not change. A refusal of lines has `line` (from 1) of the first wrong one and an `errors` pointer for each wrong field; with more than one fault, `lineFaults` lists their `line`, `field` and `code`. Only for a company in Azerbaijan or Ukraine that is not a VAT payer on the start date and today (409 `payments.old_debts_country_unsupported`, `payments.old_debts_vat_payer`), that has set its start date (`payments.start_date_missing`); 400 `identity.period_closed` while the start date is in the closed period, 409 `payments.opening_debt_duplicate` for a number already written for the customer, and 409 `payments.retail_buyer_no_debt` for the retail buyer of a shop.");

        group.MapPost("/opening-debts/{id:guid}/reverse", async (
                Guid id,
                OpeningDebtReversalBody body,
                HttpRequest request,
                IOpeningDebtService debts,
                CancellationToken cancellationToken) =>
            {
                if (PaymentsEndpoints.KeyMissing(request) is { } refused)
                {
                    return refused;
                }

                var result = await debts.ReverseAsync(id, body.Reason, cancellationToken);
                return result.IsSuccess ? Reversed(result.Value) : PaymentsProblems.Failure(result.Error!);
            })
            .RequirePermission(PaymentsPermissions.Opening)
            .ScopeRefused()
            .Idempotent<OpeningDebtView>("payments", Reversed)
            .WithSummary("Takes back an old debt that was typed wrong")
            .WithDescription("Needs an `Idempotency-Key` header. Adds a second row with the opposite amount and the same entry date, whatever today is; then the debt can be typed again. `reason` is 1 to 500 characters on one line and stays for good, so it should name no person. Refused with 409 while the debt is not in the books, and with 400 `identity.period_closed` while its date is in the closed period.");

        return group;
    }

    /// <summary>The answer to a saving; the idempotency key stores exactly this, inside the same transaction.</summary>
    private static IResult Saved(OpeningDebtsSaved saved) =>
        Results.Created("/api/payments/opening-debts", new { rows = saved.Rows.Select(Response) });

    private static IResult Reversed(OpeningDebtView row) => Results.Created("/api/payments/opening-debts", Response(row));

    private static object Response(OpeningDebtView debt) => new
    {
        id = debt.Id,
        customerId = debt.CustomerId,
        customerName = debt.CustomerName,
        number = debt.Number,
        documentDate = Text(debt.DocumentDate),
        dueDate = debt.DueDate is { } due ? Text(due) : null,
        entryDate = Text(debt.EntryDate),
        amount = DecimalText.Amount(debt.Amount),
        paid = DecimalText.Amount(debt.Paid),
        remaining = DecimalText.Amount(debt.Remaining),
        currency = debt.Currency,
        reversesId = debt.ReversesId,
        books = debt.Books,
    };

    private static string Text(DateOnly date) => date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
}

/// <summary>The body of one saving of old debts; the service owns the rules of the fields.</summary>
internal sealed record OpeningDebtsBody(IReadOnlyList<OpeningDebtBody?>? Lines);

/// <summary>One old debt: the unpaid amount as a decimal string.</summary>
internal sealed record OpeningDebtBody(Guid CustomerId, string? Number, string? DocumentDate, string? Amount, string? DueDate = null);

/// <summary>The body that takes an old debt back. It has no date: the reversal carries the debt's own.</summary>
internal sealed record OpeningDebtReversalBody(string? Reason);
