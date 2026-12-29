using ErpCore.Infrastructure.Persistence;
using ErpCore.SharedKernel;

namespace ErpCore.Modules.Catalog.Domain;

/// <summary>
/// A company's one switch for articles (decision 188): whether two products may carry the same one. No row means they may. The rule
/// itself stands in the database, on <c>catalog.products</c>, so it holds under two savings at once.
/// </summary>
internal sealed class ArticleSettings : ITenantOwned
{
    private ArticleSettings()
    {
    }

    public ArticleSettingsId Id { get; private set; }

    public TenantId TenantId { get; private set; }

    public bool UniqueArticle { get; private set; }

    public Guid? UpdatedBy { get; private set; }

    public DateTimeOffset UpdatedAt { get; private set; }

    public int Version { get; private set; }

    public static ArticleSettings Create(TenantId tenantId, bool uniqueArticle, DateTimeOffset now, Guid? userId) =>
        new() { Id = ArticleSettingsId.New(), TenantId = tenantId, UniqueArticle = uniqueArticle, UpdatedBy = userId, UpdatedAt = now, Version = 1 };

    public void Change(bool uniqueArticle, DateTimeOffset now, Guid? userId)
    {
        UniqueArticle = uniqueArticle;
        UpdatedBy = userId;
        UpdatedAt = now;
        Version++;
    }
}
