using System.Globalization;
using System.Text;
using ErpCore.Infrastructure.Authorization;
using ErpCore.Infrastructure.Idempotency;
using ErpCore.Infrastructure.Tenancy;
using ErpCore.Modules.Identity.Contracts;
using ErpCore.Modules.Ledger.Contracts;
using ErpCore.Modules.Numbering.Contracts;
using ErpCore.Modules.Payments.Application;
using ErpCore.Modules.Payments.Contracts;
using ErpCore.Modules.Payments.Domain;
using ErpCore.SharedKernel;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Wolverine.EntityFrameworkCore;

namespace ErpCore.Modules.Payments.Infrastructure;

/// <summary>
/// Records the company's expenses and takes wrong ones back. One transaction covers the closing date, the number, the row and the outbox
/// envelope. An expense never reaches the payment list, its export or the day total: those are read with <c>payments.read</c>.
/// </summary>
internal sealed class ExpenseService(
    PaymentsDbContext db,
    ITenantContext tenant,
    IClock clock,
    ITenantProfileQuery profiles,
    IClosingDateLock closingDate,
    TillReader tills,
    StartDates startDates,
    IEmployeeDirectory employees,
    INumberSeriesService numbers,
    ILedgerBalanceQuery ledger,
    IDbContextOutbox<PaymentsDbContext> outbox,
    IIdempotencyRecorder idempotency,
    IDataScope dataScope,
    ExpenseArticleService articles,
    TillCover cover) : IExpenseService
{
    /// <summary>The number series of expenses: XR/2026/0001.</summary>
    internal const string Series = "XR";

    private const int MaxCommentLength = 500;

    private static readonly Error ExpenseNotFound = new("payments.expense_not_found", "This record was not found.");

    private static readonly Error CategoryInvalid = new(
        "payments.category_invalid",
        "The category is the code of one of the company's expense articles.");

    private static readonly Error ArticleRetired = new(
        "payments.article_retired",
        "This expense article is retired. Choose another one, or bring it back.");

    private static readonly Error MethodInvalid = new("payments.method_invalid", $"The method of an expense is one of: {string.Join(", ", PaymentMethods.OfExpenses)}.");

    private static readonly Error CommentInvalid = new(
        "payments.comment_invalid",
        "A comment is at most 500 characters on one line, without hidden characters.");

    private static readonly Error NotInTheBooks = new(
        "payments.original_not_booked",
        "This expense is not in the books yet. Undo it once it is.");

    public Task<Result<ExpenseView>> RecordAsync(ExpenseInput input, CancellationToken cancellationToken) =>
        RecordAsync(input, atShop: false, cancellationToken);

    public async Task<Result<ExpenseView>> RecordAtShopAsync(ShopExpenseInput input, CancellationToken cancellationToken)
    {
        if (await profiles.GetCurrentAsync(cancellationToken) is not { } profile)
        {
            return Result.Failure<ExpenseView>(PaymentsService.TenantRequired);
        }

        var today = CompanyTime.Today(clock.UtcNow, profile.TimeZone).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        return await RecordAsync(
            new ExpenseInput(today, input.Category, PaymentMethods.Cash, input.Amount, input.WarehouseId, input.EmployeeId, input.Comment),
            atShop: true,
            cancellationToken);
    }

    private async Task<Result<ExpenseView>> RecordAsync(ExpenseInput input, bool atShop, CancellationToken cancellationToken)
    {
        if (tenant.Current is not { } tenantId || await profiles.GetCurrentAsync(cancellationToken) is not { } profile)
        {
            return Result.Failure<ExpenseView>(PaymentsService.TenantRequired);
        }

        if (tenant.UserId is not { } actor)
        {
            return Result.Failure<ExpenseView>(PaymentsService.ActorRequired);
        }

        var scope = await dataScope.GetAsync(cancellationToken);

        // A member limited to shops need not send a date: the server writes the company's today (decision 94).
        if (input.Date is null && scope.IsRestricted)
        {
            input = input with
            {
                Date = CompanyTime.Today(clock.UtcNow, profile.TimeZone).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
            };
        }

        var comment = string.IsNullOrWhiteSpace(input.Comment) ? null : input.Comment.Trim();
        if (Refusal(input, comment, out var date) is { } invalid)
        {
            return Result.Failure<ExpenseView>(invalid);
        }

        var method = input.Method!;
        var shop = await ShopAsync(method, input.WarehouseId, atShop, cancellationToken);
        if (shop.IsFailure)
        {
            return Result.Failure<ExpenseView>(shop.Error!);
        }

        // Also refuses the bank and "no shop" to a member limited to some shops: that money belongs to the whole company.
        if (!await SeesAsync(shop.Value?.Id, cancellationToken))
        {
            return Result.Failure<ExpenseView>(PaymentsService.OutOfScope);
        }

        // Last before the transaction: a first use writes the user's own employee on Identity's connection.
        var employee = await EmployeeStamp.ResolveAsync(employees, input.EmployeeId, cancellationToken);
        if (employee.IsFailure)
        {
            return Result.Failure<ExpenseView>(employee.Error!);
        }

        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        var dbTransaction = transaction.GetDbTransaction();

        // The company row first: a closing waits for this expense, or this expense sees its date.
        var closing = await closingDate.LockAsync(dbTransaction, cancellationToken);
        if (ClosedPeriod.Refusal(date, closing, "/date") is { } closed)
        {
            return Result.Failure<ExpenseView>(closed);
        }

        if (await startDates.RefusalAsync(method, shop.Value?.Id, date, "/date", cancellationToken) is { } early)
        {
            return Result.Failure<ExpenseView>(early);
        }

        var today = CompanyTime.Today(clock.UtcNow, profile.TimeZone);
        if (date > today)
        {
            return Result.Failure<ExpenseView>(new Error(
                "payments.date_future",
                $"The date {date:yyyy-MM-dd} is after today ({today:yyyy-MM-dd})."));
        }

        if (scope.DateRefusal(date, today, PaymentsService.DateNotToday, "/date") is { } backDated)
        {
            return Result.Failure<ExpenseView>(backDated);
        }

        // After the closing date, always in this order. The company's first expense may also be its first use of the articles.
        await articles.AddBuiltInsAsync(cancellationToken);
        var article = await db.ExpenseArticles.AsNoTracking().SingleOrDefaultAsync(row => row.Code == input.Category, cancellationToken);

        // At a shop, an article that is not for the shops is as good as absent: the answer does not say the company has it.
        if (atShop && article is { ForShops: false })
        {
            return Result.Failure<ExpenseView>(CategoryInvalid);
        }

        if (article is not { Active: true })
        {
            return Result.Failure<ExpenseView>(article is null ? CategoryInvalid : ArticleRetired);
        }

        if (await cover.RefusalAsync(method, shop.Value?.Id, input.Amount, profile.BaseCurrency.Code, cancellationToken) is { } uncovered)
        {
            return Result.Failure<ExpenseView>(uncovered);
        }

        var ensured = await numbers.EnsureAsync(Series, Series, date.Year, dbTransaction, cancellationToken);
        if (ensured.IsFailure)
        {
            return Result.Failure<ExpenseView>(ensured.Error!);
        }

        var number = await numbers.NextAsync(Series, date.Year, dbTransaction, cancellationToken);
        if (number.IsFailure)
        {
            return Result.Failure<ExpenseView>(number.Error!);
        }

        var amount = new Money(input.Amount, profile.BaseCurrency);
        var expense = MoneyOut.Expense(
            tenantId,
            article,
            number.Value,
            date,
            method,
            amount,
            shop.Value,
            (employee.Value.Id, employee.Value.Name),
            comment,
            clock.UtcNow,
            actor);

        db.MoneyOut.Add(expense);
        await outbox.PublishAsync(new ExpenseRecorded(expense.Id.Value, tenantId, number.Value, article.Code, date, method, amount, actor));

        return await CommitAsync(expense, cancellationToken);
    }

    public async Task<Result<ExpenseView>> ReverseAsync(ReversalInput input, CancellationToken cancellationToken)
    {
        var accepted = PaymentsService.Accept(tenant, input);
        if (accepted.IsFailure)
        {
            return Result.Failure<ExpenseView>(accepted.Error!);
        }

        var undo = accepted.Value;

        // The row never changes, so what is read here is still true under the lock. Another shop's row does not exist for the member.
        var id = new MoneyOutId(input.Id);
        var original = await db.MoneyOut.AsNoTracking()
            .FirstOrDefaultAsync(row => row.Id == id && row.Kind == MoneyOutKinds.Expense, cancellationToken);
        if (original is null || !await SeesAsync(original.WarehouseId, cancellationToken))
        {
            return Result.Failure<ExpenseView>(ExpenseNotFound);
        }

        if (original.ReversesId is not null)
        {
            return Result.Failure<ExpenseView>(PaymentsService.NotReversible);
        }

        if (await profiles.GetCurrentAsync(cancellationToken) is not { } profile)
        {
            return Result.Failure<ExpenseView>(PaymentsService.TenantRequired);
        }

        var today = CompanyTime.Today(clock.UtcNow, profile.TimeZone);
        if (PaymentsService.ReversalDateError(undo.Date, original.Date, today, await dataScope.GetAsync(cancellationToken)) is { } refused)
        {
            return Result.Failure<ExpenseView>(refused);
        }

        // The ledger mirrors the lines it stored, so there have to be some. Asked before the lock, because an entry is never
        // removed: once posted, always posted.
        var posted = await ledger.PostedSourceIdsAsync(LedgerSourceTypes.Expense, original.Date, original.Date, cancellationToken);
        if (!posted.Contains(input.Id))
        {
            return Result.Failure<ExpenseView>(NotInTheBooks);
        }

        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);

        // The company row first, as for an expense.
        var closing = await closingDate.LockAsync(transaction.GetDbTransaction(), cancellationToken);
        if (ClosedPeriod.Refusal(undo.Date, closing, "/date") is { } closed)
        {
            return Result.Failure<ExpenseView>(closed);
        }

        await db.Database.ExecuteSqlAsync(
            $"SELECT pg_advisory_xact_lock(hashtext({"payments.money_out:" + input.Id}))",
            cancellationToken);

        if (await db.MoneyOut.AnyAsync(row => row.ReversesId == id, cancellationToken))
        {
            return Result.Failure<ExpenseView>(PaymentsService.AlreadyReversed);
        }

        var reversal = original.Reverse(undo.Date, undo.Reason, clock.UtcNow, undo.Actor);
        db.MoneyOut.Add(reversal);
        await outbox.PublishAsync(new ExpenseReversed(
            reversal.Id.Value,
            undo.TenantId,
            original.Id.Value,
            undo.Date,
            original.Method,
            new Money(original.Amount, new Currency(original.Currency)),
            undo.Actor));

        return await CommitAsync(reversal, cancellationToken);
    }

    public async Task<Result<ExpenseList>> ListAsync(ExpenseFilter filter, CancellationToken cancellationToken)
    {
        if (await profiles.GetCurrentAsync(cancellationToken) is not { } profile)
        {
            return Result.Failure<ExpenseList>(PaymentsService.TenantRequired);
        }

        // A company without its articles yet has no expense either, and the five codes are still good filters.
        if (filter.Category is { } named
            && !ExpenseCategories.All.Contains(named)
            && !(ExpenseArticleService.IsCode(named) && await db.ExpenseArticles.AnyAsync(article => article.Code == named, cancellationToken)))
        {
            return Result.Failure<ExpenseList>(CategoryInvalid);
        }

        if (filter.Method is { } asked && !PaymentMethods.OfExpenses.Contains(asked))
        {
            return Result.Failure<ExpenseList>(MethodInvalid);
        }

        var expenses = db.MoneyOut.AsNoTracking().Where(row => row.Kind == MoneyOutKinds.Expense);
        if (filter.From is { } from)
        {
            expenses = expenses.Where(row => row.Date >= from);
        }

        if (filter.To is { } to)
        {
            expenses = expenses.Where(row => row.Date <= to);
        }

        if (filter.WarehouseId is { } shop)
        {
            expenses = expenses.Where(row => row.WarehouseId == shop);
        }

        if (filter.Category is { } category)
        {
            expenses = expenses.Where(row => row.Category == category);
        }

        if (filter.Method is { } method)
        {
            expenses = expenses.Where(row => row.Method == method);
        }

        // In the query, so the totals count only what the member may see; a row without a shop is the whole company's.
        var scope = await dataScope.GetAsync(cancellationToken);
        if (scope.IsRestricted)
        {
            var own = scope.WarehouseIds.ToList();
            expenses = expenses.Where(row => row.WarehouseId != null && own.Contains(row.WarehouseId.Value));
        }

        return Result.Success(await ReadAsync(expenses, filter.From, filter.To, profile, cancellationToken));
    }

    public async Task<Result<ExpenseList>> ListAtShopAsync(CancellationToken cancellationToken)
    {
        if (await profiles.GetCurrentAsync(cancellationToken) is not { } profile)
        {
            return Result.Failure<ExpenseList>(PaymentsService.TenantRequired);
        }

        if (tenant.UserId is not { } actor)
        {
            return Result.Failure<ExpenseList>(PaymentsService.ActorRequired);
        }

        var shops = await tills.ListOwnAsync(cancellationToken);
        if (shops.Count == 0)
        {
            return Result.Failure<ExpenseList>(TillReader.OwnUnknown);
        }

        var today = CompanyTime.Today(clock.UtcNow, profile.TimeZone);
        var expenses = db.MoneyOut.AsNoTracking().Where(row => row.Kind == MoneyOutKinds.Expense
            && row.Method == PaymentMethods.Cash
            && row.Date == today

            // The undo of an earlier day's expense is the office's correction of that day: it belongs to no total of today.
            && (row.ReversesId == null || db.MoneyOut.Any(original => original.Id == row.ReversesId && original.Date == today))
            && row.WarehouseId != null
            && shops.Contains(row.WarehouseId.Value)

            // What the member wrote stays on the list with its undo, whatever happens to the article: a row that vanished would be typed again.
            && (db.ExpenseArticles.Any(article => article.ForShops && article.Code == row.Category)
                || (row.ReversesId == null && row.CreatedBy == actor)
                || db.MoneyOut.Any(original => original.Id == row.ReversesId && original.CreatedBy == actor)));
        return Result.Success(await ReadAsync(expenses, today, today, profile, cancellationToken));
    }

    /// <summary>The rows of a query with their undos, their state in the ledger and the totals.</summary>
    private async Task<ExpenseList> ReadAsync(
        IQueryable<MoneyOut> expenses,
        DateOnly? from,
        DateOnly? to,
        TenantProfile profile,
        CancellationToken cancellationToken)
    {
        var rows = await expenses.ToListAsync(cancellationToken);

        // Joined to the whole table and not to the filtered rows: an undo dated outside the period still marks its row.
        var undone = await expenses
            .Join(
                db.MoneyOut.AsNoTracking(),
                row => (MoneyOutId?)row.Id,
                reversal => reversal.ReversesId,
                (row, reversal) => new { row.Id, ReversedBy = reversal.Id })
            .ToDictionaryAsync(pair => pair.Id, pair => pair.ReversedBy.Value, cancellationToken);
        var books = await BooksAsync(from, to, cancellationToken);

        // Read after the rows, so every article they name is here.
        var known = await db.ExpenseArticles.AsNoTracking().ToListAsync(cancellationToken);
        var totals = rows
            .GroupBy(row => row.Category!)
            .ToDictionary(group => group.Key, group => group.Sum(row => row.Amount), StringComparer.Ordinal);
        return new ExpenseList(
            [
                .. rows.OrderByDescending(row => row.Date)
                    .ThenByDescending(row => row.CreatedAt)
                    .ThenBy(row => row.Id)
                    .Select(row => View(
                        row,
                        books(row.Id.Value),
                        undone.TryGetValue(row.Id, out var by) ? by : null)),
            ],
            [
                .. ExpenseArticleService.InListOrder(known)
                    .Where(article => totals.ContainsKey(article.Code))
                    .Select(article => new ExpenseTotal(article.Code, article.Name, totals[article.Code])),
            ],
            rows.Sum(row => row.Amount),
            profile.BaseCurrency.Code);
    }

    /// <summary>The first rule the fields of an expense break, or null; <paramref name="date"/> is the parsed date.</summary>
    private static Error? Refusal(ExpenseInput input, string? comment, out DateOnly date)
    {
        if (!PaymentsService.TryParseDate(input.Date, out date))
        {
            return PaymentsService.DateInvalid;
        }

        if (!PaymentsService.IsAmount(input.Amount))
        {
            return PaymentsService.AmountInvalid;
        }

        if (!ExpenseArticleService.IsCode(input.Category))
        {
            return CategoryInvalid;
        }

        if (input.Method is null || !PaymentMethods.OfExpenses.Contains(input.Method))
        {
            return MethodInvalid;
        }

        return CommentRefusal(comment);
    }

    /// <summary>Why a trimmed comment cannot be kept, or null; the same for every row of money paid out.</summary>
    internal static Error? CommentRefusal(string? comment) =>
        comment is not null && (comment.Length > MaxCommentLength || HasHidden(comment)) ? CommentInvalid : null;

    /// <summary>True for a control, line-breaking or invisible formatting character, as on a stock document's comment.</summary>
    internal static bool HasHidden(string text) => text.EnumerateRunes().Any(rune => Rune.GetUnicodeCategory(rune)
        is UnicodeCategory.Control or UnicodeCategory.Format or UnicodeCategory.LineSeparator
        or UnicodeCategory.ParagraphSeparator or UnicodeCategory.OtherNotAssigned);

    /// <summary>The till that pays, with its name. Null for the bank, and for a company without a till.</summary>
    private async Task<Result<(Guid Id, string Name)?>> ShopAsync(string method, Guid? named, bool atShop, CancellationToken cancellationToken)
    {
        var till = atShop
            ? await tills.ResolveOwnAsync(named, cancellationToken)
            : await tills.ResolveAsync(method, named, documentShop: null, cancellationToken);
        if (till.IsFailure)
        {
            return Result.Failure<(Guid, string)?>(till.Error!);
        }

        return till.Value is { } shop
            ? Result.Success<(Guid, string)?>((shop, await tills.NameAsync(shop, cancellationToken)))
            : Result.Success<(Guid, string)?>(null);
    }

    private async ValueTask<bool> SeesAsync(Guid? warehouseId, CancellationToken cancellationToken)
    {
        var scope = await dataScope.GetAsync(cancellationToken);
        return !scope.IsRestricted || (warehouseId is { } id && scope.Allows(id));
    }

    /// <summary>How the ledger stands to the expenses and undos dated in the period.</summary>
    private async Task<Func<Guid, string>> BooksAsync(DateOnly? from, DateOnly? to, CancellationToken cancellationToken)
    {
        var posted = new HashSet<Guid>();
        var failed = new HashSet<Guid>();
        foreach (var type in new[] { LedgerSourceTypes.Expense, LedgerSourceTypes.ExpenseReversal })
        {
            posted.UnionWith(await ledger.PostedSourceIdsAsync(type, from, to, cancellationToken));
            failed.UnionWith(await ledger.FailedSourceIdsAsync(type, cancellationToken));
        }

        return id => posted.Contains(id) ? BookStates.Posted : failed.Contains(id) ? BookStates.Failed : BookStates.Pending;
    }

    private async Task<Result<ExpenseView>> CommitAsync(MoneyOut row, CancellationToken cancellationToken)
    {
        // The ledger has not seen the row yet: it posts from the event this transaction carries.
        var view = View(row, BookStates.Pending, reversedBy: null);

        // The request's answer joins this transaction, so the row and the key that remembers it commit together.
        await idempotency.RecordAsync(db, view);

        // The flush saves the row, the key and the envelope, then commits this transaction.
        await outbox.SaveChangesAndFlushMessagesAsync(cancellationToken);
        return Result.Success(view);
    }

    private static ExpenseView View(MoneyOut row, string books, Guid? reversedBy) => new(
        row.Id.Value,
        row.Number,
        row.Date,
        row.Category!,
        row.CategoryName,
        row.Method,
        row.Amount,
        row.Currency,
        row.WarehouseId,
        row.WarehouseName,
        row.EmployeeId,
        row.EmployeeName,
        row.Comment,
        row.ReversesId?.Value,
        reversedBy,
        row.Reason,
        books,
        row.CreatedAt,
        row.CreatedBy);
}
