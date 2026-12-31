using System.Globalization;
using ErpCore.Infrastructure.Authorization;
using ErpCore.Infrastructure.HeavyReads;
using ErpCore.Modules.Ledger.Application;
using ErpCore.Modules.Ledger.Contracts;
using ErpCore.SharedKernel;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;

namespace ErpCore.Modules.Ledger.Endpoints;

/// <summary>
/// The ledger routes: the chart and its roles, the trial balance, an account's card, one entry and its reversal, and the postings the
/// rules refused with the retry that resolves them. Amounts are decimal strings, like every other money on this API.
/// </summary>
internal static class LedgerEndpoints
{
    public static RouteGroupBuilder MapLedger(this RouteGroupBuilder group)
    {
        group.MapGet("/accounts", async (ILedgerService ledger, CancellationToken cancellationToken) =>
            {
                var result = await ledger.ListAccountsAsync(cancellationToken);
                return result.IsSuccess ? Results.Ok(result.Value) : LedgerProblems.Failure(result.Error!);
            })
            .RequirePermission(LedgerPermissions.Read)
            .WithSummary("Lists the chart of accounts of the company");

        group.MapPost("/accounts", async (AccountBody body, ILedgerService ledger, CancellationToken cancellationToken) =>
            {
                var result = await ledger.CreateAccountAsync(
                    new AccountInput(body.Code, body.Name, body.Type, body.ParentCode),
                    cancellationToken);
                return result.IsSuccess
                    ? Results.Created($"/api/ledger/accounts/{result.Value.Code}", result.Value)
                    : LedgerProblems.Failure(result.Error!);
            })
            .RequirePermission(LedgerPermissions.Manage)
            .WithSummary("Adds an account to the chart");

        group.MapPut("/accounts/{code}", async (
                string code,
                AccountUpdateBody body,
                ILedgerService ledger,
                CancellationToken cancellationToken) =>
            {
                var result = await ledger.UpdateAccountAsync(code, new AccountUpdate(body.Name, body.IsActive), cancellationToken);
                return result.IsSuccess ? Results.Ok(result.Value) : LedgerProblems.Failure(result.Error!);
            })
            .RequirePermission(LedgerPermissions.Manage)
            .WithSummary("Renames an account or deactivates it")
            .WithDescription("The code is the account's identity and never changes; a deactivated account keeps its history.");

        group.MapGet("/roles", async (ILedgerService ledger, CancellationToken cancellationToken) =>
            {
                var result = await ledger.ListRolesAsync(cancellationToken);
                return result.IsSuccess ? Results.Ok(result.Value) : LedgerProblems.Failure(result.Error!);
            })
            .RequirePermission(LedgerPermissions.Read)
            .WithSummary("Lists the account each posting role resolves to");

        group.MapPut("/roles/{role}", async (
                string role,
                RoleBody body,
                ILedgerService ledger,
                CancellationToken cancellationToken) =>
            {
                var result = await ledger.SetRoleAsync(role, body.AccountCode, cancellationToken);
                return result.IsSuccess ? Results.Ok(result.Value) : LedgerProblems.Failure(result.Error!);
            })
            .RequirePermission(LedgerPermissions.Manage)
            .WithSummary("Maps a posting role to an account of this company")
            .WithDescription("This is the per-company override of the chart's roles; the code must be an active account.");

        group.MapGet("/trial-balance", async (
                string? from,
                string? to,
                ILedgerService ledger,
                CancellationToken cancellationToken) =>
            {
                var start = ParseDate(from, "/from");
                if (start.IsFailure)
                {
                    return LedgerProblems.Failure(start.Error!);
                }

                var end = ParseDate(to, "/to");
                if (end.IsFailure)
                {
                    return LedgerProblems.Failure(end.Error!);
                }

                var result = await ledger.TrialBalanceAsync(start.Value, end.Value, cancellationToken);
                return result.IsSuccess
                    ? Results.Ok(new
                    {
                        rows = result.Value.Rows.Select(row => new
                        {
                            code = row.Code,
                            name = row.Name,
                            debit = DecimalText.Amount(row.Debit),
                            credit = DecimalText.Amount(row.Credit),
                            balance = DecimalText.Amount(row.Balance),
                            openingBalance = DecimalText.Amount(row.OpeningBalance),
                            closingBalance = DecimalText.Amount(row.ClosingBalance),
                        }),
                        totalDebit = DecimalText.Amount(result.Value.TotalDebit),
                        totalCredit = DecimalText.Amount(result.Value.TotalCredit),
                        totalOpeningDebit = DecimalText.Amount(result.Value.TotalOpeningDebit),
                        totalOpeningCredit = DecimalText.Amount(result.Value.TotalOpeningCredit),
                        totalClosingDebit = DecimalText.Amount(result.Value.TotalClosingDebit),
                        totalClosingCredit = DecimalText.Amount(result.Value.TotalClosingCredit),
                        unresolvedPostingFailures = result.Value.UnresolvedPostingFailures,
                        currency = result.Value.Currency,
                    })
                    : LedgerProblems.Failure(result.Error!);
            })
            // A few rows when it reads the day totals; the whole journal otherwise.
            .HeavyRead(static request => request.HttpContext.RequestServices.GetRequiredService<ILedgerService>().TrialBalanceIsSmall)
            .RequirePermission(LedgerPermissions.Read)
            .WithSummary("Sums the journal per account: opening balance, turnover and closing balance")
            .WithDescription("`debit`, `credit` and `balance` are the period's turnover; `openingBalance` and `closingBalance` are debit "
                + "positive. The number of unresolved posting failures travels with the numbers the owner reads.");

        group.MapGet("/accounts/{code}/entries", async (
                string code,
                string? from,
                string? to,
                int? offset,
                int? limit,
                ILedgerService ledger,
                CancellationToken cancellationToken) =>
            {
                var start = ParseDate(from, "/from");
                if (start.IsFailure)
                {
                    return LedgerProblems.Failure(start.Error!);
                }

                var end = ParseDate(to, "/to");
                if (end.IsFailure)
                {
                    return LedgerProblems.Failure(end.Error!);
                }

                if (offset < 0)
                {
                    return LedgerProblems.Failure(new Error(
                        "ledger.request_invalid",
                        "offset is zero or more.",
                        new Dictionary<string, IReadOnlyList<string>> { ["/offset"] = ["Zero or more."] }));
                }

                var result = await ledger.AccountCardAsync(code, start.Value, end.Value, offset ?? 0, limit ?? 100, cancellationToken);
                return result.IsSuccess
                    ? Results.Ok(new
                    {
                        code = result.Value.Code,
                        name = result.Value.Name,
                        currency = result.Value.Currency,
                        openingBalance = DecimalText.Amount(result.Value.OpeningBalance),
                        totalDebit = DecimalText.Amount(result.Value.TotalDebit),
                        totalCredit = DecimalText.Amount(result.Value.TotalCredit),
                        balance = DecimalText.Amount(result.Value.Balance),
                        lineCount = result.Value.LineCount,
                        offset = result.Value.Offset,
                        unresolvedPostingFailures = result.Value.UnresolvedPostingFailures,
                        rows = result.Value.Rows.Select(row => new
                        {
                            entryId = row.EntryId,
                            date = row.Date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                            description = row.Description,
                            debit = DecimalText.Amount(row.Debit),
                            credit = DecimalText.Amount(row.Credit),
                            balance = DecimalText.Amount(row.Balance),
                        }),
                    })
                    : LedgerProblems.Failure(result.Error!);
            })
            .RequirePermission(LedgerPermissions.Read)
            .WithSummary("The account card: a page of one account's lines with their running balance")
            .WithDescription("`openingBalance`, `totalDebit`, `totalCredit`, the closing `balance` and `lineCount` cover the whole period; "
                + "`offset` and `limit` (1 to 500) pick the lines. Balances are debit positive.");

        group.MapGet("/entries", async (string? sourceType, Guid? sourceId, ILedgerService ledger, CancellationToken cancellationToken) =>
            {
                if (sourceType is not (LedgerSourceTypes.SalesInvoice or LedgerSourceTypes.SalesCreditNote))
                {
                    return LedgerProblems.Failure(new Error(
                        "ledger.request_invalid",
                        "sourceType is sales.invoice or sales.credit_note.",
                        new Dictionary<string, IReadOnlyList<string>> { ["sourceType"] = ["sales.invoice or sales.credit_note."] }));
                }

                if (sourceId is not { } id || id == Guid.Empty)
                {
                    return LedgerProblems.Failure(new Error(
                        "ledger.request_invalid",
                        "sourceId names the document.",
                        new Dictionary<string, IReadOnlyList<string>> { ["sourceId"] = ["The document's id."] }));
                }

                var result = await ledger.EntriesForSourceAsync(sourceType, id, cancellationToken);
                return result.IsSuccess
                    ? Results.Ok(new { items = result.Value.Select(View) })
                    : LedgerProblems.Failure(result.Error!);
            })
            .RequirePermission(LedgerPermissions.Read)
            .WithSummary("The journal entries one sales document produced")
            .WithDescription("`sourceType` is `sales.invoice` or `sales.credit_note` and `sourceId` is the document's id. Returns its entry and the "
                + "reversals that follow it, oldest first, with lines and totals. A draft, a posting still in the queue, or a refused posting "
                + "(listed under posting-failures) returns an empty list.");

        group.MapGet("/entries/{id:guid}", async (Guid id, ILedgerService ledger, CancellationToken cancellationToken) =>
            {
                var result = await ledger.EntryAsync(id, cancellationToken);
                return result.IsSuccess ? Results.Ok(View(result.Value)) : LedgerProblems.Failure(result.Error!);
            })
            .RequirePermission(LedgerPermissions.Read)
            .WithSummary("Reads one journal entry with its lines");

        group.MapPost("/entries/{id:guid}/reverse", async (
                Guid id,
                ReverseBody body,
                ILedgerService ledger,
                CancellationToken cancellationToken) =>
            {
                var date = ParseDate(body.Date, "/date");
                if (date.IsFailure)
                {
                    return LedgerProblems.Failure(date.Error!);
                }

                if (date.Value is not { } day)
                {
                    return LedgerProblems.Failure(new Error("ledger.request_invalid", "A reversal needs a date."));
                }

                var result = await ledger.ReverseAsync(id, day, cancellationToken);
                return result.IsSuccess ? Results.Ok(View(result.Value)) : LedgerProblems.Failure(result.Error!);
            })
            .RequirePermission(LedgerPermissions.Manage)
            .WithSummary("Reverses an entry with a storno entry")
            .WithDescription("The date is not before the entry's own (`ledger.reverse_date_early`, 409), and not after today in the company's "
                + "time zone, or the entry's date when that is later (`ledger.reverse_date_future`, 400). A second reversal of the same entry "
                + "is a conflict: an entry is corrected once.");

        group.MapGet("/posting-failures", async (
                bool? unresolved,
                ILedgerService ledger,
                CancellationToken cancellationToken) =>
            {
                var result = await ledger.ListFailuresAsync(unresolved ?? true, cancellationToken);
                return result.IsSuccess ? Results.Ok(result.Value) : LedgerProblems.Failure(result.Error!);
            })
            .RequirePermission(LedgerPermissions.Read)
            .WithSummary("Lists the postings the ledger refused, with the account to fix");

        group.MapGet("/unposted", async (ILedgerService ledger, CancellationToken cancellationToken) =>
            {
                var result = await ledger.ListUnpostedAsync(cancellationToken);
                return result.IsSuccess ? Results.Ok(result.Value) : LedgerProblems.Failure(result.Error!);
            })
            .RequirePermission(LedgerPermissions.Read)
            .WithSummary("Lists the posted documents that have no journal entry")
            .WithDescription("Recorded more than 15 minutes ago and neither booked nor refused; a refused one is listed under "
                + "posting-failures. `total` counts them all, `documents` has the oldest 200.");

        group.MapPost("/posting-failures/{id:guid}/retry", async (
                Guid id,
                ILedgerService ledger,
                CancellationToken cancellationToken) =>
            {
                var result = await ledger.RetryAsync(id, cancellationToken);
                return result.IsSuccess ? Results.Ok(result.Value) : LedgerProblems.Failure(result.Error!);
            })
            .RequirePermission(LedgerPermissions.Manage)
            .WithSummary("Re-posts a refused posting after the chart was fixed");

        // No Idempotency-Key: a posting is booked once per source, so a second call finds nothing left to book.
        group.MapPost("/posting-failures/retry", async (ILedgerService ledger, CancellationToken cancellationToken) =>
            {
                var result = await ledger.RetryAllAsync(cancellationToken);
                return result.IsSuccess ? Results.Ok(result.Value) : LedgerProblems.Failure(result.Error!);
            })
            .RequirePermission(LedgerPermissions.Manage)
            .WithSummary("Re-posts every open posting failure of the company")
            .WithDescription("One after another, the oldest first; an undo waits for what it takes back. One that fails again stays open "
                + "and does not stop the others. A run that was cut off keeps what it booked: call it again for the rest.");

        return group;
    }

    private static Result<DateOnly?> ParseDate(string? text, string field) =>
        text is null
            ? Result.Success<DateOnly?>(null)
            : DateOnly.TryParseExact(text, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date)
                ? Result.Success<DateOnly?>(date)
                : Result.Failure<DateOnly?>(new Error(
                    "ledger.request_invalid",
                    "A date is yyyy-MM-dd.",
                    new Dictionary<string, IReadOnlyList<string>> { [field] = ["A date is yyyy-MM-dd."] }));

    private static object View(EntryView entry) => new
    {
        id = entry.Id,
        date = entry.Date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
        description = entry.Description,
        sourceType = entry.SourceType,
        sourceEventId = entry.SourceEventId,
        reversesEntryId = entry.ReversesEntryId,
        currency = entry.Currency,
        totalDebit = DecimalText.Amount(entry.TotalDebit),
        totalCredit = DecimalText.Amount(entry.TotalCredit),
        lines = entry.Lines.Select(line => new
        {
            lineNo = line.LineNo,
            accountCode = line.AccountCode,
            accountName = line.AccountName,
            debit = DecimalText.Amount(line.Debit),
            credit = DecimalText.Amount(line.Credit),
        }),
    };
}

internal sealed record AccountBody(string Code, string Name, string Type, string? ParentCode);

internal sealed record AccountUpdateBody(string Name, bool IsActive);

internal sealed record RoleBody(string AccountCode);

internal sealed record ReverseBody(string? Date);

/// <summary>Ledger's RFC 7807 mapping: a missing account, entry or failure is 404, a second reversal, an entry of a payment or a stock document or a taken code is 409, the rest is 400.</summary>
internal static class LedgerProblems
{
    public static IResult Failure(Error error)
    {
        var status = error.Code switch
        {
            "ledger.account_unknown" or "ledger.entry_not_found" or "ledger.posting_failure_not_found" => StatusCodes.Status404NotFound,
            "ledger.already_reversed" or "ledger.code_taken" or "ledger.write_contended" or "ledger.reverse_payment_instead"
                or "ledger.opening_not_reversible" or "ledger.stock_entry_not_reversible" or "ledger.reverse_date_early" => StatusCodes.Status409Conflict,
            _ => StatusCodes.Status400BadRequest,
        };

        var extensions = new Dictionary<string, object?>(error.Extensions ?? new Dictionary<string, object?>()) { ["code"] = error.Code };
        if (error.Fields is { Count: > 0 } fields)
        {
            extensions["errors"] = fields;
        }

        return Results.Problem(statusCode: status, title: error.Message, extensions: extensions);
    }
}
