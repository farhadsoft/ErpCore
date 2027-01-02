using System.Diagnostics;
using ErpCore.Infrastructure.Auditing;
using ErpCore.Infrastructure.Authorization;
using ErpCore.Infrastructure.Idempotency;
using ErpCore.Infrastructure.Tenancy;
using ErpCore.Modules.Identity.Contracts;
using ErpCore.Modules.Ledger.Contracts;
using ErpCore.Modules.Parties.Contracts;
using ErpCore.Modules.Payments.Application;
using ErpCore.Modules.Payments.Contracts;
using ErpCore.Modules.Payments.Domain;
using ErpCore.Modules.Sales.Contracts;
using ErpCore.SharedKernel;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Wolverine.EntityFrameworkCore;

namespace ErpCore.Modules.Payments.Infrastructure;

/// <summary>
/// Takes money in advance on customer orders, gives it back, undoes a wrong row of either and takes it back from an invoice that used
/// it. One transaction covers the closing date, the order's lock, the row, its audit entry and the outbox envelope. What is held and
/// what the order allows are read after that lock, which Sales takes too before it changes, marks, deletes or sells an order.
/// </summary>
internal sealed class AdvanceService(
    PaymentsDbContext db,
    ITenantContext tenant,
    IClock clock,
    ICustomerOrderQuery orders,
    IPartyQuery parties,
    OrderMoneyQuery orderMoney,
    IReceivableQuery receivables,
    ITenantProfileQuery profiles,
    IClosingDateLock closingDate,
    TillReader tills,
    StartDates startDates,
    ICustomerAdvanceReadiness readiness,
    IVatStatusQuery vatStatuses,
    IEmployeeDirectory employees,
    IDbContextOutbox<PaymentsDbContext> outbox,
    IIdempotencyRecorder idempotency,
    IDataScope dataScope,
    ITenantAccessResolver access,
    TenantContext caller,
    IAuditSink audit,
    TillCover cover,
    OpeningAdvanceUses openingUses,
    OpeningAdvanceGiveBacks openingGiveBacks) : IAdvanceService
{
    private static readonly Error OrderNotFound = new("payments.order_not_found", "This order was not found.");

    internal static readonly Error AdvanceNotFound = new("payments.advance_not_found", "This record was not found.");

    private static readonly Error OrderMarked = new(
        "sales.order_marked",
        "The order is marked for deletion, so no money is taken on it. Remove the mark first.");

    private static readonly Error OrderMarkedTakeBack = new(
        "sales.order_marked",
        "The order is marked for deletion, so it cannot hold this money again. Remove the mark first.");

    private static readonly Error RetailBuyerElsewhere = new(
        "sales.order_advance_other_shop",
        "This order is for another shop's retail buyer. Choose this shop's buyer or another customer in the order first.");

    private static readonly Error WarehouseRequired = new(
        "payments.order_warehouse_required",
        "The order names no warehouse. Choose one in the order first: the money belongs to its shop.");

    private static readonly Error VatNotSupported = new(
        "payments.advance_vat_not_supported",
        "The company is a VAT payer, and the program does not record VAT on money taken in advance yet.");

    // Neither refusal says how much is held or open: the routes do not ask for the right to read payments.
    private static readonly Error ExceedsHeld = AmountError(
        "payments.exceeds_held",
        "Less money is held on this order than was to be given back.");

    private static readonly Error AboveOpen = AmountError(
        "payments.advance_above_open",
        "The order's goods not yet invoiced are worth less than the money held on it would then be.");

    private static readonly Error InUse = new(
        "payments.advance_in_use",
        "This money was given back or used on an invoice since. Undo that first.");

    public async Task<Result<AdvanceView>> TakeAsync(AdvanceInput input, CancellationToken cancellationToken)
    {
        DateOnly? asked = null;
        if (input.Date is not null)
        {
            if (!PaymentsService.TryParseDate(input.Date, out var parsed))
            {
                return Result.Failure<AdvanceView>(PaymentsService.DateInvalid);
            }

            asked = parsed;
        }

        var prepared = await PrepareAsync(input.OrderId, input.Method, input.Amount, input.WarehouseId, input.EmployeeId, cancellationToken);
        if (prepared.IsFailure)
        {
            return Result.Failure<AdvanceView>(prepared.Error!);
        }

        var write = prepared.Value;
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        var entered = await EnterAsync(transaction, input.OrderId, write.Profile, asked, (input.Method!, write.Till), cancellationToken);
        if (entered.IsFailure)
        {
            return Result.Failure<AdvanceView>(entered.Error!);
        }

        var (today, order, money) = entered.Value;

        // A shop's retail buyer pays into its own shop's orders only (ERPCO-512). Money given back is never held up by this.
        if ((await parties.GetAsync(order.CustomerId, cancellationToken))?.RetailWarehouseId is { } buyerShop && buyerShop != order.WarehouseId)
        {
            return Result.Failure<AdvanceView>(RetailBuyerElsewhere);
        }

        var raised = await RaiseAsync(order, money, input.Amount, today, cancellationToken);
        if (raised.IsFailure)
        {
            return Result.Failure<AdvanceView>(raised.Error!);
        }

        var placed = await PlaceAsync(write, input.Method!, input.WarehouseId, order, today, cancellationToken);
        if (placed.IsFailure)
        {
            return Result.Failure<AdvanceView>(placed.Error!);
        }

        write = placed.Value;
        var amount = new Money(input.Amount, write.Profile.BaseCurrency);
        var row = Row(write, order, AdvanceKinds.Received, today, input.Method!, amount, null);
        await outbox.PublishAsync(new AdvanceReceived(row.Id.Value, write.TenantId, order.Id, today, row.Method, amount, write.Actor));
        return await CommitAsync(row, "advance.take", raised.Value, cancellationToken);
    }

    public async Task<Result<AdvanceView>> GiveBackAsync(AdvanceRefundInput input, CancellationToken cancellationToken)
    {
        if (PaymentsService.Reason(input.Reason) is not { } reason)
        {
            return Result.Failure<AdvanceView>(PaymentsService.ReasonInvalid);
        }

        var prepared = await PrepareAsync(input.OrderId, input.Method, input.Amount, input.WarehouseId, input.EmployeeId, cancellationToken);
        if (prepared.IsFailure)
        {
            return Result.Failure<AdvanceView>(prepared.Error!);
        }

        var write = prepared.Value;
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        var entered = await EnterAsync(transaction, input.OrderId, write.Profile, null, (input.Method!, write.Till), cancellationToken);
        if (entered.IsFailure)
        {
            return Result.Failure<AdvanceView>(entered.Error!);
        }

        // Only what is held counts here: the buyer gets their money back whatever became of the order, the accounts or the VAT status.
        var (today, order, money) = entered.Value;
        if (input.Amount > money.Held)
        {
            return Result.Failure<AdvanceView>(ExceedsHeld);
        }

        // Money that came by card or bank and leaves a till as cash needs whoever may undo payments (decision 159).
        if (input.Method == PaymentMethods.Cash)
        {
            var left = await orderMoney.CashAsync(order.Id, cancellationToken);
            if (input.Amount > left && !await AuthorizationSetup.HasPermissionAsync(access, caller, PaymentsPermissions.Reverse, cancellationToken))
            {
                var told = await AuthorizationSetup.HasPermissionAsync(access, caller, PaymentsPermissions.Read, cancellationToken);
                return Result.Failure<AdvanceView>(InvoiceCash.AboveTaken("order", told ? left : null, write.Profile.BaseCurrency.Code));
            }
        }

        var placed = await PlaceAsync(write, input.Method!, input.WarehouseId, order, today, cancellationToken);
        if (placed.IsFailure)
        {
            return Result.Failure<AdvanceView>(placed.Error!);
        }

        write = placed.Value;
        if (await cover.RefusalAsync(input.Method!, write.Till, input.Amount, write.Profile.BaseCurrency.Code, cancellationToken) is { } uncovered)
        {
            return Result.Failure<AdvanceView>(uncovered);
        }

        var amount = new Money(input.Amount, write.Profile.BaseCurrency);
        var row = Row(write, order, AdvanceKinds.Refund, today, input.Method!, amount, reason);
        await outbox.PublishAsync(new AdvanceRefunded(row.Id.Value, write.TenantId, order.Id, today, row.Method, amount, write.Actor));
        return await CommitAsync(row, "advance.giveback", null, cancellationToken);
    }

    public async Task<Result<AdvanceView>> UndoAsync(Guid id, string? reason, CancellationToken cancellationToken)
    {
        if (tenant.Current is not { } tenantId || await profiles.GetCurrentAsync(cancellationToken) is not { } profile)
        {
            return Result.Failure<AdvanceView>(PaymentsService.TenantRequired);
        }

        if (tenant.UserId is not { } actor)
        {
            return Result.Failure<AdvanceView>(PaymentsService.ActorRequired);
        }

        if (PaymentsService.Reason(reason) is not { } why)
        {
            return Result.Failure<AdvanceView>(PaymentsService.ReasonInvalid);
        }

        // The row never changes, so what is read here is still true under the lock. Another shop's row does not exist for the member.
        var rowId = new OrderAdvanceId(id);
        var original = await db.OrderAdvances.AsNoTracking().SingleOrDefaultAsync(row => row.Id == rowId, cancellationToken);

        // First of all, before anything is read by order: an old advance has none, and no shop that could be asked.
        if (original is { OpeningAdvanceId: not null })
        {
            return await openingGiveBacks.UndoAsync(original, why, cancellationToken);
        }

        if (original is null || !await SeesAsync(original.OrderWarehouseId, cancellationToken))
        {
            return Result.Failure<AdvanceView>(AdvanceNotFound);
        }

        // The undo changes the total of the till the money went through, which need not be the order's shop.
        if (original.WarehouseId is { } till && !await SeesAsync(till, cancellationToken))
        {
            return Result.Failure<AdvanceView>(PaymentsService.OutOfScope);
        }

        if (original.ReversesId is not null)
        {
            return Result.Failure<AdvanceView>(PaymentsService.NotReversible);
        }

        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        var entered = await EnterAsync(transaction, original.OrderId!.Value, profile, null, (original.Method, original.WarehouseId), cancellationToken);
        if (entered.IsFailure)
        {
            return Result.Failure<AdvanceView>(entered.Error!);
        }

        var (today, order, money) = entered.Value;
        if (await db.OrderAdvances.AnyAsync(row => row.ReversesId == rowId, cancellationToken))
        {
            return Result.Failure<AdvanceView>(PaymentsService.AlreadyReversed);
        }

        PriceLimitEntry? letThrough = null;
        if (original.Kind == AdvanceKinds.Received)
        {
            if (money.Held < original.Amount)
            {
                return Result.Failure<AdvanceView>(InUse);
            }
        }
        else
        {
            var raised = await RaiseAsync(order, money, original.Amount, today, cancellationToken);
            if (raised.IsFailure)
            {
                return Result.Failure<AdvanceView>(raised.Error!);
            }

            letThrough = raised.Value;
        }

        var reversal = original.Reverse(today, why, clock.UtcNow, actor);
        await outbox.PublishAsync(new AdvanceReversed(
            reversal.Id.Value,
            tenantId,
            original.Id.Value,
            original.Kind,
            original.OrderId,
            today,
            original.Method,
            new Money(original.Amount, new Currency(original.Currency)),
            actor));
        return await CommitAsync(reversal, "advance.undo", letThrough, cancellationToken);
    }

    public async Task<Result<AdvanceApplicationView>> TakeBackAsync(Guid applicationId, string? reason, CancellationToken cancellationToken)
    {
        if (tenant.Current is not { } tenantId || await profiles.GetCurrentAsync(cancellationToken) is not { } profile)
        {
            return Result.Failure<AdvanceApplicationView>(PaymentsService.TenantRequired);
        }

        if (tenant.UserId is not { } actor)
        {
            return Result.Failure<AdvanceApplicationView>(PaymentsService.ActorRequired);
        }

        if (PaymentsService.Reason(reason) is not { } why)
        {
            return Result.Failure<AdvanceApplicationView>(PaymentsService.ReasonInvalid);
        }

        // The row never changes, so what is read here is still true under the lock. It belongs to the shop its order's money belongs to.
        var rowId = new AdvanceApplicationId(applicationId);
        var original = await db.AdvanceApplications.AsNoTracking().SingleOrDefaultAsync(row => row.Id == rowId, cancellationToken);

        // First of all, before anything is read by order: an empty order would match the use of every other old advance.
        if (original is { OpeningAdvanceId: not null })
        {
            return await openingUses.TakeBackAsync(original, why, cancellationToken);
        }

        var shop = original is null
            ? null
            : await db.OrderAdvances.AsNoTracking()
                .Where(row => row.OrderId == original.OrderId)
                .Select(row => row.OrderWarehouseId)
                .FirstOrDefaultAsync(cancellationToken);
        if (original is null || !await SeesAsync(shop, cancellationToken))
        {
            return Result.Failure<AdvanceApplicationView>(AdvanceNotFound);
        }

        if (original.ReversesId is not null)
        {
            return Result.Failure<AdvanceApplicationView>(PaymentsService.NotReversible);
        }

        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        var entered = await EnterAsync(transaction, original.OrderId!.Value, profile, null, null, cancellationToken);
        if (entered.IsFailure)
        {
            return Result.Failure<AdvanceApplicationView>(entered.Error!);
        }

        // The order holds the money again afterwards, and an order that holds money is not marked.
        var (today, order, _) = entered.Value;
        if (order.DeletionMarked)
        {
            return Result.Failure<AdvanceApplicationView>(OrderMarkedTakeBack);
        }

        // The invoice owes more afterwards: its lock comes after the order's, as when the invoice is posted.
        await db.Database.ExecuteSqlAsync(
            $"SELECT pg_advisory_xact_lock(hashtext({ReceivableLock.Key(original.InvoiceId)}))",
            cancellationToken);
        if (await db.AdvanceApplications.AnyAsync(row => row.ReversesId == rowId, cancellationToken))
        {
            return Result.Failure<AdvanceApplicationView>(PaymentsService.AlreadyReversed);
        }

        if (await RefundRestsOnAsync(db, receivables, original, cancellationToken))
        {
            return Result.Failure<AdvanceApplicationView>(PaymentsService.UndoRefundFirst);
        }

        var date = original.Date > today ? original.Date : today;
        var reversal = original.Reverse(date, why, clock.UtcNow, actor);
        db.AdvanceApplications.Add(reversal);
        await outbox.PublishAsync(new AdvanceApplicationReversed(
            reversal.Id.Value,
            tenantId,
            original.Id.Value,
            original.OrderId,
            original.InvoiceId,
            date,
            new Money(original.Amount, new Currency(original.Currency)),
            actor));
        await audit.WriteAsync([AdvanceApplier.Entry(reversal, "advance.unapply", tenant, clock)], db, cancellationToken);

        var view = View(reversal);
        await idempotency.RecordAsync(db, view);
        await outbox.SaveChangesAndFlushMessagesAsync(cancellationToken);
        return Result.Success(view);
    }

    public async Task<Result<OrderAdvancesView>> ReadAsync(Guid orderId, CancellationToken cancellationToken)
    {
        if (await profiles.GetCurrentAsync(cancellationToken) is not { } profile)
        {
            return Result.Failure<OrderAdvancesView>(PaymentsService.TenantRequired);
        }

        var order = await orders.GetAsync(orderId, cancellationToken);
        if (order is null || !await SeesAsync(order.WarehouseId, cancellationToken))
        {
            return Result.Failure<OrderAdvancesView>(OrderNotFound);
        }

        var today = CompanyTime.Today(clock.UtcNow, profile.TimeZone);
        // An old order too large to value still shows its money (ERPCO-992): nothing more can be taken on it.
        var open = await orders.OpenValueAsync(orderId, today, cancellationToken);
        if (open.IsFailure && open.Error!.Code != "sales.amount_too_large")
        {
            return Result.Failure<OrderAdvancesView>(open.Error!);
        }

        var money = await orderMoney.SumAsync(orderId, cancellationToken);
        var rows = await db.OrderAdvances.AsNoTracking().Where(row => row.OrderId == orderId).ToListAsync(cancellationToken);
        var undone = rows.Where(row => row.ReversesId is not null).ToDictionary(row => row.ReversesId!.Value, row => row.Id.Value);
        var applications = await db.AdvanceApplications.AsNoTracking().Where(row => row.OrderId == orderId).ToListAsync(cancellationToken);
        var takenBack = applications.Where(row => row.ReversesId is not null).ToDictionary(row => row.ReversesId!.Value, row => row.Id.Value);
        // A missing account for advances is not looked at: taking the money then refuses and names the account (decision 152).
        var takes = open.IsSuccess
            && !order.DeletionMarked
            && order.WarehouseId is not null
            && !await vatStatuses.IsPayerOnAsync(today, cancellationToken);
        return Result.Success(new OrderAdvancesView(
            orderId,
            profile.BaseCurrency.Code,
            money.Held,
            takes ? Math.Max(0m, open.Value.Amount - money.Held) : 0m,
            [
                .. rows.OrderByDescending(row => row.CreatedAt)
                    .ThenByDescending(row => row.Id)
                    .Select(row => View(row) with { ReversedById = undone.TryGetValue(row.Id, out var by) ? by : null }),
            ],
            [
                .. applications.OrderByDescending(row => row.CreatedAt)
                    .ThenByDescending(row => row.Id)
                    .Select(row => View(row) with { ReversedById = takenBack.TryGetValue(row.Id, out var by) ? by : null }),
            ]));
    }

    /// <summary>Whether money given back on the invoice would no longer be money its buyer paid and was owed, as when a payment is undone.</summary>
    internal static async Task<bool> RefundRestsOnAsync(
        PaymentsDbContext db, IReceivableQuery receivables, AdvanceApplication original, CancellationToken cancellationToken)
    {
        var balance = await receivables.GetAsync(original.InvoiceId, cancellationToken)
            ?? throw new InvalidOperationException($"The invoice {original.InvoiceId} that used advance money was not found.");
        var givenBack = await db.Refunds.AsNoTracking()
            .Where(refund => refund.InvoiceId == original.InvoiceId)
            .SumAsync(refund => refund.Amount, cancellationToken);
        var others = balance.Paid.Amount + givenBack - original.Amount;
        return !PaymentsService.RefundsStayCovered(givenBack, others, balance.Credited.Amount, balance.Gross.Amount);
    }

    /// <summary>
    /// What taking and giving back check alike before the transaction: who writes, the shape of the amount and method, the order, the till
    /// and the employee. The order is read again under its lock.
    /// </summary>
    private async Task<Result<AdvanceWrite>> PrepareAsync(
        Guid orderId,
        string? method,
        decimal amount,
        Guid? namedTill,
        Guid? namedEmployee,
        CancellationToken cancellationToken)
    {
        if (tenant.Current is not { } tenantId || await profiles.GetCurrentAsync(cancellationToken) is not { } profile)
        {
            return Result.Failure<AdvanceWrite>(PaymentsService.TenantRequired);
        }

        if (tenant.UserId is not { } actor)
        {
            return Result.Failure<AdvanceWrite>(PaymentsService.ActorRequired);
        }

        if (!PaymentsService.IsAmount(amount))
        {
            return Result.Failure<AdvanceWrite>(PaymentsService.AmountInvalid);
        }

        if (method is null || !PaymentMethods.All.Contains(method))
        {
            return Result.Failure<AdvanceWrite>(PaymentsService.MethodInvalid);
        }

        // Another shop's order does not exist to a member limited to some locations: the same answer as no order.
        var order = await orders.GetAsync(orderId, cancellationToken);
        if (order is null || !await SeesAsync(order.WarehouseId, cancellationToken))
        {
            return Result.Failure<AdvanceWrite>(OrderNotFound);
        }

        if (order.WarehouseId is null)
        {
            return Result.Failure<AdvanceWrite>(WarehouseRequired);
        }

        var till = await tills.ResolveAsync(method, namedTill, order.WarehouseId, cancellationToken);
        if (till.IsFailure)
        {
            return Result.Failure<AdvanceWrite>(till.Error!);
        }

        // The money goes into or out of the till's shop, so that shop has to be the member's as well.
        if (till.Value is { } shop && !await SeesAsync(shop, cancellationToken))
        {
            return Result.Failure<AdvanceWrite>(PaymentsService.OutOfScope);
        }

        // Last, because a first use writes the user's own employee on Identity's connection: a request refused above leaves no trace.
        var employee = await EmployeeStamp.ResolveAsync(employees, namedEmployee, cancellationToken);
        return employee.IsFailure
            ? Result.Failure<AdvanceWrite>(employee.Error!)
            : Result.Success(new AdvanceWrite(tenantId, actor, profile, order.WarehouseId, till.Value, employee.Value));
    }

    /// <summary>
    /// Takes the locks every writer of an order's money takes, the company row first, and reads under them what the checks need. Every row
    /// is dated today by the server; <paramref name="asked"/> is the date a request named, if it named one. <paramref name="through"/> is the
    /// method and the till the money moves through, null when none moves.
    /// </summary>
    private async Task<Result<OrderState>> EnterAsync(
        IDbContextTransaction transaction,
        Guid orderId,
        TenantProfile profile,
        DateOnly? asked,
        (string Method, Guid? Till)? through,
        CancellationToken cancellationToken)
    {
        var closing = await closingDate.LockAsync(transaction.GetDbTransaction(), cancellationToken);
        var today = CompanyTime.Today(clock.UtcNow, profile.TimeZone);
        if (asked > today)
        {
            return Result.Failure<OrderState>(DateError("payments.date_future", $"The date {asked:yyyy-MM-dd} is after today ({today:yyyy-MM-dd})."));
        }

        if (ClosedPeriod.Refusal(asked ?? today, closing, asked is null ? null : "/date") is { } closed)
        {
            return Result.Failure<OrderState>(closed);
        }

        if (through is { } money
            && await startDates.RefusalAsync(money.Method, money.Till, asked ?? today, asked is null ? null : "/date", cancellationToken) is { } early)
        {
            return Result.Failure<OrderState>(early);
        }

        if (asked is { } chosen
            && (await dataScope.GetAsync(cancellationToken)).DateRefusal(chosen, today, PaymentsService.DateNotToday, "/date") is { } notToday)
        {
            return Result.Failure<OrderState>(notToday);
        }

        // Decision 95: an earlier date needs a right of its own, which no role has yet.
        if (asked < today)
        {
            return Result.Failure<OrderState>(DateError("payments.advance_date_today", $"Money on an order is recorded with today's date ({today:yyyy-MM-dd})."));
        }

        await db.Database.ExecuteSqlAsync(
            $"SELECT pg_advisory_xact_lock(hashtext({OrderLock.Key(orderId)}))",
            cancellationToken);

        // The warehouse may have changed since it was checked, as long as the order had no money; the member has to see the new one too.
        var order = await orders.GetAsync(orderId, cancellationToken);
        return order is null || !await SeesAsync(order.WarehouseId, cancellationToken)
            ? Result.Failure<OrderState>(OrderNotFound)
            : order.WarehouseId is null
                ? Result.Failure<OrderState>(WarehouseRequired)
                : Result.Success(new OrderState(today, order, await orderMoney.SumAsync(orderId, cancellationToken)));
    }

    /// <summary>
    /// The request with the till that belongs to the order as it is under its lock: an order without money may have moved to another shop
    /// since the till was chosen. A till the request named stays.
    /// </summary>
    private async Task<Result<AdvanceWrite>> PlaceAsync(
        AdvanceWrite write,
        string method,
        Guid? namedTill,
        CustomerOrderInfo order,
        DateOnly today,
        CancellationToken cancellationToken)
    {
        if (namedTill is not null || order.WarehouseId == write.Shop)
        {
            return Result.Success(write);
        }

        var till = await tills.ResolveAsync(method, null, order.WarehouseId, cancellationToken);
        if (till.IsFailure)
        {
            return Result.Failure<AdvanceWrite>(till.Error!);
        }

        if (till.Value is { } shop && !await SeesAsync(shop, cancellationToken))
        {
            return Result.Failure<AdvanceWrite>(PaymentsService.OutOfScope);
        }

        return await startDates.RefusalAsync(method, till.Value, today, null, cancellationToken) is { } early
            ? Result.Failure<AdvanceWrite>(early)
            : Result.Success(write with { Till = till.Value });
    }

    /// <summary>
    /// Whether the money held on the order may go up by <paramref name="amount"/>. Taking money and undoing a give-back both ask: either
    /// way the company owes the buyer more goods afterwards. The answer is the entry of the prices an override let through, if any.
    /// </summary>
    private async Task<Result<PriceLimitEntry?>> RaiseAsync(
        CustomerOrderInfo order,
        OrderMoney money,
        decimal amount,
        DateOnly today,
        CancellationToken cancellationToken)
    {
        if (order.DeletionMarked)
        {
            return Result.Failure<PriceLimitEntry?>(OrderMarked);
        }

        if (await vatStatuses.IsPayerOnAsync(today, cancellationToken))
        {
            return Result.Failure<PriceLimitEntry?>(VatNotSupported);
        }

        var ready = await readiness.CheckAsync(cancellationToken);
        if (ready.IsFailure)
        {
            return Result.Failure<PriceLimitEntry?>(ready.Error!);
        }

        var open = await orders.OpenValueAsync(order.Id, today, cancellationToken);
        if (open.IsFailure)
        {
            return Result.Failure<PriceLimitEntry?>(open.Error!);
        }

        if (money.Held + amount > open.Value.Amount)
        {
            return Result.Failure<PriceLimitEntry?>(AboveOpen);
        }

        // From the first money on the order keeps its prices (decision 85), so they are checked once, here, against the one who takes it.
        if (money.NetReceived > 0m)
        {
            return Result.Success<PriceLimitEntry?>(null);
        }

        var prices = await orders.CheckPricesTodayAsync(order.Id, cancellationToken);
        return prices.Error is { } low ? Result.Failure<PriceLimitEntry?>(OnAmount(low)) : prices;
    }

    /// <summary>
    /// A price refusal of an order line, for a request that has no lines: it points at the amount. The product's name and the lowest price
    /// stay, because the screen's text names them.
    /// </summary>
    private static Error OnAmount(Error price) => price.Fields is null
        ? price
        : price with { Fields = new Dictionary<string, IReadOnlyList<string>> { ["/amount"] = [price.Message] } };

    private OrderAdvance Row(AdvanceWrite write, CustomerOrderInfo order, string kind, DateOnly date, string method, Money amount, string? reason) =>
        OrderAdvance.Record(
            write.TenantId,
            order.Id,
            order.CustomerId,
            order.WarehouseId!.Value,
            kind,
            date,
            method,
            amount,
            write.Till,
            reason,
            write.Employee.Id,
            write.Employee.Name,
            clock.UtcNow,
            write.Actor);

    /// <summary>
    /// Stores the row with its audit entry, which names the order and neither an amount nor the reason, and with the entry of the prices an
    /// override let through.
    /// </summary>
    private async Task<Result<AdvanceView>> CommitAsync(
        OrderAdvance row,
        string action,
        PriceLimitEntry? letThrough,
        CancellationToken cancellationToken)
    {
        db.OrderAdvances.Add(row);
        List<AuditRecord> entries =
        [
            Record(nameof(OrderAdvance), row.Id.Value, action, [new AuditFieldChange("order", null, row.OrderId.ToString())]),
        ];
        if (letThrough is { } prices)
        {
            entries.Add(Record(
                prices.EntityType,
                prices.DocumentId,
                prices.Action,
                [.. prices.Fields.Select(field => new AuditFieldChange(field.Key, null, field.Value))]));
        }

        await audit.WriteAsync(entries, db, cancellationToken);

        // A keyed request's answer joins this transaction, so the row and the key that remembers it commit together.
        var view = View(row);
        await idempotency.RecordAsync(db, view);

        // The flush saves the row, the key and the envelope, then commits this transaction.
        await outbox.SaveChangesAndFlushMessagesAsync(cancellationToken);
        return Result.Success(view);

        AuditRecord Record(string type, Guid id, string name, IReadOnlyList<AuditFieldChange> changes) =>
            new(type, id.ToString(), name, changes, tenant.UserId, tenant.Current?.Value, clock.UtcNow, Activity.Current?.TraceId.ToString());
    }

    private async ValueTask<bool> SeesAsync(Guid? warehouseId, CancellationToken cancellationToken)
    {
        var scope = await dataScope.GetAsync(cancellationToken);
        return !scope.IsRestricted || (warehouseId is { } id && scope.Allows(id));
    }

    private static Error AmountError(string code, string message) => FieldError(code, message, "/amount");

    private static Error DateError(string code, string message) => FieldError(code, message, "/date");

    private static Error FieldError(string code, string message, string field) =>
        new(code, message, new Dictionary<string, IReadOnlyList<string>> { [field] = [message] });

    internal static AdvanceView View(OrderAdvance row) => new(
        row.Id.Value,
        row.OrderId,
        row.Kind,
        row.Date,
        row.Method,
        row.Kind == AdvanceKinds.Refund ? -row.Amount : row.Amount,
        row.Currency,
        row.WarehouseId,
        row.ReversesId?.Value,
        row.Reason,
        row.EmployeeId,
        row.EmployeeName,
        row.CreatedAt,
        row.CreatedBy,
        OpeningAdvanceId: row.OpeningAdvanceId?.Value);

    internal static AdvanceApplicationView View(AdvanceApplication row) => new(
        row.Id.Value,
        row.OrderId,
        row.InvoiceId,
        row.Date,
        row.Amount,
        row.ReversesId?.Value,
        row.Reason,
        row.CreatedAt,
        row.CreatedBy,
        OpeningAdvanceId: row.OpeningAdvanceId?.Value);

    /// <summary>What a request knows once it is accepted and before it takes the locks. The till was chosen for an order of <paramref name="Shop"/>.</summary>
    private sealed record AdvanceWrite(TenantId TenantId, Guid Actor, TenantProfile Profile, Guid? Shop, Guid? Till, EmployeeSummary Employee);

    /// <summary>What is true under the locks: the company's day, the order and its money.</summary>
    private sealed record OrderState(DateOnly Today, CustomerOrderInfo Order, OrderMoney Money);
}
