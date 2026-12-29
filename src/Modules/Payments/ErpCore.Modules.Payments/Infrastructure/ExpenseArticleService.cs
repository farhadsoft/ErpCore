using System.Globalization;
using ErpCore.Infrastructure.Tenancy;
using ErpCore.Modules.Payments.Application;
using ErpCore.Modules.Payments.Contracts;
using ErpCore.Modules.Payments.Domain;
using ErpCore.SharedKernel;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace ErpCore.Modules.Payments.Infrastructure;

/// <summary>Keeps the company's expense articles. The unique index on the name decides who wins when two requests add the same one.</summary>
internal sealed class ExpenseArticleService(PaymentsDbContext db, ITenantContext tenant, IClock clock) : IExpenseArticleService
{
    private const int MaxNameLength = 100;

    private static readonly Error NotFound = new("payments.article_not_found", "This expense article was not found.");

    private static readonly Error NameInvalid = new(
        "payments.article_name_invalid",
        "The name of an expense article is 1 to 100 characters on one line, without hidden characters.");

    private static readonly Error Incomplete = new(
        "payments.article_incomplete",
        "Say whether the expense article is active and whether the shops may use it.");

    private static readonly Error BuiltInName = new(
        "payments.article_builtin",
        "This expense article comes with the program: it can be retired and brought back, not renamed.");

    private static readonly Error SalaryForShops = new(
        "payments.article_not_for_shops",
        "Salaries cannot be opened for the shops.");

    private static readonly Error Exists = new(
        "payments.article_exists",
        "An expense article with this name exists already. A retired one can be brought back.");

    public async Task<IReadOnlyList<ExpenseArticleView>> ListAsync(CancellationToken cancellationToken)
    {
        await AddBuiltInsAsync(cancellationToken);
        var articles = await db.ExpenseArticles.AsNoTracking().ToListAsync(cancellationToken);
        return [.. InListOrder(articles).Select(View)];
    }

    public async Task<IReadOnlyList<ExpenseArticleView>> ListForShopsAsync(CancellationToken cancellationToken)
    {
        // None is open for the shops until the administrator says so, so a company without its articles yet has nothing to list.
        var articles = await db.ExpenseArticles.AsNoTracking()
            .Where(article => article.ForShops && article.Active)
            .ToListAsync(cancellationToken);
        return [.. InListOrder(articles).Select(View)];
    }

    public async Task<Result<ExpenseArticleView>> AddAsync(string? name, bool forShops, CancellationToken cancellationToken)
    {
        if (tenant.Current is not { } tenantId)
        {
            return Result.Failure<ExpenseArticleView>(PaymentsService.TenantRequired);
        }

        if (tenant.UserId is not { } actor)
        {
            return Result.Failure<ExpenseArticleView>(PaymentsService.ActorRequired);
        }

        if (Name(name) is not { } typed)
        {
            return Result.Failure<ExpenseArticleView>(NameInvalid);
        }

        var article = ExpenseArticle.Own(tenantId, typed, forShops, clock.UtcNow, actor);
        db.ExpenseArticles.Add(article);
        return await SaveAsync(article, cancellationToken);
    }

    public async Task<Result<ExpenseArticleView>> ChangeAsync(ExpenseArticleChange change, CancellationToken cancellationToken)
    {
        var id = new ExpenseArticleId(change.Id);
        var article = await db.ExpenseArticles.SingleOrDefaultAsync(row => row.Id == id, cancellationToken);
        if (article is null)
        {
            return Result.Failure<ExpenseArticleView>(NotFound);
        }

        if (change.Active is not { } active || change.ForShops is not { } forShops)
        {
            return Result.Failure<ExpenseArticleView>(Incomplete);
        }

        if (article.IsBuiltIn && change.Name is not null)
        {
            return Result.Failure<ExpenseArticleView>(BuiltInName);
        }

        if (forShops && article.Code == ExpenseCategories.Salary)
        {
            return Result.Failure<ExpenseArticleView>(SalaryForShops);
        }

        var name = Name(change.Name);
        if (!article.IsBuiltIn && name is null)
        {
            return Result.Failure<ExpenseArticleView>(NameInvalid);
        }

        article.Change(name, active, forShops);
        return await SaveAsync(article, cancellationToken);
    }

    /// <summary>
    /// Gives the company the articles every company has, if it lacks one. Two first uses at once wait for each other here, so the second
    /// finds what the first added. Joins the caller's transaction when there is one, and then its caller commits.
    /// </summary>
    public Task AddBuiltInsAsync(CancellationToken cancellationToken) => AddMissingAsync(newCompany: false, cancellationToken);

    /// <summary>The five as sign-up gives them, some open to shops (<see cref="ExpenseArticle.IsOpenInANewCompany"/>).</summary>
    public Task AddForNewCompanyAsync(CancellationToken cancellationToken) => AddMissingAsync(newCompany: true, cancellationToken);

    private async Task AddMissingAsync(bool newCompany, CancellationToken cancellationToken)
    {
        // The usual case, and it takes no lock.
        var codes = ExpenseCategories.All.ToList();
        if (await db.ExpenseArticles.CountAsync(article => codes.Contains(article.Code), cancellationToken) == codes.Count)
        {
            return;
        }

        var company = tenant.Current ?? throw new InvalidOperationException("Expense articles belong to a company; none is current.");
        await using var own = db.Database.CurrentTransaction is null
            ? await db.Database.BeginTransactionAsync(cancellationToken)
            : null;
        await db.Database.ExecuteSqlAsync(
            $"SELECT pg_advisory_xact_lock(hashtext({"payments.expense_articles:" + company.Value}))",
            cancellationToken);

        var present = await db.ExpenseArticles.Select(article => article.Code).ToListAsync(cancellationToken);
        var now = clock.UtcNow;
        db.ExpenseArticles.AddRange(codes.Except(present).Select(
            code => ExpenseArticle.BuiltIn(company, code, now, forShops: newCompany && ExpenseArticle.IsOpenInANewCompany(code))));
        await db.SaveChangesAsync(cancellationToken);
        if (own is not null)
        {
            await own.CommitAsync(cancellationToken);
        }
    }

    /// <summary>The order of the Azerbaijani alphabet (Ç after C), as in the product reports, whatever the server's own language is.</summary>
    private static readonly StringComparer Names = StringComparer.Create(CultureInfo.GetCultureInfo("az-Latn-AZ"), ignoreCase: true);

    /// <summary>The five in their usual order, then the company's own by name.</summary>
    public static IEnumerable<ExpenseArticle> InListOrder(IEnumerable<ExpenseArticle> articles)
    {
        var order = ExpenseCategories.All.ToList();
        return articles
            .OrderBy(article => article.IsBuiltIn ? order.IndexOf(article.Code) : order.Count)
            .ThenBy(article => article.Name, Names)
            .ThenBy(article => article.Id);
    }

    /// <summary>Whether the text can be an article's code at all; anything else is refused before it reaches the database.</summary>
    public static bool IsCode(string? text) => text is { Length: > 0 and <= 16 } && text.All(char.IsAsciiLetterOrDigit);

    /// <summary>The name to store, or null when it breaks a rule.</summary>
    private static string? Name(string? name)
    {
        var trimmed = name?.Trim();
        return trimmed is { Length: > 0 and <= MaxNameLength } && !ExpenseService.HasHidden(trimmed) ? trimmed : null;
    }

    private async Task<Result<ExpenseArticleView>> SaveAsync(ExpenseArticle article, CancellationToken cancellationToken)
    {
        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException exception) when (exception.InnerException is PostgresException
        {
            SqlState: PostgresErrorCodes.UniqueViolation,
            ConstraintName: PaymentsDbContext.ArticleNameIndex,
        })
        {
            return Result.Failure<ExpenseArticleView>(Exists);
        }

        return Result.Success(View(article));
    }

    private static ExpenseArticleView View(ExpenseArticle article) =>
        new(article.Id.Value, article.Code, article.Name, article.IsBuiltIn, article.Active, article.ForShops);
}
