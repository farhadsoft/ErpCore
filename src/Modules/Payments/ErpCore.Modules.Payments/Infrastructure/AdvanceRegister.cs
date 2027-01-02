using ErpCore.Infrastructure.Authorization;
using ErpCore.Modules.Payments.Application;
using ErpCore.Modules.Payments.Contracts;
using ErpCore.Modules.Payments.Domain;
using ErpCore.Modules.Sales.Contracts;
using Microsoft.EntityFrameworkCore;

namespace ErpCore.Modules.Payments.Infrastructure;

/// <summary>
/// The money of customer orders as the payment list, the day total and the list of held money read it. A row belongs to the shop of its
/// order; a till's day counts it at the till the money went through.
/// </summary>
internal sealed class AdvanceRegister(PaymentsDbContext db, ICustomerOrderQuery orders)
{
    /// <summary>The rows of a period, each marked when it was undone, also by an undo dated outside the period.</summary>
    public async Task<IReadOnlyList<PaymentView>> ListAsync(
        DateOnly? from,
        DateOnly? to,
        string? method,
        DataScope scope,
        CancellationToken cancellationToken)
    {
        var rows = Asked(from, to, method, scope);
        var undone = await rows
            .Join(
                db.OrderAdvances.AsNoTracking(),
                row => (OrderAdvanceId?)row.Id,
                reversal => reversal.ReversesId,
                (row, reversal) => new { row.Id, ReversedBy = reversal.Id })
            .ToDictionaryAsync(pair => pair.Id.Value, pair => pair.ReversedBy.Value, cancellationToken);
        return
        [
            .. (await ViewsAsync(rows, cancellationToken))
                .Select(view => view with { ReversedById = undone.TryGetValue(view.Id, out var by) ? by : null }),
        ];
    }

    /// <summary>
    /// The first <paramref name="take"/> rows of a period behind <paramref name="after"/>, in the order of the payment list. None is
    /// marked as undone: the list marks its own page.
    /// </summary>
    public async Task<IReadOnlyList<PaymentView>> PageAsync(
        DateOnly? from,
        DateOnly? to,
        string? method,
        DataScope scope,
        PaymentCursor? after,
        int take,
        CancellationToken cancellationToken)
    {
        var rows = Asked(from, to, method, scope);
        var tied = new List<OrderAdvance>();
        if (after is not null)
        {
            tied = [.. (await rows.Where(row => row.Date == after.Date && row.CreatedAt == after.CreatedAt).ToListAsync(cancellationToken))
                .Where(row => row.Id.Value.CompareTo(after.Id) < 0)
                .OrderByDescending(row => row.Id.Value)
                .Take(take)];
            rows = rows.Where(row => row.Date <= after.Date && (row.Date < after.Date || row.CreatedAt < after.CreatedAt));
        }

        tied.AddRange(await rows
            .OrderByDescending(row => row.Date)
            .ThenByDescending(row => row.CreatedAt)
            .ThenByDescending(row => row.Id)
            .Take(take - tied.Count)
            .ToListAsync(cancellationToken));
        return await ViewsAsync(tied, cancellationToken);
    }

    /// <summary>What the rows of <see cref="ListAsync"/> add up to, one part per method that has any.</summary>
    public async Task<IReadOnlyList<MethodTotal>> TotalsAsync(
        DateOnly? from,
        DateOnly? to,
        string? method,
        DataScope scope,
        CancellationToken cancellationToken)
    {
        var totals = await Asked(from, to, method, scope)
            .GroupBy(row => row.Method)
            .Select(group => new
            {
                Method = group.Key,
                Count = group.Count(),
                Amount = group.Sum(row => row.Kind == AdvanceKinds.Refund ? -row.Amount : row.Amount),
            })
            .ToListAsync(cancellationToken);
        return [.. totals.Select(row => new MethodTotal(row.Method, row.Count, row.Amount))];
    }

    /// <summary>The rows dated <paramref name="day"/>, of one till or of all.</summary>
    public Task<IReadOnlyList<PaymentView>> OfDayAsync(DateOnly day, Guid? till, DataScope scope, CancellationToken cancellationToken) =>
        AsReadByAsync(At(till).Where(row => row.Date == day), scope, cancellationToken);

    /// <summary>The rows entered between two moments, the bounds of <paramref name="day"/>, and dated another day.</summary>
    public Task<IReadOnlyList<PaymentView>> EnteredForOtherDaysAsync(
        DateOnly day,
        DateTimeOffset start,
        DateTimeOffset end,
        Guid? till,
        DataScope scope,
        CancellationToken cancellationToken) =>
        AsReadByAsync(At(till).Where(row => row.CreatedAt >= start && row.CreatedAt < end && row.Date != day), scope, cancellationToken);

    /// <summary>
    /// What invoices used of each order's money on <paramref name="day"/>, less what was taken back that day; an order whose two are equal
    /// is left out. No money goes through a till here, so <paramref name="warehouseId"/> keeps the orders of that shop.
    /// </summary>
    public async Task<IReadOnlyList<OrderAmount>> UsedOnAsync(DateOnly day, Guid? warehouseId, CancellationToken cancellationToken)
    {
        var used = await db.AdvanceApplications.AsNoTracking()
            .Where(row => row.Date == day && row.OrderId != null)
            .GroupBy(row => row.OrderId!.Value)
            .Select(group => new { OrderId = group.Key, Amount = group.Sum(row => row.Amount) })
            .ToDictionaryAsync(order => order.OrderId, order => order.Amount, cancellationToken);
        if (used.Count == 0)
        {
            return [];
        }

        var ids = used.Keys.ToArray();
        var customers = await db.OrderAdvances.AsNoTracking()
            .Where(row => row.OrderId != null && ids.Contains(row.OrderId.Value) && (warehouseId == null || row.OrderWarehouseId == warehouseId))
            .Select(row => new { OrderId = row.OrderId!.Value, row.CustomerId })
            .Distinct()
            .ToListAsync(cancellationToken);
        return await NumberedAsync(customers.Select(order => (order.OrderId, order.CustomerId, used[order.OrderId])), cancellationToken);
    }

    /// <summary>
    /// What invoices used of each old advance on <paramref name="day"/>, less what was taken back that day. An old advance belongs to no
    /// shop: it is left out when one shop is asked for, and a member limited to some does not get it.
    /// </summary>
    public async Task<IReadOnlyList<OpeningAdvanceAmount>> OpeningUsedOnAsync(
        DateOnly day, Guid? warehouseId, DataScope scope, CancellationToken cancellationToken)
    {
        if (warehouseId is not null || scope.IsRestricted)
        {
            return [];
        }

        var used = await db.AdvanceApplications.AsNoTracking()
            .Where(row => row.Date == day && row.OpeningAdvanceId != null)
            .GroupBy(row => row.OpeningAdvanceId!.Value)
            .Select(group => new { Advance = group.Key, Amount = group.Sum(row => row.Amount) })
            .Where(advance => advance.Amount != 0m)
            .ToDictionaryAsync(advance => advance.Advance, advance => advance.Amount, cancellationToken);
        if (used.Count == 0)
        {
            return [];
        }

        var ids = used.Keys.ToArray();
        var advances = await db.CustomerOpeningAdvances.AsNoTracking()
            .Where(row => ids.Contains(row.Id))
            .OrderBy(row => row.DocumentDate)
            .ThenBy(row => row.Id)
            .ToListAsync(cancellationToken);
        return [.. advances.Select(row => new OpeningAdvanceAmount(row.Id.Value, row.OldNumber, row.CustomerId, used[row.Id]))];
    }

    /// <summary>What each order holds at the end of <paramref name="day"/>: taken less given back and used, all by their own dates.</summary>
    public async Task<IReadOnlyList<OrderAmount>> HeldAsync(DateOnly day, DataScope scope, CancellationToken cancellationToken)
    {
        var received = await Of(scope)
            .Where(row => row.Date <= day && row.OrderId != null)
            .GroupBy(row => new { OrderId = row.OrderId!.Value, row.CustomerId })
            .Select(group => new
            {
                group.Key.OrderId,
                group.Key.CustomerId,
                Amount = group.Sum(row => row.Kind == AdvanceKinds.Refund ? -row.Amount : row.Amount),
            })
            .ToListAsync(cancellationToken);
        var used = await db.AdvanceApplications.AsNoTracking()
            .Where(row => row.Date <= day && row.OrderId != null)
            .GroupBy(row => row.OrderId!.Value)
            .Select(group => new { OrderId = group.Key, Amount = group.Sum(row => row.Amount) })
            .ToDictionaryAsync(order => order.OrderId, order => order.Amount, cancellationToken);
        return await NumberedAsync(
            received.Select(order => (order.OrderId, order.CustomerId, order.Amount - used.GetValueOrDefault(order.OrderId))),
            cancellationToken);
    }

    /// <summary>
    /// The old advances that hold money at the end of <paramref name="day"/>, less what was used or given back by then. They belong to no shop: a
    /// member limited to some does not get them.
    /// </summary>
    public async Task<IReadOnlyList<OpeningAdvanceAmount>> OpeningHeldAsync(
        DateOnly day, DataScope scope, CancellationToken cancellationToken) =>
        scope.IsRestricted
            ? []
            :
            [
                .. (await OpeningAdvanceMoney.ListAsync(db, null, day, cancellationToken))
                    .Where(row => row.Left != 0m)
                    .Select(row => new OpeningAdvanceAmount(row.Advance.Id.Value, row.Advance.OldNumber, row.Advance.CustomerId, row.Left)),
            ];

    /// <summary>The rows the filters of the payment list ask for, of the orders <paramref name="scope"/> allows. An old advance is of no shop.</summary>
    private IQueryable<OrderAdvance> Asked(DateOnly? from, DateOnly? to, string? method, DataScope scope)
    {
        var rows = Of(scope);
        if (from is { } start)
        {
            rows = rows.Where(row => row.Date >= start);
        }

        if (to is { } end)
        {
            rows = rows.Where(row => row.Date <= end);
        }

        return method is null ? rows : rows.Where(row => row.Method == method);
    }

    private IQueryable<OrderAdvance> Of(DataScope scope)
    {
        var rows = db.OrderAdvances.AsNoTracking();
        if (!scope.IsRestricted)
        {
            return rows;
        }

        var shops = scope.WarehouseIds.ToArray();
        return rows.Where(row => row.OrderWarehouseId != null && shops.Contains(row.OrderWarehouseId.Value));
    }

    private IQueryable<OrderAdvance> At(Guid? till) =>
        db.OrderAdvances.AsNoTracking().Where(row => till == null || row.WarehouseId == till);

    private async Task<IReadOnlyList<OrderAmount>> NumberedAsync(
        IEnumerable<(Guid OrderId, Guid CustomerId, decimal Amount)> amounts,
        CancellationToken cancellationToken)
    {
        var rows = amounts.Where(row => row.Amount != 0m).ToList();
        var numbers = await orders.NumbersAsync([.. rows.Select(row => row.OrderId)], cancellationToken);
        return
        [
            .. rows
                .Select(row => new OrderAmount(row.OrderId, numbers.GetValueOrDefault(row.OrderId), row.CustomerId, row.Amount))
                .OrderBy(row => row.Number, StringComparer.Ordinal)
                .ThenBy(row => row.OrderId),
        ];
    }

    /// <summary>
    /// A till's rows as <paramref name="scope"/> may read them. The money counts for the till whoever's order it is, but an order of
    /// another shop is not this member's to know, nor is an old advance, which is of no shop: the row names neither it nor the customer.
    /// </summary>
    private async Task<IReadOnlyList<PaymentView>> AsReadByAsync(
        IQueryable<OrderAdvance> query, DataScope scope, CancellationToken cancellationToken)
    {
        var rows = await query.ToListAsync(cancellationToken);
        var views = await ViewsAsync(rows, cancellationToken);
        return [.. rows.Zip(views, (row, view) => !scope.IsRestricted || (row.OrderWarehouseId is { } shop && scope.Allows(shop))
            ? view
            : view with { OrderId = null, OrderNumber = null, CustomerId = null, OpeningAdvanceId = null })];
    }

    private async Task<IReadOnlyList<PaymentView>> ViewsAsync(IQueryable<OrderAdvance> query, CancellationToken cancellationToken) =>
        await ViewsAsync(await query.ToListAsync(cancellationToken), cancellationToken);

    private async Task<IReadOnlyList<PaymentView>> ViewsAsync(List<OrderAdvance> rows, CancellationToken cancellationToken)
    {
        var numbers = await orders.NumbersAsync([.. rows.Select(row => row.OrderId).OfType<Guid>().Distinct()], cancellationToken);
        return [.. rows.Select(row => View(row, row.OrderId is { } order ? numbers.GetValueOrDefault(order) : null))];
    }

    private static PaymentView View(OrderAdvance row, string? number) => new(
        row.Id.Value,
        null,
        row.Date,
        row.Method,
        row.Kind == AdvanceKinds.Refund ? -row.Amount : row.Amount,
        row.Currency,
        row.CreatedAt,
        row.CreatedBy,
        Kind(row),
        row.WarehouseId,
        row.ReversesId?.Value,
        Reason: row.Reason,
        EmployeeId: row.EmployeeId,
        EmployeeName: row.EmployeeName,
        OrderId: row.OrderId,
        OrderNumber: number,
        CustomerId: row.CustomerId,
        OpeningAdvanceId: row.OpeningAdvanceId?.Value);

    private static string Kind(OrderAdvance row) => (row.Kind == AdvanceKinds.Refund, row.ReversesId is not null) switch
    {
        (false, false) => PaymentKinds.Advance,
        (false, true) => PaymentKinds.AdvanceUndo,
        (true, false) => PaymentKinds.AdvanceRefund,
        (true, true) => PaymentKinds.AdvanceRefundUndo,
    };
}
