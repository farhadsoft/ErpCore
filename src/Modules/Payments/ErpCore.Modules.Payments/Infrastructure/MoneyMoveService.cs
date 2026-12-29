using System.Globalization;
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
/// Moves money between the tills and the bank, and records what the owner put in or took out. It works as <see cref="ExpenseService"/>
/// does: one transaction covers the closing date, the number, the row and the outbox envelope, and nothing of it reaches the payment
/// list, its export or the day total.
/// </summary>
internal sealed class MoneyMoveService(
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
    TillCover cover) : IMoneyMoveService
{
    /// <summary>The number series of transfers, from the Azerbaijani "pul köçürməsi": PK/2026/0001.</summary>
    internal const string TransferSeries = "PK";

    /// <summary>The number series of the owner's money, "sahibkarın pulu": SP/2026/0001.</summary>
    internal const string OwnerSeries = "SP";

    private static readonly string[] TransferKinds = [MoneyOutKinds.Transfer];

    private static readonly string[] OwnerKinds = [MoneyOutKinds.OwnerIn, MoneyOutKinds.OwnerOut];

    private static readonly Error MethodInvalid = new(
        "payments.method_invalid",
        $"Money is moved between places that are one of: {string.Join(", ", PaymentMethods.OfMoves)}.");

    private static readonly Error DirectionInvalid = new(
        "payments.direction_invalid",
        $"The owner's money goes {OwnerDirections.In} or {OwnerDirections.Out}.");

    private static readonly Error SamePlace = new(
        "payments.transfer_same_place",
        "Money is moved from one place to another: choose two different ones.");

    private static readonly Error NotFound = new("payments.move_not_found", "This record was not found.");

    private static readonly Error NotInTheBooks = new(
        "payments.original_not_booked",
        "This record is not in the books yet. Undo it once it is.");

    public async Task<Result<TransferView>> TransferAsync(TransferInput input, CancellationToken cancellationToken)
    {
        if (!IsMethod(input.FromMethod) || !IsMethod(input.ToMethod))
        {
            return Result.Failure<TransferView>(MethodInvalid);
        }

        var accepted = await AcceptAsync(input.Date, input.Amount, input.Comment, cancellationToken);
        if (accepted.IsFailure)
        {
            return Result.Failure<TransferView>(accepted.Error!);
        }

        var source = await SideAsync(
            input.FromMethod!,
            await tills.ResolveSourceAsync(input.FromMethod!, input.FromWarehouseId, input.FromNoShop, cancellationToken),
            cancellationToken);
        if (source.IsFailure)
        {
            return Result.Failure<TransferView>(source.Error!);
        }

        var target = await SideAsync(
            input.ToMethod!,
            await tills.ResolveAsync(input.ToMethod!, input.ToWarehouseId, documentShop: null, cancellationToken),
            cancellationToken);
        if (target.IsFailure)
        {
            return Result.Failure<TransferView>(target.Error!);
        }

        var (from, to) = (source.Value, target.Value);
        if (from.Method == to.Method && from.Shop?.Id == to.Shop?.Id)
        {
            return Result.Failure<TransferView>(SamePlace);
        }

        // A member limited to some shops gives money from an own one to any other; the bank and the cash of no shop are the company's.
        var scope = accepted.Value.Scope;
        if (!Sees(scope, from.Shop?.Id) || (scope.IsRestricted && to.Shop is null))
        {
            return Result.Failure<TransferView>(PaymentsService.OutOfScope);
        }

        return await RecordAsync(
            accepted.Value,
            TransferSeries,
            [from, to],
            paysOut: from,
            input.EmployeeId,
            header => MoneyOut.Transfer(header, from, to),
            Transfer,
            cancellationToken);
    }

    public async Task<Result<OwnerMoneyView>> RecordOwnerAsync(OwnerMoneyInput input, CancellationToken cancellationToken)
    {
        if (input.Direction is not (OwnerDirections.In or OwnerDirections.Out))
        {
            return Result.Failure<OwnerMoneyView>(DirectionInvalid);
        }

        if (!IsMethod(input.Method))
        {
            return Result.Failure<OwnerMoneyView>(MethodInvalid);
        }

        var accepted = await AcceptAsync(input.Date, input.Amount, input.Comment, cancellationToken);
        if (accepted.IsFailure)
        {
            return Result.Failure<OwnerMoneyView>(accepted.Error!);
        }

        var side = await SideAsync(
            input.Method!,
            await tills.ResolveAsync(input.Method!, input.WarehouseId, documentShop: null, cancellationToken),
            cancellationToken);
        if (side.IsFailure)
        {
            return Result.Failure<OwnerMoneyView>(side.Error!);
        }

        var place = side.Value;
        if (!Sees(accepted.Value.Scope, place.Shop?.Id))
        {
            return Result.Failure<OwnerMoneyView>(PaymentsService.OutOfScope);
        }

        return await RecordAsync(
            accepted.Value,
            OwnerSeries,
            [place],
            paysOut: input.Direction == OwnerDirections.Out ? place : null,
            input.EmployeeId,
            header => MoneyOut.Owner(header, input.Direction == OwnerDirections.In, place.Method, place.Shop),
            OwnerMoney,
            cancellationToken);
    }

    public Task<Result<TransferView>> ReverseTransferAsync(ReversalInput input, CancellationToken cancellationToken) =>
        ReverseAsync(input, TransferKinds, Transfer, cancellationToken);

    public Task<Result<OwnerMoneyView>> ReverseOwnerAsync(ReversalInput input, CancellationToken cancellationToken) =>
        ReverseAsync(input, OwnerKinds, OwnerMoney, cancellationToken);

    public Task<Result<IReadOnlyList<TransferView>>> ListTransfersAsync(MoveFilter filter, CancellationToken cancellationToken) =>
        ListAsync(filter, TransferKinds, [LedgerSourceTypes.Transfer, LedgerSourceTypes.TransferReversal], Transfer, cancellationToken);

    public Task<Result<IReadOnlyList<OwnerMoneyView>>> ListOwnerAsync(MoveFilter filter, CancellationToken cancellationToken) =>
        ListAsync(filter, OwnerKinds, [LedgerSourceTypes.OwnerMoney, LedgerSourceTypes.OwnerMoneyReversal], OwnerMoney, cancellationToken);

    /// <summary>What both kinds check alike before their places: who writes, the date, the amount and the comment.</summary>
    private async Task<Result<Accepted>> AcceptAsync(string? date, decimal amount, string? comment, CancellationToken cancellationToken)
    {
        if (tenant.Current is not { } tenantId || await profiles.GetCurrentAsync(cancellationToken) is not { } profile)
        {
            return Result.Failure<Accepted>(PaymentsService.TenantRequired);
        }

        if (tenant.UserId is not { } actor)
        {
            return Result.Failure<Accepted>(PaymentsService.ActorRequired);
        }

        // A member limited to shops need not send a date: the server writes the company's today (decision 94).
        var scope = await dataScope.GetAsync(cancellationToken);
        if (date is null && scope.IsRestricted)
        {
            date = CompanyTime.Today(clock.UtcNow, profile.TimeZone).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        }

        if (!PaymentsService.TryParseDate(date, out var day))
        {
            return Result.Failure<Accepted>(PaymentsService.DateInvalid);
        }

        if (!PaymentsService.IsAmount(amount))
        {
            return Result.Failure<Accepted>(PaymentsService.AmountInvalid);
        }

        var note = string.IsNullOrWhiteSpace(comment) ? null : comment.Trim();
        return ExpenseService.CommentRefusal(note) is { } refused
            ? Result.Failure<Accepted>(refused)
            : Result.Success(new Accepted(tenantId, actor, profile, scope, day, new Money(amount, profile.BaseCurrency), note));
    }

    private async Task<Result<Side>> SideAsync(string method, Result<Guid?> till, CancellationToken cancellationToken)
    {
        if (till.IsFailure)
        {
            return Result.Failure<Side>(till.Error!);
        }

        return Result.Success(new Side(method, till.Value is { } shop ? (shop, await tills.NameAsync(shop, cancellationToken)) : null));
    }

    private async Task<Result<TView>> RecordAsync<TView>(
        Accepted accepted,
        string series,
        IReadOnlyList<Side> sides,
        Side? paysOut,
        Guid? employeeId,
        Func<MoveHeader, MoneyOut> build,
        Func<MoneyOut, string, Guid?, TView> view,
        CancellationToken cancellationToken)
        where TView : class
    {
        // Last before the transaction: a first use writes the user's own employee on Identity's connection.
        var employee = await EmployeeStamp.ResolveAsync(employees, employeeId, cancellationToken);
        if (employee.IsFailure)
        {
            return Result.Failure<TView>(employee.Error!);
        }

        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        var dbTransaction = transaction.GetDbTransaction();

        // The company row first: a closing, or a till that starts, waits for this row, or this row sees its date.
        var date = accepted.Date;
        var closing = await closingDate.LockAsync(dbTransaction, cancellationToken);
        if (ClosedPeriod.Refusal(date, closing, "/date") is { } closed)
        {
            return Result.Failure<TView>(closed);
        }

        foreach (var side in sides)
        {
            if (await startDates.RefusalAsync(side.Method, side.Shop?.Id, date, "/date", cancellationToken) is { } early)
            {
                return Result.Failure<TView>(early);
            }
        }

        var today = CompanyTime.Today(clock.UtcNow, accepted.Profile.TimeZone);
        if (date > today)
        {
            return Result.Failure<TView>(new Error(
                "payments.date_future",
                $"The date {date:yyyy-MM-dd} is after today ({today:yyyy-MM-dd})."));
        }

        if (accepted.Scope.DateRefusal(date, today, PaymentsService.DateNotToday, "/date") is { } backDated)
        {
            return Result.Failure<TView>(backDated);
        }

        if (paysOut is { } source
            && await cover.RefusalAsync(
                source.Method, source.Shop?.Id, accepted.Amount.Amount, accepted.Amount.Currency.Code, cancellationToken) is { } uncovered)
        {
            return Result.Failure<TView>(uncovered);
        }

        var ensured = await numbers.EnsureAsync(series, series, date.Year, dbTransaction, cancellationToken);
        if (ensured.IsFailure)
        {
            return Result.Failure<TView>(ensured.Error!);
        }

        var number = await numbers.NextAsync(series, date.Year, dbTransaction, cancellationToken);
        if (number.IsFailure)
        {
            return Result.Failure<TView>(number.Error!);
        }

        var row = build(new MoveHeader(
            accepted.TenantId,
            number.Value,
            date,
            accepted.Amount,
            (employee.Value.Id, employee.Value.Name),
            accepted.Comment,
            clock.UtcNow,
            accepted.Actor));
        db.MoneyOut.Add(row);
        if (row.Kind != MoneyOutKinds.Transfer)
        {
            await outbox.PublishAsync(new OwnerMoneyRecorded(
                row.Id.Value, row.TenantId, row.Number, date, row.Kind == MoneyOutKinds.OwnerIn, row.Method, accepted.Amount, accepted.Actor));
        }
        else if (IsBooked(row))
        {
            await outbox.PublishAsync(new MoneyTransferred(
                row.Id.Value, row.TenantId, row.Number, date, row.Method, row.TargetMethod!, accepted.Amount, accepted.Actor));
        }

        return await CommitAsync(row, view, cancellationToken);
    }

    private async Task<Result<TView>> ReverseAsync<TView>(
        ReversalInput input,
        string[] kinds,
        Func<MoneyOut, string, Guid?, TView> view,
        CancellationToken cancellationToken)
        where TView : class
    {
        var accepted = PaymentsService.Accept(tenant, input);
        if (accepted.IsFailure)
        {
            return Result.Failure<TView>(accepted.Error!);
        }

        var undo = accepted.Value;

        // The row never changes, so what is read here is still true under the lock. Another shop's row does not exist for the member.
        var id = new MoneyOutId(input.Id);
        var original = await db.MoneyOut.AsNoTracking().FirstOrDefaultAsync(row => row.Id == id && kinds.Contains(row.Kind), cancellationToken);
        var scope = await dataScope.GetAsync(cancellationToken);
        if (original is null || !(Sees(scope, original.WarehouseId) || (original.TargetWarehouseId is not null && Sees(scope, original.TargetWarehouseId))))
        {
            return Result.Failure<TView>(NotFound);
        }

        // An undo takes money out of the one place and puts it into the other, so both have to be the member's own.
        if (original.TargetMethod is not null && !(Sees(scope, original.WarehouseId) && Sees(scope, original.TargetWarehouseId)))
        {
            return Result.Failure<TView>(PaymentsService.OutOfScope);
        }

        if (original.ReversesId is not null)
        {
            return Result.Failure<TView>(PaymentsService.NotReversible);
        }

        if (await profiles.GetCurrentAsync(cancellationToken) is not { } profile)
        {
            return Result.Failure<TView>(PaymentsService.TenantRequired);
        }

        var today = CompanyTime.Today(clock.UtcNow, profile.TimeZone);
        if (PaymentsService.ReversalDateError(undo.Date, original.Date, today, scope) is { } refused)
        {
            return Result.Failure<TView>(refused);
        }

        // The ledger mirrors the lines it stored, so there have to be some. Asked before the lock, because an entry is never
        // removed: once posted, always posted. Cash moved between two tills has no entry and waits for none.
        if (IsBooked(original)
            && !(await ledger.PostedSourceIdsAsync(MoneyOutBooks.SourceType(original.Kind, undo: false), original.Date, original.Date, cancellationToken))
                .Contains(input.Id))
        {
            return Result.Failure<TView>(NotInTheBooks);
        }

        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);

        // The company row first, as for a new row.
        var closing = await closingDate.LockAsync(transaction.GetDbTransaction(), cancellationToken);
        if (ClosedPeriod.Refusal(undo.Date, closing, "/date") is { } closed)
        {
            return Result.Failure<TView>(closed);
        }

        await db.Database.ExecuteSqlAsync(
            $"SELECT pg_advisory_xact_lock(hashtext({"payments.money_out:" + input.Id}))",
            cancellationToken);

        if (await db.MoneyOut.AnyAsync(row => row.ReversesId == id, cancellationToken))
        {
            return Result.Failure<TView>(PaymentsService.AlreadyReversed);
        }

        var reversal = original.Reverse(undo.Date, undo.Reason, clock.UtcNow, undo.Actor);
        db.MoneyOut.Add(reversal);
        var amount = new Money(original.Amount, new Currency(original.Currency));
        if (original.Kind != MoneyOutKinds.Transfer)
        {
            await outbox.PublishAsync(new OwnerMoneyReversed(
                reversal.Id.Value, undo.TenantId, input.Id, undo.Date, original.Kind == MoneyOutKinds.OwnerIn, original.Method, amount, undo.Actor));
        }
        else if (IsBooked(original))
        {
            await outbox.PublishAsync(new MoneyTransferReversed(
                reversal.Id.Value, undo.TenantId, input.Id, undo.Date, original.Method, original.TargetMethod!, amount, undo.Actor));
        }

        return await CommitAsync(reversal, view, cancellationToken);
    }

    private async Task<Result<IReadOnlyList<TView>>> ListAsync<TView>(
        MoveFilter filter,
        string[] kinds,
        string[] sourceTypes,
        Func<MoneyOut, string, Guid?, TView> view,
        CancellationToken cancellationToken)
    {
        var moves = db.MoneyOut.AsNoTracking().Where(row => kinds.Contains(row.Kind));
        if (filter.From is { } from)
        {
            moves = moves.Where(row => row.Date >= from);
        }

        if (filter.To is { } to)
        {
            moves = moves.Where(row => row.Date <= to);
        }

        if (filter.WarehouseId is { } shop)
        {
            moves = moves.Where(row => row.WarehouseId == shop || row.TargetWarehouseId == shop);
        }

        // One end is enough to see it: the money came into, or left, a till of the member's own.
        var scope = await dataScope.GetAsync(cancellationToken);
        if (scope.IsRestricted)
        {
            var own = scope.WarehouseIds.ToList();
            moves = moves.Where(row => (row.WarehouseId != null && own.Contains(row.WarehouseId.Value))
                || (row.TargetWarehouseId != null && own.Contains(row.TargetWarehouseId.Value)));
        }

        var rows = await moves.ToListAsync(cancellationToken);

        // Joined to the whole table and not to the filtered rows: an undo dated outside the period still marks its row.
        var undone = await moves
            .Join(
                db.MoneyOut.AsNoTracking(),
                row => (MoneyOutId?)row.Id,
                reversal => reversal.ReversesId,
                (row, reversal) => new { row.Id, ReversedBy = reversal.Id })
            .ToDictionaryAsync(pair => pair.Id, pair => pair.ReversedBy.Value, cancellationToken);

        var posted = new HashSet<Guid>();
        var failed = new HashSet<Guid>();
        foreach (var type in sourceTypes)
        {
            posted.UnionWith(await ledger.PostedSourceIdsAsync(type, filter.From, filter.To, cancellationToken));
            failed.UnionWith(await ledger.FailedSourceIdsAsync(type, cancellationToken));
        }

        return Result.Success<IReadOnlyList<TView>>(
        [
            .. rows.OrderByDescending(row => row.Date)
                .ThenByDescending(row => row.CreatedAt)
                .ThenBy(row => row.Id)
                .Select(row => view(row, Books(row), undone.TryGetValue(row.Id, out var by) ? by : null)),
        ]);

        string Books(MoneyOut row) => !IsBooked(row) ? BookStates.None
            : posted.Contains(row.Id.Value) ? BookStates.Posted
            : failed.Contains(row.Id.Value) ? BookStates.Failed
            : BookStates.Pending;
    }

    private async Task<Result<TView>> CommitAsync<TView>(
        MoneyOut row, Func<MoneyOut, string, Guid?, TView> build, CancellationToken cancellationToken)
        where TView : class
    {
        // The ledger has not seen the row yet: it posts from the event this transaction carries.
        var view = build(row, IsBooked(row) ? BookStates.Pending : BookStates.None, null);

        // The request's answer joins this transaction, so the row and the key that remembers it commit together.
        await idempotency.RecordAsync(db, view);

        // The flush saves the row, the key and the envelope, then commits this transaction.
        await outbox.SaveChangesAndFlushMessagesAsync(cancellationToken);
        return Result.Success(view);
    }

    /// <summary>False for cash moved between two tills: it stays in the one cash account.</summary>
    private static bool IsBooked(MoneyOut row) => row.Method != row.TargetMethod;

    private static bool IsMethod(string? method) => method is not null && PaymentMethods.OfMoves.Contains(method);

    /// <summary>A place without a shop belongs to the whole company, so a member limited to some shops does not see it.</summary>
    private static bool Sees(DataScope scope, Guid? warehouseId) => !scope.IsRestricted || (warehouseId is { } id && scope.Allows(id));

    private static TransferView Transfer(MoneyOut row, string books, Guid? reversedBy) => new(
        Details(row, books, reversedBy),
        new MoneyPlace(row.Method, row.WarehouseId, row.WarehouseName),
        new MoneyPlace(row.TargetMethod!, row.TargetWarehouseId, row.TargetWarehouseName));

    private static OwnerMoneyView OwnerMoney(MoneyOut row, string books, Guid? reversedBy) => new(
        Details(row, books, reversedBy),
        row.Kind == MoneyOutKinds.OwnerIn ? OwnerDirections.In : OwnerDirections.Out,
        new MoneyPlace(row.Method, row.WarehouseId, row.WarehouseName));

    internal static MoveDetails Details(MoneyOut row, string books, Guid? reversedBy) => new(
        row.Id.Value,
        row.Number,
        row.Date,
        row.Amount,
        row.Currency,
        row.EmployeeId,
        row.EmployeeName,
        row.Comment,
        row.ReversesId?.Value,
        reversedBy,
        row.Reason,
        books,
        row.CreatedAt,
        row.CreatedBy);

    private sealed record Accepted(
        TenantId TenantId, Guid Actor, TenantProfile Profile, DataScope Scope, DateOnly Date, Money Amount, string? Comment);

    /// <summary>One end of a move, with the shop's name of today.</summary>
    private readonly record struct Side(string Method, (Guid Id, string Name)? Shop)
    {
        public static implicit operator (string Method, (Guid Id, string Name)? Shop)(Side side) => (side.Method, side.Shop);
    }
}
