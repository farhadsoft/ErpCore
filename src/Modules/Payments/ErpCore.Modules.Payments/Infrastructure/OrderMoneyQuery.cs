using ErpCore.Modules.Payments.Contracts;
using Microsoft.EntityFrameworkCore;

namespace ErpCore.Modules.Payments.Infrastructure;

/// <summary>
/// The one place that adds up an order's advance rows, for the advance routes and for Sales. It reads only the
/// <c>payments</c> schema and never asks Sales back.
/// </summary>
internal sealed class OrderMoneyQuery(PaymentsDbContext db) : IOrderMoneyQuery
{
    public async Task<OrderMoneyState> GetAsync(Guid orderId, CancellationToken cancellationToken)
    {
        var money = await SumAsync(orderId, cancellationToken);
        return new OrderMoneyState(money.Recorded, money.Held > 0m, money.NetReceived > 0m);
    }

    public async Task<decimal> NetReceivedAsync(Guid orderId, CancellationToken cancellationToken) =>
        (await SumAsync(orderId, cancellationToken)).NetReceived;

    public async Task<OrderMoneyAmounts> AmountsAsync(
        IReadOnlyCollection<Guid> orderIds,
        IReadOnlyCollection<Guid> invoiceIds,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(orderIds);
        ArgumentNullException.ThrowIfNull(invoiceIds);
        Guid[] orders = [.. orderIds];
        Guid[] invoices = [.. invoiceIds];

        var advances = await db.OrderAdvances.AsNoTracking()
            .Where(row => row.OrderId != null && orders.Contains(row.OrderId.Value))
            .GroupBy(row => new { OrderId = row.OrderId!.Value, row.Kind })
            .Select(group => new { group.Key.OrderId, group.Key.Kind, Amount = group.Sum(row => row.Amount) })
            .ToListAsync(cancellationToken);
        var applied = await db.AdvanceApplications.AsNoTracking()
            .Where(row => row.OrderId != null && orders.Contains(row.OrderId.Value))
            .GroupBy(row => new { OrderId = row.OrderId!.Value, row.InvoiceId })
            .Select(group => new { group.Key.OrderId, group.Key.InvoiceId, Amount = group.Sum(row => row.Amount) })
            .ToListAsync(cancellationToken);

        // An old advance pays an invoice of the order without being the order's money.
        var opening = await db.AdvanceApplications.AsNoTracking()
            .Where(row => row.OpeningAdvanceId != null && invoices.Contains(row.InvoiceId))
            .GroupBy(row => row.InvoiceId)
            .Select(group => new { InvoiceId = group.Key, Amount = group.Sum(row => row.Amount) })
            .ToListAsync(cancellationToken);
        var payments = await db.Payments.AsNoTracking()
            .Where(payment => payment.InvoiceId != null && invoices.Contains(payment.InvoiceId.Value))
            .GroupBy(payment => payment.InvoiceId!.Value)
            .Select(group => new { InvoiceId = group.Key, Amount = group.Sum(payment => payment.Amount) })
            .ToListAsync(cancellationToken);
        var refunds = await db.Refunds.AsNoTracking()
            .Where(refund => invoices.Contains(refund.InvoiceId))
            .GroupBy(refund => refund.InvoiceId)
            .Select(group => new { InvoiceId = group.Key, Amount = group.Sum(refund => refund.Amount) })
            .ToListAsync(cancellationToken);

        var held = advances
            .Select(row => (row.OrderId, Amount: row.Kind == AdvanceKinds.Refund ? -row.Amount : row.Amount))
            .Concat(applied.Select(row => (row.OrderId, Amount: -row.Amount)))
            .GroupBy(row => row.OrderId)
            .ToDictionary(group => group.Key, group => group.Sum(row => row.Amount));
        var paid = payments
            .Select(row => (row.InvoiceId, row.Amount))
            .Concat(applied.Select(row => (row.InvoiceId, row.Amount)))
            .Concat(opening.Select(row => (row.InvoiceId, row.Amount)))
            .Concat(refunds.Select(row => (row.InvoiceId, Amount: -row.Amount)))
            .GroupBy(row => row.InvoiceId)
            .ToDictionary(group => group.Key, group => group.Sum(row => row.Amount));
        return new OrderMoneyAmounts(held, paid);
    }

    /// <summary>The order's money now. An undo row is negative, so an undone pair adds up to nothing.</summary>
    public async Task<OrderMoney> SumAsync(Guid orderId, CancellationToken cancellationToken)
    {
        var kinds = await db.OrderAdvances.AsNoTracking()
            .Where(row => row.OrderId == orderId)
            .GroupBy(row => row.Kind)
            .Select(group => new { Kind = group.Key, Amount = group.Sum(row => row.Amount) })
            .ToListAsync(cancellationToken);
        var applied = await db.AdvanceApplications.AsNoTracking()
            .Where(row => row.OrderId == orderId)
            .SumAsync(row => row.Amount, cancellationToken);
        return new OrderMoney(
            kinds.Count > 0,
            kinds.Sum(kind => kind.Kind == AdvanceKinds.Refund ? -kind.Amount : kind.Amount),
            applied);
    }

    /// <summary>
    /// The cash that may still be given back on the order: taken in cash, less given back in cash on the order and on its invoices. The order
    /// and its invoices share one amount, so the same note never leaves the till twice (decision 159). An undo row carries the opposite
    /// amount, so an undone pair adds up to nothing.
    /// </summary>
    public async Task<decimal> CashAsync(Guid orderId, CancellationToken cancellationToken)
    {
        var onOrder = await db.OrderAdvances.AsNoTracking()
            .Where(row => row.OrderId == orderId && row.Method == PaymentMethods.Cash)
            .SumAsync(row => row.Kind == AdvanceKinds.Refund ? -row.Amount : row.Amount, cancellationToken);
        return onOrder - await InvoiceCash.OfOrderGivenBackAsync(db, orderId, except: null, cancellationToken);
    }
}

/// <summary><paramref name="NetReceived"/> is what was taken less what was given back; <paramref name="Applied"/> is what invoices used of it.</summary>
internal sealed record OrderMoney(bool Recorded, decimal NetReceived, decimal Applied)
{
    /// <summary>What can still be given back or used.</summary>
    public decimal Held => NetReceived - Applied;
}
