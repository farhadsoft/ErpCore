using System.Globalization;
using ErpCore.Infrastructure.Authorization;
using ErpCore.Infrastructure.HeavyReads;
using ErpCore.Infrastructure.Idempotency;
using ErpCore.Modules.Inventory.Contracts;
using ErpCore.Modules.Payments.Application;
using ErpCore.Modules.Payments.Contracts;
using ErpCore.SharedKernel;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;

namespace ErpCore.Modules.Payments.Endpoints;

/// <summary>
/// Whom the company owes for goods, the payments to them and what it owed before it started here. Every amount is a decimal string. A
/// debt is made of what goods cost, so a route that shows one or pays it asks for the right to see costs as well. Entering and
/// undoing an opening debt ask for <c>payments.opening</c> only: they show what was typed, and an undo tells no more than that a payment
/// went to the debt. The list of them asks for what the payables ask for.
/// </summary>
internal static class SupplierPaymentEndpoints
{
    public static RouteGroupBuilder MapSupplierPayments(this RouteGroupBuilder group)
    {
        group.MapGet("/payables", async (ISupplierPaymentService payments, CancellationToken cancellationToken) =>
            {
                var result = await payments.PayablesAsync(cancellationToken);
                return result.IsSuccess ? Results.Ok(Response(result.Value)) : PaymentsProblems.Failure(result.Error!);
            })
            .HeavyRead()
            .RequirePermission(PaymentsPermissions.Out)
            .RequirePermission(InventoryPermissions.CostRead)
            .ScopeRefused()
            .WithSummary("Lists the suppliers the company owes")
            .WithDescription("One row per supplier with a debt, the oldest debt first, and one without `supplierId` for goods received from nobody named, which cannot be paid here. `owed` is the opening debt and the posted goods receipts less the payments; `receipts` counts the receipts not fully paid and `since` is the date of the oldest open debt. `total` is the sum of the rows. Returned sales, opening stock and counts are no debts. 409 `payments.supplier_debts_vat_payer` for a company that is a VAT payer today.");

        group.MapGet("/payables/{supplierId:guid}", async (
                Guid supplierId, ISupplierPaymentService payments, CancellationToken cancellationToken) =>
            {
                var result = await payments.PayableAsync(supplierId, cancellationToken);
                return result.IsSuccess ? Results.Ok(Response(result.Value)) : PaymentsProblems.Failure(result.Error!);
            })
            .RequirePermission(PaymentsPermissions.Out)
            .RequirePermission(InventoryPermissions.CostRead)
            .ScopeRefused()
            .WithSummary("Shows what one supplier is owed for")
            .WithDescription("`debts` holds the debts not fully paid in the order payments close them: the opening debt first (`kind` is `opening`, no number and no warehouse), then the goods receipts (`receipt`) as they were posted. `paid` and `owed` split the `amount` of each. A supplier who is owed nothing has an empty list.");

        group.MapPost("/supplier-payments", async (
                SupplierPaymentBody body,
                HttpRequest request,
                ISupplierPaymentService payments,
                CancellationToken cancellationToken) =>
            {
                if (PaymentsEndpoints.KeyMissing(request) is { } refused)
                {
                    return refused;
                }

                if (!DecimalText.TryParseAmount(body.Amount, out var amount) || !DecimalText.TryParseAmount(body.Owed, out var owed))
                {
                    return PaymentsProblems.Failure(new Error("payments.amount_format", "An amount is a decimal string."));
                }

                var result = await payments.PayAsync(
                    new SupplierPaymentInput(
                        body.SupplierId, body.Date, body.Method, body.WarehouseId, amount, owed, body.EmployeeId, body.Comment),
                    cancellationToken);
                return result.IsSuccess ? Created(result.Value) : PaymentsProblems.Failure(result.Error!);
            })
            .RequirePermission(PaymentsPermissions.Out)
            .RequirePermission(InventoryPermissions.CostRead)
            .ScopeRefused()
            .Idempotent<SupplierPaymentView>("payments", Created)
            .WithSummary("Records a payment to a supplier")
            .WithDescription("Needs an `Idempotency-Key` header. `owed` is the debt the user was shown: 409 `payments.debt_changed`, with the debt of now in `owed`, when it is another one by now. 409 `payments.exceeds_outstanding` for more than is owed now, or was owed on `date` or on the day of a later payment; `most` is what can be paid, and `date` in the answer is the day that sets it, when a day is the reason. `method` is `cash` or `bank`; cash names its till with `warehouseId` as for an expense. `date` (yyyy-MM-dd) is not after the company's today and not before the start date of the till or, for the bank, of the company. The payment names no receipt: it closes the oldest debts first. It gets a number of the series TO and is posted right after. Refused for a VAT payer (409 `payments.supplier_debts_vat_payer`).");

        group.MapPost("/supplier-payments/{id:guid}/reverse", async (
                Guid id,
                PaymentReversalBody body,
                HttpRequest request,
                ISupplierPaymentService payments,
                CancellationToken cancellationToken) =>
            {
                if (PaymentsEndpoints.KeyMissing(request) is { } refused)
                {
                    return refused;
                }

                var result = await payments.ReverseAsync(new ReversalInput(id, body.Date, body.Reason), cancellationToken);
                return result.IsSuccess ? Created(result.Value) : PaymentsProblems.Failure(result.Error!);
            })
            .RequirePermission(PaymentsPermissions.Out)
            .RequirePermission(PaymentsPermissions.Reverse)
            .ScopeRefused()
            .Idempotent<SupplierPaymentView>("payments", Created)
            .WithSummary("Undoes a payment to a supplier that was recorded by mistake")
            .WithDescription("Needs an `Idempotency-Key` header. Adds a second row with the same number and the opposite amount, and the debt is back. `date` (yyyy-MM-dd) is not before the payment's and not after the company's today. `reason` is 1 to 500 characters on one line. Refused with 409 while the payment is not in the books.");

        group.MapGet("/supplier-payments", async (
                DateOnly? from,
                DateOnly? to,
                Guid? supplierId,
                string? method,
                int? limit,
                string? cursor,
                HttpContext http,
                ISupplierPaymentService payments,
                CancellationToken cancellationToken) =>
            {
                var filter = new SupplierPaymentFilter(from, to, supplierId, PaymentsEndpoints.Method(method));

                // Without a limit this answers as it did before paging: every row and no cursor.
                if (limit is not { } size)
                {
                    var result = await payments.ListAsync(filter, cancellationToken);
                    return result.IsSuccess ? Results.Ok(new { rows = result.Value.Select(Response) }) : PaymentsProblems.Failure(result.Error!);
                }

                if (!PaymentsEndpoints.TryReadCursor(cursor, out var after))
                {
                    return PaymentsProblems.Failure(PaymentsEndpoints.CursorInvalid);
                }

                var page = await payments.ListPageAsync(
                    filter, Math.Clamp(size, 1, PaymentsEndpoints.PageLimit), after, cancellationToken);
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
            // A page is small; only the whole list waits.
            .HeavyRead(request => request.NamesOne("limit"))
            .RequirePermission(PaymentsPermissions.Out)
            .ScopeRefused()
            .WithSummary("Lists the payments to suppliers, newest first")
            .WithDescription("`from` and `to` (yyyy-MM-dd, inclusive) bound the date, `supplierId` names one supplier and `method` (`cash` or `bank`) keeps one method; another one is refused (`400` `payments.method_invalid`). An undo is a row with the number of its payment and a negative amount. `books` is `posted`, `pending`, or `failed` until the accountant fixes the account and retries. With `limit` (1-500) the list comes in pages: pass the `Next-Cursor` response header back as `cursor`; the last page has none. A cursor that cannot be read is refused (`400` `payments.cursor_invalid`). Without `limit` the whole list is answered and `cursor` is ignored.");

        group.MapGet("/supplier-payments/totals", async (
                DateOnly? from,
                DateOnly? to,
                Guid? supplierId,
                string? method,
                ISupplierPaymentService payments,
                CancellationToken cancellationToken) =>
            {
                var result = await payments.TotalsAsync(
                    new SupplierPaymentFilter(from, to, supplierId, PaymentsEndpoints.Method(method)), cancellationToken);
                return result.IsSuccess ? Results.Ok(PaymentsEndpoints.Response(result.Value)) : PaymentsProblems.Failure(result.Error!);
            })
            // As the payment list's totals: a month, or one supplier, does not stand behind a report.
            .HeavyRead(request => request.NamesOne("supplierId") || request.AsksOneMonth())
            .RequirePermission(PaymentsPermissions.Out)
            .ScopeRefused()
            .WithSummary("Adds up the payments to suppliers by method, over the whole period")
            .WithDescription("Takes the filters of the list (`from`, `to`, `supplierId`, `method`) and adds up every row they ask for, whatever page is on screen. `methods` has one line each for `cash` and `bank`, with the number of rows in `count` and their net money in `amount`: an undo is a row too and takes its payment off. `count` and `total` are over the two. With `method` the other line is zero. An unknown `method` is refused (`400` `payments.method_invalid`).");

        group.MapGet("/supplier-opening-debts", async (ISupplierOpeningDebtService debts, CancellationToken cancellationToken) =>
            {
                var result = await debts.ListAsync(cancellationToken);
                return result.IsSuccess ? Results.Ok(new { rows = result.Value.Select(Response) }) : PaymentsProblems.Failure(result.Error!);
            })
            .HeavyRead()
            .RequirePermission(PaymentsPermissions.Out)
            .RequirePermission(InventoryPermissions.CostRead)
            .ScopeRefused()
            .WithSummary("Lists the opening debts to suppliers")
            .WithDescription("What the company owed on its start date. `amount` stays as it was typed; `paid` is what the payments to that supplier have closed of this debt, which is the first a payment closes, and `remaining` is the rest of it. A reversed debt and the row that reversed it are not listed; the journal shows both entries.");

        group.MapPost("/supplier-opening-debts", async (
                SupplierOpeningDebtsBody body,
                HttpRequest request,
                ISupplierOpeningDebtService debts,
                CancellationToken cancellationToken) =>
            {
                if (PaymentsEndpoints.KeyMissing(request) is { } refused)
                {
                    return refused;
                }

                var lines = new List<SupplierOpeningDebtLine>(body.Lines?.Count ?? 0);
                var unread = new LineFaults();
                for (var index = 0; index < body.Lines?.Count; index++)
                {
                    if (body.Lines[index] is { } line && DecimalText.TryParseAmount(line.Amount, out var amount))
                    {
                        lines.Add(new SupplierOpeningDebtLine(line.SupplierId, amount));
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
            .Idempotent<SupplierOpeningDebtsSaved>("payments", Saved)
            .WithSummary("Records what the company already owed its suppliers on its start date")
            .WithDescription("Needs an `Idempotency-Key` header. `lines` holds 1 to 100 suppliers with the `amount` owed, saved all or none; a refusal of lines has `line` (from 1) of the first wrong one and an `errors` pointer for each wrong field, and with more than one fault `lineFaults` lists their `line`, `field` and `code`. A supplier has one opening debt: 409 `payments.supplier_debt_exists` for a second one. Each is booked on the start date, opening balances against the debts to suppliers. Only for a company that has set its start date (409 `payments.start_date_missing`) and is not a VAT payer on it or today (409 `payments.supplier_debts_vat_payer`); 400 `identity.period_closed` while the start date is in the closed period.");

        group.MapPost("/supplier-opening-debts/{id:guid}/reverse", async (
                Guid id,
                SupplierOpeningDebtReversalBody body,
                HttpRequest request,
                ISupplierOpeningDebtService debts,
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
            .Idempotent<SupplierOpeningDebtView>("payments", Reversed)
            .WithSummary("Takes back an opening debt to a supplier that was typed wrong")
            .WithDescription("Needs an `Idempotency-Key` header. Adds a second row with the opposite amount and the same date, whatever today is; then the debt can be typed again. `reason` is 1 to 500 characters on one line. 409 `payments.supplier_debt_paid` when a payment went to this debt, also when other debts would cover it: undo the payment first. 409 while the debt is not in the books, and 400 `identity.period_closed` while its date is in the closed period.");

        return group;
    }

    /// <summary>The answer to a payment or its undo; the idempotency key stores exactly this, inside the same transaction.</summary>
    private static IResult Created(SupplierPaymentView payment) => Results.Created("/api/payments/supplier-payments", Response(payment));

    private static IResult Saved(SupplierOpeningDebtsSaved saved) =>
        Results.Created("/api/payments/supplier-opening-debts", new { rows = saved.Rows.Select(Response) });

    private static IResult Reversed(SupplierOpeningDebtView row) =>
        Results.Created("/api/payments/supplier-opening-debts", Response(row));

    private static object Response(PayablesView payables) => new
    {
        total = DecimalText.Amount(payables.Total),
        suppliers = payables.Suppliers,
        rows = payables.Rows.Select(row => new
        {
            supplierId = row.SupplierId,
            supplierName = row.SupplierName,
            receipts = row.Receipts,
            since = Text(row.Since),
            owed = DecimalText.Amount(row.Owed),
        }),
        currency = payables.Currency,
    };

    private static object Response(PayableDetails payable) => new
    {
        supplierId = payable.SupplierId,
        supplierName = payable.SupplierName,
        owed = DecimalText.Amount(payable.Owed),
        since = Text(payable.Since),
        debts = payable.Debts.Select(debt => new
        {
            kind = debt.Kind,
            id = debt.Id,
            number = debt.Number,
            date = Text(debt.Date),
            warehouseId = debt.WarehouseId,
            warehouseName = debt.WarehouseName,
            amount = DecimalText.Amount(debt.Amount),
            paid = DecimalText.Amount(debt.Paid),
            owed = DecimalText.Amount(debt.Owed),
        }),
        currency = payable.Currency,
    };

    private static object Response(SupplierPaymentView payment) => new
    {
        id = payment.Details.Id,
        number = payment.Details.Number,
        date = Text(payment.Details.Date),
        supplierId = payment.SupplierId,
        supplierName = payment.SupplierName,
        method = payment.Place.Method,
        warehouseId = payment.Place.WarehouseId,
        warehouseName = payment.Place.WarehouseName,
        amount = DecimalText.Amount(payment.Details.Amount),
        currency = payment.Details.Currency,
        employeeId = payment.Details.EmployeeId,
        employeeName = payment.Details.EmployeeName,
        comment = payment.Details.Comment,
        reversesId = payment.Details.ReversesId,
        reversedById = payment.Details.ReversedById,
        reason = payment.Details.Reason,
        books = payment.Details.Books,
        createdAt = payment.Details.CreatedAt,
        createdBy = payment.Details.CreatedBy,
    };

    private static object Response(SupplierOpeningDebtView debt) => new
    {
        id = debt.Id,
        supplierId = debt.SupplierId,
        supplierName = debt.SupplierName,
        entryDate = Text(debt.EntryDate),
        amount = DecimalText.Amount(debt.Amount),
        currency = debt.Currency,
        reversesId = debt.ReversesId,
        books = debt.Books,
    };

    private static object Response(SupplierOpeningDebtListed row) => new
    {
        id = row.Debt.Id,
        supplierId = row.Debt.SupplierId,
        supplierName = row.Debt.SupplierName,
        entryDate = Text(row.Debt.EntryDate),
        amount = DecimalText.Amount(row.Debt.Amount),
        paid = DecimalText.Amount(row.Paid),
        remaining = DecimalText.Amount(row.Debt.Amount - row.Paid),
        currency = row.Debt.Currency,
        reversesId = row.Debt.ReversesId,
        books = row.Debt.Books,
    };

    private static string? Text(DateOnly? date) => date?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
}

/// <summary>The body of a payment to a supplier: the amount and the debt shown, as decimal strings.</summary>
internal sealed record SupplierPaymentBody(
    Guid SupplierId,
    string? Date,
    string? Method,
    string? Amount,
    string? Owed,
    Guid? WarehouseId = null,
    Guid? EmployeeId = null,
    string? Comment = null);

/// <summary>The body of one saving of opening debts; the service owns the rules of the fields.</summary>
internal sealed record SupplierOpeningDebtsBody(IReadOnlyList<SupplierOpeningDebtBody?>? Lines);

internal sealed record SupplierOpeningDebtBody(Guid SupplierId, string? Amount);

/// <summary>The body that takes an opening debt back. It has no date: the reversal carries the debt's own.</summary>
internal sealed record SupplierOpeningDebtReversalBody(string? Reason);
