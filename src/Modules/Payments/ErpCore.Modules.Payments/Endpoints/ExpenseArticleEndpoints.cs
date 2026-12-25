using ErpCore.Infrastructure.Authorization;
using ErpCore.Modules.Payments.Application;
using ErpCore.Modules.Payments.Contracts;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;

namespace ErpCore.Modules.Payments.Endpoints;

/// <summary>The routes of the expense articles: read the list, add an article, and rename, retire or bring one back.</summary>
internal static class ExpenseArticleEndpoints
{
    public static RouteGroupBuilder MapExpenseArticles(this RouteGroupBuilder group)
    {
        // Either permission opens the list, which a policy cannot say: who keeps the articles need not see every expense.
        group.MapGet("/expense-articles", async (
                HttpContext context,
                IAuthorizationService authorization,
                IExpenseArticleService articles,
                CancellationToken cancellationToken) =>
                await authorization.HasPermissionAsync(context.User, PaymentsPermissions.Out)
                    || await authorization.HasPermissionAsync(context.User, PaymentsPermissions.Articles)
                    ? Results.Ok(new { rows = await articles.ListAsync(cancellationToken) })
                    : Results.Forbid())
            .RequireAuthorization()
            .ScopeOpen("the articles belong to the company, and an expense of any shop needs one")
            .WithSummary("Lists the expense articles of the company, retired ones included")
            .WithDescription("Needs `payments.out` or `payments.articles`. `code` is what an expense takes as its `category`. The five articles every company has come first; they have `builtIn` true and no `name`, because the client translates their codes: `rent`, `salary`, `transport`, `utilities`, `other`. A retired article has `active` false.");

        group.MapPost("/expense-articles", async (
                ExpenseArticleBody body,
                IExpenseArticleService articles,
                CancellationToken cancellationToken) =>
            {
                var result = await articles.AddAsync(body.Name, body.ForShops ?? false, cancellationToken);
                return result.IsSuccess
                    ? Results.Created($"/api/payments/expense-articles/{result.Value.Id}", result.Value)
                    : PaymentsProblems.Failure(result.Error!);
            })
            .RequirePermission(PaymentsPermissions.Articles)
            .ScopeRefused()
            .WithSummary("Adds an expense article")
            .WithDescription("`name` is 1 to 100 characters on one line. A name the company already has, in any case and even on a retired article, is refused with 409. `forShops` (false when left out) marks the article as one the shops may use. The server chooses the `code`.");

        group.MapPut("/expense-articles/{id:guid}", async (
                Guid id,
                ExpenseArticleBody body,
                IExpenseArticleService articles,
                CancellationToken cancellationToken) =>
            {
                var result = await articles.ChangeAsync(
                    new ExpenseArticleChange(id, body.Name, body.Active, body.ForShops),
                    cancellationToken);
                return result.IsSuccess ? Results.Ok(result.Value) : PaymentsProblems.Failure(result.Error!);
            })
            .RequirePermission(PaymentsPermissions.Articles)
            .ScopeRefused()
            .WithSummary("Renames an expense article, retires it or brings it back")
            .WithDescription("Replaces the article, so `active` and `forShops` are required, and `name` too except for the five built-in articles, which take none. `forShops` is refused for `salary`. A rename shows in the list and the totals; an expense keeps the name it was recorded with.");

        return group;
    }
}

/// <summary>The body of an expense article; <c>active</c> is read by a change only, because a new article is active.</summary>
internal sealed record ExpenseArticleBody(string? Name = null, bool? Active = null, bool? ForShops = null);
