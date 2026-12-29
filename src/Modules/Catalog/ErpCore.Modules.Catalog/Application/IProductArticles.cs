using ErpCore.SharedKernel;

namespace ErpCore.Modules.Catalog.Application;

/// <summary>Whether two products of the company may carry the same article.</summary>
internal sealed record ArticleSettingsView(bool UniqueArticle);

internal sealed record ArticleSettingsInput(bool? UniqueArticle);

/// <summary>A product that carries an article, as a warning or a refusal names it.</summary>
internal sealed record ArticleHolder(Guid Id, string Code, string Name, bool MarkedForDeletion);

/// <summary>Who already carries an article: the first of them by code, how many there are, and whether the company refuses that.</summary>
internal sealed record SameArticle(bool UniqueArticle, int Total, IReadOnlyList<ArticleHolder> Products);

/// <summary>An article more than one product carries.</summary>
internal sealed record DoubleArticle(string Article, int Total, IReadOnlyList<ArticleHolder> Products);

/// <summary>The article of a product (decision 188): who else carries it, and the company's switch that forbids it.</summary>
internal interface IProductArticles
{
    Task<Result<ArticleSettingsView>> GetSettingsAsync(CancellationToken cancellationToken);

    Task<Result<ArticleSettingsView>> SetSettingsAsync(ArticleSettingsInput input, CancellationToken cancellationToken);

    /// <summary>The products other than <paramref name="except"/> with this article; none for a blank one.</summary>
    Task<SameArticle> FindSameAsync(string? article, Guid? except, CancellationToken cancellationToken);
}
