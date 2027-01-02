using System.Buffers.Text;
using System.Globalization;
using System.Text;
using ErpCore.Infrastructure.Authorization;
using ErpCore.Infrastructure.HeavyReads;
using ErpCore.Infrastructure.Idempotency;
using ErpCore.Modules.Identity.Contracts;
using ErpCore.Modules.Payments.Infrastructure;
using ErpCore.Modules.Payments.Application;
using ErpCore.Modules.Payments.Contracts;
using ErpCore.SharedKernel;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;

namespace ErpCore.Modules.Payments.Endpoints;

/// <summary>
/// The payment routes: record a payment against a posted invoice, give money back to its buyer, undo a wrong one of either, read the payments and refunds of one
/// invoice, read what an invoice still owes, and add up the money of one day. Every amount on the wire is a decimal string.
/// </summary>
internal static class PaymentsEndpoints
{
    public static RouteGroupBuilder MapPayments(this RouteGroupBuilder group)
    {
        group.MapPost("/payments", async (PaymentBody body, IPaymentsService payments, CancellationToken cancellationToken) =>
            {
                DateOnly? date = null;
                var dated = body.PaymentDate is null;
                if (DateOnly.TryParseExact(body.PaymentDate, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var sent))
                {
                    (date, dated) = (sent, true);
                }

                if (!DecimalText.TryParseAmount(body.Amount, out var amount))
                {
                    return PaymentsProblems.Failure(dated ? PaymentInput.AmountUnreadable : PaymentInput.AmountAndDateUnreadable);
                }

                if (!dated)
                {
                    return PaymentsProblems.Failure(PaymentInput.DateUnreadable);
                }

                var result = await payments.RecordAsync(new PaymentInput(body.InvoiceId, date, body.Method, amount, body.WarehouseId, body.EmployeeId, body.OpeningDebtId), cancellationToken);
                return result.IsSuccess ? Created(result.Value) : PaymentsProblems.Failure(result.Error!);
            })
            .RequirePermission(PaymentsPermissions.Write)
            .ScopeFiltered()
            .Idempotent<PaymentView>("payments", Created)
            .WithSummary("Records a payment against a posted invoice or an old debt")
            .WithDescription("An `Idempotency-Key` header makes the record repeatable: a repeat replays the first answer with Idempotent-Replay: true for 24 hours. `warehouseId` names the till for cash and card; without it the invoice's warehouse is taken. Send exactly one of `invoiceId` and `openingDebtId`, else `400` `payments.target_invalid`; a payment of an old debt takes the company's only active warehouse as its till when none is named, and a member limited to some warehouses cannot record one (`404`). `employeeId` names the employee; without it the signed-in user's own is taken. A member limited to some warehouses records today only: `paymentDate` is left out or is the company's today, else `409` `payments.date_not_today`.");

        group.MapPost("/payments/{id:guid}/reverse", async (
                Guid id,
                PaymentReversalBody body,
                IPaymentsService payments,
                CancellationToken cancellationToken) =>
            {
                var result = await payments.ReverseAsync(new ReversalInput(id, body.Date, body.Reason), cancellationToken);
                return result.IsSuccess ? Created(result.Value) : PaymentsProblems.Failure(result.Error!);
            })
            .RequirePermission(PaymentsPermissions.Reverse)
            .ScopeFiltered()
            .Idempotent<PaymentView>("payments", Created)
            .WithSummary("Undoes a payment that was recorded by mistake")
            .WithDescription("Adds a second row with the opposite amount; the payment stays. `date` (yyyy-MM-dd) is not before the payment's and not after the company's today, or the payment's own date if that is later. `reason` is 1 to 500 characters on one line. Refused with 409 while money given back on the invoice would lose its cover. Money really returned to a buyer is a refund, not an undo. A member limited to some warehouses dates it today (`409` `payments.date_not_today`).");

        group.MapPost("/refunds", async (
                RefundBody body,
                HttpRequest request,
                IPaymentsService payments,
                CancellationToken cancellationToken) =>
            {
                if (KeyMissing(request) is { } refused)
                {
                    return refused;
                }

                if (!DecimalText.TryParseAmount(body.Amount, out var amount))
                {
                    return PaymentsProblems.Failure(new Error("payments.amount_format", "An amount is a decimal string."));
                }

                var result = await payments.RecordRefundAsync(
                    new RefundInput(body.InvoiceId, body.RefundDate, body.Method, amount, body.WarehouseId, body.EmployeeId),
                    cancellationToken);
                return result.IsSuccess ? Created(result.Value) : PaymentsProblems.Failure(result.Error!);
            })
            .RequirePermission(PaymentsPermissions.Refund)
            .ScopeFiltered()
            .Idempotent<PaymentView>("payments", Created)
            .WithSummary("Gives money back to the buyer of an invoice that owes them")
            .WithDescription("Needs an `Idempotency-Key` header. `refundDate` (yyyy-MM-dd) is required for card and bank and refused for cash, which takes the company's today. `employeeId` names the employee; without it the signed-in user's own is taken. The answer is the row of the payment list: kind `refund`, amount negative. Cash is given back up to the cash taken on the invoice; more needs `payments.reverse` too, else `409` `payments.cash_above_taken`, with `most` and `currency` for who has `payments.read`. A member limited to some warehouses records today only: `refundDate` is left out or is the company's today, else `409` `payments.date_not_today`.");

        group.MapPost("/refunds/{id:guid}/reverse", async (
                Guid id,
                PaymentReversalBody body,
                HttpRequest request,
                IPaymentsService payments,
                CancellationToken cancellationToken) =>
            {
                if (KeyMissing(request) is { } refused)
                {
                    return refused;
                }

                var result = await payments.ReverseRefundAsync(new ReversalInput(id, body.Date, body.Reason), cancellationToken);
                return result.IsSuccess ? Created(result.Value) : PaymentsProblems.Failure(result.Error!);
            })
            .RequirePermission(PaymentsPermissions.Reverse)
            .ScopeFiltered()
            .Idempotent<PaymentView>("payments", Created)
            .WithSummary("Undoes a refund that was recorded by mistake")
            .WithDescription("Needs an `Idempotency-Key` header. Adds a second row with the opposite amount, so the buyer is owed the money again; the refund stays. `date` (yyyy-MM-dd) is not before the refund's and not after the company's today. `reason` is 1 to 500 characters on one line. The answer is the row of the payment list: kind `refund_undo`, amount positive. A member limited to some warehouses dates it today (`409` `payments.date_not_today`).");

        group.MapGet("/payments", async (
                Guid? invoiceId,
                Guid? openingDebtId,
                DateOnly? from,
                DateOnly? to,
                string? method,
                int? limit,
                string? cursor,
                HttpContext http,
                IPaymentsService payments,
                CancellationToken cancellationToken) =>
            {
                // Without a limit this answers as it did before paging: every row and no cursor.
                if (limit is not { } size)
                {
                    var result = await payments.ListAsync(invoiceId, cancellationToken, from, to, openingDebtId, Method(method));
                    return result.IsSuccess
                        ? Results.Ok(result.Value.Select(Response))
                        : PaymentsProblems.Failure(result.Error!);
                }

                if (!TryReadCursor(cursor, out var after))
                {
                    return PaymentsProblems.Failure(CursorInvalid);
                }

                var page = await payments.ListPageAsync(
                    Math.Clamp(size, 1, PageLimit), after, cancellationToken, invoiceId, from, to, openingDebtId, Method(method));
                if (page.IsFailure)
                {
                    return PaymentsProblems.Failure(page.Error!);
                }

                if (page.Value.Next is { } next)
                {
                    http.Response.Headers["Next-Cursor"] = Cursor(next);
                }

                return Results.Ok(page.Value.Rows.Select(Response));
            })
            // A page, one invoice's money, one old debt's or one day's (the till's day total) is small: none waits behind a report.
            .HeavyRead(request => request.NamesOne("limit", "invoiceId", "openingDebtId") || request.AsksOneDay())
            .RequirePermission(PaymentsPermissions.Read)
            .ScopeFiltered()
            .WithSummary("Lists the payments, refunds and order money of the company, newest first, optionally of one invoice or old debt")
            .WithDescription("`from` and `to` (yyyy-MM-dd, inclusive) bound the date and `method` (`cash`, `card` or `bank`) keeps one method; another one is refused (`400` `payments.method_invalid`). `kind` is `payment` or `refund`, money of an invoice, or `advance` or `advance_refund`, money taken in advance on a customer order or given back from it; the amount of money given back is negative. The undo of one is `payment_undo`, `refund_undo`, `advance_undo` or `advance_refund_undo`. A row of an order has no `invoiceId`: it names `orderId`, `orderNumber` and `customerId`, belongs to the order's warehouse, and is left out when `invoiceId` or `openingDebtId` is asked for. It is undone at `/api/payments/advances/{id}/reverse`. Money given back from an advance of the old program is an `advance_refund` without an order: it carries `openingAdvanceId`, `oldNumber`, `customerId` and `customerName`, and is undone at the same route. `warehouseId` is the till, null on a payment recorded before it was kept. An undone row names its undo in `reversedById`, also when that is dated outside the period; the undo is a row of its own kind with the opposite amount that names the undone row in `reversesId` and says why in `reason`. A payment of an old debt has a null `invoiceId` and carries `openingDebtId`, `oldNumber`, `customerId` and `customerName`; `openingDebtId`, `openingAdvanceId`, `oldNumber` and `customerName` are null on every other row. With `limit` (1-500) the list comes in pages: pass the `Next-Cursor` response header back as `cursor`; the last page has none. A cursor that cannot be read is refused (`400` `payments.cursor_invalid`). Without `limit` the whole list is answered and `cursor` is ignored.");

        group.MapGet("/payments/totals", async (
                Guid? invoiceId,
                Guid? openingDebtId,
                DateOnly? from,
                DateOnly? to,
                string? method,
                IPaymentsService payments,
                CancellationToken cancellationToken) =>
            {
                var result = await payments.TotalsAsync(cancellationToken, invoiceId, from, to, openingDebtId, Method(method));
                return result.IsSuccess ? Results.Ok(Response(result.Value)) : PaymentsProblems.Failure(result.Error!);
            })
            // The database adds the rows up, so a month goes on while a report runs, as the pages of the list do.
            .HeavyRead(request => request.NamesOne("invoiceId", "openingDebtId") || request.AsksOneMonth())
            .RequirePermission(PaymentsPermissions.Read)
            .ScopeFiltered()
            .WithSummary("Adds up the payment list by method, over the whole period")
            .WithDescription("Takes the filters of the payment list (`invoiceId`, `openingDebtId`, `from`, `to`, `method`) and adds up every row they ask for, whatever page is on screen. `methods` has one line each for `cash`, `card` and `bank`, with the number of rows in `count` and their net money in `amount`: money given back and undone is taken off, so it can be negative. `count` and `total` are over the three. With `method` the other lines are zero. A member limited to some warehouses gets the sum of the rows that member sees. An unknown `method` is refused (`400` `payments.method_invalid`).");

        group.MapGet("/day-totals", async (
                string? date,
                Guid? warehouseId,
                IPaymentsService payments,
                CancellationToken cancellationToken) =>
            {
                var result = await payments.DayTotalsAsync(date, warehouseId, cancellationToken);
                return result.IsSuccess ? Results.Ok(Response(result.Value)) : PaymentsProblems.Failure(result.Error!);
            })
            .RequirePermission(PaymentsPermissions.Read)
            .ScopeFiltered()
            .WithSummary("Reads the money recorded for one date, by method and by person")
            .WithDescription("`date` (yyyy-MM-dd, 2000 to 2100) is the company's today when left out; `warehouseId` keeps one till, and without it the whole company counts. Per method, `in` and `back` are what was recorded, `undone` the undos dated that day with their signed amount, and `result` is in less back plus undone. `people` splits the same money by who recorded it and the till. `otherDate` lists rows entered during that day but dated another one; no total counts them. The `kind` of a row is the payment list's. Money of a customer order counts on the day it was taken or given back. `paidFromAdvances` lists what invoices used of each order's money that day, less what was taken back (then negative); no total counts it, and `warehouseId` keeps the orders of that warehouse. This is not the cash in the drawer: there is no opening balance and there are no expenses. A member limited to locations names one of their own in `warehouseId`, else 403 access.out_of_scope. Such a member gets a null `orderId`, `orderNumber` and `customerId` on the row of a customer order of another location; the amount still counts.");

        group.MapGet("/unpaid-retail", async (
                Guid? warehouseId,
                IUnpaidRetailQuery unpaid,
                CancellationToken cancellationToken) =>
            {
                var result = await unpaid.ListAsync(warehouseId, cancellationToken);
                return Results.Ok(new
                {
                    currency = result.Currency,
                    total = DecimalText.Amount(result.Total),
                    invoices = result.Invoices.Select(invoice => new
                    {
                        invoiceId = invoice.InvoiceId,
                        number = invoice.Number,
                        outstanding = DecimalText.Amount(invoice.Outstanding),
                    }),
                });
            })
            .RequirePermission(PaymentsPermissions.Read)
            .ScopeRefused()
            .WithSummary("Lists the unpaid sales to the retail buyers of the shops")
            .WithDescription("Every posted invoice of a shop's retail buyer that owes money today, by number, with `total`, their sum in the company's base currency. `warehouseId` keeps the invoices of one shop. There is no date: an unpaid retail sale stays listed until it is paid. A retail sale is paid when it is posted, so it appears here after its payment was undone or the use of an order's money was taken back.");

        group.MapGet("/receivables/{invoiceId:guid}", async (
                Guid invoiceId,
                IPaymentsService payments,
                CancellationToken cancellationToken) =>
            {
                var result = await payments.ReceivableAsync(invoiceId, cancellationToken);
                return result.IsSuccess
                    ? Results.Ok(new
                    {
                        invoiceId = result.Value.InvoiceId,
                        gross = DecimalText.Amount(result.Value.Gross.Amount),
                        credited = DecimalText.Amount(result.Value.Credited.Amount),
                        paid = DecimalText.Amount(result.Value.Paid.Amount),
                        outstanding = DecimalText.Amount(result.Value.Outstanding.Amount),
                        currency = result.Value.Gross.Currency.Code,
                        refundable = DecimalText.Amount(result.Value.Refundable.Amount),
                        latestDocumentDate = result.Value.LatestDocumentDate?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                    })
                    : PaymentsProblems.Failure(result.Error!);
            })
            .RequirePermission(PaymentsPermissions.Read)
            .ScopeFiltered()
            .WithSummary("Reads what one invoice still owes")
            .WithDescription("`paid` is payments less refunds. `refundable` is the most that can be given back now; `latestDocumentDate` is the earliest date a refund by card or bank may carry.");

        return group;
    }

    /// <summary>The most rows one page of a money list holds.</summary>
    internal const int PageLimit = 500;

    internal static readonly Error CursorInvalid = new(
        "payments.cursor_invalid",
        "The cursor is not one this list returned. Leave it out to start from the newest row.");

    /// <summary>The <c>method</c> of a query: a filter sent empty (<c>?method=</c>) asks for every method.</summary>
    internal static string? Method(string? text) => string.IsNullOrEmpty(text) ? null : text;

    /// <summary>The totals of a money list, the payments' and the suppliers' alike.</summary>
    internal static object Response(MethodTotals totals) => new
    {
        currency = totals.Currency,
        count = totals.Count,
        total = DecimalText.Amount(totals.Total),
        methods = totals.Methods.Select(line => new
        {
            method = line.Method,
            count = line.Count,
            amount = DecimalText.Amount(line.Amount),
        }),
    };

    internal static string Cursor(PaymentCursor cursor) =>
        Base64Url.EncodeToString(Encoding.UTF8.GetBytes(
            string.Create(CultureInfo.InvariantCulture, $"{cursor.Date.DayNumber}.{cursor.CreatedAt.UtcTicks}.{cursor.Id:N}")));

    /// <summary>No text is the first page; false is a text that <see cref="Cursor"/> did not write.</summary>
    internal static bool TryReadCursor(string? text, out PaymentCursor? cursor)
    {
        cursor = null;
        if (string.IsNullOrWhiteSpace(text))
        {
            return true;
        }

        try
        {
            var parts = Encoding.UTF8.GetString(Base64Url.DecodeFromChars(text)).Split('.');
            if (parts.Length == 3
                && int.TryParse(parts[0], NumberStyles.None, CultureInfo.InvariantCulture, out var day)
                && day <= DateOnly.MaxValue.DayNumber
                && long.TryParse(parts[1], NumberStyles.None, CultureInfo.InvariantCulture, out var ticks)
                && ticks <= DateTimeOffset.MaxValue.UtcTicks
                && Guid.TryParseExact(parts[2], "N", out var id))
            {
                cursor = new PaymentCursor(DateOnly.FromDayNumber(day), new DateTimeOffset(ticks, TimeSpan.Zero), id);
                return true;
            }
        }
        catch (FormatException)
        {
        }

        return false;
    }

    /// <summary>
    /// The refusal of a request without an idempotency key, or null. The filter lets such a request through, and money given back twice
    /// cannot be taken back, so the refund, advance and expense routes ask for a key.
    /// </summary>
    internal static IResult? KeyMissing(HttpRequest request) =>
        string.IsNullOrWhiteSpace(request.Headers[IdempotencyErrors.Header])
            ? PaymentsProblems.Failure(new Error(
                "payments.key_required",
                $"Money taken in advance, given back or paid out, and its undo, need an {IdempotencyErrors.Header} header, so a repeat is not recorded twice."))
            : null;

    /// <summary>The answer to a recorded payment, undo or refund; the idempotency key stores exactly this, inside the same transaction.</summary>
    private static IResult Created(PaymentView payment) => Results.Created($"/api/payments/{payment.Id}", Response(payment));

    private static object Response(DayTotals day) => new
    {
        date = day.Date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
        currency = day.Currency,
        cash = Response(day.Totals.Cash),
        card = Response(day.Totals.Card),
        bank = Response(day.Totals.Bank),
        people = day.People.Select(person => new
        {
            createdBy = person.CreatedBy,
            warehouseId = person.WarehouseId,
            cash = Response(person.Figures.Cash),
            card = Response(person.Figures.Card),
            bank = Response(person.Figures.Bank),
        }),
        rows = day.Rows.Select(DayRow),
        otherDate = day.OtherDate.Select(DayRow),
        paidFromAdvances = new
        {
            total = DecimalText.Amount(day.PaidFromAdvances.Sum(order => order.Amount) + day.PaidFromOpeningAdvances.Sum(advance => advance.Amount)),
            orders = day.PaidFromAdvances.Select(Response),
            openingAdvances = day.PaidFromOpeningAdvances.Select(Response),
        },
    };

    /// <summary>The money of one order. The name of the customer is left to whoever may read customers.</summary>
    internal static object Response(OrderAmount order) => new
    {
        orderId = order.OrderId,
        number = order.Number,
        customerId = order.CustomerId,
        amount = DecimalText.Amount(order.Amount),
    };

    /// <summary>The money of one old advance: its customer and old document in place of an order.</summary>
    internal static object Response(OpeningAdvanceAmount advance) => new
    {
        id = advance.Id,
        number = advance.Number,
        customerId = advance.CustomerId,
        amount = DecimalText.Amount(advance.Amount),
    };

    private static object Response(MethodFigures figures) => new
    {
        @in = DecimalText.Amount(figures.In),
        back = DecimalText.Amount(figures.Back),
        undone = new { count = figures.Undone.Count, amount = DecimalText.Amount(figures.Undone.Amount) },
        result = DecimalText.Amount(figures.Result),
    };

    /// <summary>A row of the day. It does not say whether it was undone later: that is a question for the payment list.</summary>
    private static object DayRow(PaymentView row) => new
    {
        kind = row.Kind,
        id = row.Id,
        invoiceId = row.InvoiceId,
        orderId = row.OrderId,
        orderNumber = row.OrderNumber,
        customerId = row.CustomerId,
        warehouseId = row.WarehouseId,
        date = row.PaymentDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
        method = row.Method,
        amount = DecimalText.Amount(row.Amount),
        createdAt = row.CreatedAt,
        createdBy = row.CreatedBy,
        reversesId = row.ReversesId,
        openingDebtId = row.OpeningDebtId,
        oldNumber = row.OldNumber,
        customerName = row.CustomerName,
        openingAdvanceId = row.OpeningAdvanceId,
    };

    private static object Response(PaymentView payment) => new
    {
        id = payment.Id,
        invoiceId = payment.InvoiceId,
        orderId = payment.OrderId,
        orderNumber = payment.OrderNumber,
        customerId = payment.CustomerId,
        paymentDate = payment.PaymentDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
        method = payment.Method,
        amount = DecimalText.Amount(payment.Amount),
        currency = payment.Currency,
        createdAt = payment.CreatedAt,
        createdBy = payment.CreatedBy,
        kind = payment.Kind,
        warehouseId = payment.WarehouseId,
        reversesId = payment.ReversesId,
        reversedById = payment.ReversedById,
        reason = payment.Reason,
        employeeId = payment.EmployeeId,
        employeeName = payment.EmployeeName,
        openingDebtId = payment.OpeningDebtId,
        oldNumber = payment.OldNumber,
        customerName = payment.CustomerName,
        openingAdvanceId = payment.OpeningAdvanceId,
    };
}

/// <summary>The body of a payment: the invoice or the old debt, and the amount as a decimal string, as everywhere else on the wire.</summary>
internal sealed record PaymentBody(
    Guid? InvoiceId, string? PaymentDate, string Method, string Amount, Guid? WarehouseId = null, Guid? EmployeeId = null, Guid? OpeningDebtId = null);

/// <summary>The body of an undo; both fields are required, and the service says so with a code of its own for each.</summary>
internal sealed record PaymentReversalBody(string? Date = null, string? Reason = null);

/// <summary>The body of a refund: a positive amount as a decimal string, and a date for card and bank only.</summary>
internal sealed record RefundBody(Guid InvoiceId, string Method, string Amount, string? RefundDate = null, Guid? WarehouseId = null, Guid? EmployeeId = null);

/// <summary>Payments' RFC 7807 mapping: a missing invoice, order, payment, refund, advance, expense, expense article, opening figure, old debt, old advance or count of a till is 404, what the state of the invoice, the order or the books refuses is 409, undoing an undo is 422, everything else is the caller's input.</summary>
internal static class PaymentsProblems
{
    /// <summary>
    /// The money of a body, and what is wrong with it. "1.250" and "1,250" are 1250 to one writer and 1.25 to another: refused with
    /// what to write in their place, never guessed (decision 217).
    /// </summary>
    public static Error? AmountProblem(string? text, out decimal amount)
    {
        if (DecimalText.TwoReadings(text) is not { } meant)
        {
            return DecimalText.TryParseAmount(text, out amount) ? null : new Error("payments.amount_format", "An amount is a decimal string.");
        }

        amount = 0m;
        var facts = new Dictionary<string, object?> { ["typed"] = text, ["whole"] = meant[0] };
        if (meant.Count == 2)
        {
            facts["fraction"] = meant[1];
        }

        var write = meant.Count == 2 ? $"{meant[0]} or {meant[1]}" : $"{meant[0]}, or an amount with at most two decimals";
        return new Error(
            "payments.amount_mark",
            $"The amount \"{text}\" has one point or comma and three digits after it: a thousand or a fraction, so it is not guessed. Write {write}.",
            Extensions: facts);
    }

    public static IResult Failure(Error error)
    {
        var status = error.Code switch
        {
            DataScopeMiddleware.OutOfScopeCode or "payments.count_not_yours" => StatusCodes.Status403Forbidden,
            "payments.invoice_not_found" or "payments.payment_not_found" or "payments.refund_not_found" or "payments.expense_not_found"
                or "payments.article_not_found" or "payments.order_not_found" or "payments.advance_not_found"
                or "payments.opening_not_found" or "payments.till_not_found" or "payments.move_not_found"
                or "payments.supplier_not_found" or "payments.supplier_payment_not_found" or "payments.supplier_debt_not_found"
                or "payments.opening_debt_not_found" or "payments.opening_advance_not_found" or "payments.count_not_found" => StatusCodes.Status404NotFound,
            "payments.not_reversible" or "payments.opening_advance_is_undo" or "metadata.import_rows_invalid" => StatusCodes.Status422UnprocessableEntity,
            "metadata.import_type_unsupported" => StatusCodes.Status415UnsupportedMediaType,
            "metadata.import_stopped" => StatusCodes.Status500InternalServerError,
            "payments.exceeds_outstanding"
                or "payments.exceeds_customer_debt"
                or "payments.retail_buyer_by_invoice"
                or "payments.customer_bank_not_here"
                or "payments.retail_buyer_full_amount_required"
                or "payments.exceeds_overpaid"
                or TillCover.Code
                or "payments.cash_above_taken"
                or "payments.refund_later_document"
                or "payments.refund_date_early"
                or "payments.reverse_date_early"
                or "payments.date_not_today"
                or "payments.already_reversed"
                or "payments.undo_refund_first"
                or "payments.original_not_booked"
                or "payments.article_exists"
                or "payments.article_retired"
                or "payments.own_shop_unknown"
                or "payments.exceeds_held"
                or "payments.advance_above_open"
                or "payments.advance_in_use"
                or "payments.opening_exists"
                or "payments.debt_changed"
                or "payments.supplier_debts_vat_payer"
                or "payments.opening_file_books_changed"
                or "payments.supplier_debt_exists"
                or "payments.supplier_debt_paid"
                or "payments.supplier_not_allowed"
                or "payments.old_debts_country_unsupported"
                or "payments.old_debts_vat_payer"
                or "payments.opening_debt_duplicate"
                or "payments.opening_advance_country_unsupported"
                or "payments.opening_advance_vat_payer"
                or "payments.opening_advance_no_account"
                or "payments.opening_advance_duplicate"
                or "payments.opening_advance_in_use"
                or "payments.opening_advance_other_customer"
                or "payments.opening_advance_exceeds_left"
                or "payments.opening_advance_exceeds_invoice"
                or "payments.opening_advance_cash_right"
                or "payments.retail_buyer_no_advance"
                or "payments.retail_buyer_no_debt"
                or "payments.opening_debt_reversed"
                or "payments.opening_debt_not_booked"
                or "payments.opening_debt_has_payments"
                or "payments.count_till_closed"
                or "payments.count_matches"
                or "payments.count_reason_exists"
                or "payments.start_date_missing"
                or "payments.start_date_in_use"
                or "payments.start_has_earlier_rows"
                or "payments.till_earlier_than_company"
                or "payments.advance_vat_not_supported"
                or "payments.order_warehouse_required"
                or "sales.order_marked"
                or "sales.order_advance_other_shop"
                or "sales.price_below_minimum"
                or "sales.price_not_in_list"
                or "ledger.role_unmapped"
                or "ledger.account_unknown"
                or "metadata.import_running"
                or "metadata.import_busy"
                or EmployeeStamp.InactiveCode => StatusCodes.Status409Conflict,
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
