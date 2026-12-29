using System.Linq.Expressions;
using System.Runtime.CompilerServices;
using ErpCore.Modules.Sales.Contracts;
using ErpCore.Modules.Sales.Domain;
using ErpCore.SharedKernel;
using Microsoft.EntityFrameworkCore;

namespace ErpCore.Modules.Sales.Infrastructure;

/// <summary>
/// The <c>ISalesInvoiceQuery</c>: one invoice's balance for the payments module, and the posted document rows the reports aggregate
/// without reading the <c>sales</c> schema themselves (architecture rule 3).
/// </summary>
internal sealed class SalesInvoiceQuery(SalesDbContext db) : ISalesInvoiceQuery
{
    public async Task<InvoiceBalanceInfo?> GetAsync(Guid invoiceId, CancellationToken cancellationToken) =>
        (await GetManyAsync([invoiceId], cancellationToken)).SingleOrDefault();

    public async Task<IReadOnlyList<InvoiceBalanceInfo>> GetManyAsync(
        IReadOnlyCollection<Guid> invoiceIds,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(invoiceIds);
        if (invoiceIds.Count == 0)
        {
            return [];
        }

        var ids = invoiceIds.Select(id => new InvoiceId(id)).ToArray();
        var invoices = await db.Invoices.AsNoTracking()
            .Where(entity => ids.Contains(entity.Id) && entity.Kind == InvoiceKind.Invoice && entity.Status == InvoiceStatus.Posted)
            .ToListAsync(cancellationToken);
        if (invoices.Count == 0)
        {
            return [];
        }

        // One read, so each invoice's sum and latest date speak of the same notes.
        var corrected = ids.Select(id => (InvoiceId?)id).ToArray();
        var notes = (await db.Invoices.AsNoTracking()
                .Where(note => corrected.Contains(note.CorrectsInvoiceId)
                    && note.Kind == InvoiceKind.CreditNote
                    && note.Status == InvoiceStatus.Posted)
                .Select(note => new { note.CorrectsInvoiceId, note.GrossAmount, note.IssueDate })
                .ToListAsync(cancellationToken))
            .ToLookup(note => note.CorrectsInvoiceId!.Value);

        return [.. invoices.Select(invoice =>
        {
            var currency = new Currency(invoice.Currency);
            return new InvoiceBalanceInfo(
                invoice.Id.Value,
                invoice.Number!,
                invoice.CustomerId,
                new Money(invoice.GrossAmount, currency),
                new Money(notes[invoice.Id].Sum(note => note.GrossAmount), currency),
                notes[invoice.Id].Max(note => (DateOnly?)note.IssueDate),
                invoice.WarehouseId == Guid.Empty ? null : invoice.WarehouseId);
        })];
    }

    public async Task<IReadOnlyList<CustomerInvoiceInfo>> OfCustomerAsync(Guid customerId, CancellationToken cancellationToken)
    {
        var invoices = await db.Invoices.AsNoTracking()
            .Where(entity => entity.CustomerId == customerId && entity.Kind == InvoiceKind.Invoice && entity.Status == InvoiceStatus.Posted)
            .Select(entity => new { entity.Id, entity.Number, entity.IssueDate, entity.GrossAmount, entity.Currency, entity.WarehouseId })
            .ToListAsync(cancellationToken);
        if (invoices.Count == 0)
        {
            return [];
        }

        var corrected = invoices.Select(invoice => (InvoiceId?)invoice.Id).ToArray();
        var credited = (await db.Invoices.AsNoTracking()
                .Where(note => corrected.Contains(note.CorrectsInvoiceId)
                    && note.Kind == InvoiceKind.CreditNote
                    && note.Status == InvoiceStatus.Posted)
                .Select(note => new { note.CorrectsInvoiceId, note.GrossAmount })
                .ToListAsync(cancellationToken))
            .ToLookup(note => note.CorrectsInvoiceId!.Value, note => note.GrossAmount);

        return [.. invoices.Select(invoice =>
        {
            var currency = new Currency(invoice.Currency);
            return new CustomerInvoiceInfo(
                invoice.Id.Value,
                invoice.Number!,
                invoice.IssueDate,
                new Money(invoice.GrossAmount, currency),
                new Money(credited[invoice.Id].Sum(), currency),
                invoice.WarehouseId == Guid.Empty ? null : invoice.WarehouseId);
        })];
    }

    public async Task<IReadOnlyList<PostedDocumentInfo>> PostedAsync(
        DateOnly? from,
        DateOnly? until,
        CancellationToken cancellationToken)
    {
        // Plan I: bound a report read so a runaway query is cancelled, not left holding a connection.
        db.Database.SetCommandTimeout(TimeSpan.FromSeconds(60));
        var query = db.Invoices.AsNoTracking().Where(invoice => invoice.Status == InvoiceStatus.Posted);
        if (from is { } start)
        {
            query = query.Where(invoice => invoice.IssueDate >= start);
        }

        if (until is { } end)
        {
            query = query.Where(invoice => invoice.IssueDate <= end);
        }

        var documents = await query
            .OrderBy(invoice => invoice.IssueDate)
            .ThenBy(invoice => invoice.Id)
            .ToListAsync(cancellationToken);

        return [.. documents.Select(document => new PostedDocumentInfo(
            document.Id.Value,
            document.Kind == InvoiceKind.CreditNote ? SalesDocumentKinds.CreditNote : SalesDocumentKinds.Invoice,
            document.CorrectsInvoiceId?.Value,
            document.Number,
            document.CustomerId,
            document.IssueDate,
            document.DueDate,
            document.Currency,
            document.NetAmount,
            document.VatAmount,
            document.GrossAmount))];
    }

    public async Task<IReadOnlyList<PostedLineInfo>> PostedLinesAsync(
        DateOnly? from,
        DateOnly? until,
        IReadOnlyCollection<Guid>? warehouseIds,
        CancellationToken cancellationToken)
    {
        // Plan I: bound a report read so a runaway query is cancelled, not left holding a connection.
        db.Database.SetCommandTimeout(TimeSpan.FromSeconds(60));
        var query = from line in db.InvoiceLines.AsNoTracking()
                    join invoice in db.Invoices.AsNoTracking() on line.InvoiceId equals invoice.Id
                    join corrected in db.Invoices.AsNoTracking() on invoice.CorrectsInvoiceId equals (InvoiceId?)corrected.Id into originals
                    from original in originals.DefaultIfEmpty()
                    where invoice.Status == InvoiceStatus.Posted
                    select new
                    {
                        line,
                        invoice.Kind,
                        invoice.CreditKind,
                        invoice.CustomerId,
                        invoice.IssueDate,
                        InvoiceId = invoice.Id,
                        invoice.Currency,
                        invoice.WarehouseId,
                        invoice.SaleDate,
                        OriginalSaleDate = original == null ? (DateOnly?)null : original.SaleDate,
                    };

        if (from is { } start)
        {
            query = query.Where(row => row.IssueDate >= start);
        }

        if (until is { } end)
        {
            query = query.Where(row => row.IssueDate <= end);
        }

        if (warehouseIds is not null)
        {
            var shops = warehouseIds.ToArray();
            query = query.Where(row => shops.Contains(row.WarehouseId));
        }

        var rows = await query
            .OrderBy(row => row.IssueDate)
            .ThenBy(row => row.InvoiceId)
            .ThenBy(row => row.line.LineNo)
            .ToListAsync(cancellationToken);

        return [.. rows.Select(row => new PostedLineInfo(
            row.InvoiceId.Value,
            row.Kind == InvoiceKind.CreditNote ? SalesDocumentKinds.CreditNote : SalesDocumentKinds.Invoice,
            row.CustomerId,
            row.IssueDate,
            row.line.ProductId,
            row.line.ProductName,
            // A price change lowers the money of what was sold, not the amount sold; its line quantity is what was still on
            // the invoice, so a report summing sold or returned units reads zero for it.
            row.CreditKind == CreditKind.Price ? 0m : row.line.Quantity,
            row.line.VatRateCode,
            row.line.NetAmount,
            row.line.VatAmount,
            row.line.GrossAmount,
            row.Currency,
            row.line.UnitCode,
            row.WarehouseId == Guid.Empty ? null : row.WarehouseId,
            row.SaleDate,
            row.OriginalSaleDate,
            row.line.ProductKind))];
    }

    public async Task<IReadOnlyList<PostedTotalInfo>> PostedTotalsAsync(PostedTotalsQuery query, CancellationToken cancellationToken)
    {
        var lines = PostedRows(query.From, query.Until);
        if (query.CustomerId is { } customer)
        {
            lines = lines.Where(line => line.CustomerId == customer);
        }

        if (query.ProductId is { } product)
        {
            lines = lines.Where(line => line.ProductId == product);
        }

        if (query.WarehouseIds is { } warehouseIds)
        {
            var shops = warehouseIds.ToArray();
            lines = lines.Where(line => shops.Contains(line.WarehouseId));
        }

        switch (query.By)
        {
            case PostedTotalsBy.Customer:
                var customers = await AddUpAsync(
                    lines,
                    line => new { line.CustomerId, line.Currency, line.UnitCode, Counted = line.Quantity != 0m },
                    cancellationToken);
                return [.. customers.Select(sum => sum.ToTotal(
                    null, sum.Key.CustomerId, null, null, sum.Key.Currency, sum.Key.UnitCode, sum.Key.Counted))];

            case PostedTotalsBy.Product:
                var products = await AddUpAsync(
                    lines,
                    line => new { line.ProductId, line.ProductName, line.Currency, line.UnitCode, Counted = line.Quantity != 0m },
                    cancellationToken);
                var names = await LatestNamesAsync(
                    lines,
                    products.Select(sum => (sum.Key.ProductId, sum.Key.ProductName)).Distinct().ToLookup(row => row.ProductId, row => row.ProductName),
                    cancellationToken);
                return [.. products.Select(sum => sum.ToTotal(
                    null, null, sum.Key.ProductId, names[sum.Key.ProductId], sum.Key.Currency, sum.Key.UnitCode, sum.Key.Counted))];

            default:
                var months = await AddUpAsync(
                    lines,
                    line => new { line.IssueDate.Year, line.IssueDate.Month, line.Currency, line.UnitCode, Counted = line.Quantity != 0m },
                    cancellationToken);
                return [.. months.Select(sum => sum.ToTotal(
                    new DateOnly(sum.Key.Year, sum.Key.Month, 1), null, null, null, sum.Key.Currency, sum.Key.UnitCode, sum.Key.Counted))];
        }
    }

    public async Task<IReadOnlyList<PostedNetInfo>> PostedNetsAsync(DateOnly from, DateOnly until, CancellationToken cancellationToken)
    {
        var documents = await PostedRows(from, until)
            .GroupBy(line => new { line.InvoiceId, line.Currency })
            .Select(document => new
            {
                document.Key,
                Net = document.Sum(line => line.IsCredit ? -line.Net : line.Net),
                Valued = document.Count(line => line.Gross != 0m),
            })
            .ToListAsync(cancellationToken);
        return [.. documents.Select(document =>
            new PostedNetInfo(document.Key.InvoiceId.Value, document.Key.Currency, document.Net, document.Valued > 0))];
    }

    /// <summary>The posted lines of a period with the few fields the sums need; nothing is read until they are added up.</summary>
    private IQueryable<PostedRow> PostedRows(DateOnly from, DateOnly until)
    {
        // Plan I: bound a report read so a runaway query is cancelled, not left holding a connection.
        db.Database.SetCommandTimeout(TimeSpan.FromSeconds(60));
        return from line in db.InvoiceLines.AsNoTracking()
               join invoice in db.Invoices.AsNoTracking() on line.InvoiceId equals invoice.Id
               where invoice.Status == InvoiceStatus.Posted && invoice.IssueDate >= @from && invoice.IssueDate <= until
               select new PostedRow
               {
                   InvoiceId = invoice.Id,
                   IssueDate = invoice.IssueDate,
                   LineNo = line.LineNo,
                   IsCredit = invoice.Kind == InvoiceKind.CreditNote,
                   CustomerId = invoice.CustomerId,
                   WarehouseId = invoice.WarehouseId,
                   Currency = invoice.Currency,
                   ProductId = line.ProductId,
                   ProductName = line.ProductName,
                   UnitCode = line.UnitCode,
                   // As in PostedLinesAsync: a price change moves no goods.
                   Quantity = invoice.CreditKind == CreditKind.Price ? 0m : line.Quantity,
                   Net = line.NetAmount,
                   Vat = line.VatAmount,
                   Gross = line.GrossAmount,
               };
    }

    private static Task<List<Sum<TKey>>> AddUpAsync<TKey>(
        IQueryable<PostedRow> lines,
        Expression<Func<PostedRow, TKey>> key,
        CancellationToken cancellationToken) =>
        lines
            .GroupBy(key)
            .Select(group => new Sum<TKey>(
                group.Key,
                group.Sum(line => line.IsCredit ? -line.Quantity : line.Quantity),
                group.Sum(line => line.IsCredit ? -line.Net : line.Net),
                group.Sum(line => line.IsCredit ? -line.Vat : line.Vat),
                group.Sum(line => line.IsCredit ? -line.Gross : line.Gross),
                group.Count(line => line.Vat != 0m)))
            .ToListAsync(cancellationToken);

    /// <summary>The name of each product; one sold under several names is asked for again and takes the name on its latest line.</summary>
    private static async Task<Dictionary<Guid, string>> LatestNamesAsync(
        IQueryable<PostedRow> lines,
        ILookup<Guid, string> names,
        CancellationToken cancellationToken)
    {
        var latest = names.ToDictionary(product => product.Key, product => product.First());
        var renamed = names.Where(product => product.Skip(1).Any()).Select(product => product.Key).ToArray();
        if (renamed.Length == 0)
        {
            return latest;
        }

        var found = await lines
            .Where(line => renamed.Contains(line.ProductId))
            .GroupBy(line => line.ProductId)
            .Select(product => product
                .OrderByDescending(line => line.IssueDate)
                .ThenByDescending(line => line.InvoiceId)
                .ThenByDescending(line => line.LineNo)
                .Select(line => new { line.ProductId, line.ProductName })
                .First())
            .ToListAsync(cancellationToken);
        foreach (var product in found)
        {
            latest[product.ProductId] = product.ProductName;
        }

        return latest;
    }

    public async Task<IReadOnlyList<MonthlyNet>> NetByMonthAsync(DateOnly from, DateOnly until, CancellationToken cancellationToken)
    {
        db.Database.SetCommandTimeout(TimeSpan.FromSeconds(60));

        // The lines are added up, not the documents' own totals: the sales report adds up lines, and the two must agree.
        var months = await (
            from line in db.InvoiceLines.AsNoTracking()
            join invoice in db.Invoices.AsNoTracking() on line.InvoiceId equals invoice.Id
            where invoice.Status == InvoiceStatus.Posted && invoice.IssueDate >= @from && invoice.IssueDate <= until
            group new { invoice.Kind, line.NetAmount } by new { invoice.IssueDate.Year, invoice.IssueDate.Month, invoice.Currency } into month
            select new
            {
                month.Key,
                Net = month.Sum(row => row.Kind == InvoiceKind.CreditNote ? -row.NetAmount : row.NetAmount),
            })
            .ToListAsync(cancellationToken);

        return [.. months.Select(month => new MonthlyNet(new DateOnly(month.Key.Year, month.Key.Month, 1), month.Key.Currency, month.Net))];
    }

    public async IAsyncEnumerable<InvoiceDebtInfo> DebtsAsync(
        DateOnly until,
        [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        db.Database.SetCommandTimeout(TimeSpan.FromSeconds(60));

        // One read, so an invoice and its credit notes are of one moment.
        await foreach (var document in db.Invoices.AsNoTracking()
            .Where(invoice => invoice.Status == InvoiceStatus.Posted && invoice.IssueDate <= until)
            .Select(document => new
            {
                document.Id,
                document.Kind,
                document.CorrectsInvoiceId,
                document.CustomerId,
                Due = document.DueDate ?? document.IssueDate,
                document.Currency,
                document.GrossAmount,
            })
            .AsAsyncEnumerable()
            .WithCancellation(cancellationToken))
        {
            if (document.Kind == InvoiceKind.Invoice)
            {
                yield return new InvoiceDebtInfo(
                    document.Id.Value, document.Id.Value, document.CustomerId, document.Due, document.Currency, document.GrossAmount);
            }
            else if (document.CorrectsInvoiceId is { } corrected)
            {
                yield return new InvoiceDebtInfo(
                    document.Id.Value, corrected.Value, document.CustomerId, null, document.Currency, -document.GrossAmount);
            }
        }
    }

    public async Task<IReadOnlySet<Guid>> InWarehousesAsync(
        IReadOnlyCollection<Guid> invoiceIds,
        IReadOnlyCollection<Guid> warehouseIds,
        CancellationToken cancellationToken)
    {
        if (invoiceIds.Count == 0 || warehouseIds.Count == 0)
        {
            return new HashSet<Guid>();
        }

        var ids = invoiceIds.Select(id => new InvoiceId(id)).ToArray();
        var shops = warehouseIds.ToArray();
        var found = await db.Invoices.AsNoTracking()
            .Where(invoice => ids.Contains(invoice.Id) && shops.Contains(invoice.WarehouseId))
            .Select(invoice => invoice.Id)
            .ToListAsync(cancellationToken);
        return found.Select(id => id.Value).ToHashSet();
    }

    private sealed class PostedRow
    {
        public InvoiceId InvoiceId { get; init; }

        public DateOnly IssueDate { get; init; }

        public int LineNo { get; init; }

        public bool IsCredit { get; init; }

        public Guid CustomerId { get; init; }

        public Guid WarehouseId { get; init; }

        public required string Currency { get; init; }

        public Guid ProductId { get; init; }

        public required string ProductName { get; init; }

        public required string UnitCode { get; init; }

        public decimal Quantity { get; init; }

        public decimal Net { get; init; }

        public decimal Vat { get; init; }

        public decimal Gross { get; init; }
    }

    private sealed record Sum<TKey>(TKey Key, decimal Quantity, decimal Net, decimal Vat, decimal Gross, int WithVat)
    {
        public PostedTotalInfo ToTotal(
            DateOnly? month, Guid? customerId, Guid? productId, string? productName, string currency, string unitCode, bool counted) =>
            new(month, customerId, productId, productName, currency, unitCode, counted, Quantity, Net, Vat, Gross, WithVat > 0);
    }
}
