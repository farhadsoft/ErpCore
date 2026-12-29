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

/// <summary>The expense routes: record one, undo a wrong one, and list them with what was spent. Every amount is a decimal string.</summary>
internal static class ExpenseEndpoints
{
    public static RouteGroupBuilder MapExpenses(this RouteGroupBuilder group)
    {
        group.MapPost("/expenses", async (
                ExpenseBody body,
                HttpRequest request,
                IExpenseService expenses,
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

                var result = await expenses.RecordAsync(
                    new ExpenseInput(body.Date, body.Category, body.Method, amount, body.WarehouseId, body.EmployeeId, body.Comment),
                    cancellationToken);
                return result.IsSuccess ? Created(result.Value) : PaymentsProblems.Failure(result.Error!);
            })
            .RequirePermission(PaymentsPermissions.Out)
            .ScopeFiltered()
            .Idempotent<ExpenseView>("payments", Created)
            .WithSummary("Records an expense paid from a till or the bank")
            .WithDescription("Needs an `Idempotency-Key` header. `category` is the `code` of an active expense article (`GET /api/payments/expense-articles`); `method` is `cash` or `bank`; `date` (yyyy-MM-dd) is not after the company's today. `warehouseId` names the shop whose till paid: required for cash when the company has several active ones, filled in when it has one, refused for the bank. `employeeId` names the employee; without it the signed-in user's own is taken. `comment` is at most 500 characters on one line. The expense gets a number of the series XR and is posted to the ledger right after. A member limited to some warehouses records today only: `date` is left out or is the company's today, else `409` `payments.date_not_today`.");

        group.MapPost("/expenses/{id:guid}/reverse", async (
                Guid id,
                PaymentReversalBody body,
                HttpRequest request,
                IExpenseService expenses,
                CancellationToken cancellationToken) =>
            {
                if (PaymentsEndpoints.KeyMissing(request) is { } refused)
                {
                    return refused;
                }

                var result = await expenses.ReverseAsync(new ReversalInput(id, body.Date, body.Reason), cancellationToken);
                return result.IsSuccess ? Created(result.Value) : PaymentsProblems.Failure(result.Error!);
            })
            .RequirePermission(PaymentsPermissions.Out)
            .RequirePermission(PaymentsPermissions.Reverse)
            .ScopeFiltered()
            .Idempotent<ExpenseView>("payments", Created)
            .WithSummary("Undoes an expense that was recorded by mistake")
            .WithDescription("Needs an `Idempotency-Key` header. Adds a second row with the same number and the opposite amount; the expense stays. `date` (yyyy-MM-dd) is not before the expense's and not after the company's today. `reason` is 1 to 500 characters on one line. Refused with 409 while the expense is not in the books. A member limited to some warehouses dates it today (`409` `payments.date_not_today`).");

        group.MapGet("/expenses", async (
                DateOnly? from,
                DateOnly? to,
                Guid? warehouseId,
                string? category,
                string? method,
                IExpenseService expenses,
                CancellationToken cancellationToken) =>
            {
                var result = await expenses.ListAsync(new ExpenseFilter(from, to, warehouseId, category, method), cancellationToken);
                return result.IsSuccess ? Results.Ok(Response(result.Value)) : PaymentsProblems.Failure(result.Error!);
            })
            // A month's expenses are small, and a cashier reads them beside the till.
            .HeavyRead(request => request.AsksOneMonth())
            .RequirePermission(PaymentsPermissions.Out)
            .ScopeFiltered()
            .WithSummary("Lists the expenses of the company, newest first, with what was spent per article")
            .WithDescription("`from` and `to` (yyyy-MM-dd, inclusive) bound the date; `warehouseId`, `category` and `method` narrow it further. `category` is an article's code, retired ones included; `categoryName` is null for the five built-in articles, on a row it is the name of that day and in `totals` today's. An undo is a row with the number of its expense and a negative amount, so the totals count what was really spent. `books` says whether the ledger has the row: `posted`, `pending`, or `failed` until the accountant fixes the account and retries.");

        return group.MapShopExpenses();
    }

    /// <summary>What a shop manager has: the own shop's till, today, the articles opened for the shops, and no undo.</summary>
    private static RouteGroupBuilder MapShopExpenses(this RouteGroupBuilder group)
    {
        group.MapPost("/shop-expenses", async (
                ShopExpenseBody body,
                HttpRequest request,
                IExpenseService expenses,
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

                var result = await expenses.RecordAtShopAsync(
                    new ShopExpenseInput(body.Category, amount, body.WarehouseId, body.EmployeeId, body.Comment),
                    cancellationToken);
                return result.IsSuccess ? CreatedAtShop(result.Value) : PaymentsProblems.Failure(result.Error!);
            })
            .RequirePermission(PaymentsPermissions.ShopExpense)
            .ScopeFiltered()
            .Idempotent<ExpenseView>("payments", CreatedAtShop)
            .WithSummary("Records what the signed-in member's own shop paid from its till today")
            .WithDescription("Needs an `Idempotency-Key` header. The date is the company's today and the money is cash; neither is in the body. `category` is the `code` of an article opened for the shops (`GET /api/payments/shop-expenses/articles`). The own shop is the one the member is limited to, or the company's only active one; `warehouseId` is needed when the member is limited to several. Without an own shop the answer is 409 `payments.own_shop_unknown`. `employeeId` and `comment` are as for `/expenses`.");

        group.MapGet("/shop-expenses", async (IExpenseService expenses, CancellationToken cancellationToken) =>
            {
                var result = await expenses.ListAtShopAsync(cancellationToken);
                return result.IsSuccess ? Results.Ok(Response(result.Value)) : PaymentsProblems.Failure(result.Error!);
            })
            .RequirePermission(PaymentsPermissions.ShopExpense)
            .ScopeFiltered()
            .WithSummary("Lists today's expenses from the till of the member's own shop")
            .WithDescription("Only articles opened for the shops, whoever recorded them; the same shape as `GET /api/payments/expenses`.");

        group.MapGet("/shop-expenses/articles", async (IExpenseArticleService articles, CancellationToken cancellationToken) =>
                Results.Ok(new
                {
                    rows = (await articles.ListForShopsAsync(cancellationToken))
                        .Select(article => new { code = article.Code, name = article.Name, builtIn = article.BuiltIn }),
                }))
            .RequirePermission(PaymentsPermissions.ShopExpense)
            .ScopeOpen("the articles opened for the shops are the same in every shop")
            .WithSummary("Lists the active expense articles opened for the shops")
            .WithDescription("`name` is null for a built-in article, whose code the client translates.");

        return group;
    }

    private static object Response(ExpenseList list) => new
    {
        rows = list.Rows.Select(Response),
        totals = list.Totals.Select(total => new
        {
            category = total.Category,
            categoryName = total.CategoryName,
            amount = DecimalText.Amount(total.Amount),
        }),
        total = DecimalText.Amount(list.Total),
        currency = list.Currency,
    };

    /// <summary>The answer to a recorded expense or undo; the idempotency key stores exactly this, inside the same transaction.</summary>
    private static IResult Created(ExpenseView expense) => Results.Created($"/api/payments/expenses/{expense.Id}", Response(expense));

    private static IResult CreatedAtShop(ExpenseView expense) => Results.Created("/api/payments/shop-expenses", Response(expense));

    private static object Response(ExpenseView expense) => new
    {
        id = expense.Id,
        number = expense.Number,
        date = expense.Date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
        category = expense.Category,
        categoryName = expense.CategoryName,
        method = expense.Method,
        amount = DecimalText.Amount(expense.Amount),
        currency = expense.Currency,
        warehouseId = expense.WarehouseId,
        warehouseName = expense.WarehouseName,
        employeeId = expense.EmployeeId,
        employeeName = expense.EmployeeName,
        comment = expense.Comment,
        reversesId = expense.ReversesId,
        reversedById = expense.ReversedById,
        reason = expense.Reason,
        books = expense.Books,
        createdAt = expense.CreatedAt,
        createdBy = expense.CreatedBy,
    };
}

/// <summary>The body of a shop's expense: no date and no method, because it is today's cash.</summary>
internal sealed record ShopExpenseBody(
    string? Category,
    string? Amount,
    Guid? WarehouseId = null,
    Guid? EmployeeId = null,
    string? Comment = null);

/// <summary>The body of an expense: a positive amount as a decimal string; the service owns the rules of the other fields.</summary>
internal sealed record ExpenseBody(
    string? Date,
    string? Category,
    string? Method,
    string? Amount,
    Guid? WarehouseId = null,
    Guid? EmployeeId = null,
    string? Comment = null);
