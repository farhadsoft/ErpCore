using System.Data.Common;
using System.Globalization;
using System.Text.Json;
using ErpCore.Infrastructure.Authorization;
using ErpCore.Infrastructure.Idempotency;
using ErpCore.Infrastructure.Records;
using ErpCore.Infrastructure.Tenancy;
using ErpCore.Modules.Catalog.Contracts;
using ErpCore.Modules.Identity.Contracts;
using ErpCore.Modules.Inventory.Contracts;
using ErpCore.Modules.Numbering.Contracts;
using ErpCore.Modules.Parties.Contracts;
using ErpCore.Modules.Sales.Application;
using ErpCore.Modules.Sales.Contracts;
using ErpCore.Modules.Sales.Domain;
using ErpCore.SharedKernel;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Wolverine.EntityFrameworkCore;

namespace ErpCore.Modules.Sales.Infrastructure;

/// <summary>
/// The sales documents. A draft is a header and its lines, priced by <see cref="VatCalculator"/> on every edit. Posting is one
/// transaction: the header is locked, the totals are recomputed with the policy of the issue date, the number comes from
/// <c>Numbering</c> on this same transaction, the goods leave (or return to) stock through <c>IStockService</c> on the caller's
/// transaction, and the events -- the invoice's and each movement's -- go through the outbox in it. Any refusal rolls all of that
/// back, so a refused posting leaves no number, no movement and no event behind.
/// </summary>
internal sealed class SalesService(
    SalesDbContext db,
    ITenantContext tenant,
    IClock clock,
    IPartyQuery parties,
    IEmployeeDirectory employees,
    IProductQuery products,
    IPriceListQuery priceLists,
    IVatPolicyQuery vatPolicies,
    ITenantProfileQuery profiles,
    IClosingDateLock closingDate,
    IStockService stock,
    IStockQuery stockBalances,
    IWarehouseQuery warehouses,
    ReservationQuery reservations,
    INumberSeriesService numbers,
    IDbContextOutbox<SalesDbContext> outbox,
    IIdempotencyRecorder idempotency,
    IVatStatusReader vatStatuses,
    IDataScope dataScope) : ISalesService
{
    private static readonly Error TenantRequired = new("sales.tenant_required", "Sales documents live inside a company.");

    private static readonly Error ActorRequired = new(
        "sales.actor_required",
        "Posting a sales document needs the user who posts it; the event carries that user to the ledger.");

    /// <summary>A draft change that named an older version: another writer committed first, so nothing is overwritten.</summary>
    private static readonly Error Stale = new("sales.stale_version", "The document changed since it was read; reload it and try again.");

    /// <summary>A write that lost to a concurrent command holding the same rows: refused cleanly, retried by the caller.</summary>
    private static readonly Error ContendedWrite = new(
        "sales.write_contended",
        "Another command changed this document at the same time; reload it and try again.");

    /// <summary>A draft someone marked for deletion: it is neither posted nor invoiced until it is unmarked.</summary>
    private static readonly Error Marked = new(
        "sales.document_marked",
        "The document is marked for deletion; unmark it first.");

    /// <summary>The stable answer to a second conversion, whoever lost the race to the order row.</summary>
    private static readonly Error AlreadyInvoiced = new("sales.order_already_invoiced", "The order is already invoiced.");

    private static readonly Error VatStatusChanged = new(
        "sales.vat_status_changed",
        "VAT status changed, open and save the document.");

    /// <summary>The code and prefix of the customer order series: <c>SF/2026/0001</c>.</summary>
    private const string OrderSeries = "SF";

    private static readonly Error OrderYearInvalid = new(
        "numbering.year_invalid",
        "An order date is between the years 2000 and 9999.",
        new Dictionary<string, IReadOnlyList<string>> { ["/orderDate"] = ["An order date is between the years 2000 and 9999."] });

    private static readonly Error CommentTooLong = new(
        "sales.comment_invalid",
        "The comment is at most 1000 characters.",
        new Dictionary<string, IReadOnlyList<string>> { ["/comment"] = ["The comment is at most 1000 characters."] });

    public async Task<Result<IReadOnlyList<OrderView>>> ListOrdersAsync(OrderFilter filter, CancellationToken cancellationToken)
    {
        if (SearchInvalid(filter.Query))
        {
            return Result.Failure<IReadOnlyList<OrderView>>(QueryInvalid);
        }

        var take = Math.Clamp(filter.Limit, 1, filter.MaxLimit);
        var query = db.Orders.AsNoTracking();

        // Before the customer search, the cursor and the page limit: a limited member counts only their shops' orders.
        var scope = await dataScope.GetAsync(cancellationToken);
        if (scope.IsRestricted)
        {
            var shops = scope.WarehouseIds.ToArray();
            query = query.Where(order => order.WarehouseId != null && shops.Contains(order.WarehouseId.Value));
        }

        switch (filter.Status)
        {
            case null:
                break;
            case "draft":
                query = query.Where(order => order.Status == SalesOrderStatus.Draft && !order.DeletionMarked);
                break;
            case "invoiced":
                query = query.Where(order => order.Status == SalesOrderStatus.Invoiced);
                break;
            case "marked":
                query = query.Where(order => order.DeletionMarked);
                break;
            default:
                return Result.Failure<IReadOnlyList<OrderView>>(
                    new Error("sales.status_invalid", "An order status is 'draft', 'invoiced' or 'marked'."));
        }

        if (filter.From is { } from)
        {
            query = query.Where(order => order.OrderDate >= from);
        }

        if (filter.To is { } to)
        {
            query = query.Where(order => order.OrderDate <= to);
        }

        if (filter.CustomerId is { } customer)
        {
            query = query.Where(order => order.CustomerId == customer);
        }

        if (Search(filter.Query) is { } text)
        {
            var known = await query.Select(order => order.CustomerId).Distinct().ToListAsync(cancellationToken);
            var matching = await CustomersNamedAsync(known, text, cancellationToken);
            var pattern = LikePattern.ContainsFolded(text);
            query = query.Where(order => matching.Contains(order.CustomerId) || EF.Functions.ILike(order.Number, pattern, "\\"));
        }

        // Newest first: the ids are version-7 GUIDs, so the id order is the creation order, and the cursor is the last id of a page.
        if (filter.Cursor is { } before)
        {
            query = query.Where(order => order.Id < new SalesOrderId(before));
        }

        var orders = await query.OrderByDescending(order => order.Id).Take(take).ToListAsync(cancellationToken);
        var lines = await LinesOfAsync([.. orders.Select(order => order.Id)], cancellationToken);
        var names = await parties.GetNamesAsync([.. orders.Select(order => order.CustomerId).Distinct()], cancellationToken);
        var listNames = await PriceListNamesAsync(orders.Select(order => order.PriceListId), cancellationToken);
        var invoiceNumbers = await InvoiceNumbersAsync(orders.Select(order => order.InvoiceId), cancellationToken);
        return Result.Success<IReadOnlyList<OrderView>>([.. orders.Select(order =>
            OrderViewOf(order, lines) with
            {
                CustomerName = names.GetValueOrDefault(order.CustomerId),
                PriceListName = NameOf(listNames, order.PriceListId),
                InvoiceNumber = order.InvoiceId is { } made ? invoiceNumbers.GetValueOrDefault(made.Value) : null,
            })]);
    }

    /// <summary>The trimmed search text, or null when there is nothing to search for.</summary>
    private static string? Search(string? query) => string.IsNullOrWhiteSpace(query) ? null : query.Trim();

    private static readonly Error QueryInvalid = new("sales.query_invalid", "The search text cannot hold control characters.");

    /// <summary>PostgreSQL text cannot hold U+0000, and no control character belongs in a search box (as in the global search).</summary>
    private static bool SearchInvalid(string? query) => query is not null && query.Any(char.IsControl);

    /// <summary>
    /// The customers among <paramref name="candidates"/> whose current name contains <paramref name="text"/>, case-insensitively. Names
    /// live in Parties, so they are read for the customers this company's documents name and matched here; no other module's table is
    /// queried.
    /// </summary>
    private async Task<List<Guid>> CustomersNamedAsync(List<Guid> candidates, string text, CancellationToken cancellationToken)
    {
        if (candidates.Count == 0)
        {
            return [];
        }

        // The Azerbaijani ı and İ fold to i first, as the record lists do; I and i are then one by ignoring case.
        var names = await parties.GetNamesAsync(candidates, cancellationToken);
        var needle = LikePattern.Fold(text);
        return [.. names.Where(pair => LikePattern.Fold(pair.Value).Contains(needle, StringComparison.OrdinalIgnoreCase)).Select(pair => pair.Key)];
    }

    public async Task<Result<OrderView>> GetOrderAsync(Guid id, CancellationToken cancellationToken)
    {
        var order = await db.Orders.AsNoTracking().FirstOrDefaultAsync(entity => entity.Id == new SalesOrderId(id), cancellationToken);
        if (order is null || !await dataScope.SeesAsync(order.WarehouseId, cancellationToken))
        {
            return Result.Failure<OrderView>(OrderNotFound(id));
        }

        var lines = await LinesOfAsync([order.Id], cancellationToken);
        return Result.Success(await NamedAsync(OrderViewOf(order, lines), cancellationToken));
    }

    public async Task<Result<OrderView>> CreateOrderAsync(OrderInput input, CancellationToken cancellationToken)
    {
        if (tenant.Current is not { } tenantId)
        {
            return Result.Failure<OrderView>(TenantRequired);
        }

        if (!await dataScope.SeesAsync(input.WarehouseId, cancellationToken))
        {
            return Result.Failure<OrderView>(SalesScope.OutOfScope);
        }

        if (await CustomerAsync(input.CustomerId, cancellationToken) is { } invalid)
        {
            return Result.Failure<OrderView>(invalid);
        }

        if (OrderLinesError(input.Lines) is { } unreadable)
        {
            return Result.Failure<OrderView>(unreadable);
        }

        if (await OrderProductsAsync(input.Lines!, cancellationToken) is { } unusable)
        {
            return Result.Failure<OrderView>(unusable);
        }

        if (await OrderWarehouseAsync(input.WarehouseId, cancellationToken) is { } unknown)
        {
            return Result.Failure<OrderView>(unknown);
        }

        if (await PriceListAsync(input.PriceListId, cancellationToken) is { } unlisted)
        {
            return Result.Failure<OrderView>(unlisted);
        }

        if (!DocumentComment.IsValid(input.Comment))
        {
            return Result.Failure<OrderView>(CommentTooLong);
        }

        // The creator comes from the session, never from the request.
        var order = SalesOrder.Create(
            tenantId,
            input.CustomerId,
            input.OrderDate,
            clock.UtcNow,
            input.WarehouseId,
            input.Comment,
            tenant.UserId,
            input.PriceListId);
        if (order.IsFailure)
        {
            return Result.Failure<OrderView>(order.Error!);
        }

        await db.Orders.AddAsync(order.Value, cancellationToken);
        var created = input.Lines!.Select(line => (line.ProductId, line.UnitPrice)).ToList();
        var rows = DraftRows(order.Value, input.Lines!, await MarksAsync(input.PriceListId, input.OrderDate, created, [], cancellationToken));
        await db.OrderLines.AddRangeAsync(rows, cancellationToken);
        var view = await NamedAsync(OrderViewOf(order.Value, rows), cancellationToken);

        // The number is taken last and on the transaction that saves the order: a refused or failed save gives it back, and the
        // series row, which every new order of the company and year waits for, is held only for the save itself.
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        var number = await NextOrderNumberAsync(input.OrderDate.Year, transaction.GetDbTransaction(), cancellationToken);
        if (number.IsFailure)
        {
            return Result.Failure<OrderView>(number.Error!);
        }

        order.Value.AssignNumber(number.Value);
        view = view with { Number = number.Value };
        await idempotency.RecordAsync(db, view);
        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return Result.Success(view);
    }

    public async Task<Result<OrderView>> UpdateOrderAsync(Guid id, OrderInput input, CancellationToken cancellationToken)
    {
        // The header is locked before the lines change, inside this command's transaction, the same order a posting takes them:
        // the two commands queue for the row instead of deadlocking over header and lines in opposite orders.
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        var order = await db.Orders
            .FromSql($"SELECT * FROM sales.orders WHERE id = {id} FOR UPDATE")
            .SingleOrDefaultAsync(cancellationToken);
        if (order is null || !await dataScope.SeesAsync(order.WarehouseId, cancellationToken))
        {
            return Result.Failure<OrderView>(OrderNotFound(id));
        }

        // Both ends of the change: the order is one of the member's, and so is the shop it is left in.
        if (!await dataScope.SeesAsync(input.WarehouseId, cancellationToken))
        {
            return Result.Failure<OrderView>(SalesScope.OutOfScope);
        }

        if (await CustomerAsync(input.CustomerId, cancellationToken) is { } invalid)
        {
            return Result.Failure<OrderView>(invalid);
        }

        if (input.Version is not { } version || version != order.Version)
        {
            return Result.Failure<OrderView>(Stale);
        }

        if (OrderLinesError(input.Lines) is { } unreadable)
        {
            return Result.Failure<OrderView>(unreadable);
        }

        if (await OrderProductsAsync(input.Lines ?? [], cancellationToken) is { } unusable)
        {
            return Result.Failure<OrderView>(unusable);
        }

        if (await OrderWarehouseAsync(input.WarehouseId, cancellationToken) is { } unknown)
        {
            return Result.Failure<OrderView>(unknown);
        }

        if (await PriceListAsync(input.PriceListId, cancellationToken) is { } unlisted)
        {
            return Result.Failure<OrderView>(unlisted);
        }

        if (!DocumentComment.IsValid(input.Comment))
        {
            return Result.Failure<OrderView>(CommentTooLong);
        }

        var previousList = order.PriceListId;
        var changed = order.SetCustomer(input.CustomerId, input.OrderDate, input.WarehouseId, input.Comment, input.PriceListId);
        if (changed.IsFailure)
        {
            return Result.Failure<OrderView>(changed.Error!);
        }

        // The old lines go before the new ones in their own statement: (order_id, line_no) is unique, so an insert that ran first
        // would collide with the row it replaces. Both statements share the transaction opened above.
        try
        {
            var existing = await db.OrderLines.Where(line => line.OrderId == order.Id).ToListAsync(cancellationToken);

            // The old lines are read before they go: a kept line keeps its mark (GH #775).
            var prior = previousList == input.PriceListId
                ? existing.Select(line => (line.ProductId, line.UnitPrice, line.PriceDocumentId)).ToList()
                : [];
            var updated = (input.Lines ?? []).Select(line => (line.ProductId, line.UnitPrice)).ToList();
            var marks = await MarksAsync(input.PriceListId, input.OrderDate, updated, prior, cancellationToken);
            db.OrderLines.RemoveRange(existing);
            await db.SaveChangesAsync(cancellationToken);

            var rows = DraftRows(order, input.Lines ?? [], marks);
            await db.OrderLines.AddRangeAsync(rows, cancellationToken);
            await db.SaveChangesAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);
            return Result.Success(await NamedAsync(OrderViewOf(order, rows), cancellationToken));
        }
        catch (DbUpdateConcurrencyException)
        {
            // The version check above raced another writer: the row changed between the read and this save.
            db.ChangeTracker.Clear();
            return Result.Failure<OrderView>(Stale);
        }
        catch (InvalidOperationException exception) when (Contended(exception))
        {
            // The other command held the rows this save needed: the draft edit is refused whole, and the caller retries.
            db.ChangeTracker.Clear();
            return Result.Failure<OrderView>(Stale);
        }
        catch (DbUpdateException exception) when (Contended(exception) || LineClash(exception))
        {
            // The other writer replaced the lines first, or the two commands deadlocked: the caller reloads and retries.
            db.ChangeTracker.Clear();
            return Result.Failure<OrderView>(Stale);
        }
    }

    public async Task<Result> DeleteOrderAsync(Guid id, CancellationToken cancellationToken)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        var order = await db.Orders.FirstOrDefaultAsync(entity => entity.Id == new SalesOrderId(id), cancellationToken);
        if (order is null || !await dataScope.SeesAsync(order.WarehouseId, cancellationToken))
        {
            return Result.Failure(OrderNotFound(id));
        }

        if (!order.IsDraft)
        {
            return Result.Failure(new Error("sales.order_invoiced", "An invoiced order is not deleted."));
        }

        // An order numbered by the upgrade may be deleted before its year has a counter. The counter is made first, past this order's
        // number, so the number is never given again. The one expected failure is left unread: a year the series does not take (an
        // old order from before 2000) gets no counter, and no new order can take a number of that year either.
        var year = OrderNumberYear(order.Number);
        await EnsureOrderSeriesAsync(year, transaction.GetDbTransaction(), cancellationToken);

        db.OrderLines.RemoveRange(await db.OrderLines.Where(line => line.OrderId == order.Id).ToListAsync(cancellationToken));
        db.Orders.Remove(order);
        try
        {
            await db.SaveChangesAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);
        }
        catch (DbUpdateConcurrencyException)
        {
            // Another writer changed or converted the order between the read and this delete.
            db.ChangeTracker.Clear();
            return Result.Failure(Stale);
        }

        return Result.Success();
    }

    public async Task<Result<InvoiceView>> InvoiceOrderAsync(Guid id, InvoiceOrderInput input, CancellationToken cancellationToken)
    {
        // One conversion at a time per order: the row lock is held to the commit, so a second caller waits here and then reads the
        // status the first one wrote. The invoice, its lines, the link and their audit rows share this transaction, so a failure at
        // any step leaves no draft behind. The company row is locked before the order's, as in every command that writes a dated
        // document; CreateInvoiceAsync reads the closing date again on this transaction.
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        _ = await closingDate.LockAsync(transaction.GetDbTransaction(), cancellationToken);

        var order = await db.Orders
            .FromSql($"SELECT * FROM sales.orders WHERE id = {id} FOR UPDATE")
            .SingleOrDefaultAsync(cancellationToken);
        if (order is null || !await dataScope.SeesAsync(order.WarehouseId, cancellationToken))
        {
            return Result.Failure<InvoiceView>(OrderNotFound(id));
        }

        if (!order.IsDraft)
        {
            return Result.Failure<InvoiceView>(AlreadyInvoiced);
        }

        if (order.DeletionMarked)
        {
            return Result.Failure<InvoiceView>(Marked);
        }

        // Compared under the row lock: an order changed elsewhere since the caller read it is not invoiced unseen (decision 122).
        if (input.Version is { } seen && seen != order.Version)
        {
            return Result.Failure<InvoiceView>(Stale);
        }

        var orderLines = await db.OrderLines.AsNoTracking()
            .Where(line => line.OrderId == order.Id)
            .OrderBy(line => line.LineNo)
            .ToListAsync(cancellationToken);

        var invoice = await CreateInvoiceAsync(
            new InvoiceInput(
                order.CustomerId,
                input.IssueDate,
                input.SaleDate,
                // An invoice made without naming a warehouse takes the order's: the reservation moves with the goods.
                input.WarehouseId != Guid.Empty ? input.WarehouseId : order.WarehouseId ?? Guid.Empty,
                [.. orderLines.Select(line => new InvoiceLineInput(
                    line.ProductId,
                    line.Quantity,
                    line.UnitPrice,
                    line.DiscountPercent))],
                // The order's comment and price list travel to its invoice, with the prices as they were typed: nothing is looked up again.
                Comment: order.Comment,
                PriceListId: order.PriceListId),
            order.Id,
            cancellationToken,
            // The order's marks travel inside the server, never in the body: the same lines, the same prices (GH #775).
            passedMarks: [.. orderLines.Select(line => line.PriceDocumentId)]);
        if (invoice.IsFailure)
        {
            return invoice;
        }

        var linked = order.Invoice(new InvoiceId(invoice.Value.Id));
        if (linked.IsFailure)
        {
            return Result.Failure<InvoiceView>(linked.Error!);
        }

        try
        {
            await db.SaveChangesAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);
        }
        catch (DbUpdateConcurrencyException)
        {
            // Another writer edited the order between this read and the link save: the caller reloads. A conversion that lost the
            // row lock stopped earlier, at the status check, with sales.order_already_invoiced.
            db.ChangeTracker.Clear();
            return Result.Failure<InvoiceView>(Stale);
        }

        return invoice;
    }

    public async Task<Result<OrderView>> SetOrderDeletionMarkAsync(Guid id, bool marked, CancellationToken cancellationToken)
    {
        // The row lock is the one a conversion takes, so a mark and an invoicing of the same order queue for the row: the second one
        // reads what the first one committed, and the CHECK on the table backs that up for any other writer.
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        var order = await db.Orders
            .FromSql($"SELECT * FROM sales.orders WHERE id = {id} FOR UPDATE")
            .SingleOrDefaultAsync(cancellationToken);
        if (order is null || !await dataScope.SeesAsync(order.WarehouseId, cancellationToken))
        {
            return Result.Failure<OrderView>(OrderNotFound(id));
        }

        var changed = order.SetDeletionMark(marked);
        if (changed.IsFailure)
        {
            return Result.Failure<OrderView>(changed.Error!);
        }

        try
        {
            await db.SaveChangesAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);
        }
        catch (DbUpdateConcurrencyException)
        {
            db.ChangeTracker.Clear();
            return Result.Failure<OrderView>(Stale);
        }

        var lines = await LinesOfAsync([order.Id], cancellationToken);
        return Result.Success(await NamedAsync(OrderViewOf(order, lines), cancellationToken));
    }

    public async Task<Result<IReadOnlyList<InvoiceView>>> ListInvoicesAsync(InvoiceFilter filter, CancellationToken cancellationToken)
    {
        if (SearchInvalid(filter.Query))
        {
            return Result.Failure<IReadOnlyList<InvoiceView>>(QueryInvalid);
        }

        var take = Math.Clamp(filter.Limit, 1, filter.MaxLimit);
        var query = db.Invoices.AsNoTracking();

        // Before the customer search, the cursor and the page limit, as for orders.
        var scope = await dataScope.GetAsync(cancellationToken);
        if (scope.IsRestricted)
        {
            var shops = scope.WarehouseIds.ToArray();
            query = query.Where(invoice => shops.Contains(invoice.WarehouseId));
        }

        if (filter.Kind is { } kind)
        {
            var parsed = ParseKind(kind);
            if (parsed is null)
            {
                return Result.Failure<IReadOnlyList<InvoiceView>>(new Error("sales.kind_invalid", "A kind is 'invoice' or 'credit_note'."));
            }

            query = query.Where(invoice => invoice.Kind == parsed);
        }

        switch (filter.Status)
        {
            case null:
                break;
            case "draft":
                query = query.Where(invoice => invoice.Status == InvoiceStatus.Draft && !invoice.DeletionMarked);
                break;
            case "posted":
                query = query.Where(invoice => invoice.Status == InvoiceStatus.Posted);
                break;
            case "marked":
                query = query.Where(invoice => invoice.DeletionMarked);
                break;
            default:
                return Result.Failure<IReadOnlyList<InvoiceView>>(
                    new Error("sales.status_invalid", "A status is 'draft', 'posted' or 'marked'."));
        }

        if (filter.CustomerId is { } customer)
        {
            query = query.Where(invoice => invoice.CustomerId == customer);
        }

        if (filter.From is { } from)
        {
            query = query.Where(invoice => invoice.IssueDate >= from);
        }

        if (filter.To is { } to)
        {
            query = query.Where(invoice => invoice.IssueDate <= to);
        }

        if (filter.WarehouseId is { } warehouse)
        {
            query = query.Where(invoice => invoice.WarehouseId == warehouse);
        }

        if (filter.CorrectsInvoiceId is { } corrected)
        {
            var target = new InvoiceId(corrected);
            query = query.Where(invoice => invoice.CorrectsInvoiceId == target);
        }

        if (Search(filter.Query) is { } text)
        {
            var known = await query.Select(invoice => invoice.CustomerId).Distinct().ToListAsync(cancellationToken);
            var matching = await CustomersNamedAsync(known, text, cancellationToken);
            // Folded as the record lists are, so qızıl finds QIZIL.
            var pattern = LikePattern.ContainsFolded(text);
            query = query.Where(invoice =>
                matching.Contains(invoice.CustomerId)
                || (invoice.Number != null && EF.Functions.ILike(invoice.Number, pattern, "\\"))
                || (invoice.BuyerName != null && EF.Functions.ILike(invoice.BuyerName.Replace("ı", "i").Replace("İ", "i"), pattern, "\\")));
        }

        // Newest first: the ids are version-7 GUIDs, so the id order is the creation order, and the cursor is the last id of a page.
        if (filter.Cursor is { } before)
        {
            query = query.Where(invoice => invoice.Id < new InvoiceId(before));
        }

        var invoices = await query.OrderByDescending(invoice => invoice.Id).Take(take).ToListAsync(cancellationToken);
        var lines = await InvoiceLinesOfAsync([.. invoices.Select(invoice => invoice.Id)], cancellationToken);
        var names = await parties.GetNamesAsync([.. invoices.Select(invoice => invoice.CustomerId).Distinct()], cancellationToken);
        var listNames = await PriceListNamesAsync(invoices.Select(invoice => invoice.PriceListId), cancellationToken);
        var orderNumbers = await OrderNumbersAsync(invoices.Select(invoice => invoice.OrderId), cancellationToken);
        return Result.Success<IReadOnlyList<InvoiceView>>([.. invoices.Select(invoice =>
            View(invoice, LinesOf(lines, invoice.Id)) with
            {
                CustomerName = names.GetValueOrDefault(invoice.CustomerId),
                PriceListName = NameOf(listNames, invoice.PriceListId),
                OrderNumber = invoice.OrderId is { } made ? orderNumbers.GetValueOrDefault(made.Value) : null,
            })]);
    }

    public async Task<Result<InvoiceView>> GetInvoiceAsync(Guid id, CancellationToken cancellationToken)
    {
        var invoice = await db.Invoices.AsNoTracking().FirstOrDefaultAsync(entity => entity.Id == new InvoiceId(id), cancellationToken);
        if (invoice is null || !await dataScope.SeesAsync(invoice.WarehouseId, cancellationToken))
        {
            return Result.Failure<InvoiceView>(InvoiceNotFound(id));
        }

        var lines = await db.InvoiceLines.AsNoTracking()
            .Where(line => line.InvoiceId == invoice.Id)
            .OrderBy(line => line.LineNo)
            .ToListAsync(cancellationToken);
        var view = await WithReferencesAsync(View(invoice, lines), cancellationToken);
        if (invoice.Kind != InvoiceKind.Invoice || invoice.Status != InvoiceStatus.Posted)
        {
            return Result.Success(view);
        }

        // What a credit note may still take from each line, from posted credit notes only, by the same rule
        // CreateCreditNoteAsync applies: the quantity not yet returned, at the price the latest posted price change left.
        var state = await CreditStateAsync(invoice.Id.Value, cancellationToken);
        var credited = Returned(state);
        return Result.Success(view with
        {
            Lines = [.. view.Lines.Zip(lines, (shown, line) => shown with
            {
                CreditableQuantity = line.Quantity - credited.GetValueOrDefault(line.Id.Value),
                CurrentUnitPrice = CurrentPrice(line, state),
            })],
        });
    }

    public async Task<Result<InvoiceAvailabilityView>> InvoiceAvailabilityAsync(Guid id, CancellationToken cancellationToken)
    {
        var invoice = await db.Invoices.AsNoTracking().FirstOrDefaultAsync(entity => entity.Id == new InvoiceId(id), cancellationToken);
        if (invoice is null || !await dataScope.SeesAsync(invoice.WarehouseId, cancellationToken))
        {
            return Result.Failure<InvoiceAvailabilityView>(InvoiceNotFound(id));
        }

        if (invoice.Kind != InvoiceKind.Invoice || invoice.Status != InvoiceStatus.Draft || invoice.WarehouseId == Guid.Empty)
        {
            return Result.Success(new InvoiceAvailabilityView(invoice.Id.Value, invoice.WarehouseId, []));
        }

        var requested = await db.InvoiceLines.AsNoTracking()
            .Where(line => line.InvoiceId == invoice.Id && line.ProductKind == ProductKinds.Goods)
            .GroupBy(line => new { line.ProductId, line.ProductName })
            .Select(group => new { group.Key.ProductId, group.Key.ProductName, Quantity = group.Sum(line => line.Quantity) })
            .ToListAsync(cancellationToken);
        if (requested.Count == 0)
        {
            return Result.Success(new InvoiceAvailabilityView(invoice.Id.Value, invoice.WarehouseId, []));
        }

        // This invoice's own reservation is what it asks for, not what others hold, so it is left out; orders without a warehouse are
        // not in any warehouse's figure.
        var reserved = (await reservations.ReservedAsync(invoice.Id, invoice.WarehouseId, cancellationToken))
            .GroupBy(row => row.ProductId)
            .ToDictionary(group => group.Key, group => group.Sum(row => row.Quantity));
        var lines = new List<AvailabilityLineView>();
        foreach (var product in requested.OrderBy(row => row.ProductName, StringComparer.Ordinal).ThenBy(row => row.ProductId))
        {
            var balance = await stockBalances.GetBalanceAsync(invoice.WarehouseId, product.ProductId, cancellationToken);
            lines.Add(new AvailabilityLineView(
                product.ProductId,
                product.ProductName,
                product.Quantity,
                balance.Quantity,
                reserved.GetValueOrDefault(product.ProductId)));
        }

        return Result.Success(new InvoiceAvailabilityView(invoice.Id.Value, invoice.WarehouseId, lines));
    }

    public Task<Result<InvoiceView>> CreateInvoiceAsync(InvoiceInput input, CancellationToken cancellationToken) =>
        CreateInvoiceAsync(input, orderId: null, cancellationToken);

    /// <summary>
    /// Creates the draft; an invoice made from an order names it (<paramref name="orderId"/>), so the document structure leads back
    /// from the invoice to its order as well as forward from the order.
    /// </summary>
    private async Task<Result<InvoiceView>> CreateInvoiceAsync(
        InvoiceInput input,
        SalesOrderId? orderId,
        CancellationToken cancellationToken,
        IReadOnlyList<Guid?>? passedMarks = null)
    {
        if (tenant.Current is not { } tenantId)
        {
            return Result.Failure<InvoiceView>(TenantRequired);
        }

        if (!await dataScope.SeesAsync(input.WarehouseId, cancellationToken))
        {
            return Result.Failure<InvoiceView>(SalesScope.OutOfScope);
        }

        var priced = await PriceAsync(input, cancellationToken);
        if (priced.IsFailure)
        {
            return Result.Failure<InvoiceView>(priced.Error!);
        }

        var profile = await profiles.GetCurrentAsync(cancellationToken);
        if (profile is null)
        {
            return Result.Failure<InvoiceView>(TenantRequired);
        }

        // An order's list was checked when the order was saved, and is copied as it is.
        if (orderId is null && await PriceListAsync(input.PriceListId, cancellationToken) is { } unlisted)
        {
            return Result.Failure<InvoiceView>(unlisted);
        }

        if (!DocumentComment.IsValid(input.Comment))
        {
            return Result.Failure<InvoiceView>(CommentTooLong);
        }

        // The closing date holds until the draft commits: on the conversion's transaction, else on one of its own.
        await using var owned = db.Database.CurrentTransaction is null
            ? await db.Database.BeginTransactionAsync(cancellationToken)
            : null;
        var closing = await closingDate.LockAsync(db.Database.CurrentTransaction!.GetDbTransaction(), cancellationToken);
        if (ClosedPeriod.Refusal(input.IssueDate, closing, "/issueDate") is { } closed)
        {
            return Result.Failure<InvoiceView>(closed);
        }

        var invoice = Invoice.CreateDraft(
            tenantId,
            InvoiceKind.Invoice,
            input.CustomerId,
            input.IssueDate,
            input.SaleDate,
            input.WarehouseId,
            profile.BaseCurrency,
            orderId: orderId,
            createdBy: tenant.UserId,
            comment: input.Comment,
            priceListId: input.PriceListId,
            isVatPayer: priced.Value.IsVatPayer);
        if (invoice.IsFailure)
        {
            return Result.Failure<InvoiceView>(invoice.Error!);
        }

        if (BasisError(input.ExemptionBasis) is { } basisError)
        {
            return Result.Failure<InvoiceView>(basisError);
        }

        // CreateDraft defaults the payment term; the input applies what the client stated.
        if (invoice.Value.SetDates(input.IssueDate, input.SaleDate, input.DueDate) is { IsFailure: true } dated)
        {
            return Result.Failure<InvoiceView>(dated.Error!);
        }

        invoice.Value.SetExemptionBasis(input.ExemptionBasis);
        invoice.Value.SetTotals(priced.Value.Totals);
        await db.Invoices.AddAsync(invoice.Value, cancellationToken);
        var lines = priced.Value.Lines;
        var marks = passedMarks ?? await MarksAsync(
            input.PriceListId,
            input.IssueDate,
            [.. lines.Select(line => (line.ProductId, line.UnitPrice))],
            [],
            cancellationToken);
        var rows = lines.Select((line, index) => InvoiceLine.Create(tenantId, invoice.Value.Id, index + 1, line with { PriceDocumentId = marks[index] })).ToList();
        await db.InvoiceLines.AddRangeAsync(rows, cancellationToken);
        var view = await WithReferencesAsync(View(invoice.Value, rows), cancellationToken);
        await idempotency.RecordAsync(db, view);
        await db.SaveChangesAsync(cancellationToken);
        if (owned is not null)
        {
            await owned.CommitAsync(cancellationToken);
        }

        return Result.Success(view);
    }

    public async Task<Result<InvoicePreview>> PreviewInvoiceAsync(InvoiceInput input, CancellationToken cancellationToken)
    {
        if (tenant.Current is null)
        {
            return Result.Failure<InvoicePreview>(TenantRequired);
        }

        // A preview may come before the warehouse is chosen; one that names another shop is refused as the write would be.
        if (input.WarehouseId != Guid.Empty && !await dataScope.SeesAsync(input.WarehouseId, cancellationToken))
        {
            return Result.Failure<InvoicePreview>(SalesScope.OutOfScope);
        }

        // The same pricing as create, so a preview cannot drift from the draft and the posting; only the party checks are skipped.
        var priced = await PriceAsync(input, cancellationToken, preview: true);
        if (priced.IsFailure)
        {
            return Result.Failure<InvoicePreview>(priced.Error!);
        }

        var profile = await profiles.GetCurrentAsync(cancellationToken);
        return profile is null
            ? Result.Failure<InvoicePreview>(TenantRequired)
            : Result.Success(new InvoicePreview(profile.BaseCurrency.Code, priced.Value.Lines, priced.Value.Totals));
    }

    public async Task<Result<InvoiceView>> UpdateInvoiceAsync(Guid id, InvoiceInput input, CancellationToken cancellationToken)
    {
        // Locked before the lines change and inside this command's transaction, the same order a posting takes header and lines, so
        // a draft edit that races a post queues behind it; the post's status then reaches this change as a conflict. The company row
        // comes before the invoice's, as in the posting.
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        var closing = await closingDate.LockAsync(transaction.GetDbTransaction(), cancellationToken);
        var invoice = await db.Invoices
            .FromSql($"SELECT * FROM sales.invoices WHERE id = {id} FOR UPDATE")
            .SingleOrDefaultAsync(cancellationToken);
        if (invoice is null || !await dataScope.SeesAsync(invoice.WarehouseId, cancellationToken))
        {
            return Result.Failure<InvoiceView>(InvoiceNotFound(id));
        }

        if (!await dataScope.SeesAsync(input.WarehouseId, cancellationToken))
        {
            return Result.Failure<InvoiceView>(SalesScope.OutOfScope);
        }

        if (!invoice.IsDraft)
        {
            return Result.Failure<InvoiceView>(new Error("sales.invoice_posted", "A posted invoice never changes; correct it with a credit note."));
        }

        // A PUT describes an ordinary invoice: taking it would replace the lines and drop which invoice line each one corrects,
        // leaving a draft that can never post.
        if (invoice.Kind == InvoiceKind.CreditNote)
        {
            return Result.Failure<InvoiceView>(new Error("sales.credit_note_fixed", "A credit-note draft cannot be changed; create a new credit note from the invoice."));
        }

        if (input.Version is not { } version || version != invoice.Version)
        {
            return Result.Failure<InvoiceView>(Stale);
        }

        var priced = await PriceAsync(input, cancellationToken);
        if (priced.IsFailure)
        {
            return Result.Failure<InvoiceView>(priced.Error!);
        }

        var customer = await CustomerAsync(input.CustomerId, cancellationToken);
        if (customer is { } invalid)
        {
            return Result.Failure<InvoiceView>(invalid);
        }

        if (await PriceListAsync(input.PriceListId, cancellationToken) is { } unlisted)
        {
            return Result.Failure<InvoiceView>(unlisted);
        }

        if (ClosedPeriod.Refusal(input.IssueDate, closing, "/issueDate") is { } closed)
        {
            return Result.Failure<InvoiceView>(closed);
        }

        var dated = invoice.SetDates(input.IssueDate, input.SaleDate, input.DueDate);
        if (dated.IsFailure)
        {
            return Result.Failure<InvoiceView>(dated.Error!);
        }

        var redrafted = invoice.SetParties(input.CustomerId, input.WarehouseId);
        if (redrafted.IsFailure)
        {
            return Result.Failure<InvoiceView>(redrafted.Error!);
        }

        if (BasisError(input.ExemptionBasis) is { } updateBasisError)
        {
            return Result.Failure<InvoiceView>(updateBasisError);
        }

        if (!DocumentComment.IsValid(input.Comment))
        {
            return Result.Failure<InvoiceView>(CommentTooLong);
        }

        var previousInvoiceList = invoice.PriceListId;
        invoice.SetComment(input.Comment);
        invoice.SetPriceList(input.PriceListId);
        invoice.SetVatStatus(priced.Value.IsVatPayer);
        invoice.SetExemptionBasis(input.ExemptionBasis);
        invoice.SetTotals(priced.Value.Totals);

        // The same order as an order's lines: (invoice_id, line_no) is unique, so the old lines are deleted first, and both
        // statements share the transaction opened above.
        try
        {
            var existing = await db.InvoiceLines.Where(line => line.InvoiceId == invoice.Id).ToListAsync(cancellationToken);

            // The old lines are read before they go: a kept line keeps its mark whatever the date is now (GH #775).
            var prior = previousInvoiceList == input.PriceListId
                ? existing.Select(line => (line.ProductId, line.UnitPrice, line.PriceDocumentId)).ToList()
                : [];
            var marks = await MarksAsync(
                input.PriceListId,
                input.IssueDate,
                [.. priced.Value.Lines.Select(line => (line.ProductId, line.UnitPrice))],
                prior,
                cancellationToken);
            db.InvoiceLines.RemoveRange(existing);
            await db.SaveChangesAsync(cancellationToken);

            var rows = priced.Value.Lines
                .Select((line, index) => InvoiceLine.Create(invoice.TenantId, invoice.Id, index + 1, line with { PriceDocumentId = marks[index] }))
                .ToList();
            await db.InvoiceLines.AddRangeAsync(rows, cancellationToken);
            await db.SaveChangesAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);
            return Result.Success(await WithReferencesAsync(View(invoice, rows), cancellationToken));
        }
        catch (DbUpdateConcurrencyException)
        {
            // The version check above raced a posting or another edit: the row changed between the read and this save.
            db.ChangeTracker.Clear();
            return Result.Failure<InvoiceView>(Stale);
        }
        catch (InvalidOperationException exception) when (Contended(exception))
        {
            // The other command held the rows this save needed: the draft edit is refused whole, and the caller retries.
            db.ChangeTracker.Clear();
            return Result.Failure<InvoiceView>(Stale);
        }
        catch (DbUpdateException exception) when (Contended(exception) || LineClash(exception))
        {
            // The other writer replaced the lines first, or the two commands deadlocked: the caller reloads and retries, and a
            // retry policy belongs to the command (P7), not to this refusal.
            db.ChangeTracker.Clear();
            return Result.Failure<InvoiceView>(Stale);
        }
        catch (DbUpdateException exception) when (DocumentLocked(exception))
        {
            // A posting committed between the read and this save: the guard trigger refuses, and the caller hears the same conflict
            // a change to an already-posted document gets.
            db.ChangeTracker.Clear();
            return Result.Failure<InvoiceView>(new Error(
                "sales.invoice_posted",
                "A posted invoice never changes; correct it with a credit note."));
        }
    }

    public async Task<Result<InvoiceView>> CreateCreditNoteAsync(Guid invoiceId, CreditNoteInput input, CancellationToken cancellationToken)
    {
        if (tenant.Current is not { } tenantId)
        {
            return Result.Failure<InvoiceView>(TenantRequired);
        }

        var corrected = await db.Invoices.AsNoTracking()
            .FirstOrDefaultAsync(entity => entity.Id == new InvoiceId(invoiceId), cancellationToken);
        if (corrected is null || !await dataScope.SeesAsync(corrected.WarehouseId, cancellationToken))
        {
            return Result.Failure<InvoiceView>(InvoiceNotFound(invoiceId));
        }

        if (corrected.Kind != InvoiceKind.Invoice || corrected.Status != InvoiceStatus.Posted)
        {
            return Result.Failure<InvoiceView>(new Error("sales.invoice_not_posted", "Only a posted invoice is corrected with a credit note."));
        }

        var original = await db.InvoiceLines.AsNoTracking()
            .Where(line => line.InvoiceId == corrected.Id)
            .OrderBy(line => line.LineNo)
            .ToListAsync(cancellationToken);
        var state = await CreditStateAsync(corrected.Id.Value, cancellationToken);
        var credited = Returned(state);

        var policy = await vatPolicies.GetAsync(input.IssueDate ?? corrected.IssueDate, cancellationToken);
        var profile = await profiles.GetCurrentAsync(cancellationToken);
        if (policy is null || profile is null)
        {
            return Result.Failure<InvoiceView>(new Error("sales.vat_policy_missing", "The company has no VAT policy on the document's date."));
        }

        // With no date sent the note takes the corrected invoice's date (GH #786): when that day is closed, the caller names another.
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        var closing = await closingDate.LockAsync(transaction.GetDbTransaction(), cancellationToken);
        if (ClosedPeriod.Refusal(input.IssueDate ?? corrected.IssueDate, closing, "/issueDate") is { } closed)
        {
            return Result.Failure<InvoiceView>(closed);
        }

        var requested = input.Lines ?? [];
        if (requested.Count == 0)
        {
            return Result.Failure<InvoiceView>(new Error("sales.lines_invalid", "A credit note corrects at least one line.", null));
        }

        var correctedLines = new List<LineDraft>(requested.Count);
        foreach (var (index, line) in requested.Index())
        {
            var source = original.FirstOrDefault(candidate => candidate.Id == new InvoiceLineId(line.InvoiceLineId));
            if (source is null)
            {
                return Result.Failure<InvoiceView>(new Error("sales.line_invalid", $"Line {line.InvoiceLineId} of the invoice does not exist."));
            }

            if (input.Kind == CreditKind.Return && source.ProductKind != ProductKinds.Goods)
            {
                return Result.Failure<InvoiceView>(NotGoods(index + 1));
            }

            // What is left on the line, at the price the latest posted price change left it at. A price change covers all
            // of it; a return takes part of it, at that price.
            var alreadyCredited = credited.GetValueOrDefault(source.Id.Value);
            var remaining = source.Quantity - alreadyCredited;
            var quantity = input.Kind == CreditKind.Price ? remaining : line.Quantity;
            if (quantity <= 0m || quantity > remaining)
            {
                return Result.Failure<InvoiceView>(new Error(
                    "sales.credit_exceeds_invoiced",
                    $"Line {index + 1} credits more than the invoice has left."));
            }

            if (input.Kind == CreditKind.Price != line.NewUnitPrice is not null)
            {
                return Result.Failure<InvoiceView>(new Error(
                    "sales.lines_invalid",
                    $"Line {index + 1}: a price change names a new unit price, and a return does not."));
            }

            correctedLines.Add(new LineDraft(
                source.ProductId,
                source.ProductName,
                source.ProductKind,
                source.UnitCode,
                quantity,
                CurrentPrice(source, state),
                source.DiscountPercent,
                source.VatRateCode,
                source.VatPercent,
                source.VatCategory,
                0m,
                0m,
                0m,
                source.Id,
                line.NewUnitPrice));
        }

        // Q15-A, the difference method: what the invoice printed before this credit minus what it prints after it.
        var amounts = CreditNoteAmounts.Calculate(
            Sources(original, state),
            credited,
            [.. correctedLines.Select(line => new CreditRequest(line.CorrectsLineId!.Value.Value, line.Quantity, line.NewUnitPrice))],
            policy,
            profile.BaseCurrency);
        if (amounts.IsFailure)
        {
            return Result.Failure<InvoiceView>(amounts.Error!);
        }

        var amountsById = amounts.Value.Lines.ToDictionary(line => line.Id);
        var priced = correctedLines
            .Select(line => line with
            {
                Net = amountsById[line.CorrectsLineId!.Value.Value].Net,
                Vat = amountsById[line.CorrectsLineId!.Value.Value].Vat,
                Gross = amountsById[line.CorrectsLineId!.Value.Value].Gross,
            })
            .ToList();

        var note = Invoice.CreateDraft(
            tenantId,
            InvoiceKind.CreditNote,
            corrected.CustomerId,
            input.IssueDate ?? corrected.IssueDate,
            null,
            corrected.WarehouseId,
            profile.BaseCurrency,
            corrected.Id.Value,
            creditKind: input.Kind,
            createdBy: tenant.UserId,
            // A correction keeps its invoice's treatment, whatever the status is today or on the note's own date (GH #89).
            isVatPayer: corrected.IsVatPayer);
        if (note.IsFailure)
        {
            return Result.Failure<InvoiceView>(note.Error!);
        }

        note.Value.SetExemptionBasis(corrected.ExemptionBasis);
        note.Value.SetTotals(amounts.Value.Totals);
        await db.Invoices.AddAsync(note.Value, cancellationToken);
        var rows = priced.Select((line, index) => InvoiceLine.Create(tenantId, note.Value.Id, index + 1, line)).ToList();
        await db.InvoiceLines.AddRangeAsync(rows, cancellationToken);
        var view = View(note.Value, rows);
        await idempotency.RecordAsync(db, view);
        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return Result.Success(view);
    }

    public async Task<Result<InvoiceView>> SetInvoiceDeletionMarkAsync(Guid id, bool marked, CancellationToken cancellationToken)
    {
        // The row lock is the one a posting takes, so a mark and a posting of the same draft queue for the row: whichever commits
        // second reads the other's status and refuses. The CHECK on the table backs that up for any other writer.
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        var invoice = await db.Invoices
            .FromSql($"SELECT * FROM sales.invoices WHERE id = {id} FOR UPDATE")
            .SingleOrDefaultAsync(cancellationToken);
        if (invoice is null || !await dataScope.SeesAsync(invoice.WarehouseId, cancellationToken))
        {
            return Result.Failure<InvoiceView>(InvoiceNotFound(id));
        }

        var changed = invoice.SetDeletionMark(marked);
        if (changed.IsFailure)
        {
            return Result.Failure<InvoiceView>(changed.Error!);
        }

        try
        {
            await db.SaveChangesAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);
        }
        catch (DbUpdateConcurrencyException)
        {
            db.ChangeTracker.Clear();
            return Result.Failure<InvoiceView>(Stale);
        }

        var lines = await db.InvoiceLines.AsNoTracking()
            .Where(line => line.InvoiceId == invoice.Id)
            .OrderBy(line => line.LineNo)
            .ToListAsync(cancellationToken);
        return Result.Success(await WithReferencesAsync(View(invoice, lines), cancellationToken));
    }

    public async Task<Result<InvoiceView>> PostAsync(Guid invoiceId, Guid? employeeId, int? version, CancellationToken cancellationToken)
    {
        try
        {
            return await PostCommandAsync(invoiceId, employeeId, version, cancellationToken);
        }
        catch (InvalidOperationException exception) when (Contended(exception))
        {
            // A draft edit held the document's rows at the moment this posting needed them: the posting is refused, not half done,
            // and the caller can retry. Retrying automatically is the command's retry policy (P7), not this refusal.
            db.ChangeTracker.Clear();
            return Result.Failure<InvoiceView>(ContendedWrite);
        }
        catch (DbUpdateException exception) when (Contended(exception))
        {
            // A draft edit held the document's rows at the moment this posting needed them: the posting is refused, not half done,
            // and the caller can retry. Retrying automatically is the command's retry policy (P7), not this refusal.
            db.ChangeTracker.Clear();
            return Result.Failure<InvoiceView>(ContendedWrite);
        }
    }

    private async Task<Result<InvoiceView>> PostCommandAsync(
        Guid invoiceId,
        Guid? employeeId,
        int? version,
        CancellationToken cancellationToken)
    {
        if (tenant.Current is not { } tenantId)
        {
            return Result.Failure<InvoiceView>(TenantRequired);
        }

        // Every posted document names the user who posted it: the event carries them to the ledger, and a posting without an actor is
        // a fault rather than a document the trail cannot attribute (Q21 as amended).
        if (tenant.UserId is null)
        {
            return Result.Failure<InvoiceView>(ActorRequired);
        }

        var profile = await profiles.GetCurrentAsync(cancellationToken);
        if (profile is null)
        {
            return Result.Failure<InvoiceView>(TenantRequired);
        }

        // Who did the work: the chosen employee, or the signed-in user's own (made on first use, on Identity's own connection, so it is
        // asked before the command transaction opens). An inactive or foreign employee is refused before a number is taken.
        var employee = await EmployeeStamp.ResolveAsync(employees, employeeId, cancellationToken);
        if (employee.IsFailure)
        {
            return Result.Failure<InvoiceView>(employee.Error!);
        }

        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        var dbTransaction = transaction.GetDbTransaction();

        // The company row first: a closing waits for this posting, or this posting sees its date.
        var closing = await closingDate.LockAsync(dbTransaction, cancellationToken);

        // The row lock serialises two postings of the same draft: the second one sees "posted" and stops at the status check.
        var invoice = await db.Invoices
            .FromSql($"SELECT * FROM sales.invoices WHERE id = {invoiceId} FOR UPDATE")
            .SingleOrDefaultAsync(cancellationToken);

        // Asked again under the lock: the draft's warehouse may have changed since the route read it.
        if (invoice is null || !await dataScope.SeesAsync(invoice.WarehouseId, cancellationToken))
        {
            return Result.Failure<InvoiceView>(InvoiceNotFound(invoiceId));
        }

        if (!invoice.IsDraft)
        {
            return Result.Failure<InvoiceView>(new Error("sales.invoice_posted", "The invoice is already posted."));
        }

        // A draft marked for deletion is refused before anything is taken: no number, no stock, no event.
        if (invoice.DeletionMarked)
        {
            return Refuse(invoice, Marked);
        }

        // Compared under the row lock: a draft changed elsewhere since the caller read it is not posted unseen (decision 122).
        if (version is { } seen && seen != invoice.Version)
        {
            return Refuse(invoice, Stale);
        }

        // One credit note at a time per corrected invoice: the remaining quantities read below are only true under this lock, so two
        // drafts over the same units cannot both post and push the credited total past the invoice.
        if (invoice.Kind == InvoiceKind.CreditNote && invoice.CorrectsInvoiceId is { } correctedId)
        {
            await db.Database.ExecuteSqlAsync(
                $"SELECT pg_advisory_xact_lock(hashtext({ReceivableLock.Key(correctedId.Value)}))",
                cancellationToken);
        }

        // Q18: a document is issued today or earlier; sales documents are dated, not planned. "Today" is the company's (GH #53).
        var today = CompanyTime.Today(clock.UtcNow, profile.TimeZone);
        if (invoice.IssueDate > today)
        {
            return Refuse(invoice, new Error(
                "sales.issue_date_out_of_order",
                $"The issue date {invoice.IssueDate:yyyy-MM-dd} is after today ({today:yyyy-MM-dd})."));
        }

        // Checked again under the locks (GH #786): the period may have been closed since the draft was saved.
        if (ClosedPeriod.Refusal(invoice.IssueDate, closing) is { } closed)
        {
            // A credit-note draft cannot be changed, so its refusal says what to do instead.
            return Refuse(invoice, invoice.Kind == InvoiceKind.CreditNote
                ? closed with
                {
                    Code = "sales.credit_note_period_closed",
                    Message = "The credit note's date is in the closed period: create a new credit note with a later date and mark this one for deletion.",
                }
                : closed);
        }

        // Q18, the verified PL limit: the supply happened at most 60 days before the issue date (art. 106i ust. 7). DE keeps no
        // refusal here: the researched limit is a warning, and no code enforces warnings in v0.1.
        if (profile.CountryCode == "PL" && invoice.SaleDate > invoice.IssueDate.AddDays(60))
        {
            return Refuse(invoice, new Error(
                "sales.sale_date_out_of_range",
                $"The sale date {invoice.SaleDate:yyyy-MM-dd} is more than 60 days after the issue date {invoice.IssueDate:yyyy-MM-dd}."));
        }

        // Q23: the seller's tax id is printed on the document in PL, DE and AZ; a company without one cannot post there. UA prints
        // it when present, and small-business sellers are out of scope, so a missing id is their signal, not a silent blank field.
        if (string.IsNullOrWhiteSpace(profile.TaxId) && profile.CountryCode is "PL" or "DE" or "AZ")
        {
            return Refuse(invoice, new Error(
                "sales.seller_tax_id_missing",
                $"A document posted in {profile.CountryCode} prints the seller's tax id; set it on the company profile first."));
        }

        // Q24: the base currency is the country's until foreign-currency documents exist.
        var countryCurrency = profile.CountryCode switch
        {
            "PL" => "PLN",
            "UA" => "UAH",
            "AZ" => "AZN",
            "DE" => "EUR",
            _ => null,
        };
        if (countryCurrency is not null && !string.Equals(profile.BaseCurrency.Code, countryCurrency, StringComparison.Ordinal))
        {
            return Refuse(invoice, new Error(
                "sales.base_currency_invalid",
                $"Documents in {profile.CountryCode} are in {countryCurrency}, and the company's is {profile.BaseCurrency.Code}."));
        }

        // GH #89: an invoice is posted only under the VAT status it was priced under. The shared lock holds the status still until
        // this posting commits. A credit note keeps its invoice's treatment and is never compared.
        if (invoice.Kind == InvoiceKind.Invoice)
        {
            await db.Database.ExecuteSqlAsync(
                $"SELECT pg_advisory_xact_lock_shared(hashtext({VatStatusLock.Key(tenantId)}))",
                cancellationToken);
            if (invoice.IsVatPayer != await vatStatuses.IsPayerOnAsync(invoice.IssueDate, cancellationToken))
            {
                return Refuse(invoice, VatStatusChanged);
            }
        }

        var lines = await db.InvoiceLines
            .Where(line => line.InvoiceId == invoice.Id)
            .OrderBy(line => line.LineNo)
            .ToListAsync(cancellationToken);
        if (!invoice.IsVatPayer && lines.Exists(line => line.VatCategory != VatCategory.NotSubject))
        {
            return Refuse(invoice, VatStatusChanged);
        }

        // A draft keeps the unit its quantity was typed in. A product not yet used may have changed it since (GH #938). A credit note
        // copies a posted invoice, whose products can no longer change.
        if (invoice.Kind != InvoiceKind.CreditNote)
        {
            var units = await products.GetUnitCodesAsync([.. lines.Select(line => line.ProductId).Distinct()], cancellationToken);
            var changed = lines.FirstOrDefault(line => units.TryGetValue(line.ProductId, out var unit) && unit != line.UnitCode);
            if (changed is not null)
            {
                return Refuse(invoice, new Error(
                    "sales.line_unit_stale",
                    $"Line {changed.LineNo}: the product's unit changed after the draft was saved. Check the quantity and save the draft again."));
            }
        }

        // The second look at the rates: one that changed between drafting and posting is caught here, before a number is taken.
        var policy = await vatPolicies.GetAsync(invoice.IssueDate, cancellationToken);
        if (policy is null)
        {
            return Refuse(invoice, new Error("sales.vat_policy_missing", "The company has no VAT policy on the issue date."));
        }

        InvoiceTotals totals;
        if (invoice.Kind == InvoiceKind.CreditNote)
        {
            // The note was drafted under the difference method, and it stays that way at posting: the rates may have changed, so the
            // difference is recomputed against the invoice as it stands today, with this note still a draft in the credited sums.
            var correctedLines = await db.InvoiceLines.AsNoTracking()
                .Where(line => line.InvoiceId == invoice.CorrectsInvoiceId)
                .OrderBy(line => line.LineNo)
                .ToListAsync(cancellationToken);
            var state = await CreditStateAsync(invoice.CorrectsInvoiceId!.Value.Value, cancellationToken);
            var creditedBefore = Returned(state);

            // A draft priced against a state that has since changed (another note posted a return or a price
            // change on the same line) is refused, not silently recomputed; the user drafts it again. Read under the advisory lock
            // above, so no other note can post between this check and the commit.
            foreach (var line in lines)
            {
                var source = correctedLines.First(candidate => candidate.Id == line.CorrectsLineId);
                var remaining = source.Quantity - creditedBefore.GetValueOrDefault(source.Id.Value);

                // A draft saved before returns became goods-only may still name a service.
                if (!invoice.IsPriceChange && line.ProductKind != ProductKinds.Goods)
                {
                    return Refuse(invoice, NotGoods(line.LineNo));
                }

                if (line.UnitPrice != CurrentPrice(source, state)
                    || (invoice.IsPriceChange && line.Quantity != remaining))
                {
                    return Refuse(invoice, new Error(
                        "sales.credit_stale",
                        $"Line {line.LineNo} was drafted against a price or quantity that another credit note has since changed; draft it again."));
                }
            }

            var amounts = CreditNoteAmounts.Calculate(
                Sources(correctedLines, state),
                creditedBefore,
                [.. lines.Select(line => new CreditRequest(line.CorrectsLineId!.Value.Value, line.Quantity, line.NewUnitPrice))],
                policy,
                profile.BaseCurrency);
            if (amounts.IsFailure)
            {
                return Refuse(invoice, amounts.Error!);
            }

            var amountsById = amounts.Value.Lines.ToDictionary(line => line.Id);
            foreach (var line in lines)
            {
                var amount = amountsById[line.CorrectsLineId!.Value.Value];
                line.SetAmounts(amount.Net, amount.Vat, amount.Gross);
            }

            totals = amounts.Value.Totals;
        }
        else
        {
            var calculated = VatCalculator.Calculate(
                [.. lines.Select(line => new LineInput(
                    line.Quantity,
                    line.UnitPrice,
                    line.DiscountPercent,
                    line.VatRateCode,
                    line.VatCategory))],
                policy,
                profile.BaseCurrency);
            if (calculated.IsFailure)
            {
                return Refuse(invoice, calculated.Error!);
            }

            totals = calculated.Value;
        }

        invoice.SetTotals(totals);

        // Q14: an exempt line needs a stated basis at posting; a document with none drops a basis typed on the draft, so a later
        // reader never sees a reason that does not apply. The line's stored category is the authority: a code that a rate row marks
        // exempt does not make a not-subject line exempt (a non-VAT payer's `zw` line is NotSubject).
        var exemptAmount = lines
            .Where(line => line.VatCategory == VatCategory.Exempt)
            .Sum(line => line.NetAmount);
        if (exemptAmount > 0m && string.IsNullOrWhiteSpace(invoice.ExemptionBasis))
        {
            return Refuse(invoice, new Error(
                "sales.exemption_basis_missing",
                "The document has exempt lines, so it must state why they are exempt."));
        }

        invoice.SetExemptionBasis(exemptAmount > 0m ? invoice.ExemptionBasis : null);

        // GH #775: an invoice keeps the mark of a price document only while that document is posted. The company's price lock is taken
        // shared here, after this invoice's row lock and before a number is taken, and held to the commit, so no unposting can slip in
        // between this answer and the status change; a document unposted a moment earlier has its mark cleared and the line keeps its
        // price. A credit note carries no mark.
        if (invoice.Kind == InvoiceKind.Invoice)
        {
            var marked = lines.Where(line => line.PriceDocumentId is not null).Select(line => line.PriceDocumentId!.Value).Distinct().ToList();
            if (marked.Count > 0)
            {
                var stillPosted = await priceLists.PinAsync(marked, dbTransaction, cancellationToken);
                foreach (var line in lines.Where(line => line.PriceDocumentId is { } mark && !stillPosted.Contains(mark)))
                {
                    line.ClearPriceDocument();
                }
            }
        }

        var series = invoice.Kind == InvoiceKind.CreditNote ? "KOR" : "FV";
        var ensured = await numbers.EnsureAsync(series, series, invoice.IssueDate.Year, dbTransaction, cancellationToken);
        if (ensured.IsFailure)
        {
            return Refuse(invoice, ensured.Error!);
        }

        var next = await numbers.NextAsync(series, invoice.IssueDate.Year, dbTransaction, cancellationToken);
        if (next.IsFailure)
        {
            return Refuse(invoice, next.Error!);
        }

        // Q18: issue dates do not run backwards inside one series, and a series is one kind of document in one year (the key
        // NextAsync just used). The series row stays locked until this transaction ends, so no concurrent posting can slip an
        // earlier document in between the read and the commit. A December document may therefore still follow a January one from
        // the next year: they are different series, and neither one's numbers run backwards.
        var latest = await db.Invoices.AsNoTracking()
            .Where(other => other.TenantId == tenantId
                && other.Kind == invoice.Kind
                && other.Status == InvoiceStatus.Posted
                && other.IssueDate.Year == invoice.IssueDate.Year)
            .MaxAsync(other => (DateOnly?)other.IssueDate, cancellationToken);
        if (latest is { } last && invoice.IssueDate < last)
        {
            // A code of its own, with the date to use (decision 117). A credit-note draft cannot be changed, so its advice differs.
            // The latest date may be after today (the company's time zone moved), so neither message says it can be used now.
            var (code, message) = invoice.Kind == InvoiceKind.CreditNote
                ? ("sales.credit_note_date_before_last",
                    $"The credit note's date {invoice.IssueDate:yyyy-MM-dd} is before the latest posted credit note ({last:yyyy-MM-dd}): create a new credit note dated that day or later and mark this one for deletion.")
                : ("sales.issue_date_before_last",
                    $"The issue date {invoice.IssueDate:yyyy-MM-dd} is before the latest posted invoice ({last:yyyy-MM-dd}): use that date or a later one.");
            return Refuse(invoice, new Error(
                code,
                message,
                Extensions: new Dictionary<string, object?> { ["lastDate"] = last.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) }));
        }

        // A price change moves no stock: only an invoice and a return touch the warehouse.
        var goods = invoice.IsPriceChange
            ? []
            : lines.Where(line => line.ProductKind == ProductKinds.Goods).ToList();
        var cost = 0m;
        IReadOnlyList<StockMoved> movements = [];
        if (goods.Count > 0)
        {
            // A credit note returns the goods at the cost the corrected invoice issued them at, not at today's average: the cost
            // lives on the invoice line, and the credit note line points at it.
            var correctedCosts = invoice.Kind == InvoiceKind.CreditNote
                ? await CorrectedCostsAsync(goods, cancellationToken)
                : [];

            var posting = invoice.Kind == InvoiceKind.CreditNote
                ? new StockPosting(
                    StockMovementKinds.Receipt,
                    invoice.WarehouseId,
                    null,
                    [.. goods.Select(line => new StockPostingLine(line.ProductId, line.Quantity, correctedCosts[line.CorrectsLineId!.Value.Value]))],
                    $"sales:credit:{invoice.Id.Value}")
                : new StockPosting(
                    StockMovementKinds.Issue,
                    invoice.WarehouseId,
                    null,
                    [.. goods.Select(line => new StockPostingLine(line.ProductId, line.Quantity, null))],
                    $"sales:invoice:{invoice.Id.Value}");

            var posted = await stock.PostAsync(posting, dbTransaction, cancellationToken);
            if (posted.IsFailure)
            {
                return Refuse(invoice, posted.Error!);
            }

            // One movement per line, in the line order, so the cost of each line is the movement's.
            for (var index = 0; index < goods.Count; index++)
            {
                var movement = posted.Value.Movements[index];
                goods[index].SetUnitCost(movement.UnitCost);
                // Signed, never the absolute value: a movement's cost is signed like its quantity, and below a negative average an
                // issue raises the stock value, so the document's cost is negative.
                cost += invoice.Kind == InvoiceKind.CreditNote ? movement.TotalCost.Amount : -movement.TotalCost.Amount;
            }

            movements = posted.Value.Events;
        }

        var buyer = await parties.GetAsync(invoice.CustomerId, cancellationToken);
        var snapshots = new InvoiceSnapshots(
            buyer?.Name,
            buyer?.TaxId,
            buyer?.Email,
            Address(buyer?.Address),
            profile.Name,
            profile.TaxId,
            profile.Address is null ? null : JsonSerializer.Serialize(profile.Address));

        // Q19: the retention period per country, counted to the end of the year that closes the period (PL Accounting Act art. 74
        // §2; DE § 147 AO), not from the issue date. PL 5 and DE 10 years are the researched figures; UA and AZ are UNVERIFIED, so
        // their documents store no date rather than an invented one, and the anonymisation job (#3) must skip them until then.
        var retentionYears = profile.CountryCode switch
        {
            "PL" => 5,
            "DE" => 10,
            _ => 0,
        };
        DateOnly? retention = retentionYears == 0
            ? null
            : new DateOnly(invoice.IssueDate.Year + retentionYears, 12, 31);
        // The posting's line writes (the goods cost, the credit note's difference amounts) are persisted while the header is still
        // a draft, so the database guard on invoice_lines never has to allow a write under a posted parent. Both saves share this
        // transaction, so the document and its lines still land or roll back together.
        await db.SaveChangesAsync(cancellationToken);

        var postedInvoice = invoice.Post(next.Value, snapshots, cost, exemptAmount, retention, clock.UtcNow, employee.Value.Id, employee.Value.Name);
        if (postedInvoice.IsFailure)
        {
            return Refuse(invoice, postedInvoice.Error!);
        }

        var currency = profile.BaseCurrency;
        var postingLines = lines
            .GroupBy(line => new { line.ProductKind, line.VatRateCode })
            .Select(group => new SalesPostingLine(
                group.Key.ProductKind,
                group.Key.VatRateCode,
                new Money(group.Sum(line => line.NetAmount), currency),
                new Money(group.Sum(line => line.VatAmount), currency)))
            .ToList();

        if (invoice.Kind == InvoiceKind.CreditNote)
        {
            await outbox.PublishAsync(new SalesCreditNotePosted(
                invoice.Id.Value,
                invoice.CorrectsInvoiceId!.Value.Value,
                tenantId,
                next.Value,
                invoice.IssueDate,
                invoice.CustomerId,
                new Money(totals.Net, currency),
                new Money(totals.Vat, currency),
                new Money(totals.Gross, currency),
                postingLines,
                new Money(cost, currency),
                tenant.UserId));
        }
        else
        {
            await outbox.PublishAsync(new SalesInvoicePosted(
                invoice.Id.Value,
                tenantId,
                next.Value,
                invoice.IssueDate,
                invoice.CustomerId,
                new Money(totals.Net, currency),
                new Money(totals.Vat, currency),
                new Money(totals.Gross, currency),
                postingLines,
                new Money(cost, currency),
                tenant.UserId));
        }

        foreach (var movement in movements)
        {
            await outbox.PublishAsync(movement);
        }

        // Every refusal is behind this point: a keyed request's answer joins the transaction, so the posting, its number and the key
        // that remembers them commit together.
        var view = await WithReferencesAsync(View(invoice, lines), cancellationToken);
        await idempotency.RecordAsync(db, view);

        // The flush saves the invoice, its lines, the movements the stock service tracked, the key, the envelope and commits this
        // transaction.
        await outbox.SaveChangesAndFlushMessagesAsync(cancellationToken);
        return Result.Success(view);
    }

    /// <summary>
    /// Where the posted credit notes left each corrected line: the quantity returned so far, and the unit price the latest
    /// posted price change set. A price note's quantity is what was still on the line, not goods coming back, so it never counts as
    /// returned. Every posted price change lowered the price it found (posting refuses a stale one), so the latest is the lowest.
    /// </summary>
    private async Task<Dictionary<Guid, CreditLineState>> CreditStateAsync(Guid invoiceId, CancellationToken cancellationToken)
    {
        var notes = await db.Invoices.AsNoTracking()
            .Where(note => note.CorrectsInvoiceId == new InvoiceId(invoiceId) && note.Status == InvoiceStatus.Posted)
            .Select(note => new { note.Id, note.CreditKind })
            .ToListAsync(cancellationToken);
        var priceNotes = notes.Where(note => note.CreditKind == CreditKind.Price).Select(note => note.Id).ToHashSet();
        var noteIds = notes.Select(note => note.Id).ToList();
        var lines = await db.InvoiceLines.AsNoTracking()
            .Where(line => noteIds.Contains(line.InvoiceId) && line.CorrectsLineId != null)
            .Select(line => new { line.InvoiceId, LineId = line.CorrectsLineId!.Value, line.Quantity, line.NewUnitPrice })
            .ToListAsync(cancellationToken);
        return lines
            .GroupBy(line => line.LineId.Value)
            .ToDictionary(
                group => group.Key,
                group => new CreditLineState(
                    group.Where(line => !priceNotes.Contains(line.InvoiceId)).Sum(line => line.Quantity),
                    group.Where(line => priceNotes.Contains(line.InvoiceId)).Min(line => line.NewUnitPrice)));
    }

    private static Dictionary<Guid, decimal> Returned(Dictionary<Guid, CreditLineState> state) =>
        state.ToDictionary(row => row.Key, row => row.Value.Returned);

    /// <summary>The unit price a line has today: the latest posted price change's, else the invoice's own.</summary>
    private static decimal CurrentPrice(InvoiceLine line, Dictionary<Guid, CreditLineState> state) =>
        state.TryGetValue(line.Id.Value, out var found) && found.Price is { } price ? price : line.UnitPrice;

    private static List<CreditSourceLine> Sources(IReadOnlyList<InvoiceLine> lines, Dictionary<Guid, CreditLineState> state) =>
        [.. lines.Select(line => new CreditSourceLine(
            line.Id.Value,
            line.Quantity,
            CurrentPrice(line, state),
            line.DiscountPercent,
            line.VatRateCode,
            line.VatCategory))];

    private sealed record CreditLineState(decimal Returned, decimal? Price);

    /// <summary>A return brings goods back. A service has nothing to bring back; its price is changed instead.</summary>
    private static Error NotGoods(int lineNo) => new(
        "sales.credit_not_goods",
        $"Line {lineNo} is not goods, so it cannot be returned. Lower its price with a price change credit note.");

    /// <summary>The issue cost of every line a credit note corrects, keyed by the corrected line's id.</summary>
    private async Task<Dictionary<Guid, decimal>> CorrectedCostsAsync(
        IReadOnlyList<InvoiceLine> lines,
        CancellationToken cancellationToken)
    {
        var corrected = lines
            .Select(line => line.CorrectsLineId ?? throw new InvalidOperationException("A credit note line corrects an invoice line."))
            .ToList();
        var costs = await db.InvoiceLines.AsNoTracking()
            .Where(line => corrected.Contains(line.Id))
            .Select(line => new { Id = line.Id, Cost = line.UnitCost })
            .ToListAsync(cancellationToken);

        return costs.ToDictionary(
            row => row.Id.Value,
            row => row.Cost ?? throw new InvalidOperationException("A posted goods line carries its issue cost."));
    }

    private Result<InvoiceView> Refuse(Invoice invoice, Error error)
    {
        // Nothing this attempt tracked may be saved with the next one; disposing the transaction rolls the rest back.
        db.ChangeTracker.Clear();
        return Result.Failure<InvoiceView>(error);
    }

    /// <summary>Prices an invoice's lines: the products first, so an unknown or inactive one is the error, then the VAT policy's rates.</summary>
    private async Task<Result<(IReadOnlyList<LineDraft> Lines, InvoiceTotals Totals, bool IsVatPayer)>> PriceAsync(
        InvoiceInput input,
        CancellationToken cancellationToken,
        bool preview = false)
    {
        // A preview prices without the parties: the customer and the warehouse change no amount, and create still checks both.
        if (!preview && await CustomerAsync(input.CustomerId, cancellationToken) is { } invalid)
        {
            return Result.Failure<(IReadOnlyList<LineDraft>, InvoiceTotals, bool)>(invalid);
        }

        var policy = await vatPolicies.GetAsync(input.IssueDate, cancellationToken);
        var profile = await profiles.GetCurrentAsync(cancellationToken);
        if (policy is null || profile is null)
        {
            return Result.Failure<(IReadOnlyList<LineDraft>, InvoiceTotals, bool)>(
                new Error("sales.vat_policy_missing", "The company has no VAT policy on the document's date."));
        }

        var requested = input.Lines ?? [];
        if (requested.Count == 0)
        {
            return Result.Failure<(IReadOnlyList<LineDraft>, InvoiceTotals, bool)>(
                new Error("sales.lines_invalid", "An invoice has at least one line."));
        }

        var found = new List<ProductInfo>(requested.Count);
        foreach (var (index, line) in requested.Index())
        {
            var product = await products.GetAsync(line.ProductId, cancellationToken);
            if (product is null || !product.IsActive)
            {
                return Result.Failure<(IReadOnlyList<LineDraft>, InvoiceTotals, bool)>(ProductInvalid(index));
            }

            found.Add(product);
        }

        // Read once per save: the same answer prices the lines and is stored on the document (GH #89).
        var isVatPayer = await vatStatuses.IsPayerOnAsync(input.IssueDate, cancellationToken);
        var totals = VatCalculator.Calculate(
            [.. requested.Select((line, index) => new LineInput(
                line.Quantity,
                line.UnitPrice,
                line.DiscountPercent ?? 0m,
                found[index].VatRateCode))],
            policy,
            profile.BaseCurrency,
            isVatPayer);
        if (totals.IsFailure)
        {
            return Result.Failure<(IReadOnlyList<LineDraft>, InvoiceTotals, bool)>(totals.Error!);
        }

        if (!preview && found.Exists(product => product.Kind == ProductKinds.Goods) && input.WarehouseId == Guid.Empty)
        {
            return Result.Failure<(IReadOnlyList<LineDraft>, InvoiceTotals, bool)>(
                new Error("sales.warehouse_invalid", "An invoice with goods names the warehouse they leave from."));
        }

        // ERPCO-312: a warehouse the draft names is one of this company's, checked when it is saved as an order's is.
        if (!preview && input.WarehouseId != Guid.Empty && await OrderWarehouseAsync(input.WarehouseId, cancellationToken) is { } unknown)
        {
            return Result.Failure<(IReadOnlyList<LineDraft>, InvoiceTotals, bool)>(unknown);
        }

        var lines = new List<LineDraft>(requested.Count);
        for (var index = 0; index < requested.Count; index++)
        {
            var line = requested[index];
            var product = found[index];
            var money = totals.Value.Lines[index];
            lines.Add(new LineDraft(
                product.Id,
                product.Name,
                product.Kind,
                product.UnitCode,
                line.Quantity,
                line.UnitPrice,
                line.DiscountPercent ?? 0m,
                product.VatRateCode,
                money.Category == VatCategory.Taxable
                    ? policy.Rates.FirstOrDefault(rate => rate.Code == product.VatRateCode)?.Percent ?? 0m
                    : 0m,
                money.Category,
                money.Net,
                money.Vat,
                money.Gross));
        }

        return Result.Success<(IReadOnlyList<LineDraft>, InvoiceTotals, bool)>((lines, totals.Value, isVatPayer));
    }

    /// <summary>An order takes the same products an invoice does: a marked or inactive one is refused when it is written.</summary>
    private async Task<Error?> OrderProductsAsync(IReadOnlyList<OrderLineInput> lines, CancellationToken cancellationToken)
    {
        foreach (var (index, line) in lines.Index())
        {
            if (await products.GetAsync(line.ProductId, cancellationToken) is not { IsActive: true })
            {
                return ProductInvalid(index);
            }
        }

        return null;
    }

    private static Error ProductInvalid(int index) => new(
        "sales.product_invalid",
        $"Line {index + 1} names a product that is not an active product of this company.",
        new Dictionary<string, IReadOnlyList<string>> { [$"/lines/{index}/productId"] = ["The product is not active."] });

    /// <summary>
    /// An order's warehouse is optional, but one it names must be a warehouse of this company; an invoice draft's too.
    /// </summary>
    private async Task<Error?> OrderWarehouseAsync(Guid? warehouseId, CancellationToken cancellationToken)
    {
        if (warehouseId is not { } id)
        {
            return null;
        }

        var known = id != Guid.Empty && (await warehouses.GetNamesAsync([id], cancellationToken)).ContainsKey(id);
        return known
            ? null
            : new Error(
                "sales.warehouse_invalid",
                "The warehouse is not a warehouse of this company.",
                new Dictionary<string, IReadOnlyList<string>> { ["/warehouseId"] = ["The warehouse is not a warehouse of this company."] });
    }

    /// <summary>A document's price list is optional, but one it names is a list of this company, in the company's base currency.</summary>
    private async Task<Error?> PriceListAsync(Guid? priceListId, CancellationToken cancellationToken)
    {
        if (priceListId is not { } id)
        {
            return null;
        }

        return await priceLists.FindAsync(id, cancellationToken) is { } list
            ? await PriceListCurrencyAsync(list, cancellationToken)
            : new Error(
                "sales.price_list_unknown",
                "The price list is not a price list of this company.",
                new Dictionary<string, IReadOnlyList<string>> { ["/priceListId"] = ["The price list is not a price list of this company."] });
    }

    /// <summary>A document is in the company's base currency, so a list in another one has no price it could take.</summary>
    private async Task<Error?> PriceListCurrencyAsync(PriceListInfo list, CancellationToken cancellationToken)
    {
        if (await profiles.GetCurrentAsync(cancellationToken) is not { } profile)
        {
            return TenantRequired;
        }

        return list.Currency == profile.BaseCurrency.Code
            ? null
            : new Error(
                "sales.price_list_currency",
                $"The price list is in {list.Currency}, and the company's documents are in {profile.BaseCurrency.Code}.");
    }

    public Task<IReadOnlyList<PriceListInfo>> ListPriceListsAsync(CancellationToken cancellationToken) =>
        priceLists.ListAsync(cancellationToken);

    public async Task<Result<PriceLookup>> LookUpPricesAsync(
        Guid priceListId,
        IReadOnlyList<Guid> productIds,
        DateOnly on,
        CancellationToken cancellationToken)
    {
        if (productIds.Count is 0 or > PriceLookup.MaxProducts)
        {
            var message = $"A price lookup names 1 to {PriceLookup.MaxProducts} products.";
            return Result.Failure<PriceLookup>(new Error(
                "sales.price_lookup_invalid",
                message,
                new Dictionary<string, IReadOnlyList<string>> { ["/productId"] = [message] }));
        }

        if (await priceLists.FindAsync(priceListId, cancellationToken) is not { } list)
        {
            return Result.Failure<PriceLookup>(new Error("sales.price_list_not_found", $"No price list has the id {priceListId}."));
        }

        if (await PriceListCurrencyAsync(list, cancellationToken) is { } foreign)
        {
            return Result.Failure<PriceLookup>(foreign);
        }

        var prices = await priceLists.PricesAsync(priceListId, productIds, on, cancellationToken);
        return Result.Success(new PriceLookup(list.Currency, prices));
    }

    private async Task<Error?> CustomerAsync(Guid customerId, CancellationToken cancellationToken)
    {
        if (customerId == Guid.Empty)
        {
            return new Error("sales.customer_invalid", "An invoice names its customer.");
        }

        var party = await parties.GetAsync(customerId, cancellationToken);
        return party is { IsCustomer: true, IsActive: true }
            ? null
            : new Error("sales.customer_invalid", "The customer is not an active customer of this company.");
    }

    /// <summary>The refusal of an order whose lines are out of range; creating and changing an order ask the same.</summary>
    private static Error? OrderLinesError(IReadOnlyList<OrderLineInput>? lines) =>
        LineError(lines?.Select(line => new LineInput(line.Quantity, line.UnitPrice, line.DiscountPercent ?? 0m, "0"))).Count > 0
            ? new Error("sales.lines_invalid", "An order line needs a quantity, a price and a discount between 0 and 100.")
            : null;

    /// <summary>The line rules a draft order shares with an invoice, without involving VAT: an order carries no taxes.</summary>
    private static IReadOnlyList<string> LineError(IEnumerable<LineInput>? lines) =>
        lines is null
            ? ["no lines"]
            : [.. lines.SelectMany((line, index) => new[]
            {
                line.Quantity <= 0m ? $"line {index + 1}: quantity" : null,
                line.UnitPrice < 0m ? $"line {index + 1}: price" : null,
                line.DiscountPercent is < 0m or > 100m ? $"line {index + 1}: discount" : null,
            }).OfType<string>()];

    private static List<SalesOrderLine> DraftRows(SalesOrder order, IReadOnlyList<OrderLineInput>? lines, IReadOnlyList<Guid?> marks) =>
        [.. (lines ?? []).Select((line, index) => SalesOrderLine.Create(
            order.TenantId,
            order.Id,
            index + 1,
            new OrderLineDraft(line.ProductId, line.Quantity, line.UnitPrice, line.DiscountPercent ?? 0m, marks[index])))];

    /// <summary>
    /// The price document each line of a saved document took its price from (GH #775), one entry per line in order, null for none. A line
    /// is marked when the document has a price list and the line's unit price equals the price in force in that list on the document's
    /// date, and that price row was written by a price document: a price typed on the product card, or a different price, marks nothing.
    /// <paramref name="prior"/> is what the document held before this save (only when its list is unchanged): a new line with the same
    /// product and unit price as a marked old line takes that line's mark whatever the date is now, each old line once; only the other
    /// lines are compared with the prices in force. Update deletes and re-inserts the lines, so the caller reads the old ones first.
    /// </summary>
    private async Task<IReadOnlyList<Guid?>> MarksAsync(
        Guid? priceListId,
        DateOnly date,
        List<(Guid ProductId, decimal UnitPrice)> lines,
        List<(Guid ProductId, decimal UnitPrice, Guid? Mark)> prior,
        CancellationToken cancellationToken)
    {
        var marks = new Guid?[lines.Count];
        if (priceListId is not { } list || lines.Count == 0)
        {
            return marks;
        }

        var unused = prior.Where(old => old.Mark is not null).ToList();
        var open = new List<int>();
        for (var index = 0; index < lines.Count; index++)
        {
            var carried = unused.FindIndex(old => old.ProductId == lines[index].ProductId && old.UnitPrice == lines[index].UnitPrice);
            if (carried >= 0)
            {
                marks[index] = unused[carried].Mark;
                unused.RemoveAt(carried);
            }
            else
            {
                open.Add(index);
            }
        }

        if (open.Count == 0)
        {
            return marks;
        }

        var prices = await priceLists.PricesAsync(list, [.. open.Select(index => lines[index].ProductId).Distinct()], date, cancellationToken);
        foreach (var index in open)
        {
            if (prices.TryGetValue(lines[index].ProductId, out var price)
                && price.SourceDocumentId is { } document
                && price.UnitPrice == lines[index].UnitPrice)
            {
                marks[index] = document;
            }
        }

        return marks;
    }

    private async Task<Dictionary<Guid, List<SalesOrderLine>>> LinesOfAsync(
        IReadOnlyList<SalesOrderId> orderIds,
        CancellationToken cancellationToken)
    {
        if (orderIds.Count == 0)
        {
            return [];
        }

        var lines = await db.OrderLines.AsNoTracking()
            .Where(line => orderIds.Contains(line.OrderId))
            .OrderBy(line => line.LineNo)
            .ToListAsync(cancellationToken);
        return lines.GroupBy(line => line.OrderId.Value).ToDictionary(group => group.Key, group => group.ToList());
    }

    private async Task<Dictionary<Guid, List<InvoiceLine>>> InvoiceLinesOfAsync(
        IReadOnlyList<InvoiceId> invoiceIds,
        CancellationToken cancellationToken)
    {
        if (invoiceIds.Count == 0)
        {
            return [];
        }

        var lines = await db.InvoiceLines.AsNoTracking()
            .Where(line => invoiceIds.Contains(line.InvoiceId))
            .OrderBy(line => line.LineNo)
            .ToListAsync(cancellationToken);
        return lines.GroupBy(line => line.InvoiceId.Value).ToDictionary(group => group.Key, group => group.ToList());
    }

    private static List<InvoiceLine> LinesOf(Dictionary<Guid, List<InvoiceLine>> lines, InvoiceId id) =>
        lines.TryGetValue(id.Value, out var found) ? found : [];

    /// <summary>The order with its customer's name and each line's product name and unit, through the modules that own them.</summary>
    private async Task<OrderView> NamedAsync(OrderView view, CancellationToken cancellationToken)
    {
        var names = await parties.GetNamesAsync([view.CustomerId], cancellationToken);
        var lines = new List<OrderLineView>(view.Lines.Count);
        foreach (var line in view.Lines)
        {
            var product = await products.GetAsync(line.ProductId, cancellationToken);
            lines.Add(line with { ProductName = product?.Name, UnitCode = product?.UnitCode });
        }

        var invoiceNumbers = await InvoiceNumbersAsync([view.InvoiceId is { } made ? new InvoiceId(made) : null], cancellationToken);
        return view with
        {
            CustomerName = names.GetValueOrDefault(view.CustomerId),
            Lines = lines,
            PriceListName = await PriceListNameAsync(view.PriceListId, cancellationToken),
            InvoiceNumber = view.InvoiceId is { } invoiced ? invoiceNumbers.GetValueOrDefault(invoiced) : null,
        };
    }

    /// <summary>
    /// The invoice with what its own rows do not hold: the name of its price list, which the catalog owns, and the number of the
    /// order it was made from.
    /// </summary>
    private async Task<InvoiceView> WithReferencesAsync(InvoiceView view, CancellationToken cancellationToken)
    {
        var orderNumbers = await OrderNumbersAsync([view.OrderId is { } made ? new SalesOrderId(made) : null], cancellationToken);
        return view with
        {
            PriceListName = await PriceListNameAsync(view.PriceListId, cancellationToken),
            OrderNumber = view.OrderId is { } order ? orderNumbers.GetValueOrDefault(order) : null,
        };
    }

    /// <summary>The orders' numbers by id; an order of a shop outside the member's scope is left out.</summary>
    private async Task<Dictionary<Guid, string>> OrderNumbersAsync(IEnumerable<SalesOrderId?> orderIds, CancellationToken cancellationToken)
    {
        var ids = orderIds.OfType<SalesOrderId>().Distinct().ToList();
        if (ids.Count == 0)
        {
            return [];
        }

        var query = db.Orders.AsNoTracking().Where(order => ids.Contains(order.Id));
        var scope = await dataScope.GetAsync(cancellationToken);
        if (scope.IsRestricted)
        {
            var shops = scope.WarehouseIds.ToArray();
            query = query.Where(order => order.WarehouseId != null && shops.Contains(order.WarehouseId.Value));
        }

        var rows = await query.Select(order => new { order.Id, order.Number }).ToListAsync(cancellationToken);
        return rows.ToDictionary(row => row.Id.Value, row => row.Number);
    }

    /// <summary>
    /// The numbers of the invoices by id: only posted ones have a number, and one of a shop outside the member's scope is left out.
    /// </summary>
    private async Task<Dictionary<Guid, string>> InvoiceNumbersAsync(IEnumerable<InvoiceId?> invoiceIds, CancellationToken cancellationToken)
    {
        var ids = invoiceIds.OfType<InvoiceId>().Distinct().ToList();
        if (ids.Count == 0)
        {
            return [];
        }

        var query = db.Invoices.AsNoTracking().Where(invoice => ids.Contains(invoice.Id) && invoice.Number != null);
        var scope = await dataScope.GetAsync(cancellationToken);
        if (scope.IsRestricted)
        {
            var shops = scope.WarehouseIds.ToArray();
            query = query.Where(invoice => shops.Contains(invoice.WarehouseId));
        }

        var rows = await query.Select(invoice => new { invoice.Id, invoice.Number }).ToListAsync(cancellationToken);
        return rows.ToDictionary(row => row.Id.Value, row => row.Number!);
    }

    /// <summary>The next number of the company's order series for the order date's year, on the transaction that saves the order.</summary>
    private async Task<Result<string>> NextOrderNumberAsync(int year, DbTransaction transaction, CancellationToken cancellationToken)
    {
        var number = await numbers.NextAsync(OrderSeries, year, transaction, cancellationToken);
        if (number.Error?.Code == "numbering.series_not_found")
        {
            var created = await EnsureOrderSeriesAsync(year, transaction, cancellationToken);
            number = created.IsFailure
                ? Result.Failure<string>(created.Error!)
                : await numbers.NextAsync(OrderSeries, year, transaction, cancellationToken);
        }

        // The year is the order date's, so the refusal names that field.
        return number.Error?.Code == "numbering.year_invalid" ? Result.Failure<string>(OrderYearInvalid) : number;
    }

    /// <summary>
    /// Creates the year's counter when it is missing, past the numbers this company's orders of that year already hold: the upgrade
    /// numbered the orders that existed, and Sales may not write another module's table.
    /// </summary>
    private async Task<Result> EnsureOrderSeriesAsync(int year, DbTransaction transaction, CancellationToken cancellationToken)
    {
        // The year and the count are read from the number itself: an order keeps its number when its date moves to another year.
        var given = await db.Database
            .SqlQuery<long>($"SELECT COALESCE(MAX(split_part(number, '/', 3)::bigint), 0) AS \"Value\" FROM sales.orders WHERE split_part(number, '/', 2) = {year.ToString("D4", CultureInfo.InvariantCulture)}")
            .SingleAsync(cancellationToken);
        return await numbers.EnsureAfterAsync(OrderSeries, OrderSeries, year, given, transaction, cancellationToken);
    }

    private static int OrderNumberYear(string number) => int.Parse(number.Split('/')[1], CultureInfo.InvariantCulture);

    private async Task<string?> PriceListNameAsync(Guid? id, CancellationToken cancellationToken) =>
        id is { } list ? (await priceLists.FindAsync(list, cancellationToken))?.Name : null;

    /// <summary>The names a journal page needs, from one read of the company's lists; no read when no row names a list.</summary>
    private async Task<IReadOnlyDictionary<Guid, string>> PriceListNamesAsync(IEnumerable<Guid?> ids, CancellationToken cancellationToken) =>
        ids.Any(id => id is not null)
            ? (await priceLists.ListAsync(cancellationToken)).ToDictionary(list => list.Id, list => list.Name)
            : new Dictionary<Guid, string>();

    private static string? NameOf(IReadOnlyDictionary<Guid, string> names, Guid? id) =>
        id is { } list ? names.GetValueOrDefault(list) : null;

    private static OrderView OrderViewOf(SalesOrder order, Dictionary<Guid, List<SalesOrderLine>> lines) =>
        new(
            order.Id.Value,
            order.CustomerId,
            order.OrderDate,
            order.Status == SalesOrderStatus.Invoiced ? "invoiced" : "draft",
            order.InvoiceId?.Value,
            [.. (lines.TryGetValue(order.Id.Value, out var found) ? found : []).Select(line =>
                new OrderLineView(line.Id.Value, line.LineNo, line.ProductId, line.Quantity, line.UnitPrice, line.DiscountPercent))],
            order.Version,
            MarkedForDeletion: order.DeletionMarked,
            WarehouseId: order.WarehouseId,
            Comment: order.Comment,
            CreatedBy: order.CreatedBy,
            PriceListId: order.PriceListId,
            Number: order.Number);

    private static OrderView OrderViewOf(SalesOrder order, IReadOnlyList<SalesOrderLine> lines) =>
        new(
            order.Id.Value,
            order.CustomerId,
            order.OrderDate,
            order.Status == SalesOrderStatus.Invoiced ? "invoiced" : "draft",
            order.InvoiceId?.Value,
            [.. lines.Select(line =>
                new OrderLineView(line.Id.Value, line.LineNo, line.ProductId, line.Quantity, line.UnitPrice, line.DiscountPercent))],
            order.Version,
            MarkedForDeletion: order.DeletionMarked,
            WarehouseId: order.WarehouseId,
            Comment: order.Comment,
            CreatedBy: order.CreatedBy,
            PriceListId: order.PriceListId,
            Number: order.Number);

    private static InvoiceView View(Invoice invoice, IReadOnlyList<InvoiceLine> lines) =>
        new(
            invoice.Id.Value,
            invoice.Kind == InvoiceKind.CreditNote ? "credit_note" : "invoice",
            invoice.Status == InvoiceStatus.Posted ? "posted" : "draft",
            invoice.Number,
            invoice.CorrectsInvoiceId?.Value,
            invoice.OrderId?.Value,
            invoice.CustomerId,
            invoice.IssueDate,
            invoice.SaleDate,
            invoice.DueDate,
            invoice.WarehouseId,
            invoice.Currency,
            invoice.NetAmount,
            invoice.VatAmount,
            invoice.GrossAmount,
            invoice.CostAmount,
            invoice.ExemptAmount,
            invoice.ExemptionBasis,
            invoice.RetentionUntil,
            invoice.BuyerName,
            invoice.BuyerTaxId,
            invoice.BuyerAddress,
            invoice.SellerName,
            invoice.SellerTaxId,
            invoice.SellerAddress,
            invoice.PostedAt,
            [.. lines.Select(line => new InvoiceLineView(
                line.Id.Value,
                line.LineNo,
                line.ProductId,
                line.ProductName,
                line.ProductKind,
                line.UnitCode,
                line.Quantity,
                line.UnitPrice,
                line.DiscountPercent,
                line.VatRateCode,
                line.VatPercent,
                line.NetAmount,
                line.VatAmount,
                line.GrossAmount,
                line.UnitCost,
                line.NewUnitPrice))],
            invoice.Version,
            MarkedForDeletion: invoice.DeletionMarked,
            CreditKind: invoice.CreditKind switch
            {
                CreditKind.Price => "price",
                CreditKind.Return => "return",
                _ => null,
            },
            Comment: invoice.Comment,
            CreatedBy: invoice.CreatedBy,
            PriceListId: invoice.PriceListId,
            EmployeeId: invoice.EmployeeId,
            EmployeeName: invoice.EmployeeName);

    private static string? Address(PartyAddressInfo? address) =>
        address is null ? null : JsonSerializer.Serialize(address);

    private static InvoiceKind? ParseKind(string text) => text switch
    {
        "invoice" => InvoiceKind.Invoice,
        "credit_note" => InvoiceKind.CreditNote,
        _ => null,
    };

    /// <summary>
    /// The database refused a write because two commands took each other's locks, and neither may proceed. Npgsql wraps a transient
    /// failure (a deadlock is one) in an <see cref="InvalidOperationException"/> when its execution strategy does not retry, so the
    /// chain is walked rather than the outer type inspected.
    /// </summary>
    private static bool Contended(Exception exception)
    {
        for (var inner = exception; inner is not null; inner = inner.InnerException)
        {
            if (inner is Npgsql.PostgresException
                {
                    SqlState: Npgsql.PostgresErrorCodes.DeadlockDetected or Npgsql.PostgresErrorCodes.SerializationFailure,
                })
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>The posted-document guard refused: the document left draft between the read and the save.</summary>
    private static bool DocumentLocked(DbUpdateException exception) =>
        exception.InnerException is Npgsql.PostgresException { SqlState: Npgsql.PostgresErrorCodes.RestrictViolation };

    /// <summary>A unique line number means another writer already replaced this document's lines.</summary>
    private static bool LineClash(DbUpdateException exception) =>
        exception.InnerException is Npgsql.PostgresException
        {
            SqlState: Npgsql.PostgresErrorCodes.UniqueViolation,
            ConstraintName: "ix_invoice_lines_invoice_id_line_no" or "ix_order_lines_order_id_line_no",
        };

    private static Error OrderNotFound(Guid id) => new("sales.order_not_found", $"No sales order has the id {id}.");

    private static Error InvoiceNotFound(Guid id) => new("sales.invoice_not_found", $"No invoice has the id {id}.");

    /// <summary>The exemption basis is at most 200 characters (Q14) and never carries control characters.</summary>
    private static Error? BasisError(string? basis)
    {
        if (string.IsNullOrWhiteSpace(basis))
        {
            return null;
        }

        var trimmed = basis.Trim();
        return trimmed.Length > 200 || trimmed.Any(char.IsControl)
            ? new Error("sales.exemption_basis_invalid", "The exemption basis is at most 200 characters and carries no control characters.")
            : null;
    }
}
