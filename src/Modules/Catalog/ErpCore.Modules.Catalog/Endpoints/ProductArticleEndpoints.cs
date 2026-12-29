using ErpCore.Infrastructure.Authorization;
using ErpCore.Modules.Catalog.Application;
using ErpCore.Modules.Catalog.Contracts;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;

namespace ErpCore.Modules.Catalog.Endpoints;

/// <summary>The article of a product (decision 188): who else carries it, and whether the company refuses that.</summary>
internal static class ProductArticleEndpoints
{
    /// <summary>The setting is one flag; the body is read before it can be checked.</summary>
    private const long BodyLimit = 1_024;

    public static RouteGroupBuilder MapProductArticles(this RouteGroupBuilder group)
    {
        group.MapGet("/settings/article", async (IProductArticles articles, CancellationToken cancellationToken) =>
            {
                var result = await articles.GetSettingsAsync(cancellationToken);
                return result.IsSuccess ? Results.Ok(result.Value) : CatalogProblems.Failure(result.Error!);
            })
            .RequirePermission(CatalogPermissions.Read)
            .WithSummary("Whether two products may carry the same article")
            .WithDescription("Answers { uniqueArticle }. The default is false.");

        group.MapPut("/settings/article", async (ArticleSettingsInput input, IProductArticles articles, CancellationToken cancellationToken) =>
            {
                var result = await articles.SetSettingsAsync(input, cancellationToken);
                return result.IsSuccess ? Results.Ok(result.Value) : CatalogProblems.Failure(result.Error!);
            })
            .WithMetadata(new RequestSizeLimitAttribute(BodyLimit))
            .RequirePermission(CatalogPermissions.SettingsManage)
            .WithSummary("Forbids or allows the same article on two products")
            .WithDescription("The body is { uniqueArticle }. Switching it on while articles are doubled is 409 catalog.article_doubles with `doubles` ({ article, total, products }, at most 100 articles of 10 products) and `total`, and it stays off.");

        group.MapGet("/products/same-article", async (
                string? article,
                Guid? except,
                IProductArticles articles,
                CancellationToken cancellationToken) =>
                Results.Ok(await articles.FindSameAsync(article, except, cancellationToken)))
            .RequirePermission(CatalogPermissions.Read)
            .WithSummary("The products that already carry an article")
            .WithDescription("Answers { uniqueArticle, total, products }: at most 3 products by code, those marked for deletion among them. Articles are compared without case, outer spaces or the letters of Azerbaijani. `except` leaves a product out.");

        return group;
    }
}
