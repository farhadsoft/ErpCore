using System.Data.Common;
using System.Diagnostics;
using System.Globalization;
using System.Text.Json;
using ErpCore.Infrastructure.Auditing;
using ErpCore.Infrastructure.Authorization;
using ErpCore.Infrastructure.Idempotency;
using ErpCore.Infrastructure.Records;
using ErpCore.Infrastructure.Tenancy;
using ErpCore.Modules.Catalog.Contracts;
using ErpCore.Modules.Identity.Contracts;
using ErpCore.Modules.Inventory.Contracts;
using ErpCore.Modules.Numbering.Contracts;
using ErpCore.Modules.Parties.Contracts;
using ErpCore.Modules.Payments.Contracts;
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
internal sealed partial class SalesService(
    SalesDbContext db,
    ITenantContext tenant,
    IClock clock,
    IPartyQuery parties,
    IPartyNameQuery partyNames,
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
    IDataScope dataScope,
    IAuditSink audit,
    PriceFloorCheck priceFloor,
    IOrderMoneyQuery orderMoney,
    IAdvanceApplier advances,
    IPaymentRecording paymentRecording,
    ICharacteristicLines characteristicLines,
    IProductCharacteristics productCharacteristics,
    ITransferPosting transferPosting,
    ITransferProgressQuery transferProgress) : ISalesService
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

    private static readonly Error NotPosted = new("sales.invoice_not_posted", "Only a posted invoice is corrected with a credit note.");

    /// <summary>The stable answer to a sale from an order with nothing left, whoever lost the race for it.</summary>
    private static readonly Error AlreadyInvoiced = new("sales.order_already_invoiced", "The order is already invoiced.");

    private static readonly Error RetailBuyerElsewhere = new(
        "sales.order_advance_other_shop",
        "A shop's retail buyer orders in that shop. Choose this shop's buyer or another customer, or the buyer's own warehouse.");

    private static readonly Error CustomerFixed = new(
        "sales.order_invoice_customer_fixed",
        "An invoice made from an order keeps the order's customer.");

    private static readonly Error OrderMarked = new(
        "sales.order_marked",
        "The order of this invoice is marked for deletion; unmark the order first.");

    private static readonly Error MoneyRecorded = new(
        "sales.order_money_recorded",
        "Money was recorded on this order, so it is not deleted.");

    private static readonly Error MoneyHeldLines = new(
        "sales.order_money_held",
        "Money is held on this order, so its lines cannot change. Sell the order and add the extra goods on the invoice; they are paid at the counter.");

    private static readonly Error MoneyHeldMark = new(
        "sales.order_money_held",
        "Money is held on this order, so it cannot be marked for deletion. Give the money back first.");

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

    private static readonly Error CommentCharacters = new(
        "sales.comment_characters",
        "The comment holds a character that cannot be saved. Delete the comment and type it again.",
        new Dictionary<string, IReadOnlyList<string>>
        {
            ["/comment"] = ["The comment holds a character that cannot be saved. Delete the comment and type it again."],
        });

    private static Error? CommentRefusal(string? comment) =>
        !DocumentComment.IsValid(comment) ? CommentTooLong : DocumentComment.HasControlCharacters(comment) ? CommentCharacters : null;

    /// <summary>
    /// Every date of the request that is past <see cref="DocumentDate.Latest"/>, all at once (decision 174), each under its own
    /// field, with the values the screen words them by.
    /// </summary>
    private static Error? FarDateRefusal(params (string Field, string Name, DateOnly? Date)[] dates)
    {
        var far = dates.Where(entry => entry.Date > DocumentDate.Latest).ToList();
        if (far.Count == 0)
        {
            return null;
        }

        var said = far.ToDictionary(
            entry => entry.Field,
            entry => string.Create(
                CultureInfo.InvariantCulture,
                $"The {entry.Name} {entry.Date:yyyy-MM-dd} is after {DocumentDate.Latest:yyyy-MM-dd}, the latest date allowed. Check the year and correct the date."));
        var facts = far.ToDictionary(entry => entry.Field, entry => (object?) entry.Date);
        facts["latestDate"] = DocumentDate.Latest;
        return new Error(
            "sales.date_too_far",
            string.Join(" ", said.Values),
            said.ToDictionary(entry => $"/{entry.Key}", entry => (IReadOnlyList<string>) [entry.Value]),
            facts);
    }

    private static Error? FarOrderDate(DateOnly orderDate) => FarDateRefusal(("orderDate", "order date", orderDate));

    private static Error? FarInvoiceDates(DateOnly? issueDate, DateOnly? saleDate = null, DateOnly? dueDate = null) =>
        FarDateRefusal(("issueDate", "document date", issueDate), ("saleDate", "sale date", saleDate), ("dueDate", "due date", dueDate));

    public async Task<Result<IReadOnlyList<OrderView>>> ListOrdersAsync(OrderFilter filter, CancellationToken cancellationToken)
    {
        if (SearchRefusal(filter.Query) is { } refusal)
        {
            return Result.Failure<IReadOnlyList<OrderView>>(refusal);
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
            var matching = await partyNames.EveryIdByNameAsync(text, cancellationToken);
            var patterns = LikePattern.ContainsWords(text);
            query = query.Where(order =>
                matching.Contains(order.CustomerId) || patterns.All(pattern => EF.Functions.Like(LikePattern.Folded(order.Number), pattern)));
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
        var views = await WithSalesAsync(
            [.. orders.Select(order =>
                OrderViewOf(order, lines) with
                {
                    CustomerName = names.GetValueOrDefault(order.CustomerId),
                    PriceListName = NameOf(listNames, order.PriceListId),
                })],
            cancellationToken);
        return Result.Success(filter.WithStates ? await WithStatesAsync(views, withGoods: false, cancellationToken) : views);
    }

    /// <summary>The trimmed search text, or null when there is nothing to search for.</summary>
    private static string? Search(string? query) => string.IsNullOrWhiteSpace(query) ? null : query.Trim();

    /// <summary>As long as the search of a card may be. Every word of an invoice search adds its own condition to the query.</summary>
    private const int MaxSearchText = 200;

    private static readonly Error QueryTooLong = new(
        "sales.query_invalid", $"The search text is at most {MaxSearchText} characters. Shorten it and search again.");

    private static readonly Error QueryInvalid = new("sales.query_invalid", "The search text cannot hold control characters.");

    /// <summary>
    /// Why the search text is refused, or null when it is not. The length is that of the trimmed text, which is what is searched
    /// for. PostgreSQL text cannot hold U+0000, and no control character belongs in a search box (as in the global search).
    /// </summary>
    private static Error? SearchRefusal(string? query) =>
        Search(query) is { Length: > MaxSearchText } ? QueryTooLong
        : query is not null && query.Any(char.IsControl) ? QueryInvalid
        : null;

    public async Task<Result<OrderView>> GetOrderAsync(Guid id, CancellationToken cancellationToken)
    {
        var order = await db.Orders.AsNoTracking().FirstOrDefaultAsync(entity => entity.Id == new SalesOrderId(id), cancellationToken);
        if (order is null || !await dataScope.SeesAsync(order.WarehouseId, cancellationToken))
        {
            return Result.Failure<OrderView>(OrderNotFound(id));
        }

        var lines = await LinesOfAsync([order.Id], cancellationToken);
        var view = await NamedAsync(OrderViewOf(order, lines), cancellationToken);
        return Result.Success((await WithStatesAsync([view], withGoods: true, cancellationToken))[0]);
    }

    public async Task<Result<OrderView>> CreateOrderAsync(OrderInput input, CancellationToken cancellationToken)
    {
        input = input with { Lines = AsStored(input.Lines) };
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

        if (await OrderLinesRefusalAsync(input.Lines, input.OrderDate, cancellationToken) is { } wrongLines)
        {
            return Result.Failure<OrderView>(wrongLines);
        }

        if (await OrderValuesAsync(input.Lines!, cancellationToken) is { } wrongValue)
        {
            return Result.Failure<OrderView>(wrongValue);
        }

        if (await OrderWarehouseAsync(input.WarehouseId, cancellationToken) is { } unknown)
        {
            return Result.Failure<OrderView>(unknown);
        }

        if (await RetailBuyerShopAsync(input.CustomerId, input.WarehouseId, cancellationToken) is { } elsewhere)
        {
            return Result.Failure<OrderView>(elsewhere);
        }

        // Only on create: a change that names no list clears it, as the client asked.
        input = input with { PriceListId = input.PriceListId ?? await priceFloor.StartingListAsync(cancellationToken) };
        if (await PriceListAsync(input.PriceListId, cancellationToken) is { } unlisted)
        {
            return Result.Failure<OrderView>(unlisted);
        }

        if (FarOrderDate(input.OrderDate) is { } farAhead)
        {
            return Result.Failure<OrderView>(farAhead);
        }

        if (CommentRefusal(input.Comment) is { } badComment)
        {
            return Result.Failure<OrderView>(badComment);
        }

        var selling = Selling(input.Lines);
        var allowed = await priceFloor.CheckAsync(
            new PriceFloorRequest(
                selling, [], input.OrderDate, tenant.UserId, "/orderDate", List: new ListTerms(input.PriceListId, Saved: null, Kept: [])),
            cancellationToken);
        if (allowed.IsFailure)
        {
            return Result.Failure<OrderView>(allowed.Error!);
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

        // On the same transaction: the order and the entry that records a price below the limit.
        await db.SaveChangesAsync(cancellationToken);
        await priceFloor.AuditAsync(db, order.Value.Id.Value, selling, allowed.Value, cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return Result.Success(view);
    }

    public async Task<Result<OrderView>> UpdateOrderAsync(Guid id, OrderInput input, CancellationToken cancellationToken)
    {
        input = input with { Lines = AsStored(input.Lines) };

        // The header is locked before the lines change, inside this command's transaction, the same order a posting takes them:
        // the two commands queue for the row instead of deadlocking over header and lines in opposite orders.
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        var order = await LockedOrderAsync(id, cancellationToken);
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

        if (await OrderLinesRefusalAsync(input.Lines, input.OrderDate, cancellationToken) is { } wrongLines)
        {
            return Result.Failure<OrderView>(wrongLines);
        }

        if (await OrderValuesAsync(input.Lines ?? [], cancellationToken) is { } wrongValue)
        {
            return Result.Failure<OrderView>(wrongValue);
        }

        if (await OrderWarehouseAsync(input.WarehouseId, cancellationToken) is { } unknown)
        {
            return Result.Failure<OrderView>(unknown);
        }

        if (await RetailBuyerShopAsync(input.CustomerId, input.WarehouseId, cancellationToken) is { } elsewhere)
        {
            return Result.Failure<OrderView>(elsewhere);
        }

        if (await PriceListAsync(input.PriceListId, cancellationToken) is { } unlisted)
        {
            return Result.Failure<OrderView>(unlisted);
        }

        if (FarOrderDate(input.OrderDate) is { } farAhead)
        {
            return Result.Failure<OrderView>(farAhead);
        }

        if (CommentRefusal(input.Comment) is { } badComment)
        {
            return Result.Failure<OrderView>(badComment);
        }

        // What an invoice was made from stays as it was. An invoiced order is refused below, with its own code.
        if (order.IsDraft && await LiveInvoicesOf(order.Id).AnyAsync(cancellationToken))
        {
            return Result.Failure<OrderView>(HasDocuments("An order with an invoice is not changed."));
        }

        // Nor what goods were sent for: the shop's warehouse and the lines are what the transfers were counted against.
        if (order.IsDraft && await TransfersOf(order.Id).AnyAsync(cancellationToken))
        {
            return Result.Failure<OrderView>(HasDocuments("An order with a transfer is not changed."));
        }

        if (order.IsDraft && await MoneyRefusalAsync(order, input, cancellationToken) is { } paid)
        {
            return Result.Failure<OrderView>(paid);
        }

        // What the lines were priced under, read before the header changes: only then is an old line still the same sale.
        var previousList = order.PriceListId;
        var sameCustomer = order.CustomerId == input.CustomerId;
        var existing = await db.OrderLines.Where(line => line.OrderId == order.Id).ToListAsync(cancellationToken);
        var selling = Selling(input.Lines);
        var asSaved = sameCustomer && order.OrderDate == input.OrderDate && previousList == input.PriceListId ? Selling(existing) : [];
        input = input with { PriceListId = await priceFloor.ListOfChangeAsync(input.PriceListId, selling, asSaved, cancellationToken) };
        var sameTerms = order.CustomerId == input.CustomerId && order.OrderDate == input.OrderDate && previousList == input.PriceListId;
        var stale = await PricedEarlierAsync(input.OrderDate, order.UpdatedAt, cancellationToken);
        var changed = order.SetCustomer(input.CustomerId, input.OrderDate, input.WarehouseId, input.Comment, input.PriceListId);
        if (changed.IsFailure)
        {
            return Result.Failure<OrderView>(changed.Error!);
        }

        // The old lines go before the new ones in their own statement: (order_id, line_no) is unique, so an insert that ran first
        // would collide with the row it replaces. Both statements share the transaction opened above.
        try
        {
            var kept = sameTerms ? Selling(existing) : [];
            var allowed = await priceFloor.CheckAsync(
                new PriceFloorRequest(
                    selling,
                    stale ? [] : kept,
                    input.OrderDate,
                    order.CreatedBy,
                    "/orderDate",
                    List: new ListTerms(input.PriceListId, sameCustomer ? previousList : null, kept)),
                cancellationToken);
            if (allowed.IsFailure)
            {
                return Result.Failure<OrderView>(allowed.Error!);
            }

            // The old lines are read before they go: a kept line keeps its mark (GH #775).
            var prior = previousList == input.PriceListId
                ? existing.Select(line => (line.ProductId, line.UnitPrice, line.PriceDocumentId)).ToList()
                : [];
            var updated = (input.Lines ?? []).Select(line => (line.ProductId, line.UnitPrice)).ToList();
            var marks = await MarksAsync(input.PriceListId, input.OrderDate, updated, prior, cancellationToken);
            db.OrderLines.RemoveRange(existing);
            await db.SaveChangesAsync(cancellationToken);

            var rows = DraftRows(order, input.Lines ?? [], marks);
            order.LinesSaved(clock.UtcNow);
            await db.OrderLines.AddRangeAsync(rows, cancellationToken);
            await db.SaveChangesAsync(cancellationToken);
            await priceFloor.AuditAsync(db, order.Id.Value, selling, allowed.Value, cancellationToken);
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
        // Under the order lock, so a sale that runs beside this delete is either seen here or finds no order.
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        var order = await LockedOrderAsync(id, cancellationToken);
        if (order is null || !await dataScope.SeesAsync(order.WarehouseId, cancellationToken))
        {
            return Result.Failure(OrderNotFound(id));
        }

        if (!order.IsDraft)
        {
            return Result.Failure(new Error("sales.order_invoiced", "An invoiced order is not deleted."));
        }

        // Any invoice, one marked for deletion too: its link to the order must not point at nothing.
        if (await db.Invoices.AnyAsync(invoice => invoice.OrderId == order.Id, cancellationToken))
        {
            return Result.Failure(HasDocuments("An order with an invoice is not deleted; mark it for deletion instead."));
        }

        if (await TransfersOf(order.Id).AnyAsync(cancellationToken))
        {
            return Result.Failure(HasDocuments("An order with a transfer is not deleted; mark it for deletion instead."));
        }

        // Accounting records name the order, so it stays, also when all the money was given back.
        if ((await orderMoney.GetAsync(id, cancellationToken)).Recorded)
        {
            return Result.Failure(MoneyRecorded);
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
        // One sale at a time per order: the order lock is held to the commit, so a second caller waits here and then reads what the
        // first one sold. The invoice, its lines, the order's new state and their audit rows share this transaction, so a failure at
        // any step leaves no draft behind. The company row is locked before the order, as in every command that writes a dated
        // document; CreateInvoiceAsync reads the closing date again on this transaction.
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        _ = await closingDate.LockAsync(transaction.GetDbTransaction(), cancellationToken);

        var order = await LockedOrderAsync(id, cancellationToken);
        if (order is null || !await dataScope.SeesAsync(order.WarehouseId, cancellationToken))
        {
            return Result.Failure<InvoiceView>(OrderNotFound(id));
        }

        if (order.DeletionMarked)
        {
            return Result.Failure<InvoiceView>(Marked);
        }

        // Compared under the order lock: an order changed elsewhere since the caller read it is not sold from unseen (decision 122).
        if (input.Version is { } seen && seen != order.Version)
        {
            return Result.Failure<InvoiceView>(Stale);
        }

        // What is left is asked of the invoices, not of the stored status: an invoice edited or marked since gave some of it back.
        var before = await SalesOfAsync(order.Id, cancellationToken);
        if (before.EverythingSold)
        {
            return Result.Failure<InvoiceView>(AlreadyInvoiced);
        }

        // Asked under the order lock, so the money that opens the choice is still on the order when the sale commits.
        var cheaper = input.Lines?.Any(line => line.UseTodayPrice) == true
            ? await TodayPricesAsync(order.Id.Value, order.PriceListId, before.Lines, cancellationToken)
            : [];
        var goods = input.Lines is null
            ? new Dictionary<Guid, string>()
            : await products.GetNamesAsync([.. before.Lines.Select(line => line.ProductId).Distinct()], cancellationToken);
        var picked = SellLines(before, input.Lines, cheaper, goods);
        if (picked.IsFailure)
        {
            return Result.Failure<InvoiceView>(picked.Error!);
        }

        // What was already checked is what this sale takes at the order's own price and discount: today's order, at today's prices, so a
        // part of a line at its price passes. A line sent at another price or discount is held to the limit, and no line left out of the
        // sale answers for one in it. An order of another day, or dated today but last saved earlier, is compared again, so that an order
        // written before a price rise does not sell at the old price (decision 84). Money taken on the order keeps its prices, whatever
        // the day (decision 85): they were checked when the first of it was taken.
        var ofToday = await OfTodayAsync(order, cancellationToken);
        var heldByDeposit = !ofToday && (await orderMoney.GetAsync(id, cancellationToken)).NetReceived;

        var invoice = await CreateInvoiceAsync(
            new InvoiceInput(
                order.CustomerId,
                input.IssueDate,
                input.SaleDate,
                // An invoice made without naming a warehouse takes the order's: the reservation moves with the goods.
                input.WarehouseId != Guid.Empty ? input.WarehouseId : order.WarehouseId ?? Guid.Empty,
                [.. picked.Value.Select(sale => sale.Line)],
                // The order's comment and price list travel to its invoice, with the prices as they were typed: nothing is looked up again.
                Comment: order.Comment,
                PriceListId: order.PriceListId),
            order.Id,
            cancellationToken,
            // The order's marks travel inside the server, never in the body: the same lines, the same prices (GH #775).
            passedMarks: [.. picked.Value.Select(sale => sale.PriceDocumentId)],
            checkedLines: ofToday || heldByDeposit ? [.. picked.Value.Select(sale => sale.AsOrdered).OfType<PricedLine>()] : [],
            heldByDeposit: heldByDeposit,
            // A price the caller sent is held to the list; the order's own and the one the server found today are not.
            serverPriced: [.. picked.Value.Select(sale => sale.AsOrdered ?? sale.AtToday).OfType<PricedLine>()]);
        if (invoice.IsFailure)
        {
            return invoice;
        }

        try
        {
            await RecalculateAsync(order, cancellationToken);
            await audit.WriteAsync([PartSale(order, invoice.Value)], db, cancellationToken);
            await transaction.CommitAsync(cancellationToken);
        }
        catch (DbUpdateConcurrencyException)
        {
            db.ChangeTracker.Clear();
            return Result.Failure<InvoiceView>(Stale);
        }

        return invoice;
    }

    public async Task<Result<OrderView>> SetOrderDeletionMarkAsync(Guid id, bool marked, CancellationToken cancellationToken)
    {
        // The order lock is the one a sale takes, so a mark and a sale of the same order queue: the second one reads what the first
        // one committed, and the CHECK on the table backs "marked, so not invoiced" up for any other writer.
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        var order = await LockedOrderAsync(id, cancellationToken);
        if (order is null || !await dataScope.SeesAsync(order.WarehouseId, cancellationToken))
        {
            return Result.Failure<OrderView>(OrderNotFound(id));
        }

        // A draft invoice still counts on the order. Posted ones do not stand in the way: marking closes the rest of a part-sold order.
        if (marked
            && order.IsDraft
            && await LiveInvoicesOf(order.Id).AnyAsync(invoice => invoice.Status == InvoiceStatus.Draft, cancellationToken))
        {
            return Result.Failure<OrderView>(HasDocuments("The order has a draft invoice; post it or mark it for deletion first."));
        }

        if (marked
            && order is { IsDraft: true, DeletionMarked: false }
            && (await SentAsync(order.Id, cancellationToken)).Any(piece => piece.OnTheWay > 0m))
        {
            return Result.Failure<OrderView>(HasDocuments("Goods of this order are on the way; receive them first."));
        }

        if (marked && order is { IsDraft: true, DeletionMarked: false } && (await orderMoney.GetAsync(id, cancellationToken)).Held)
        {
            return Result.Failure<OrderView>(MoneyHeldMark);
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

    public async Task<Result<int>> CountInvoicesAsync(InvoiceFilter filter, CancellationToken cancellationToken)
    {
        var matched = await InvoicesMatchingAsync(filter, cancellationToken);
        return matched.IsSuccess
            ? Result.Success(await matched.Value.CountAsync(cancellationToken))
            : Result.Failure<int>(matched.Error!);
    }

    public async Task<Result<IReadOnlyList<InvoiceView>>> ListInvoicesAsync(InvoiceFilter filter, CancellationToken cancellationToken)
    {
        var matched = await InvoicesMatchingAsync(filter, cancellationToken);
        if (matched.IsFailure)
        {
            return Result.Failure<IReadOnlyList<InvoiceView>>(matched.Error!);
        }

        var take = Math.Clamp(filter.Limit, 1, filter.MaxLimit);
        var query = matched.Value;

        // Newest first: the ids are version-7 GUIDs, so the id order is the creation order, and the cursor is the last id of a page.
        if (filter.Cursor is { } before)
        {
            query = query.Where(invoice => invoice.Id < new InvoiceId(before));
        }

        query = query.OrderByDescending(invoice => invoice.Id).Take(take);
        if (Search(filter.Query) is not null)
        {
            // The ids first, from the search index alone, then the rows: the index filters only when nothing else is asked of it.
            var ids = await query.Select(invoice => invoice.Id).ToListAsync(cancellationToken);
            query = db.Invoices.AsNoTracking().Where(invoice => ids.Contains(invoice.Id)).OrderByDescending(invoice => invoice.Id);
        }

        var invoices = await query.ToListAsync(cancellationToken);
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

    /// <summary>The documents the member may see that the filter matches, before the cursor and the page limit.</summary>
    private async Task<Result<IQueryable<Invoice>>> InvoicesMatchingAsync(InvoiceFilter filter, CancellationToken cancellationToken)
    {
        if (SearchRefusal(filter.Query) is { } refusal)
        {
            return Result.Failure<IQueryable<Invoice>>(refusal);
        }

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
                return Result.Failure<IQueryable<Invoice>>(new Error("sales.kind_invalid", "A kind is 'invoice' or 'credit_note'."));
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
                return Result.Failure<IQueryable<Invoice>>(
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
            var matching = await partyNames.EveryIdByNameAsync(text, cancellationToken);
            // Without the letters of Azerbaijani too, so sefeq finds Şəfəq; the stored columns are folded the same way.
            var patterns = LikePattern.ContainsWords(text);
            // Goods and amounts are not in the search index, so they are asked only when the text can be one of them (decision 221):
            // a buyer without the paper knows what was bought and for how much. A number alone is an amount, never goods: "50"
            // would otherwise find every sale of a 50 kg sack.
            if (AmountText.Read(text) is { } amount)
            {
                var ofTotal = db.Invoices.AsNoTracking().Where(invoice => invoice.GrossAmount == amount).Select(invoice => invoice.Id);
                query = query.Where(invoice =>
                    matching.Contains(invoice.CustomerId)
                    || patterns.All(pattern => EF.Functions.Like(EF.Property<string>(invoice, SalesDbContext.SearchNumber), pattern))
                    || patterns.All(pattern => EF.Functions.Like(EF.Property<string>(invoice, SalesDbContext.SearchBuyer), pattern))
                    || ofTotal.Contains(invoice.Id));
            }
            else if (await GoodsNamedAsync(text, cancellationToken) is { Length: > 0 } goods)
            {
                // Asked of each invoice through the index of its lines. A list of the invoices that hold the goods outgrows
                // work_mem when the word is common, and PostgreSQL then reads that list again for every invoice.
                query = query.Where(invoice =>
                    matching.Contains(invoice.CustomerId)
                    || patterns.All(pattern => EF.Functions.Like(EF.Property<string>(invoice, SalesDbContext.SearchNumber), pattern))
                    || patterns.All(pattern => EF.Functions.Like(EF.Property<string>(invoice, SalesDbContext.SearchBuyer), pattern))
                    || db.InvoiceLines.Any(line => line.InvoiceId == invoice.Id && goods.Contains(line.ProductId)));
            }
            else
            {
                query = query.Where(invoice =>
                    matching.Contains(invoice.CustomerId)
                    || patterns.All(pattern => EF.Functions.Like(EF.Property<string>(invoice, SalesDbContext.SearchNumber), pattern))
                    || patterns.All(pattern => EF.Functions.Like(EF.Property<string>(invoice, SalesDbContext.SearchBuyer), pattern)));
            }
        }

        return Result.Success(query);
    }

    /// <summary>
    /// The products of this name; none for a text too short to ask. The product's own name is stored folded: folding the name on
    /// every line takes seconds in a large company. The search answers codes too, and a row shows none.
    /// </summary>
    private async Task<Guid[]> GoodsNamedAsync(string text, CancellationToken cancellationToken)
    {
        if (text.Length < MinGoodsText)
        {
            return [];
        }

        var words = LikePattern.SearchWords(text);
        return
        [
            .. (await products.SearchAsync(text, int.MaxValue, cancellationToken))
                .Where(product => LikePattern.HasWords(product.Name, words))
                .Select(product => product.Id),
        ];
    }

    /// <summary>The shortest text searched among the goods: one letter is in most of their names.</summary>
    private const int MinGoodsText = 2;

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
        var view = await WithReferencesAsync(invoice, lines, cancellationToken);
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
            .GroupBy(line => new { line.ProductId, line.ProductName, line.CharacteristicId, line.CharacteristicText })
            .Select(group => new
            {
                group.Key.ProductId,
                group.Key.ProductName,
                group.Key.CharacteristicId,
                group.Key.CharacteristicText,
                Quantity = group.Sum(line => line.Quantity),
            })
            .ToListAsync(cancellationToken);
        if (requested.Count == 0)
        {
            return Result.Success(new InvoiceAvailabilityView(invoice.Id.Value, invoice.WarehouseId, []));
        }

        // This invoice's own reservation is what it asks for, not what others hold, so it is left out; orders without a warehouse are
        // not in any warehouse's figure.
        var held = await reservations.HeldAsync(invoice.Id, invoice.WarehouseId, cancellationToken);
        var ofValues = await characteristicLines.InWarehouseAsync(
            invoice.WarehouseId,
            [.. requested.Where(row => row.CharacteristicId is not null).Select(row => row.ProductId).Distinct()],
            cancellationToken);
        var lines = new List<AvailabilityLineView>();
        foreach (var row in requested
            .OrderBy(row => row.ProductName, StringComparer.Ordinal)
            .ThenBy(row => row.ProductId)
            .ThenBy(row => row.CharacteristicText, StringComparer.Ordinal))
        {
            // A line that names a value is covered by that value's stock and what is reserved of it, any other by the whole balance.
            var onHand = row.CharacteristicId is { } value
                ? ofValues.Where(stocked => stocked.ProductId == row.ProductId && stocked.CharacteristicId == value).Sum(stocked => stocked.Quantity)
                : (await stockBalances.GetBalanceAsync(invoice.WarehouseId, row.ProductId, cancellationToken)).Quantity;
            var reserved = held
                .Where(other => other.ProductId == row.ProductId
                    && (row.CharacteristicId is null || other.CharacteristicId == row.CharacteristicId))
                .Sum(other => other.Quantity);
            lines.Add(new AvailabilityLineView(
                row.ProductId,
                row.ProductName,
                row.Quantity,
                onHand,
                reserved,
                row.CharacteristicId,
                row.CharacteristicText));
        }

        return Result.Success(new InvoiceAvailabilityView(invoice.Id.Value, invoice.WarehouseId, lines));
    }

    public async Task<Result> CheckStockAsync(InvoiceInput input, CancellationToken cancellationToken)
    {
        if (tenant.Current is null)
        {
            return Result.Failure(TenantRequired);
        }

        if (input.WarehouseId == Guid.Empty)
        {
            return Result.Success();
        }

        if (!await dataScope.SeesAsync(input.WarehouseId, cancellationToken))
        {
            return Result.Failure(SalesScope.OutOfScope);
        }

        // Only goods leave stock: each of them with its place among the lines sent, which a refusal points at.
        var goods = new List<StockPostingLine>();
        var places = new List<int>();
        var sent = input.Lines ?? [];
        foreach (var (index, line) in sent.Index())
        {
            if (await products.GetAsync(line.ProductId, cancellationToken) is not { } product)
            {
                return Result.Failure(ProductInvalid(index));
            }

            if (product.Kind == ProductKinds.Goods)
            {
                goods.Add(new StockPostingLine(
                    line.ProductId, PriceFloor.Stored(line.Quantity), null, CharacteristicId: line.CharacteristicId));
                places.Add(index);
            }
        }

        var checkedGoods = await stock.CheckIssueAsync(input.WarehouseId, goods, input.IssueDate, cancellationToken);
        if (checkedGoods.IsSuccess)
        {
            return checkedGoods;
        }

        return Result.Failure(
            await DateRefusalAsync(input.IssueDate, input.SaleDate, cancellationToken)
            ?? OnInvoiceLines(checkedGoods.Error!, sent.Count, places));
    }

    public async Task<Result> CheckStockAsync(Guid id, CancellationToken cancellationToken)
    {
        var invoice = await db.Invoices.AsNoTracking().FirstOrDefaultAsync(entity => entity.Id == new InvoiceId(id), cancellationToken);
        if (invoice is null || !await dataScope.SeesAsync(invoice.WarehouseId, cancellationToken))
        {
            return Result.Failure(InvoiceNotFound(id));
        }

        if (invoice.Kind != InvoiceKind.Invoice || !invoice.IsDraft)
        {
            return Result.Success();
        }

        var lines = await db.InvoiceLines.AsNoTracking()
            .Where(line => line.InvoiceId == invoice.Id)
            .OrderBy(line => line.LineNo)
            .ToListAsync(cancellationToken);
        var goods = lines.Where(line => line.ProductKind == ProductKinds.Goods).ToList();
        var checkedGoods = await stock.CheckIssueAsync(
            invoice.WarehouseId,
            [.. goods.Select(line => new StockPostingLine(line.ProductId, line.Quantity, null, CharacteristicId: line.CharacteristicId))],
            invoice.IssueDate,
            cancellationToken);
        if (checkedGoods.IsSuccess)
        {
            return checkedGoods;
        }

        // Posting refuses the date before it looks at goods, so the check says that first: stock advice would be no use (GH #1636).
        if (await DateRefusalAsync(invoice.IssueDate, invoice.SaleDate, cancellationToken) is { } dated)
        {
            return Result.Failure(dated);
        }

        var refused = OnInvoiceLines(checkedGoods.Error!, lines.Count, [.. goods.Select(line => lines.IndexOf(line))]);
        var buyer = await parties.GetAsync(invoice.CustomerId, cancellationToken);
        return Result.Failure(await OnSaleAsync(refused, invoice, buyer, cancellationToken));
    }

    /// <summary>The date refusals posting gives an invoice before it looks at its goods, in posting's order.</summary>
    private async Task<Error?> DateRefusalAsync(DateOnly issueDate, DateOnly? saleDate, CancellationToken cancellationToken)
    {
        var today = await TodayAsync(cancellationToken);
        if (issueDate > today)
        {
            return AfterToday(issueDate, today.Value);
        }

        if (await DayRefusalAsync(issueDate, saleDate, cancellationToken) is { } backDated)
        {
            return backDated;
        }

        if (today is { } day && await priceFloor.PostingDateAsync(issueDate, day, cancellationToken) is { } notToday)
        {
            return notToday;
        }

        // The closing date is read only under its lock, which this short transaction gives back at once.
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        var closing = await closingDate.LockAsync(transaction.GetDbTransaction(), cancellationToken);
        return ClosedPeriod.Refusal(issueDate, closing, "/issueDate");
    }

    private static Error AfterToday(DateOnly issueDate, DateOnly today)
    {
        var message = string.Create(
            CultureInfo.InvariantCulture, $"The issue date {issueDate:yyyy-MM-dd} is after today ({today:yyyy-MM-dd}).");
        return new Error(
            "sales.issue_date_out_of_order",
            message,
            new Dictionary<string, IReadOnlyList<string>> { ["/issueDate"] = [message] });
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
        IReadOnlyList<Guid?>? passedMarks = null,
        IReadOnlyList<PricedLine>? checkedLines = null,
        bool heldByDeposit = false,
        IReadOnlyList<PricedLine>? serverPriced = null)
    {
        input = input with { Lines = AsStored(input.Lines) };
        if (tenant.Current is not { } tenantId)
        {
            return Result.Failure<InvoiceView>(TenantRequired);
        }

        if (!await dataScope.SeesAsync(input.WarehouseId, cancellationToken))
        {
            return Result.Failure<InvoiceView>(SalesScope.OutOfScope);
        }

        if (FarInvoiceDates(input.IssueDate, input.SaleDate, input.DueDate) is { } farAhead)
        {
            return Result.Failure<InvoiceView>(farAhead);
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

        // A new invoice starts with the member's own list; one made from an order takes the order's, even when that is none.
        if (orderId is null)
        {
            input = input with { PriceListId = input.PriceListId ?? await priceFloor.StartingListAsync(cancellationToken) };
        }

        // An order's list was checked when the order was saved, and is copied as it is.
        if (orderId is null && await PriceListAsync(input.PriceListId, cancellationToken) is { } unlisted)
        {
            return Result.Failure<InvoiceView>(unlisted);
        }

        // An order's comment was checked when the order was saved, and is copied as it is: an older one still sells.
        if ((orderId is null ? CommentRefusal(input.Comment) : null) is { } badComment)
        {
            return Result.Failure<InvoiceView>(badComment);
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

        if (await DayRefusalAsync(input.IssueDate, input.SaleDate, cancellationToken) is { } backDated)
        {
            return Result.Failure<InvoiceView>(backDated);
        }

        var selling = Selling(input.Lines);
        var allowed = await priceFloor.CheckAsync(
            new PriceFloorRequest(
                selling,
                checkedLines ?? [],
                input.IssueDate,
                tenant.UserId,
                "/issueDate",
                AlwaysToday: orderId is not null,
                List: new ListTerms(input.PriceListId, orderId is null ? null : input.PriceListId, serverPriced ?? [])),
            cancellationToken);
        if (allowed.IsFailure)
        {
            return Result.Failure<InvoiceView>(allowed.Error!);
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

        // CreateDraft starts with the fixed term; here the date the client stated applies, or else the company's own term.
        if (invoice.Value.SetDates(input.IssueDate, input.SaleDate, input.DueDate, profile.DefaultPaymentTermDays) is { IsFailure: true } dated)
        {
            return Result.Failure<InvoiceView>(dated.Error!);
        }

        invoice.Value.SetExemptionBasis(input.ExemptionBasis);
        invoice.Value.SetTotals(priced.Value.Totals);
        invoice.Value.LinesSaved(clock.UtcNow);
        await db.Invoices.AddAsync(invoice.Value, cancellationToken);
        var lines = priced.Value.Lines;
        var marks = passedMarks ?? await MarksAsync(
            input.PriceListId,
            input.IssueDate,
            [.. lines.Select(line => (line.ProductId, line.UnitPrice))],
            [],
            cancellationToken);
        // A line the member could not sell by their own limit passed only because of the order's money.
        var held = heldByDeposit ? await priceFloor.BeyondOwnLimitAsync(selling, cancellationToken) : new HashSet<int>();
        var rows = lines
            .Select((line, index) => InvoiceLine.Create(
                tenantId,
                invoice.Value.Id,
                index + 1,
                line with { PriceDocumentId = marks[index], PriceHeldByDeposit = held.Contains(index) }))
            .ToList();
        await db.InvoiceLines.AddRangeAsync(rows, cancellationToken);
        var view = await WithReferencesAsync(invoice.Value, rows, cancellationToken);
        await idempotency.RecordAsync(db, view);
        await db.SaveChangesAsync(cancellationToken);
        await priceFloor.AuditAsync(db, invoice.Value.Id.Value, selling, allowed.Value, cancellationToken);
        if (owned is not null)
        {
            await owned.CommitAsync(cancellationToken);
        }

        return Result.Success(view);
    }

    public async Task<Result<InvoicePreview>> PreviewInvoiceAsync(InvoiceInput input, CancellationToken cancellationToken)
    {
        input = input with { Lines = AsStored(input.Lines) };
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
            : Result.Success(new InvoicePreview(profile.BaseCurrency.Code, priced.Value.Lines, priced.Value.Totals, priced.Value.IsVatPayer));
    }

    public async Task<Result<InvoiceView>> UpdateInvoiceAsync(Guid id, InvoiceInput input, CancellationToken cancellationToken)
    {
        input = input with { Lines = AsStored(input.Lines) };

        // Locked before the lines change and inside this command's transaction, the same order a posting takes header and lines, so
        // a draft edit that races a post queues behind it; the post's status then reaches this change as a conflict. The company row
        // comes before the invoice's, as in the posting.
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        var closing = await closingDate.LockAsync(transaction.GetDbTransaction(), cancellationToken);
        var order = await LockedOrderOfAsync(new InvoiceId(id), cancellationToken);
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

        if (order is not null && input.CustomerId != order.CustomerId)
        {
            return Result.Failure<InvoiceView>(CustomerFixed);
        }

        if (FarInvoiceDates(input.IssueDate, input.SaleDate, input.DueDate) is { } farAhead)
        {
            return Result.Failure<InvoiceView>(farAhead);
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

        if (await DayRefusalAsync(input.IssueDate, input.SaleDate, cancellationToken) is { } backDated)
        {
            return Result.Failure<InvoiceView>(backDated);
        }

        // Compared before the header changes: only a line of the same customer, date and list is still the same sale.
        var existing = await db.InvoiceLines.Where(line => line.InvoiceId == invoice.Id).ToListAsync(cancellationToken);
        var sameCustomer = invoice.CustomerId == input.CustomerId;
        var sameHeader = sameCustomer && invoice.IssueDate == input.IssueDate;
        var stale = await PricedEarlierAsync(input.IssueDate, invoice.UpdatedAt, cancellationToken);
        var selling = Selling(input.Lines);
        // Money taken on the order keeps its prices when the draft's date or another term changes (decision 85). The date itself is still
        // asked, as it is of every line that is not simply kept.
        var paidOrder = order is not null && (await orderMoney.GetAsync(order.Id.Value, cancellationToken)).NetReceived ? order : null;
        var asSaved = AsSaved();
        var atOrder = await AtOrderAsync(asSaved);
        var list = await priceFloor.ListOfChangeAsync(input.PriceListId, selling, [.. asSaved, .. atOrder], cancellationToken);
        if (list != input.PriceListId)
        {
            input = input with { PriceListId = list };
            asSaved = AsSaved();
            atOrder = await AtOrderAsync(asSaved);
        }

        var kept = stale ? [] : asSaved;
        var asOrdered = stale ? await AtOrderAsync([]) : atOrder;
        var allowed = await priceFloor.CheckAsync(
            new PriceFloorRequest(
                selling,
                [.. kept, .. asOrdered],
                input.IssueDate,
                invoice.CreatedBy,
                "/issueDate",
                AlwaysToday: asOrdered.Count > 0,
                List: new ListTerms(input.PriceListId, sameCustomer ? invoice.PriceListId : null, [.. asSaved, .. atOrder])),
            cancellationToken);
        if (allowed.IsFailure)
        {
            return Result.Failure<InvoiceView>(allowed.Error!);
        }

        var profile = await profiles.GetCurrentAsync(cancellationToken);
        var dated = invoice.SetDates(input.IssueDate, input.SaleDate, input.DueDate, profile?.DefaultPaymentTermDays);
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

        if (CommentRefusal(input.Comment) is { } badComment)
        {
            return Result.Failure<InvoiceView>(badComment);
        }

        var previousInvoiceList = invoice.PriceListId;
        invoice.SetComment(input.Comment);
        invoice.SetPriceList(input.PriceListId);
        invoice.SetVatStatus(priced.Value.IsVatPayer);
        invoice.SetExemptionBasis(input.ExemptionBasis);
        invoice.SetTotals(priced.Value.Totals);
        invoice.LinesSaved(clock.UtcNow);

        // The same order as an order's lines: (invoice_id, line_no) is unique, so the old lines are deleted first, and both
        // statements share the transaction opened above.
        try
        {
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
            var held = await HeldByDepositAsync(order, existing, selling, kept, asOrdered, cancellationToken);
            db.InvoiceLines.RemoveRange(existing);
            await db.SaveChangesAsync(cancellationToken);

            var rows = priced.Value.Lines
                .Select((line, index) => InvoiceLine.Create(
                    invoice.TenantId,
                    invoice.Id,
                    index + 1,
                    line with { PriceDocumentId = marks[index], PriceHeldByDeposit = held[index] }))
                .ToList();
            await db.InvoiceLines.AddRangeAsync(rows, cancellationToken);
            await db.SaveChangesAsync(cancellationToken);
            await priceFloor.AuditAsync(db, invoice.Id.Value, selling, allowed.Value, cancellationToken);

            // An edited invoice of an order sells more or less of it than before: the order is invoiced, or open again.
            if (order is not null)
            {
                await RecalculateAsync(order, cancellationToken);
            }

            await transaction.CommitAsync(cancellationToken);
            return Result.Success(await WithReferencesAsync(invoice, rows, cancellationToken));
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

        List<PricedLine> AsSaved() => sameHeader && invoice.PriceListId == input.PriceListId ? Selling(existing) : [];

        async Task<List<PricedLine>> AtOrderAsync(IReadOnlyList<PricedLine> besides) =>
            paidOrder is null ? [] : await AsOrderedAsync(paidOrder.Id, invoice.Id, selling, besides, cancellationToken);
    }

    public async Task<Result<InvoicePreview>> PreviewCreditNoteAsync(Guid invoiceId, CreditNoteInput input, CancellationToken cancellationToken)
    {
        if (tenant.Current is null)
        {
            return Result.Failure<InvoicePreview>(TenantRequired);
        }

        var corrected = await db.Invoices.AsNoTracking()
            .FirstOrDefaultAsync(entity => entity.Id == new InvoiceId(invoiceId), cancellationToken);
        if (corrected is null || !await dataScope.SeesAsync(corrected.WarehouseId, cancellationToken))
        {
            return Result.Failure<InvoicePreview>(InvoiceNotFound(invoiceId));
        }

        if (corrected.Kind != InvoiceKind.Invoice || corrected.Status != InvoiceStatus.Posted)
        {
            return Result.Failure<InvoicePreview>(NotPosted);
        }

        var original = await db.InvoiceLines.AsNoTracking()
            .Where(line => line.InvoiceId == corrected.Id)
            .OrderBy(line => line.LineNo)
            .ToListAsync(cancellationToken);
        var state = await CreditStateAsync(corrected.Id.Value, cancellationToken);
        var policy = await vatPolicies.GetAsync(input.IssueDate ?? corrected.IssueDate, cancellationToken);
        var profile = await profiles.GetCurrentAsync(cancellationToken);
        if (policy is null || profile is null)
        {
            return Result.Failure<InvoicePreview>(new Error("sales.vat_policy_missing", "The company has no VAT policy on the document's date."));
        }

        // The dates and the price floor are not asked: they change no amount, and the save refuses them.
        var computed = PriceCredit(input, original, state, policy, profile.BaseCurrency);
        return computed.IsFailure
            ? Result.Failure<InvoicePreview>(computed.Error!)
            : Result.Success(new InvoicePreview(
                profile.BaseCurrency.Code,
                WithAmounts(computed.Value.Requested, computed.Value.Amounts),
                computed.Value.Amounts.Totals,
                corrected.IsVatPayer));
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
            return Result.Failure<InvoiceView>(NotPosted);
        }

        var original = await db.InvoiceLines.AsNoTracking()
            .Where(line => line.InvoiceId == corrected.Id)
            .OrderBy(line => line.LineNo)
            .ToListAsync(cancellationToken);
        var state = await CreditStateAsync(corrected.Id.Value, cancellationToken);

        // A return is written on the day the goods come back: with no date sent, a member limited to shops gets today (decision 94).
        if (input.IssueDate is null
            && (await dataScope.GetAsync(cancellationToken)).IsRestricted
            && await TodayAsync(cancellationToken) is { } writtenOn)
        {
            input = input with { IssueDate = writtenOn };
        }

        if (FarInvoiceDates(input.IssueDate) is { } farAhead)
        {
            return Result.Failure<InvoiceView>(farAhead);
        }

        if (input.IssueDate is { } chosen && await DayRefusalAsync(chosen, null, cancellationToken) is { } backDated)
        {
            return Result.Failure<InvoiceView>(backDated);
        }

        // Decision 150: a correction is never dated before the sale it corrects; with no date sent the note takes that sale's date.
        if (input.IssueDate is { } dated && dated < corrected.IssueDate)
        {
            return Result.Failure<InvoiceView>(BeforeInvoice(dated, corrected.IssueDate));
        }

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

        var computed = PriceCredit(input, original, state, policy, profile.BaseCurrency);
        if (computed.IsFailure)
        {
            return Result.Failure<InvoiceView>(computed.Error!);
        }

        var correctedLines = computed.Value.Requested;
        var amounts = computed.Value.Amounts;

        // A new price is a sale price again: compared on the invoice's own day, and no document date is asked for (decision 83). A return
        // keeps the price the goods were sold at.
        List<PricedLine> selling = input.Kind == CreditKind.Price
            ? [.. correctedLines.Select(line => new PricedLine(line.ProductId, line.Quantity, line.NewUnitPrice!.Value, line.DiscountPercent))]
            : [];
        IReadOnlyList<int> below = [];
        if (input.Kind == CreditKind.Price)
        {
            var allowed = await priceFloor.CheckAsync(
                new PriceFloorRequest(selling, [], corrected.IssueDate, tenant.UserId, DateField: null, PriceField: "newUnitPrice"),
                cancellationToken);
            if (allowed.IsFailure)
            {
                return Result.Failure<InvoiceView>(allowed.Error!);
            }

            below = allowed.Value;
        }

        var priced = WithAmounts(correctedLines, amounts);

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
        note.Value.SetTotals(amounts.Totals);
        await db.Invoices.AddAsync(note.Value, cancellationToken);
        var rows = priced.Select((line, index) => InvoiceLine.Create(tenantId, note.Value.Id, index + 1, line)).ToList();
        await db.InvoiceLines.AddRangeAsync(rows, cancellationToken);
        var view = View(note.Value, rows);
        await idempotency.RecordAsync(db, view);
        await db.SaveChangesAsync(cancellationToken);
        await priceFloor.AuditAsync(db, note.Value.Id.Value, selling, below, cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return Result.Success(view);
    }

    /// <summary>
    /// The lines a credit note asks for, checked against what is left on the invoice, and their amounts: one path for the draft that
    /// is saved and for the preview before it, so the two cannot differ (ERPCO-804).
    /// </summary>
    private static Result<PricedCredit> PriceCredit(
        CreditNoteInput input,
        IReadOnlyList<InvoiceLine> original,
        Dictionary<Guid, CreditLineState> state,
        VatPolicy policy,
        Currency currency)
    {
        var credited = Returned(state);
        var requested = input.Lines ?? [];
        if (requested.Count == 0)
        {
            return Result.Failure<PricedCredit>(new Error("sales.lines_invalid", "A credit note corrects at least one line.", null));
        }

        var correctedLines = new List<LineDraft>(requested.Count);
        var faults = new List<LineFault>();
        var named = new HashSet<Guid>();
        foreach (var (index, line) in requested.Index())
        {
            var row = index + 1;
            var source = original.FirstOrDefault(candidate => candidate.Id == new InvoiceLineId(line.InvoiceLineId));
            var again = !named.Add(line.InvoiceLineId);
            if (source is null)
            {
                faults.Add(new(row, "sales.line_invalid", "invoiceLineId", $"Line {row}: not a line of this invoice."));
                continue;
            }

            if (input.Kind == CreditKind.Return && source.ProductKind != ProductKinds.Goods)
            {
                faults.Add(NotGoodsFault(row, source.ProductName));
                continue;
            }

            if (input.Kind == CreditKind.Price != line.NewUnitPrice is not null)
            {
                faults.Add(new(
                    row,
                    "sales.lines_invalid",
                    "newUnitPrice",
                    $"Line {row} ({source.ProductName}): a price change names a new unit price, and a return does not.",
                    source.ProductName));
                continue;
            }

            // What is left on the line, at the price the latest posted price change left it at. A price change covers all
            // of it; a return takes part of it, at that price.
            var alreadyCredited = credited.GetValueOrDefault(source.Id.Value);
            var remaining = source.Quantity - alreadyCredited;
            var quantity = input.Kind == CreditKind.Price ? remaining : line.Quantity;
            var left = new CreditSourceLine(
                source.Id.Value,
                remaining,
                CurrentPrice(source, state),
                source.DiscountPercent,
                source.VatRateCode,
                source.VatCategory);
            if (CreditNoteAmounts.FaultOf(left, new CreditRequest(source.Id.Value, quantity, line.NewUnitPrice), again) is { } wrong)
            {
                faults.Add(new(
                    row,
                    wrong.Code,
                    wrong.Field,
                    $"Line {row} ({source.ProductName}): {wrong.Reason}",
                    source.ProductName,
                    wrong.Typed,
                    wrong.Allowed));
                continue;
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
                line.NewUnitPrice is { } lowered ? PriceFloor.Stored(lowered) : null,
                CharacteristicId: source.CharacteristicId,
                CharacteristicText: source.CharacteristicText));
        }

        if (faults.Count > 0)
        {
            return Result.Failure<PricedCredit>(LineFaults(faults));
        }

        // Q15-A, the difference method: what the invoice printed before this credit minus what it prints after it.
        var amounts = CreditNoteAmounts.Calculate(
            Sources(original, state),
            credited,
            [.. correctedLines.Select(line => new CreditRequest(line.CorrectsLineId!.Value.Value, line.Quantity, line.NewUnitPrice))],
            policy,
            currency);
        if (amounts.IsFailure)
        {
            return Result.Failure<PricedCredit>(amounts.Error!);
        }

        return Result.Success(new PricedCredit(correctedLines, amounts.Value));
    }

    private static List<LineDraft> WithAmounts(IReadOnlyList<LineDraft> lines, CreditAmounts amounts)
    {
        var byId = amounts.Lines.ToDictionary(line => line.Id);
        return [.. lines.Select(line => line with
        {
            Net = byId[line.CorrectsLineId!.Value.Value].Net,
            Vat = byId[line.CorrectsLineId!.Value.Value].Vat,
            Gross = byId[line.CorrectsLineId!.Value.Value].Gross,
        })];
    }

    private sealed record PricedCredit(IReadOnlyList<LineDraft> Requested, CreditAmounts Amounts);

    public async Task<Result<InvoiceView>> SetInvoiceDeletionMarkAsync(Guid id, bool marked, CancellationToken cancellationToken)
    {
        // The row lock is the one a posting takes, so a mark and a posting of the same draft queue for the row: whichever commits
        // second reads the other's status and refuses. The CHECK on the table backs that up for any other writer.
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        var order = await LockedOrderOfAsync(new InvoiceId(id), cancellationToken);
        var invoice = await db.Invoices
            .FromSql($"SELECT * FROM sales.invoices WHERE id = {id} FOR UPDATE")
            .SingleOrDefaultAsync(cancellationToken);
        if (invoice is null || !await dataScope.SeesAsync(invoice.WarehouseId, cancellationToken))
        {
            return Result.Failure<InvoiceView>(InvoiceNotFound(id));
        }

        var wasMarked = invoice.DeletionMarked;
        var changed = invoice.SetDeletionMark(marked);
        if (changed.IsFailure)
        {
            return Result.Failure<InvoiceView>(changed.Error!);
        }

        // Bringing an invoice back takes from its order again, so the order must still have room for it, at its price.
        var returned = new ReturnedSale([], []);
        if (order is not null && wasMarked && !marked)
        {
            var taken = await ReturnToOrderAsync(order, invoice, cancellationToken);
            if (taken.IsFailure)
            {
                return Result.Failure<InvoiceView>(taken.Error!);
            }

            returned = taken.Value;
        }

        try
        {
            await db.SaveChangesAsync(cancellationToken);
            await priceFloor.AuditAsync(db, invoice.Id.Value, returned.Lines, returned.LetThrough, cancellationToken);
            // A repeated mark or unmark changes nothing, so the order and its version stay.
            if (order is not null && wasMarked != marked)
            {
                await RecalculateAsync(order, cancellationToken);
            }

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
        return Result.Success(await WithReferencesAsync(invoice, lines, cancellationToken));
    }

    public async Task<Result<InvoiceView>> PostAsync(
        Guid invoiceId,
        Guid? employeeId,
        int? version,
        InvoicePaymentInput? payment,
        CancellationToken cancellationToken)
    {
        try
        {
            return await PostCommandAsync(invoiceId, employeeId, version, payment, cancellationToken);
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
        InvoicePaymentInput? payment,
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

        // An invoice made from an order posts under that order's lock, taken before the invoice row as by every writer of the order.
        var order = await LockOrderOfAsync(new InvoiceId(invoiceId), cancellationToken);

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
            return Result.Failure<InvoiceView>(payment is null
                ? new Error("sales.invoice_posted", "The invoice is already posted.")
                : PaymentOnPosted(invoice));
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

        var buyer = await parties.GetAsync(invoice.CustomerId, cancellationToken);
        if (await RetailBuyerRefusalAsync(invoice, buyer, payment, cancellationToken) is { } notHere)
        {
            return Refuse(invoice, notHere);
        }

        // A draft outlives its check at saving: the customer may have been switched off since. A customer never loses the role, so
        // that is all there is to ask again. A credit note still posts: a return or a price correction is owed to them all the same.
        if (invoice.Kind == InvoiceKind.Invoice && buyer is not { IsActive: true })
        {
            return Refuse(invoice, CustomerSwitchedOff(buyer, order is not null));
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
            return Refuse(invoice, AfterToday(invoice.IssueDate, today));
        }

        // Without a date the money came in today.
        var paidOn = payment?.Date ?? today;

        // Decisions 94 and 149: a member limited to shops does not put a document of another day into the books, whoever drafted it.
        // A credit note's sale date is the day of the sale it corrects, so only an invoice's is asked.
        if (await DayRefusalAsync(
                invoice.IssueDate, invoice.Kind == InvoiceKind.Invoice ? invoice.SaleDate : null, cancellationToken) is { } backDated)
        {
            return Refuse(invoice, backDated.Code == DateNotToday && invoice.Kind == InvoiceKind.CreditNote
                ? backDated with
                {
                    Message = "The credit note is not dated today: create a new credit note and mark this one for deletion.",
                }
                : backDated);
        }

        // Decision 150, asked again: a draft made before the rule may still be dated before its invoice.
        if (invoice.Kind == InvoiceKind.CreditNote && invoice.CorrectsInvoiceId is { } sold)
        {
            var soldOn = await db.Invoices.AsNoTracking()
                .Where(entity => entity.Id == sold)
                .Select(entity => entity.IssueDate)
                .SingleAsync(cancellationToken);
            if (invoice.IssueDate < soldOn)
            {
                return Refuse(invoice, BeforeInvoice(invoice.IssueDate, soldOn) with
                {
                    Message = "The credit note is dated before its invoice: create a new credit note and mark this one for deletion.",
                });
            }
        }

        // A member with a price limit posts an invoice only on its own day: a draft kept for days would sell at an old price
        // (decision 84).
        if (invoice.Kind == InvoiceKind.Invoice
            && await priceFloor.PostingDateAsync(invoice.IssueDate, today, cancellationToken) is { } notToday)
        {
            return Refuse(invoice, notToday);
        }

        // Checked again under the locks (GH #786): the period may have been closed since the draft was saved.
        if (ClosedPeriod.Refusal(invoice.IssueDate, closing) is { } closed)
        {
            // A credit-note draft cannot be changed, so its refusal says what to do instead.
            return Refuse(invoice, invoice.Kind == InvoiceKind.CreditNote
                ? closed with
                {
                    Code = "sales.credit_note_period_closed",
                    Message = string.Create(
                        CultureInfo.InvariantCulture,
                        $"The credit note of {invoice.IssueDate:yyyy-MM-dd} was not posted: the books are closed until {closed.Extensions?["closedUntil"]}. Ask an administrator to move the closing date back, or create a new credit note with a later date and mark this one for deletion."),
                }
                : closed);
        }

        // Q18, the verified PL limit: the supply happened at most 60 days before the issue date (art. 106i ust. 7). DE keeps no
        // refusal here: the researched limit is a warning, and no code enforces warnings in v0.1.
        if (profile.CountryCode == "PL" && invoice.SaleDate > invoice.IssueDate.AddDays(60))
        {
            return Refuse(invoice, SaleDateTooLate(invoice.SaleDate, invoice.IssueDate));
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

        // Q23: the seller's tax id is printed on the document in PL, DE and AZ; a company without one cannot post there. In AZ a
        // company that is not a VAT payer is the exception (decision 100): the print leaves the line out. UA prints the id when
        // present, and small-business sellers are out of scope, so a missing id is their signal, not a silent blank field.
        // The flag is the document's own. It comes after the comparison above: a draft priced under the old status is to be saved
        // again, not told to set a tax id the company does not need.
        if (string.IsNullOrWhiteSpace(profile.TaxId)
            && (profile.CountryCode is "PL" or "DE" || (profile.CountryCode == "AZ" && invoice.IsVatPayer)))
        {
            return Refuse(invoice, new Error(
                "sales.seller_tax_id_missing",
                $"A document posted in {profile.CountryCode} prints the seller's tax id; set it on the company profile first."));
        }

        var lines = await db.InvoiceLines
            .Where(line => line.InvoiceId == invoice.Id)
            .OrderBy(line => line.LineNo)
            .ToListAsync(cancellationToken);
        var soldFrom = invoice.Kind == InvoiceKind.Invoice && order is { } soldOrder
            ? await db.Orders.AsNoTracking().SingleAsync(entity => entity.Id == soldOrder, cancellationToken)
            : null;
        if (invoice.Kind == InvoiceKind.Invoice
            && await PostingPriceAsync(invoice, soldFrom, lines, today, cancellationToken) is { } outdated)
        {
            return Refuse(invoice, outdated);
        }

        if (!invoice.IsVatPayer && lines.Exists(line => line.VatCategory != VatCategory.NotSubject))
        {
            return Refuse(invoice, VatStatusChanged);
        }

        // A draft keeps the unit its quantity was typed in. A product not yet used may have changed it since (GH #938). A credit note
        // copies a posted invoice, whose products can no longer change.
        if (invoice.Kind != InvoiceKind.CreditNote)
        {
            var units = await products.GetUnitCodesAsync([.. lines.Select(line => line.ProductId).Distinct()], cancellationToken);
            var changed = lines.Index()
                .Where(row => units.TryGetValue(row.Item.ProductId, out var unit) && unit != row.Item.UnitCode)
                .Select(row => new UnitChange(row.Index, row.Item.ProductName, row.Item.UnitCode, units[row.Item.ProductId]))
                .ToList();
            if (changed.Count > 0)
            {
                return Refuse(invoice, UnitsChanged(changed));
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
            if (await StaleCreditAsync(invoice, lines, correctedLines, state, cancellationToken) is { } stale)
            {
                return Refuse(invoice, stale);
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
            var rows = string.Join(", ", lines.Where(line => line.VatCategory == VatCategory.Exempt).Select(line => line.LineNo).Order());
            return Refuse(invoice, new Error(
                "sales.exemption_basis_missing",
                $"Exempt lines: {rows}. The document must state why they are exempt from VAT: fill in the exemption basis.",
                Extensions: new Dictionary<string, object?> { ["rows"] = rows }));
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
            var facts = new Dictionary<string, object?> { ["lastDate"] = last.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) };
            var number = await NumberSeenOnAsync(tenantId, invoice.Kind, last, cancellationToken);
            if (number is not null)
            {
                facts["lastNumber"] = number;
            }

            var note = number is null ? "credit note" : $"credit note {number}";
            var newest = number is null ? "invoice" : $"invoice {number}";
            var (code, message) = invoice.Kind == InvoiceKind.CreditNote
                ? ("sales.credit_note_date_before_last",
                    $"The credit note's date {invoice.IssueDate:yyyy-MM-dd} is before the latest posted {note} ({last:yyyy-MM-dd}): create a new credit note dated that day or later and mark this one for deletion.")
                : ("sales.issue_date_before_last",
                    $"The issue date {invoice.IssueDate:yyyy-MM-dd} is before the latest posted {newest} ({last:yyyy-MM-dd}): use that date or a later one.");
            return Refuse(invoice, new Error(code, message, Extensions: facts));
        }

        // Money taken in advance on the order pays its invoice first, up to what the invoice sells of the order. The use joins this
        // transaction, so a posting refused below leaves the money on the order.
        AdvanceApplied? advance = null;
        if (order is { } made && invoice.Kind == InvoiceKind.Invoice)
        {
            var part = await OrderPartAsync(
                made,
                [.. lines.Select((line, index) => Billed(line, totals.Lines[index].Gross))],
                policy,
                profile.BaseCurrency,
                cancellationToken);
            if (part.IsFailure)
            {
                return Refuse(invoice, part.Error!);
            }

            var used = await advances.ApplyAsync(
                new AdvanceUse(
                    made.Value,
                    invoice.Id.Value,
                    invoice.CustomerId,
                    invoice.WarehouseId,
                    invoice.IssueDate,
                    new Money(part.Value, profile.BaseCurrency)),
                dbTransaction,
                cancellationToken);
            if (used.IsFailure)
            {
                return Refuse(invoice, used.Error!);
            }

            advance = used.Value;
        }

        // The retail buyer pays the rest now, on this transaction, so the invoice and its payment stand together or not at all.
        PaymentRecorded? paid = null;
        if (invoice.Kind == InvoiceKind.Invoice && buyer?.RetailWarehouseId is not null)
        {
            var toPay = totals.Gross - (advance?.Amount.Amount ?? 0m);
            if (RetailPaymentRefusal(toPay, buyer, payment, paidOn, invoice.IssueDate, today) is { } unpaid)
            {
                return Refuse(invoice, unpaid);
            }

            if (payment is not null)
            {
                var recorded = await paymentRecording.RecordAsync(
                    new InvoicePayment(
                        invoice.Id.Value,
                        new Money(totals.Gross, profile.BaseCurrency),
                        invoice.WarehouseId,
                        payment.Method,
                        payment.Amount,
                        paidOn,
                        employee.Value.Id,
                        employee.Value.Name),
                    dbTransaction,
                    cancellationToken);
                if (recorded.IsFailure)
                {
                    return Refuse(invoice, recorded.Error!);
                }

                paid = recorded.Value;
            }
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

            // The text a posted invoice line keeps is the value's text now, as it may have been renamed since the draft was saved. A
            // credit note keeps the name its invoice printed.
            var values = await ValuesAsync(goods.Select(line => line.CharacteristicId), cancellationToken);
            foreach (var line in invoice.Kind == InvoiceKind.Invoice ? goods : [])
            {
                if (line.CharacteristicId is { } named && values.TryGetValue(named, out var value))
                {
                    line.NameCharacteristic(value.Value);
                }
            }

            var posting = invoice.Kind == InvoiceKind.CreditNote
                ? new StockPosting(
                    StockMovementKinds.Receipt,
                    invoice.WarehouseId,
                    null,
                    [.. goods.Select(line => new StockPostingLine(
                        line.ProductId, line.Quantity, correctedCosts[line.CorrectsLineId!.Value.Value], CharacteristicId: line.CharacteristicId))],
                    $"sales:credit:{invoice.Id.Value}",
                    DocumentDate: invoice.IssueDate)
                : new StockPosting(
                    StockMovementKinds.Issue,
                    invoice.WarehouseId,
                    null,
                    [.. goods.Select(line => new StockPostingLine(line.ProductId, line.Quantity, null, CharacteristicId: line.CharacteristicId))],
                    $"sales:invoice:{invoice.Id.Value}",
                    DocumentDate: invoice.IssueDate);

            var posted = await stock.PostAsync(posting, dbTransaction, cancellationToken);
            if (posted.IsFailure)
            {
                var onLines = OnInvoiceLines(posted.Error!, lines.Count, [.. goods.Select(line => lines.IndexOf(line))]);
                return Refuse(invoice, await OnSaleAsync(onLines, invoice, buyer, cancellationToken));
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

        var snapshots = new InvoiceSnapshots(
            buyer?.Name,
            buyer?.TaxId,
            buyer?.Email,
            Address(buyer?.Address),
            profile.Name,
            profile.TaxId,
            SellerAddressSnapshot.Of(profile));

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

        if (advance is not null)
        {
            await outbox.PublishAsync(advance);
        }

        if (paid is not null)
        {
            await outbox.PublishAsync(paid);
        }

        foreach (var movement in movements)
        {
            await outbox.PublishAsync(movement);
        }

        if (soldFrom is not null)
        {
            await RecordOldPricesAsync(invoice, soldFrom, lines, tenant.UserId.Value, cancellationToken);
        }

        // Every refusal is behind this point: a keyed request's answer joins the transaction, so the posting, its number and the key
        // that remembers them commit together.
        var view = await WithReferencesAsync(invoice, lines, cancellationToken);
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
    private static LineFault NotGoodsFault(int row, string product) => new(
        row,
        "sales.credit_not_goods",
        "invoiceLineId",
        $"Line {row} ({product}) is not goods, so it cannot be returned. Lower its price with a price change credit note.",
        product);

    /// <summary>A draft line whose product has another unit than its quantity was typed in; the line counts from 0.</summary>
    private sealed record UnitChange(int Line, string ProductName, string Was, string Now);

    /// <summary>Every line whose product changed its unit, with both units and a pointer at its quantity (decision 174).</summary>
    private static Error UnitsChanged(IReadOnlyList<UnitChange> changed)
    {
        static string Sentence(UnitChange change) =>
            $"Line {change.Line + 1} ({change.ProductName}): the unit changed from {change.Was} to {change.Now} after the draft was saved.";

        return new Error(
            "sales.line_unit_stale",
            $"{string.Join(' ', changed.Select(Sentence))} Check the quantity and save the draft again.",
            changed.ToDictionary(change => $"/lines/{change.Line}/quantity", change => (IReadOnlyList<string>)[Sentence(change)]),
            new Dictionary<string, object?> { ["unitLines"] = changed });
    }

    /// <summary>One wrong line of a request: the row counts from 1, as sent.</summary>
    private sealed record LineFault(
        int Row,
        string Code,
        string Field,
        string Sentence,
        string? ProductName = null,
        decimal? Typed = null,
        decimal? Allowed = null,
        string? Number = null);

    /// <summary>
    /// Every wrong line at once (decision 174): the first one's code, all the sentences, a pointer and the facts per line.
    /// </summary>
    private static Error LineFaults(IReadOnlyList<LineFault> faults) => new(
        faults[0].Code,
        string.Join(' ', faults.Select(fault => fault.Sentence)),
        faults.ToDictionary(
            fault => $"/lines/{fault.Row - 1}/{fault.Field}",
            fault => (IReadOnlyList<string>)[fault.Sentence]),
        Extensions: new Dictionary<string, object?>
        {
            ["faults"] = faults
                .Select(fault => new
                {
                    code = fault.Code,
                    row = fault.Row,
                    productName = fault.ProductName,
                    typed = fault.Typed?.ToString("0.############", CultureInfo.InvariantCulture),
                    allowed = fault.Allowed?.ToString("0.############", CultureInfo.InvariantCulture),
                    number = fault.Number,
                })
                .ToList(),
        });

    /// <summary>
    /// Every line of the draft credit note that another posted note has moved since it was drafted, each with the latest such note's
    /// number. That note corrects the same invoice, so it is of the same warehouse, which the caller sees. Null: none moved.
    /// </summary>
    private async Task<Error?> StaleCreditAsync(
        Invoice note,
        IReadOnlyList<InvoiceLine> lines,
        IReadOnlyList<InvoiceLine> correctedLines,
        Dictionary<Guid, CreditLineState> state,
        CancellationToken cancellationToken)
    {
        var faults = new List<LineFault>();
        var moved = new List<(Guid Line, LineFault Fault)>();
        var creditedBefore = Returned(state);
        foreach (var (index, line) in lines.Index())
        {
            var row = index + 1;
            var source = correctedLines.First(candidate => candidate.Id == line.CorrectsLineId);
            var remaining = source.Quantity - creditedBefore.GetValueOrDefault(source.Id.Value);

            // A draft saved before returns became goods-only may still name a service.
            if (!note.IsPriceChange && line.ProductKind != ProductKinds.Goods)
            {
                faults.Add(NotGoodsFault(row, line.ProductName));
                continue;
            }

            var code = line.UnitPrice != CurrentPrice(source, state) || (note.IsPriceChange && line.Quantity != remaining)
                ? "sales.credit_stale"
                : remaining <= 0m ? "sales.line_invalid"
                : line.Quantity > remaining ? "sales.credit_exceeds_invoiced"
                : null;
            if (code is not null)
            {
                moved.Add((source.Id.Value, new(row, code, "quantity", string.Empty, line.ProductName)));
            }
        }

        if (moved.Count > 0)
        {
            var others = await db.Invoices.AsNoTracking()
                .Where(other => other.CorrectsInvoiceId == note.CorrectsInvoiceId && other.Status == InvoiceStatus.Posted)
                .OrderBy(other => other.PostedAt)
                .Select(other => new { other.Id, other.Number })
                .ToListAsync(cancellationToken);
            var ids = others.Select(other => other.Id).ToList();
            var corrected = await db.InvoiceLines.AsNoTracking()
                .Where(line => ids.Contains(line.InvoiceId) && line.CorrectsLineId != null)
                .Select(line => new { line.InvoiceId, LineId = line.CorrectsLineId!.Value })
                .ToListAsync(cancellationToken);
            foreach (var (lineId, fault) in moved)
            {
                var number = others.LastOrDefault(other => corrected.Exists(row => row.InvoiceId == other.Id && row.LineId.Value == lineId))?.Number;
                var by = number is null ? "another credit note" : $"credit note {number}";
                faults.Add(fault with
                {
                    Number = number,
                    Sentence = $"Line {fault.Row} ({fault.ProductName}) was drafted against a price or quantity that {by} has since changed; draft it again.",
                });
            }
        }

        return faults.Count == 0 ? null : LineFaults([.. faults.OrderBy(fault => fault.Row)]);
    }

    /// <summary>The number of a posted document of this kind and day that the caller may see; another shop's is not named.</summary>
    private async Task<string?> NumberSeenOnAsync(TenantId tenantId, InvoiceKind kind, DateOnly day, CancellationToken cancellationToken)
    {
        var notes = db.Invoices.AsNoTracking().Where(other => other.TenantId == tenantId
            && other.Kind == kind
            && other.Status == InvoiceStatus.Posted
            && other.IssueDate == day);
        var scope = await dataScope.GetAsync(cancellationToken);
        if (scope.IsRestricted)
        {
            var shops = scope.WarehouseIds.ToArray();
            notes = notes.Where(other => shops.Contains(other.WarehouseId));
        }

        return await notes.OrderByDescending(other => other.PostedAt).Select(other => other.Number).FirstOrDefaultAsync(cancellationToken);
    }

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

    /// <summary>
    /// A stock refusal counts the lines it was sent, which are the goods only; the invoice's own lines are what the screen shows, so
    /// each <c>/lines/{i}/…</c> pointer is moved to the line it means.
    /// </summary>
    private static Error OnInvoiceLines(Error error, int lineCount, List<int> places)
    {
        if (error.Fields is null || places.Count == lineCount)
        {
            return error;
        }

        // The lists of a refusal name each line's own place too, as its pointer has it.
        var extensions = error.Extensions;
        foreach (var list in new[] { "shortages", "dateFaults" })
        {
            if (extensions?.GetValueOrDefault(list) is List<Dictionary<string, object?>> entries)
            {
                extensions = new Dictionary<string, object?>(extensions)
                {
                    [list] = entries
                        .Select(entry => entry.GetValueOrDefault("line") is int line && line < places.Count
                            ? new Dictionary<string, object?>(entry) { ["line"] = places[line] }
                            : entry)
                        .ToList(),
                };
            }
        }

        return error with
        {
            Fields = error.Fields.ToDictionary(field => OnInvoiceLine(field.Key), field => field.Value),
            Extensions = extensions,
        };

        string OnInvoiceLine(string pointer)
        {
            var parts = pointer.Split('/');
            return parts is ["", "lines", var at, ..]
                && int.TryParse(at, NumberStyles.None, CultureInfo.InvariantCulture, out var index) && index < places.Count
                    ? string.Join('/', ["", "lines", places[index].ToString(CultureInfo.InvariantCulture), .. parts[3..]])
                    : pointer;
        }
    }

    /// <summary>
    /// A refusal of the goods names the document it stopped (decision 174). A draft has no number yet, so it is told by its date,
    /// customer and warehouse; whoever posts it reads all three on the invoice.
    /// </summary>
    private async Task<Error> OnSaleAsync(Error error, Invoice invoice, PartyInfo? buyer, CancellationToken cancellationToken)
    {
        if (error.Code is not ("inventory.insufficient_stock" or "inventory.short_on_date" or "inventory.sold_before_count"
                or "inventory.sold_before_opening")
            || await WarehouseNameAsync(invoice.WarehouseId, cancellationToken) is not { } warehouse)
        {
            return error;
        }

        var date = $"{invoice.IssueDate:yyyy-MM-dd}";
        var customer = buyer?.Name;
        return error with
        {
            Message = $"Draft {(invoice.Kind == InvoiceKind.CreditNote ? "credit note" : "invoice")} of {date}{(customer is null ? string.Empty : $" for {customer}")}, warehouse {warehouse}: {error.Message}",
            Extensions = new Dictionary<string, object?>(error.Extensions!)
            {
                ["issueDate"] = date,
                ["customerName"] = customer,
                [WarehouseName] = warehouse,
            },
        };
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
        var retired = new List<int>();
        var retiredNames = new Dictionary<int, string>();
        // Every wrong value of every line, so one answer names them all, as an order's does (decision 174).
        var wrong = new Dictionary<string, IReadOnlyList<string>>();
        string? firstWrong = null;
        foreach (var (index, line) in requested.Index())
        {
            foreach (var (field, sentence) in OutOfRange(line.Quantity, line.UnitPrice, line.DiscountPercent)
                .Concat(Unstorable(index + 1, line.Quantity, line.UnitPrice)))
            {
                firstWrong ??= sentence;
                wrong[$"/lines/{index}/{field}"] = [sentence];
            }

            var product = await products.GetAsync(line.ProductId, cancellationToken);
            if (product is null || !product.IsActive)
            {
                retired.Add(index);
                if (product is not null)
                {
                    retiredNames[index] = product.Name;
                }

                continue;
            }

            found.Add(product);
        }

        if (firstWrong is not null)
        {
            foreach (var (field, messages) in retired.SelectMany(index => ProductInvalid(index).Fields!))
            {
                wrong[field] = messages;
            }

            return Result.Failure<(IReadOnlyList<LineDraft>, InvoiceTotals, bool)>(
                new Error("sales.lines_invalid", firstWrong, wrong));
        }

        if (retired.Count > 0)
        {
            // Every such line, with its product (decision 174).
            return Result.Failure<(IReadOnlyList<LineDraft>, InvoiceTotals, bool)>(ProductsInvalid(
                [.. retired.Select(index => (index, retiredNames.GetValueOrDefault(index)))]));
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

        // A preview changes no stock and names no value; a saved draft names one on every line of a ticked product.
        if (!preview && await characteristicLines.RefusalAsync(
                [.. requested.Select(line => new CharacteristicLine(line.ProductId, line.CharacteristicId))],
                cancellationToken) is { } wrongValue)
        {
            return Result.Failure<(IReadOnlyList<LineDraft>, InvoiceTotals, bool)>(wrongValue);
        }

        var values = preview
            ? new Dictionary<Guid, CharacteristicValue>()
            : await ValuesAsync(requested.Select(line => line.CharacteristicId), cancellationToken);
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
                money.Gross,
                CharacteristicId: line.CharacteristicId,
                CharacteristicText: line.CharacteristicId is { } named ? values.GetValueOrDefault(named)?.Value : null));
        }

        return Result.Success<(IReadOnlyList<LineDraft>, InvoiceTotals, bool)>((lines, totals.Value, isVatPayer));
    }

    /// <summary>A ticked product names its value on an order line too (plan 58 part B); Inventory holds the rules.</summary>
    private Task<Error?> OrderValuesAsync(IReadOnlyList<OrderLineInput> lines, CancellationToken cancellationToken) =>
        characteristicLines.RefusalAsync(
            [.. lines.Select(line => new CharacteristicLine(line.ProductId, line.CharacteristicId))], cancellationToken);

    /// <summary>The values with these ids, by id; nothing is asked when no line names one.</summary>
    private async Task<IReadOnlyDictionary<Guid, CharacteristicValue>> ValuesAsync(
        IEnumerable<Guid?> ids,
        CancellationToken cancellationToken)
    {
        var named = ids.OfType<Guid>().Distinct().ToList();
        return named.Count == 0
            ? new Dictionary<Guid, CharacteristicValue>()
            : await productCharacteristics.GetAsync(named, cancellationToken);
    }

    private static Error ProductInvalid(int index, string? name = null) => new(
        "sales.product_invalid",
        $"Line {index + 1}{(name is null ? string.Empty : $" ({name})")} names a product that is not an active product of this company: choose another product.",
        new Dictionary<string, IReadOnlyList<string>> { [$"/lines/{index}/productId"] = ["The product is not active."] });

    private static Error ProductsInvalid(IReadOnlyList<(int Index, string? Name)> lines) => new(
        "sales.product_invalid",
        string.Join(' ', lines.Select(line => ProductInvalid(line.Index, line.Name).Message)),
        lines.ToDictionary(line => $"/lines/{line.Index}/productId", _ => (IReadOnlyList<string>)["The product is not active."]));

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

        if (list.Currency == profile.BaseCurrency.Code)
        {
            return null;
        }

        var message = $"The price list is in {list.Currency}, and the company's documents are in {profile.BaseCurrency.Code}.";
        return new Error(
            "sales.price_list_currency",
            message,
            new Dictionary<string, IReadOnlyList<string>> { ["/priceListId"] = [message] },
            new Dictionary<string, object?> { ["listCurrency"] = list.Currency, ["baseCurrency"] = profile.BaseCurrency.Code });
    }

    public Task<IReadOnlyList<PriceListInfo>> ListPriceListsAsync(CancellationToken cancellationToken) =>
        priceLists.ListAsync(cancellationToken);

    public async Task<SellingRule> PriceRuleAsync(CancellationToken cancellationToken) =>
        new(await priceFloor.RuleAsync(cancellationToken), await priceFloor.StartingListAsync(cancellationToken));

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
        var payer = await vatStatuses.IsPayerOnAsync(on, cancellationToken);
        return Result.Success(new PriceLookup(
            list.Currency,
            prices,
            await priceFloor.LowestAsync(productIds, cancellationToken),
            payer,
            payer ? await WithVatAsync(prices, on, cancellationToken) : null));
    }

    /// <summary>
    /// What a customer pays for one of each priced product on the date, by the calculator that prices a document: one product per
    /// call, so no product's rounding reaches another's. A product whose rate the date's policy does not have is left out.
    /// </summary>
    private async Task<IReadOnlyDictionary<Guid, decimal>> WithVatAsync(
        IReadOnlyDictionary<Guid, PriceListPrice> prices,
        DateOnly on,
        CancellationToken cancellationToken)
    {
        var withVat = new Dictionary<Guid, decimal>(prices.Count);
        var policy = await vatPolicies.GetAsync(on, cancellationToken);
        var profile = await profiles.GetCurrentAsync(cancellationToken);
        if (policy is null || profile is null || prices.Count == 0)
        {
            return withVat;
        }

        var found = await products.GetManyAsync([.. prices.Keys], cancellationToken);
        foreach (var (productId, price) in prices)
        {
            if (found.TryGetValue(productId, out var product)
                && VatCalculator.Calculate([new LineInput(1, price.UnitPrice, 0, product.VatRateCode)], policy, profile.BaseCurrency) is
                { IsSuccess: true, Value: var totals })
            {
                withVat[productId] = totals.Gross;
            }
        }

        return withVat;
    }

    private async Task<Error?> CustomerAsync(Guid customerId, CancellationToken cancellationToken)
    {
        if (customerId == Guid.Empty)
        {
            return new Error("sales.customer_invalid", "An invoice names its customer.");
        }

        var party = await parties.GetAsync(customerId, cancellationToken);
        if (party is { IsCustomer: true, IsActive: true })
        {
            return null;
        }

        return party is null
            ? new Error("sales.customer_invalid", "The customer is not an active customer of this company: choose another customer.")
            : new Error(
                "sales.customer_invalid",
                $"\"{party.Name}\" is not an active customer of this company: choose another customer, or mark \"{party.Name}\" in Parties as an active customer.",
                Extensions: new Dictionary<string, object?> { ["customerName"] = party.Name });
    }

    /// <summary>
    /// Why a saved draft is not posted for a customer switched off since, and what to do. An order's invoice keeps the order's
    /// customer, so it is not told to choose another.
    /// </summary>
    private static Error CustomerSwitchedOff(PartyInfo? buyer, bool fromOrder)
    {
        var name = buyer?.Name ?? "The customer";
        var todo = fromOrder
            ? $"The invoice keeps the order's customer: turn {name} on again, or ask an administrator to, then post it."
            : $"Choose another customer and save the draft, or turn {name} on again and post it.";
        return OnBuyer(buyer, "sales.invoice_customer_off", $"{name} is switched off. {todo}", ("fromOrder", fromOrder));
    }

    /// <summary>A shop's retail buyer orders in that shop only (ERPCO-512); any other customer in every shop.</summary>
    private async Task<Error?> RetailBuyerShopAsync(Guid customerId, Guid? warehouseId, CancellationToken cancellationToken) =>
        (await parties.GetAsync(customerId, cancellationToken))?.RetailWarehouseId is { } shop && shop != warehouseId
            ? RetailBuyerElsewhere
            : null;

    /// <summary>
    /// The lines with their price and discount as the columns keep them, so that what is checked and totalled is what is saved. A value
    /// out of range stays as it came, and is refused as before.
    /// </summary>
    private static List<OrderLineInput>? AsStored(IReadOnlyList<OrderLineInput>? lines) =>
        lines?.Select(line => line with
        {
            UnitPrice = PriceFloor.Stored(line.UnitPrice),
            DiscountPercent = PriceFloor.StoredDiscount(line.DiscountPercent ?? 0m),
        }).ToList();

    private static List<InvoiceLineInput>? AsStored(IReadOnlyList<InvoiceLineInput>? lines) =>
        lines?.Select(line => line with
        {
            UnitPrice = PriceFloor.Stored(line.UnitPrice),
            DiscountPercent = PriceFloor.StoredDiscount(line.DiscountPercent ?? 0m),
        }).ToList();

    private static List<PricedLine> Selling(IReadOnlyList<OrderLineInput>? lines) =>
        [.. (lines ?? []).Select(line => new PricedLine(line.ProductId, PriceFloor.Stored(line.Quantity), line.UnitPrice, line.DiscountPercent ?? 0m))];

    private static List<PricedLine> Selling(IReadOnlyList<InvoiceLineInput>? lines) =>
        [.. (lines ?? []).Select(line => new PricedLine(line.ProductId, PriceFloor.Stored(line.Quantity), line.UnitPrice, line.DiscountPercent ?? 0m))];

    private static List<PricedLine> Selling(IEnumerable<SalesOrderLine> lines) =>
        [.. lines.Select(line => new PricedLine(line.ProductId, line.Quantity, line.UnitPrice, line.DiscountPercent))];

    private static List<PricedLine> Selling(IEnumerable<InvoiceLine> lines) =>
        [.. lines.Select(line => new PricedLine(line.ProductId, line.Quantity, line.UnitPrice, line.DiscountPercent))];

    private const string DateNotToday = "sales.date_not_today";

    private static Error BeforeInvoice(DateOnly dated, DateOnly soldOn)
    {
        var message = string.Create(
            CultureInfo.InvariantCulture,
            $"A credit note cannot be dated {dated:yyyy-MM-dd}, before the invoice it corrects ({soldOn:yyyy-MM-dd}).");
        return new Error(
            "sales.credit_note_before_invoice",
            message,
            new Dictionary<string, IReadOnlyList<string>> { ["/issueDate"] = [message] });
    }

    /// <summary>The company's date now, null without a company.</summary>
    private async Task<DateOnly?> TodayAsync(CancellationToken cancellationToken) =>
        await profiles.GetCurrentAsync(cancellationToken) is { } profile ? CompanyTime.Today(clock.UtcNow, profile.TimeZone) : null;

    /// <summary>
    /// The refusal of an issue or sale date the member may not write, or null (<see cref="DataScope.DateRefusal"/>). A sale date
    /// left out is the issue date.
    /// </summary>
    private async Task<Error?> DayRefusalAsync(DateOnly issueDate, DateOnly? saleDate, CancellationToken cancellationToken)
    {
        var scope = await dataScope.GetAsync(cancellationToken);
        if (!scope.IsRestricted || await TodayAsync(cancellationToken) is not { } today)
        {
            return null;
        }

        return scope.DateRefusal(issueDate, today, DateNotToday, "/issueDate")
            ?? scope.DateRefusal(saleDate ?? issueDate, today, DateNotToday, "/saleDate");
    }

    /// <summary><see cref="PriceFloor.WrittenAhead"/> on the company's calendar.</summary>
    private async Task<bool> PricedEarlierAsync(DateOnly documentDate, DateTimeOffset savedAt, CancellationToken cancellationToken) =>
        await profiles.GetCurrentAsync(cancellationToken) is { } profile
        && PriceFloor.WrittenAhead(documentDate, savedAt, clock.UtcNow, profile.TimeZone);

    /// <summary>Whether the order is dated today and was saved today, so that its prices are today's.</summary>
    private async Task<bool> OfTodayAsync(SalesOrder order, CancellationToken cancellationToken) =>
        order.OrderDate == await TodayAsync(cancellationToken)
        && !await PricedEarlierAsync(order.OrderDate, order.UpdatedAt, cancellationToken);

    /// <summary>
    /// The refusal of an order whose lines are out of range or name a product that is no longer sold, pointing at every wrong field of
    /// every line at once (decision 174); creating and changing an order ask the same.
    /// </summary>
    private async Task<Error?> OrderLinesRefusalAsync(
        IReadOnlyList<OrderLineInput>? lines,
        DateOnly orderDate,
        CancellationToken cancellationToken)
    {
        const string Code = "sales.lines_invalid";
        const string Message = "An order line needs a quantity, a price and a discount between 0 and 100.";
        if (lines is null)
        {
            return new Error(Code, Message);
        }

        var fields = new Dictionary<string, IReadOnlyList<string>>();
        var outOfRange = false;
        string? unstorable = null;
        var retired = new List<(int Index, string? Name)>();
        var rateCodes = new List<string>(lines.Count);
        foreach (var (index, line) in lines.Index())
        {
            foreach (var (field, _) in OutOfRange(line.Quantity, line.UnitPrice, line.DiscountPercent))
            {
                fields[$"/lines/{index}/{field}"] = [Message];
                outOfRange = true;
            }

            foreach (var (field, sentence) in Unstorable(index + 1, line.Quantity, line.UnitPrice))
            {
                fields[$"/lines/{index}/{field}"] = [sentence];
                unstorable ??= sentence;
            }

            var product = await products.GetAsync(line.ProductId, cancellationToken);
            if (product is { IsActive: true })
            {
                rateCodes.Add(product.VatRateCode);
            }
            else
            {
                retired.Add((index, product?.Name));
                foreach (var (field, messages) in ProductInvalid(index).Fields!)
                {
                    fields[field] = messages;
                }
            }
        }

        if (fields.Count == 0)
        {
            return await OrderAmountRefusalAsync(lines, rateCodes, orderDate, cancellationToken);
        }

        if (outOfRange)
        {
            return new Error(Code, Message, fields);
        }

        return unstorable is not null ? new Error(Code, unstorable, fields) : ProductsInvalid(retired);
    }

    /// <summary>
    /// An order stores no amount, but it is summed wherever it is read, with the VAT of its own date, and an invoice is made from it
    /// (ERPCO-992): what that sum cannot hold is refused. The lines are in range and name active products.
    /// </summary>
    private async Task<Error?> OrderAmountRefusalAsync(
        IReadOnlyList<OrderLineInput> lines,
        List<string> rateCodes,
        DateOnly orderDate,
        CancellationToken cancellationToken)
    {
        if (await vatPolicies.GetAsync(orderDate, cancellationToken) is { } policy
            && await profiles.GetCurrentAsync(cancellationToken) is { } profile)
        {
            var valued = VatCalculator.Calculate(
                [.. lines.Select((line, index) => new LineInput(
                    line.Quantity, line.UnitPrice, line.DiscountPercent ?? 0m, rateCodes[index]))],
                policy,
                profile.BaseCurrency,
                await vatStatuses.IsPayerOnAsync(orderDate, cancellationToken));
            if (valued.IsSuccess || valued.Error!.Code == VatCalculator.AmountTooLarge)
            {
                return valued.Error;
            }
        }

        // No policy or no rate on that date: the order is saved without a total, as before, and its amounts before VAT must still fit.
        decimal[] amounts = [.. lines.Select(line => line.Quantity * line.UnitPrice * (1m - ((line.DiscountPercent ?? 0m) / 100m)))];
        return VatCalculator.TooLargeLines(amounts)
            ?? (amounts.Sum() > VatCalculator.MaxAmount ? VatCalculator.TotalTooLarge : null);
    }

    /// <summary>A line's values that are out of range, each with its sentence; an order and an invoice keep the same limits.</summary>
    private static IEnumerable<(string Field, string Sentence)> OutOfRange(decimal quantity, decimal unitPrice, decimal? discountPercent)
    {
        if (quantity <= 0m)
        {
            yield return ("quantity", "A quantity is greater than zero.");
        }

        if (unitPrice < 0m)
        {
            yield return ("unitPrice", "A unit price is not negative.");
        }

        if (discountPercent is < 0m or > 100m)
        {
            yield return ("discountPercent", "A discount is between 0 and 100 percent.");
        }
    }

    /// <summary>
    /// A line's quantity or price the columns cannot keep as typed: too large for them (ERPCO-992), or a quantity finer than 4
    /// decimals, which would be priced as typed and stored rounded (ERPCO-971). A finer price is rounded before it is priced.
    /// </summary>
    private static IEnumerable<(string Field, string Sentence)> Unstorable(int row, decimal quantity, decimal unitPrice)
    {
        if (quantity >= PriceFloor.BeyondStorage)
        {
            yield return ("quantity", string.Create(
                CultureInfo.InvariantCulture, $"Line {row}: {quantity} is typed, a quantity is at most 99999999999999.9999."));
        }
        else if (quantity > 0m && decimal.Round(quantity, 4) != quantity)
        {
            yield return ("quantity", string.Create(
                CultureInfo.InvariantCulture, $"Line {row}: {quantity} is typed, a quantity has at most 4 decimals."));
        }

        if (unitPrice >= PriceFloor.BeyondStorage)
        {
            yield return ("unitPrice", string.Create(
                CultureInfo.InvariantCulture, $"Line {row}: {unitPrice} is typed, a unit price is at most 99999999999999.9999."));
        }
    }

    private static List<SalesOrderLine> DraftRows(SalesOrder order, IReadOnlyList<OrderLineInput>? lines, IReadOnlyList<Guid?> marks) =>
        [.. (lines ?? []).Select((line, index) => SalesOrderLine.Create(
            order.TenantId,
            order.Id,
            index + 1,
            new OrderLineDraft(
                line.ProductId, line.Quantity, line.UnitPrice, line.DiscountPercent ?? 0m, marks[index], line.CharacteristicId)))];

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

    private static Error HasDocuments(string message) => new("sales.order_has_documents", message);

    private Task<int> LockOrderAsync(Guid orderId, CancellationToken cancellationToken) =>
        db.Database.ExecuteSqlAsync($"SELECT pg_advisory_xact_lock(hashtext({OrderLock.Key(orderId)}))", cancellationToken);

    /// <summary>The order under its lock: the key every writer of the order takes, then the row.</summary>
    private async Task<SalesOrder?> LockedOrderAsync(Guid id, CancellationToken cancellationToken)
    {
        await LockOrderAsync(id, cancellationToken);
        return await db.Orders
            .FromSql($"SELECT * FROM sales.orders WHERE id = {id} FOR UPDATE")
            .SingleOrDefaultAsync(cancellationToken);
    }

    /// <summary>
    /// Takes the lock of the order the invoice was made from, if any, and answers its id. An invoice's order never changes, so it
    /// is read before anything is locked; the order comes before the invoice row in every writer's lock order.
    /// </summary>
    private async Task<SalesOrderId?> LockOrderOfAsync(InvoiceId invoiceId, CancellationToken cancellationToken)
    {
        var orderId = await db.Invoices.AsNoTracking()
            .Where(invoice => invoice.Id == invoiceId)
            .Select(invoice => invoice.OrderId)
            .FirstOrDefaultAsync(cancellationToken);
        if (orderId is { } id)
        {
            await LockOrderAsync(id.Value, cancellationToken);
        }

        return orderId;
    }

    private async Task<SalesOrder?> LockedOrderOfAsync(InvoiceId invoiceId, CancellationToken cancellationToken) =>
        await LockOrderOfAsync(invoiceId, cancellationToken) is { } id
            ? await db.Orders
                .FromSql($"SELECT * FROM sales.orders WHERE id = {id.Value} FOR UPDATE")
                .SingleOrDefaultAsync(cancellationToken)
            : null;

    /// <summary>
    /// Why money taken on the order refuses this change, or null. Its customer and shop stay from the first row on, because the rows name
    /// them; its lines stay while some of the money is held, because it was taken for these goods at these prices.
    /// </summary>
    private async Task<Error?> MoneyRefusalAsync(SalesOrder order, OrderInput input, CancellationToken cancellationToken)
    {
        var money = await orderMoney.GetAsync(order.Id.Value, cancellationToken);
        if (!money.Recorded)
        {
            return null;
        }

        var fixedField = order.CustomerId != input.CustomerId ? "/customerId"
            : order.WarehouseId != input.WarehouseId ? "/warehouseId"
            : null;
        if (fixedField is not null)
        {
            const string message = "Money was recorded on this order, so its customer and warehouse do not change.";
            return new Error(MoneyRecorded.Code, message, new Dictionary<string, IReadOnlyList<string>> { [fixedField] = [message] });
        }

        if (!money.Held)
        {
            return null;
        }

        var lines = await db.OrderLines.AsNoTracking()
            .Where(line => line.OrderId == order.Id)
            .OrderBy(line => line.LineNo)
            .ToListAsync(cancellationToken);
        var same = Selling(lines).SequenceEqual(Selling(input.Lines))
            && lines.Select(line => line.CharacteristicId).SequenceEqual((input.Lines ?? []).Select(line => line.CharacteristicId));
        return same ? null : MoneyHeldLines;
    }

    /// <summary>The order's invoices that count: those not marked for deletion.</summary>
    private IQueryable<Invoice> LiveInvoicesOf(SalesOrderId orderId) =>
        db.Invoices.Where(invoice => invoice.OrderId == orderId && !invoice.DeletionMarked);

    /// <summary>An order's lines and the invoices made from it, as they stand in this transaction.</summary>
    private sealed record OrderSales(
        IReadOnlyList<SalesOrderLine> Lines,
        IReadOnlyList<Invoice> Invoices,
        Dictionary<Guid, List<InvoiceLine>> InvoiceLines)
    {
        /// <summary>The order's lines as matching sees them.</summary>
        public IReadOnlyList<OrderedPiece> Pieces =>
            [.. Lines.Select(line => new OrderedPiece(
                line.Id.Value, line.ProductId, line.Quantity, line.UnitPrice, line.DiscountPercent, line.CharacteristicId))];

        /// <summary>What is left to sell on each order line, by line id.</summary>
        public Dictionary<Guid, decimal> Open() => OrderMatching.Open(Pieces, Sold(Invoices, InvoiceLines));

        public bool EverythingSold => Lines.Count > 0 && Open().Values.All(open => open == 0m);

        /// <summary>The oldest live invoice: ids are version-7 GUIDs.</summary>
        public InvoiceId? FirstInvoice =>
            Invoices.Where(invoice => !invoice.DeletionMarked).OrderBy(invoice => invoice.Id).Select(invoice => (InvoiceId?)invoice.Id).FirstOrDefault();
    }

    /// <summary>The live invoices' lines in matching order: posted ones first, by the time they were posted, then the drafts.</summary>
    private static IEnumerable<IReadOnlyList<SoldPiece>> Sold(
        IEnumerable<Invoice> invoices,
        Dictionary<Guid, List<InvoiceLine>> lines) =>
        invoices
            .Where(invoice => !invoice.DeletionMarked)
            .OrderBy(invoice => invoice.Status == InvoiceStatus.Posted ? 0 : 1)
            .ThenBy(invoice => invoice.PostedAt)
            .ThenBy(invoice => invoice.Id)
            .Select(invoice => (IReadOnlyList<SoldPiece>)[.. LinesOf(lines, invoice.Id)
                .Select(line => new SoldPiece(
                    line.ProductId, line.Quantity, line.UnitPrice, line.DiscountPercent, line.CharacteristicId))]);

    private async Task<OrderSales> SalesOfAsync(SalesOrderId orderId, CancellationToken cancellationToken)
    {
        var lines = await db.OrderLines.AsNoTracking()
            .Where(line => line.OrderId == orderId)
            .OrderBy(line => line.LineNo)
            .ToListAsync(cancellationToken);
        var invoices = await db.Invoices.AsNoTracking()
            .Where(invoice => invoice.OrderId == orderId && invoice.Kind == InvoiceKind.Invoice)
            .ToListAsync(cancellationToken);
        return new OrderSales(lines, invoices, await InvoiceLinesOfAsync([.. invoices.Select(invoice => invoice.Id)], cancellationToken));
    }

    /// <summary>Sets the order's state from its invoices as this transaction has saved them, and saves it.</summary>
    private async Task RecalculateAsync(SalesOrder order, CancellationToken cancellationToken)
    {
        var sales = await SalesOfAsync(order.Id, cancellationToken);
        order.Recalculate(sales.EverythingSold, sales.FirstInvoice);
        await db.SaveChangesAsync(cancellationToken);
    }

    /// <summary>
    /// One line a sale takes from the order, with the price document its price came from. <paramref name="AsOrdered"/> is the line as the
    /// order priced it, for the price check, and null when the sale sends another price or discount. <paramref name="AtToday"/> is a line at
    /// today's price, which the server looked up itself.
    /// </summary>
    private sealed record SaleLine(InvoiceLineInput Line, Guid? PriceDocumentId, PricedLine? AsOrdered, PricedLine? AtToday = null);

    /// <summary>
    /// The lines a sale takes: every order line with something left, or the ones named, each at most what is still open on it. A named
    /// line may carry another price or discount than the order's; a changed price takes no price-document mark with it, and today's price
    /// takes the mark of the document that set it.
    /// </summary>
    private static Result<IReadOnlyList<SaleLine>> SellLines(
        OrderSales sales,
        IReadOnlyList<SellLineInput>? wanted,
        Dictionary<Guid, TodayPrice> cheaper,
        IReadOnlyDictionary<Guid, string> names)
    {
        var open = sales.Open();
        if (wanted is null)
        {
            return Result.Success<IReadOnlyList<SaleLine>>(
                [.. sales.Lines.Where(line => open[line.Id.Value] > 0m).Select(line => Sale(line, open[line.Id.Value], null, null, null))]);
        }

        if (wanted.Count == 0)
        {
            return Refused("sales.lines_invalid", "Name at least one order line, or no lines at all to sell everything left.", "/lines");
        }

        var named = new HashSet<Guid>();
        var faults = new List<LineFault>();
        var ordered = sales.Lines.ToDictionary(line => line.Id.Value);
        foreach (var (index, line) in wanted.Index())
        {
            var row = index + 1;
            if (!open.TryGetValue(line.OrderLineId, out var left))
            {
                faults.Add(new(row, "sales.lines_invalid", "orderLineId", $"Line {row}: not a line of this order."));
                continue;
            }

            var product = names.GetValueOrDefault(ordered[line.OrderLineId].ProductId);
            var at = product is null ? $"Line {row}" : $"Line {row} ({product})";
            if (!named.Add(line.OrderLineId))
            {
                faults.Add(new(row, "sales.lines_invalid", "orderLineId", $"{at}: the order line is named twice.", product));
            }
            else if (line.Quantity <= 0m)
            {
                var sentence = string.Create(
                    CultureInfo.InvariantCulture, $"{at}: {line.Quantity:0.####} is typed, a quantity above 0 is needed.");
                faults.Add(new(row, "sales.lines_invalid", "quantity", sentence, product, line.Quantity, left));
            }
            else if (line.Quantity > left)
            {
                var sentence = string.Create(
                    CultureInfo.InvariantCulture, $"{at}: {line.Quantity:0.####} is typed, only {left:0.####} is left to sell.");
                faults.Add(new(row, "sales.order_quantity_exceeded", "quantity", sentence, product, line.Quantity, left));
            }
            else if (line.UseTodayPrice && !cheaper.ContainsKey(line.OrderLineId))
            {
                faults.Add(new(
                    row,
                    "sales.today_price_not_lower",
                    "useTodayPrice",
                    $"{at}: today's price is no longer offered. Reload the order and choose the price again.",
                    product));
            }
        }

        if (faults.Count > 0)
        {
            return Result.Failure<IReadOnlyList<SaleLine>>(LineFaults(faults));
        }

        // In the request's order, so that a later refusal names the line the caller sent.
        return Result.Success<IReadOnlyList<SaleLine>>(
            [.. wanted.Select(asked => asked.UseTodayPrice
                ? AtTodayPrice(asked, cheaper[asked.OrderLineId])
                : Sale(ordered[asked.OrderLineId], asked.Quantity, asked.UnitPrice, asked.DiscountPercent, asked.CharacteristicId))]);

        SaleLine AtTodayPrice(SellLineInput asked, TodayPrice today) =>
            Sale(ordered[asked.OrderLineId], asked.Quantity, today.UnitPrice, 0m, asked.CharacteristicId) with
            {
                PriceDocumentId = today.PriceDocumentId,
                AtToday = new PricedLine(
                    ordered[asked.OrderLineId].ProductId, PriceFloor.Stored(asked.Quantity), PriceFloor.Stored(today.UnitPrice), 0m),
            };

        static Result<IReadOnlyList<SaleLine>> Refused(string code, string message, string field) =>
            Result.Failure<IReadOnlyList<SaleLine>>(
                new Error(code, message, new Dictionary<string, IReadOnlyList<string>> { [field] = [message] }));
    }

    /// <summary>
    /// Every product a marked invoice sells more of than its order still has, under the invoice's first line of it (decision 174). The
    /// first one's facts stand at the top; several are also listed in <c>priceLines</c>, which the web words one line each.
    /// </summary>
    private static Error NoLongerLeft(
        IReadOnlyList<InvoiceLine> returning, IReadOnlyList<SalesOrderLine> ordered, Dictionary<Guid, decimal> open)
    {
        const string Code = "sales.order_quantity_exceeded";
        var lacking = (
            from product in returning.GroupBy(line => line.ProductId)
            let sold = product.Sum(line => line.Quantity)
            let lines = ordered.Where(line => line.ProductId == product.Key).ToList()
            let left = lines.Sum(line => open[line.Id.Value])
            where Math.Min(sold, lines.Sum(line => line.Quantity)) > left
            let first = product.First()
            orderby first.LineNo
            select (first.LineNo, first.ProductName, Sold: sold, Left: left)).ToList();

        static Dictionary<string, object?> Facts((int LineNo, string ProductName, decimal Sold, decimal Left) one) => new()
        {
            ["line"] = one.LineNo - 1,
            ["code"] = Code,
            ["productName"] = one.ProductName,
            ["holds"] = one.Sold.ToString("0.####", CultureInfo.InvariantCulture),
            ["left"] = one.Left.ToString("0.####", CultureInfo.InvariantCulture),
        };

        var sentences = lacking.Select(one => string.Create(
            CultureInfo.InvariantCulture,
            $"Line {one.LineNo}, {one.ProductName}: this invoice sells {one.Sold:0.####}, the order has only {one.Left:0.####} left to sell."));
        var facts = Facts(lacking[0]);
        facts.Remove("line");
        facts.Remove("code");
        if (lacking.Count > 1)
        {
            facts["priceLines"] = lacking.Select(Facts).ToList();
        }

        return new Error(
            Code, $"{string.Join(' ', sentences)} Make a new invoice from the order for what is left.", Extensions: facts);
    }

    private static SaleLine Sale(
        SalesOrderLine line,
        decimal quantity,
        decimal? unitPrice,
        decimal? discountPercent,
        Guid? characteristicId)
    {
        var price = unitPrice ?? line.UnitPrice;
        var discount = discountPercent ?? line.DiscountPercent;
        var asOrdered = PriceFloor.Stored(price) == line.UnitPrice && PriceFloor.StoredDiscount(discount) == line.DiscountPercent;
        return new(
            // Another value than the order's may be sold, as another price may: the order line is matched by it first.
            new InvoiceLineInput(line.ProductId, quantity, price, discount, characteristicId ?? line.CharacteristicId),
            price == line.UnitPrice ? line.PriceDocumentId : null,
            asOrdered ? new PricedLine(line.ProductId, PriceFloor.Stored(quantity), line.UnitPrice, line.DiscountPercent) : null);
    }

    /// <summary>The lines a marked invoice brought back to its order, and the positions of those a price override let through.</summary>
    private sealed record ReturnedSale(IReadOnlyList<PricedLine> Lines, IReadOnlyList<int> LetThrough);

    /// <summary>
    /// Whether the marked invoice may come back to its order. The order's lines may have changed and its goods may have been sold since.
    /// What the invoice holds beyond the order, as any edited draft may, takes nothing from it. Its lines pass the price check only as far
    /// as the order still has room at their own price and discount; the others are asked at today's prices, like new lines.
    /// </summary>
    private async Task<Result<ReturnedSale>> ReturnToOrderAsync(SalesOrder order, Invoice invoice, CancellationToken cancellationToken)
    {
        if (order.DeletionMarked)
        {
            return Result.Failure<ReturnedSale>(OrderMarked);
        }

        if (invoice.CustomerId != order.CustomerId)
        {
            return Result.Failure<ReturnedSale>(CustomerFixed);
        }

        // Read before the unmark is saved, so the invoice itself is not yet counted: matched after it, an older draft would take the
        // room of a newer one.
        var sales = await SalesOfAsync(order.Id, cancellationToken);
        var open = sales.Open();
        var returning = LinesOf(sales.InvoiceLines, invoice.Id).OrderBy(line => line.LineNo).ToList();
        var mine = returning.GroupBy(line => line.ProductId).ToDictionary(group => group.Key, group => group.Sum(line => line.Quantity));
        var fits = sales.Lines.GroupBy(line => line.ProductId).All(product =>
            Math.Min(mine.GetValueOrDefault(product.Key), product.Sum(line => line.Quantity))
            <= product.Sum(line => open[line.Id.Value]));
        if (!fits)
        {
            return Result.Failure<ReturnedSale>(NoLongerLeft(returning, sales.Lines, open));
        }

        if (await TodayAsync(cancellationToken) is not { } today)
        {
            return Result.Failure<ReturnedSale>(TenantRequired);
        }

        var selling = Selling(returning);
        var allowed = await priceFloor.CheckAsync(
            new PriceFloorRequest(selling, Covered(sales.Lines, open, selling), today, invoice.CreatedBy, DateField: null),
            cancellationToken);
        return allowed.IsFailure
            ? Result.Failure<ReturnedSale>(allowed.Error!)
            : Result.Success(new ReturnedSale(selling, allowed.Value));
    }

    /// <summary>
    /// The lines the order still has room for at their own price and discount. Order lines of one product, price and discount share
    /// their room, and each piece of it answers for one piece only. <paramref name="taken"/> are lines that use up room first.
    /// </summary>
    private static List<PricedLine> Covered(
        IReadOnlyList<SalesOrderLine> ordered,
        Dictionary<Guid, decimal> open,
        IReadOnlyList<PricedLine> lines,
        IReadOnlyList<PricedLine>? taken = null)
    {
        var room = ordered
            .GroupBy(line => (line.ProductId, line.UnitPrice, line.DiscountPercent))
            .ToDictionary(group => group.Key, group => group.Sum(line => open[line.Id.Value]));
        foreach (var line in taken ?? [])
        {
            var key = (line.ProductId, line.UnitPrice, line.DiscountPercent);
            if (room.TryGetValue(key, out var left))
            {
                room[key] = Math.Max(0m, left - line.Quantity);
            }
        }

        var covered = new List<PricedLine>();
        foreach (var line in lines)
        {
            var key = (line.ProductId, line.UnitPrice, line.DiscountPercent);
            if (room.TryGetValue(key, out var left) && line.Quantity <= left)
            {
                room[key] = left - line.Quantity;
                covered.Add(line);
            }
        }

        return covered;
    }

    /// <summary>
    /// The lines of a changed draft, beyond the <paramref name="kept"/> ones, that the order has room for at its own price and discount.
    /// The draft itself takes no room here: these lines replace its own.
    /// </summary>
    private async Task<List<PricedLine>> AsOrderedAsync(
        SalesOrderId orderId,
        InvoiceId draft,
        IReadOnlyList<PricedLine> selling,
        IReadOnlyList<PricedLine> kept,
        CancellationToken cancellationToken)
    {
        var sales = await SalesOfAsync(orderId, cancellationToken);
        var open = OrderMatching.Open(sales.Pieces, Sold(sales.Invoices.Where(other => other.Id != draft), sales.InvoiceLines));
        var stays = PriceFloor.Kept(selling, kept);
        return Covered(
            sales.Lines,
            open,
            [.. selling.Where((_, index) => !stays[index])],
            [.. selling.Where((_, index) => stays[index])]);
    }

    /// <summary>
    /// Which lines of a changed draft hold their price only by the order's money: a kept line stays as it was marked, and a line taken at
    /// the order's price is marked when the member who saves it could not sell at it.
    /// </summary>
    private async Task<bool[]> HeldByDepositAsync(
        SalesOrder? order,
        IReadOnlyList<InvoiceLine> existing,
        IReadOnlyList<PricedLine> selling,
        IReadOnlyList<PricedLine> kept,
        List<PricedLine> asOrdered,
        CancellationToken cancellationToken)
    {
        var stays = PriceFloor.Kept(selling, kept);
        var marked = existing
            .Where(line => line.PriceHeldByDeposit)
            .Select(line => (line.ProductId, line.UnitPrice, line.DiscountPercent))
            .ToHashSet();
        var beyond = order is not null && asOrdered.Count > 0 && !await OfTodayAsync(order, cancellationToken)
            ? await priceFloor.BeyondOwnLimitAsync(selling, cancellationToken)
            : new HashSet<int>();
        return [.. selling.Select((line, index) => stays[index]
            ? marked.Contains((line.ProductId, line.UnitPrice, line.DiscountPercent))
            : beyond.Contains(index))];
    }

    /// <summary>
    /// The refusal of a limited member who posts at a price that no longer stands. The prices were checked when the lines were saved, so two
    /// kinds are asked again: every line of a draft written ahead for today, saved at an earlier day's prices, and a line that passed only by
    /// money since given back. While money is on the order, its own prices stand (decision 85). Runs under the order's lock.
    /// </summary>
    private async Task<Error?> PostingPriceAsync(
        Invoice invoice, SalesOrder? order, IReadOnlyList<InvoiceLine> lines, DateOnly today, CancellationToken cancellationToken)
    {
        var writtenAhead = await PricedEarlierAsync(today, invoice.UpdatedAt, cancellationToken);
        if (!writtenAhead && !lines.Any(line => line.PriceHeldByDeposit))
        {
            return null;
        }

        var selling = Selling(lines);
        var deposit = order is not null && (await orderMoney.GetAsync(order.Id.Value, cancellationToken)).NetReceived;
        if (writtenAhead)
        {
            return await priceFloor.PostingPriceAsync(
                selling, deposit ? await StillOrderedAsync(order!.Id, selling, cancellationToken) : [], today, cancellationToken);
        }

        return deposit || (order is not null && await OfTodayAsync(order, cancellationToken))
            ? null
            : await priceFloor.PostingPriceAsync(
                selling, Selling(lines.Where(line => !line.PriceHeldByDeposit)), today, cancellationToken);
    }

    /// <summary>The lines the order has room for at its own price after its posted invoices; another draft is asked when it is posted itself.</summary>
    private async Task<List<PricedLine>> StillOrderedAsync(
        SalesOrderId orderId, IReadOnlyList<PricedLine> selling, CancellationToken cancellationToken)
    {
        var sales = await SalesOfAsync(orderId, cancellationToken);
        var posted = sales.Invoices.Where(other => other.Status == InvoiceStatus.Posted);
        return Covered(sales.Lines, OrderMatching.Open(sales.Pieces, Sold(posted, sales.InvoiceLines)), selling);
    }

    /// <summary>
    /// Records each line this posting sells at the order's price and discount, when the order is not of today and the price is below what
    /// the invoice's creator could give today (decision 85), or only the order's money let the line through for whoever saved it; such a
    /// line shows the lowest price of the member who posts. It is saved with the posting, so a refused posting leaves no row.
    /// </summary>
    private async Task RecordOldPricesAsync(
        Invoice invoice, SalesOrder order, IReadOnlyList<InvoiceLine> lines, Guid postedBy, CancellationToken cancellationToken)
    {
        if (await OfTodayAsync(order, cancellationToken))
        {
            return;
        }

        var ordered = (await LinesOfAsync([order.Id], cancellationToken)).GetValueOrDefault(order.Id.Value, [])
            .Select(line => (line.ProductId, line.UnitPrice, line.DiscountPercent))
            .ToHashSet();
        var old = lines.Where(line => ordered.Contains((line.ProductId, line.UnitPrice, line.DiscountPercent))).ToList();
        var recorded = (await priceFloor.BelowCreatorsAsync(invoice.CreatedBy, Selling(old), cancellationToken))
            .ToDictionary(line => line.Index, line => line.Lowest);
        var held = old.Index().Where(line => line.Item.PriceHeldByDeposit && !recorded.ContainsKey(line.Index)).ToList();
        if (held.Count > 0)
        {
            var lowest = await priceFloor.LowestOfAsync(postedBy, [.. held.Select(line => line.Item.ProductId)], cancellationToken);
            foreach (var (index, line) in held)
            {
                recorded.Add(index, lowest.TryGetValue(line.ProductId, out var price) ? price : null);
            }
        }

        if (recorded.Count == 0)
        {
            return;
        }

        var deposit = await orderMoney.NetReceivedAsync(order.Id.Value, cancellationToken);
        await db.OldPriceSales.AddRangeAsync(
            recorded.OrderBy(line => line.Key)
                .Select(line => OldPriceSale.Create(order.Id, invoice, old[line.Key], line.Value, deposit, postedBy, clock.UtcNow)),
            cancellationToken);
    }

    /// <summary>
    /// Today's price of each order line, by line id, where it is lower than the order's after its discount. Only an order with money taken
    /// on it offers the choice (decision 85): any other is sold at a price typed on the sale.
    /// </summary>
    private async Task<Dictionary<Guid, TodayPrice>> TodayPricesAsync(
        Guid orderId, Guid? priceListId, IReadOnlyList<SalesOrderLine> lines, CancellationToken cancellationToken)
    {
        if (lines.Count == 0 || !(await orderMoney.GetAsync(orderId, cancellationToken)).NetReceived)
        {
            return [];
        }

        var prices = await priceFloor.TodayPricesAsync(priceListId, [.. lines.Select(line => line.ProductId)], cancellationToken);
        return lines
            .Where(line => prices.TryGetValue(line.ProductId, out var price)
                && !PriceFloor.Allows(price.UnitPrice, 0m, line.UnitPrice, line.DiscountPercent))
            .ToDictionary(line => line.Id.Value, line => prices[line.ProductId]);
    }

    private AuditRecord PartSale(SalesOrder order, InvoiceView invoice) =>
        new(
            nameof(SalesOrder),
            order.Id.Value.ToString(),
            "order.partsale",
            [
                new AuditFieldChange("invoice", null, invoice.Id.ToString()),
                new AuditFieldChange("lines", null, invoice.Lines.Count.ToString(CultureInfo.InvariantCulture)),
            ],
            tenant.UserId,
            tenant.Current?.Value,
            clock.UtcNow,
            Activity.Current?.TraceId.ToString());

    /// <summary>
    /// The orders with the invoices made from them and what is left to sell on each line. A member of some shops sees only those
    /// shops' invoices listed; what is left counts every shop's.
    /// </summary>
    private async Task<IReadOnlyList<OrderView>> WithSalesAsync(IReadOnlyList<OrderView> views, CancellationToken cancellationToken)
    {
        if (views.Count == 0)
        {
            return views;
        }

        var ids = views.Select(view => (SalesOrderId?)new SalesOrderId(view.Id)).ToArray();
        var invoices = await db.Invoices.AsNoTracking()
            .Where(invoice => ids.Contains(invoice.OrderId) && invoice.Kind == InvoiceKind.Invoice)
            .OrderBy(invoice => invoice.Id)
            .ToListAsync(cancellationToken);
        var lines = await InvoiceLinesOfAsync([.. invoices.Select(invoice => invoice.Id)], cancellationToken);
        var scope = await dataScope.GetAsync(cancellationToken);
        var byOrder = invoices.ToLookup(invoice => invoice.OrderId!.Value.Value);
        var transfers = await OrderTransfersAsync([.. views.Select(view => new SalesOrderId(view.Id))], cancellationToken);
        return
        [
            .. views.Select(view =>
            {
                var open = OrderMatching.Open(
                    [.. view.Lines.Select(line => new OrderedPiece(
                        line.Id, line.ProductId, line.Quantity, line.UnitPrice, line.DiscountPercent, line.CharacteristicId))],
                    Sold(byOrder[view.Id], lines));
                var seen = byOrder[view.Id]
                    .Where(invoice => !scope.IsRestricted || scope.Allows(invoice.WarehouseId))
                    .ToList();
                var first = seen.FirstOrDefault(invoice => !invoice.DeletionMarked);
                return view with
                {
                    InvoiceId = first?.Id.Value,
                    InvoiceNumber = first?.Number,
                    // Every transfer of an order goes to the order's shop, which whoever sees the order sees.
                    Transfers = [.. transfers[view.Id]],
                    Lines = [.. view.Lines.Select(line => line with { OpenQuantity = open[line.Id] })],
                    Invoices =
                    [
                        .. seen.Select(invoice => new OrderInvoiceView(
                            invoice.Id.Value,
                            invoice.Number,
                            invoice.Status == InvoiceStatus.Posted ? "posted" : "draft",
                            invoice.IssueDate,
                            invoice.WarehouseId,
                            invoice.DeletionMarked)),
                    ],
                };
            }),
        ];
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
        var values = await ValuesAsync(view.Lines.Select(line => line.CharacteristicId), cancellationToken);
        var lines = new List<OrderLineView>(view.Lines.Count);
        foreach (var line in view.Lines)
        {
            var product = await products.GetAsync(line.ProductId, cancellationToken);
            lines.Add(line with
            {
                ProductName = product?.Name,
                UnitCode = product?.UnitCode,
                Characteristic = line.CharacteristicId is { } value ? values.GetValueOrDefault(value)?.Value : null,
            });
        }

        var named = view with
        {
            CustomerName = names.GetValueOrDefault(view.CustomerId),
            Lines = lines,
            PriceListName = await PriceListNameAsync(view.PriceListId, cancellationToken),
        };
        return await WithTodayPricesAsync((await WithSalesAsync([named], cancellationToken))[0], cancellationToken);
    }

    /// <summary>The order with today's price on each line that can still be sold at a lower one.</summary>
    private async Task<OrderView> WithTodayPricesAsync(OrderView view, CancellationToken cancellationToken)
    {
        if (view.MarkedForDeletion || !view.Lines.Any(line => line.OpenQuantity > 0m))
        {
            return view;
        }

        var stored = (await LinesOfAsync([new SalesOrderId(view.Id)], cancellationToken)).GetValueOrDefault(view.Id, []);
        var prices = await TodayPricesAsync(view.Id, view.PriceListId, stored, cancellationToken);
        return view with
        {
            Lines = [.. view.Lines.Select(line => line with
            {
                TodayPrice = line.OpenQuantity > 0m && prices.TryGetValue(line.Id, out var price) ? price.UnitPrice : null,
            })],
        };
    }

    /// <summary>
    /// The invoice with what its own rows do not hold: the name of its price list, which the catalog owns, and the number of the
    /// order it was made from.
    /// </summary>
    private async Task<InvoiceView> WithReferencesAsync(Invoice invoice, IReadOnlyList<InvoiceLine> lines, CancellationToken cancellationToken)
    {
        var view = View(invoice, lines);
        var orderNumbers = await OrderNumbersAsync([view.OrderId is { } made ? new SalesOrderId(made) : null], cancellationToken);
        return view with
        {
            PriceListName = await PriceListNameAsync(view.PriceListId, cancellationToken),
            OrderNumber = view.OrderId is { } order ? orderNumbers.GetValueOrDefault(order) : null,
            AdvanceToApply = await AdvanceToApplyAsync(invoice, lines, cancellationToken),
        };
    }

    /// <summary>
    /// What posting this draft now would use of its order's money, by the same rule; posting counts it again under the locks. Null for
    /// any other document, and where posting would refuse the money.
    /// </summary>
    private async Task<decimal?> AdvanceToApplyAsync(Invoice invoice, IReadOnlyList<InvoiceLine> lines, CancellationToken cancellationToken)
    {
        if (invoice is not { OrderId: { } order, Kind: InvoiceKind.Invoice, IsDraft: true, DeletionMarked: false }
            || await vatPolicies.GetAsync(invoice.IssueDate, cancellationToken) is not { } policy)
        {
            return null;
        }

        var currency = new Currency(invoice.Currency);
        var part = await OrderPartAsync(order, [.. lines.Select(line => Billed(line, line.GrossAmount))], policy, currency, cancellationToken);
        if (part.IsFailure)
        {
            return null;
        }

        var usable = await advances.PreviewAsync(
            new AdvanceUse(order.Value, invoice.Id.Value, invoice.CustomerId, invoice.WarehouseId, invoice.IssueDate, new Money(part.Value, currency)),
            cancellationToken);
        return usable.IsSuccess ? usable.Value.Amount : null;
    }

    private static BilledLine Billed(InvoiceLine line, decimal gross) => new(
        new SoldPiece(line.ProductId, line.Quantity, line.UnitPrice, line.DiscountPercent, line.CharacteristicId),
        line.VatRateCode,
        line.VatCategory,
        gross);

    /// <summary>The part of a draft invoice its order's money may pay, after the order's posted invoices took theirs.</summary>
    private async Task<Result<decimal>> OrderPartAsync(
        SalesOrderId orderId,
        IReadOnlyList<BilledLine> invoice,
        VatPolicy policy,
        Currency currency,
        CancellationToken cancellationToken)
    {
        var sales = await SalesOfAsync(orderId, cancellationToken);
        return OrderPart.Calculate(
            sales.Pieces,
            Sold(sales.Invoices.Where(other => other.Status == InvoiceStatus.Posted), sales.InvoiceLines),
            invoice,
            policy,
            currency);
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
                new OrderLineView(line.Id.Value, line.LineNo, line.ProductId, line.Quantity, line.UnitPrice, line.DiscountPercent,
                CharacteristicId: line.CharacteristicId))],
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
                new OrderLineView(line.Id.Value, line.LineNo, line.ProductId, line.Quantity, line.UnitPrice, line.DiscountPercent,
                CharacteristicId: line.CharacteristicId))],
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
                line.NewUnitPrice,
                CharacteristicId: line.CharacteristicId,
                Characteristic: line.CharacteristicText))],
            invoice.Version,
            MarkedForDeletion: invoice.DeletionMarked,
            IsVatPayer: invoice.IsVatPayer,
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
        if (trimmed.Length <= 200 && !trimmed.Any(char.IsControl))
        {
            return null;
        }

        const string message = "The exemption basis is at most 200 characters and carries no control characters.";
        return new Error(
            "sales.exemption_basis_invalid",
            message,
            new Dictionary<string, IReadOnlyList<string>> { ["/exemptionBasis"] = [message] });
    }

    /// <summary>The Polish limit on the sale date (Q18), with what was written and the latest day allowed (decision 174).</summary>
    private static Error SaleDateTooLate(DateOnly saleDate, DateOnly issueDate)
    {
        var message = $"The sale date {saleDate:yyyy-MM-dd} is more than 60 days after the issue date {issueDate:yyyy-MM-dd}.";
        return new Error(
            "sales.sale_date_out_of_range",
            message,
            new Dictionary<string, IReadOnlyList<string>> { ["/saleDate"] = [message] },
            new Dictionary<string, object?> { ["saleDate"] = saleDate, ["issueDate"] = issueDate, ["latestSaleDate"] = issueDate.AddDays(60) });
    }
}
