using ErpCore.Infrastructure.Records;
using ErpCore.Infrastructure.Tenancy;
using ErpCore.Modules.Catalog.Application;
using ErpCore.Modules.Catalog.Domain;
using ErpCore.SharedKernel;
using Microsoft.EntityFrameworkCore;

namespace ErpCore.Modules.Catalog.Infrastructure;

/// <summary>
/// Who carries an article, and the company's switch. Articles are compared as <see cref="Product.ArticleKey"/> holds them; a product
/// marked for deletion counts.
/// </summary>
internal sealed class ProductArticles(CatalogDbContext db, ITenantContext tenant, IClock clock) : IProductArticles
{
    /// <summary>A warning names at most this many products, then says how many more.</summary>
    internal const int Named = 3;

    /// <summary>A file's row names at most this many other rows with its article.</summary>
    internal const int NamedRows = 10;

    /// <summary>A refused switch lists at most this many articles, and this many products of each.</summary>
    private const int ListedArticles = 100;
    private const int ListedProducts = 10;

    public async Task<Result<ArticleSettingsView>> GetSettingsAsync(CancellationToken cancellationToken) =>
        Result.Success(new ArticleSettingsView(await IsUniqueAsync(cancellationToken)));

    public async Task<Result<ArticleSettingsView>> SetSettingsAsync(ArticleSettingsInput input, CancellationToken cancellationToken)
    {
        if (tenant.Current is not { } tenantId)
        {
            return Result.Failure<ArticleSettingsView>(new Error("catalog.tenant_required", "The setting belongs to a company."));
        }

        if (input.UniqueArticle is not { } unique)
        {
            const string Said = "'uniqueArticle' is true or false.";
            return Result.Failure<ArticleSettingsView>(new Error(
                "catalog.article_setting_invalid",
                Said,
                new Dictionary<string, IReadOnlyList<string>> { ["/uniqueArticle"] = [Said] }));
        }

        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);

        // Every write of an article holds this lock shared until it commits (the trigger on catalog.products). Taken alone here, no
        // article is written between the search for doubles and the commit of the switch.
        var key = tenantId.Value;
        await db.Database.ExecuteSqlAsync(
            $"SELECT pg_advisory_xact_lock(hashtextextended('catalog.article-setting:' || {key}::text, 0))",
            cancellationToken);

        if (unique && await DoublesAsync(cancellationToken) is { } doubles)
        {
            return Result.Failure<ArticleSettingsView>(doubles);
        }

        var settings = await db.ArticleSettings.FirstOrDefaultAsync(cancellationToken);
        if (settings is null)
        {
            db.ArticleSettings.Add(ArticleSettings.Create(tenantId, unique, clock.UtcNow, tenant.UserId));
        }
        else if (settings.UniqueArticle != unique)
        {
            settings.Change(unique, clock.UtcNow, tenant.UserId);
        }

        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return Result.Success(new ArticleSettingsView(unique));
    }

    public Task<bool> IsUniqueAsync(CancellationToken cancellationToken) =>
        db.ArticleSettings.AnyAsync(settings => settings.UniqueArticle, cancellationToken);

    public async Task<SameArticle> FindSameAsync(string? article, Guid? except, CancellationToken cancellationToken)
    {
        var unique = await IsUniqueAsync(cancellationToken);
        if (string.IsNullOrWhiteSpace(article))
        {
            return new SameArticle(unique, 0, []);
        }

        var typed = article.Trim();
        var same = db.Products.AsNoTracking().Where(product => product.ArticleKey == LikePattern.Folded(typed));
        if (except is { } own)
        {
            var id = new ProductId(own);
            same = same.Where(product => product.Id != id);
        }

        var total = await same.CountAsync(cancellationToken);
        var first = total == 0 ? [] : await same.OrderBy(product => product.Code).Take(Named).ToListAsync(cancellationToken);
        return new SameArticle(unique, total, [.. first.Select(Holder)]);
    }

    /// <summary>
    /// What the rows of a file are told about their articles: who already carries each, and which other rows repeat it. A filler
    /// such as "-" may stand on every row of a file and on thousands of products, so a row keeps only the first of either and how
    /// many there are.
    /// </summary>
    /// <param name="typed">The rows that bring a new article: where each stands, what it says and the key it is compared by.</param>
    /// <param name="holders">The products that carry each key, cut to the first <see cref="Named"/>.</param>
    /// <param name="unique">Whether the company refuses one article on two products.</param>
    internal static Dictionary<int, IReadOnlyList<RecordNote>> FileNotes(
        IReadOnlyList<(int Index, string Article, string Key)> typed,
        IReadOnlyDictionary<string, SameArticle> holders,
        bool unique)
    {
        // One row more than a note names, so that a row may leave itself out.
        var inFile = typed
            .GroupBy(row => row.Key, StringComparer.Ordinal)
            .ToDictionary(
                group => group.Key,
                group => (Count: group.Count(), First: group.Take(NamedRows + 1).Select(row => row.Index).ToArray()),
                StringComparer.Ordinal);
        var notes = new Dictionary<int, IReadOnlyList<RecordNote>>();
        foreach (var (index, article, key) in typed)
        {
            var said = new List<RecordNote>();
            if (holders.TryGetValue(key, out var held))
            {
                said.Add(new RecordNote(Taken(article, held), unique, []));
            }

            var (count, first) = inFile[key];
            if (count > 1)
            {
                var message = $"The article '{article}' is on more than one row of the file.";
                var error = new Error(
                    "catalog.article_in_file",
                    message,
                    new Dictionary<string, IReadOnlyList<string>> { ["/article"] = [message] },
                    new Dictionary<string, object?> { ["article"] = article, ["total"] = count - 1 });
                said.Add(new RecordNote(error, unique, [.. first.Where(other => other != index).Take(NamedRows)]));
            }

            if (said.Count > 0)
            {
                notes.Add(index, said);
            }
        }

        return notes;
    }

    /// <summary>The refusal of a product whose article others carry; it names them.</summary>
    public static Error Taken(string article, SameArticle same)
    {
        var names = string.Join("; ", same.Products.Select(holder =>
            $"{holder.Code}, {holder.Name}{(holder.MarkedForDeletion ? " (marked for deletion)" : string.Empty)}"));
        var more = same.Total > same.Products.Count ? $"; and {same.Total - same.Products.Count} more" : string.Empty;
        var message = $"The article '{article}' is already on: {names}{more}. Type another article, or clear it.";
        return new Error(
            "catalog.article_taken",
            message,
            new Dictionary<string, IReadOnlyList<string>> { ["/article"] = [message] },
            new Dictionary<string, object?> { ["article"] = article, ["products"] = same.Products, ["total"] = same.Total });
    }

    /// <summary>The same refusal for a caller who may not read products: it says how many carry the article, not which.</summary>
    public static Error TakenUnnamed(string article, int total)
    {
        var message = $"Another product already has the article '{article}'. Type another article, or clear it.";
        return new Error(
            "catalog.article_taken",
            message,
            new Dictionary<string, IReadOnlyList<string>> { ["/article"] = [message] },
            new Dictionary<string, object?> { ["article"] = article, ["total"] = total });
    }

    /// <summary>Why the switch cannot go on: every article that more than one product carries, or null when there is none.</summary>
    private async Task<Error?> DoublesAsync(CancellationToken cancellationToken)
    {
        var keys = db.Products
            .Where(product => product.ArticleKey != null)
            .GroupBy(product => product.ArticleKey)
            .Where(group => group.Count() > 1)
            .Select(group => group.Key);
        var total = await keys.CountAsync(cancellationToken);
        if (total == 0)
        {
            return null;
        }

        var listed = await keys.OrderBy(key => key).Take(ListedArticles).ToListAsync(cancellationToken);
        // The database cuts each article's products: a filler article such as "-" may stand on thousands of them.
        var groups = await db.Products.AsNoTracking()
            .Where(product => listed.Contains(product.ArticleKey))
            .GroupBy(product => product.ArticleKey)
            .Select(group => new
            {
                group.Key,
                Total = group.Count(),
                First = group.OrderBy(product => product.Code).Take(ListedProducts).ToList(),
            })
            .ToListAsync(cancellationToken);
        DoubleArticle[] doubles =
        [
            .. groups
                .OrderBy(group => group.Key, StringComparer.Ordinal)
                .Select(group => new DoubleArticle(group.First[0].Article!, group.Total, [.. group.First.Select(Holder)])),
        ];
        return new Error(
            "catalog.article_doubles",
            "Some articles are on more than one product, so the setting stays off. Give these products different articles, then switch it on.",
            Extensions: new Dictionary<string, object?> { ["doubles"] = doubles, ["total"] = total });
    }

    private static ArticleHolder Holder(Product product) =>
        new(product.Id.Value, product.Code, product.Name, product.DeletionMarked);
}
