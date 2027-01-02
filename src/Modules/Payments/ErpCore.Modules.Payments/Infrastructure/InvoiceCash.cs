using ErpCore.Modules.Payments.Contracts;
using ErpCore.Modules.Sales.Contracts;
using ErpCore.SharedKernel;
using Microsoft.EntityFrameworkCore;

namespace ErpCore.Modules.Payments.Infrastructure;

/// <summary>
/// The cash that may still be given back on an invoice by a member who may not undo payments (decision 159): the cash taken on it, less
/// the cash already given back on it. An undo row carries the method and the opposite amount, so an undone pair adds up to nothing.
/// <para>
/// Cash taken on an invoice is the cash paid on it and the cash of its customer order that it used. Money an invoice used has no method,
/// so the order keeps the cash first: an invoice holds only the order's cash that cannot still be held on the order, and only what no
/// other invoice of the order has given back. The same note is then never given back twice. Of an old advance nobody knows how it was
/// paid, so what an invoice used of one counts as no cash.
/// </para>
/// </summary>
internal static class InvoiceCash
{
    /// <summary>
    /// Takes the lock of each order whose money the invoice used, and names them. Before the invoice's own lock, as everywhere, and
    /// before any amount is read: giving money back on the order or on its other invoices waits, and so does an undo of cash paid on one.
    /// </summary>
    public static async Task<IReadOnlyList<Guid>> LockOrdersAsync(PaymentsDbContext db, Guid invoiceId, CancellationToken cancellationToken)
    {
        // Posting writes the use of an order's money with the invoice, so a posted invoice never gains an order later. A use of an old
        // advance can come later and has no order: the invoice's own lock guards it.
        var orders = await db.AdvanceApplications.AsNoTracking()
            .Where(row => row.InvoiceId == invoiceId && row.OrderId != null)
            .Select(row => row.OrderId!.Value)
            .Distinct()
            .ToListAsync(cancellationToken);
        foreach (var order in orders.Order())
        {
            await db.Database.ExecuteSqlAsync($"SELECT pg_advisory_xact_lock(hashtext({OrderLock.Key(order)}))", cancellationToken);
        }

        return orders;
    }

    /// <summary>
    /// The refusal of more cash than is left of the cash taken. <paramref name="left"/> is null for a member who may not read payments:
    /// the sentence then names no sum.
    /// </summary>
    public static Error AboveTaken(string document, decimal? left, string currency)
    {
        const string otherwise = "Give the rest back the way it was paid, or ask someone who may undo payments.";
        var most = left is { } value ? DecimalText.Amount(Math.Max(0m, value)) : null;
        var message = (most, left) switch
        {
            (null, _) => $"More cash was to be given back than is left of the cash taken on this {document}. {otherwise}",
            (_, <= 0m) => $"None of the cash taken on this {document} is left to give back. {otherwise}",
            _ => $"At most {most} {currency} of the cash taken on this {document} can still be given back in cash. {otherwise}",
        };

        return new Error(
            "payments.cash_above_taken",
            message,
            new Dictionary<string, IReadOnlyList<string>> { ["/amount"] = [message] },
            most is null ? null : new Dictionary<string, object?> { ["most"] = most, ["currency"] = currency });
    }

    /// <summary>Below zero when somebody who may undo payments gave back more cash than was taken.</summary>
    public static async Task<decimal> LeftAsync(
        PaymentsDbContext db, Guid invoiceId, IReadOnlyList<Guid> orders, CancellationToken cancellationToken)
    {
        var left = await PaidLessGivenBackAsync(db, invoiceId, cancellationToken);
        foreach (var order in orders)
        {
            left += await FromOrderAsync(db, order, invoiceId, cancellationToken);
        }

        return left;
    }

    /// <summary>The cash of the order that is inside this invoice and no other invoice of it has given back.</summary>
    private static async Task<decimal> FromOrderAsync(PaymentsDbContext db, Guid order, Guid invoiceId, CancellationToken cancellationToken)
    {
        var used = await db.AdvanceApplications.AsNoTracking()
            .Where(row => row.OrderId == order && row.InvoiceId == invoiceId)
            .SumAsync(row => row.Amount, cancellationToken);
        var taken = await db.OrderAdvances.AsNoTracking()
            .Where(row => row.OrderId == order && row.Method == PaymentMethods.Cash)
            .SumAsync(row => row.Kind == AdvanceKinds.Refund ? -row.Amount : row.Amount, cancellationToken);
        var held = (await new OrderMoneyQuery(db).SumAsync(order, cancellationToken)).Held;

        // What the order cannot hold any more went into its invoices.
        var inInvoices = Math.Max(0m, taken - held);
        inInvoices -= await OfOrderGivenBackAsync(db, order, invoiceId, cancellationToken);

        return Math.Clamp(inInvoices, 0m, Math.Max(0m, used));
    }

    /// <summary>
    /// The order's cash that its invoices have given back. An invoice gives back the cash paid on it first; only what is above that was the
    /// order's. The one place of this rule, for the order's side and the invoice's side; <paramref name="except"/> leaves one invoice out.
    /// </summary>
    public static async Task<decimal> OfOrderGivenBackAsync(
        PaymentsDbContext db, Guid orderId, Guid? except, CancellationToken cancellationToken)
    {
        var invoices = db.AdvanceApplications.AsNoTracking()
            .Where(row => row.OrderId == orderId && (except == null || row.InvoiceId != except))
            .Select(row => row.InvoiceId);
        var paid = await db.Payments.AsNoTracking()
            .Where(row => row.Method == PaymentMethods.Cash && row.InvoiceId != null && invoices.Contains(row.InvoiceId.Value))
            .GroupBy(row => row.InvoiceId!.Value)
            .Select(group => new { Invoice = group.Key, Amount = group.Sum(row => row.Amount) })
            .ToDictionaryAsync(row => row.Invoice, row => row.Amount, cancellationToken);
        var givenBack = await db.Refunds.AsNoTracking()
            .Where(row => row.Method == PaymentMethods.Cash && invoices.Contains(row.InvoiceId))
            .GroupBy(row => row.InvoiceId)
            .Select(group => new { Invoice = group.Key, Amount = group.Sum(row => row.Amount) })
            .ToListAsync(cancellationToken);
        return givenBack.Sum(row => Math.Max(0m, row.Amount - paid.GetValueOrDefault(row.Invoice)));
    }

    /// <summary>The cash paid on the invoice itself less the cash given back on it.</summary>
    private static async Task<decimal> PaidLessGivenBackAsync(PaymentsDbContext db, Guid invoiceId, CancellationToken cancellationToken)
    {
        var paid = await db.Payments.AsNoTracking()
            .Where(row => row.InvoiceId == invoiceId && row.Method == PaymentMethods.Cash)
            .SumAsync(row => row.Amount, cancellationToken);
        var givenBack = await db.Refunds.AsNoTracking()
            .Where(row => row.InvoiceId == invoiceId && row.Method == PaymentMethods.Cash)
            .SumAsync(row => row.Amount, cancellationToken);
        return paid - givenBack;
    }
}
