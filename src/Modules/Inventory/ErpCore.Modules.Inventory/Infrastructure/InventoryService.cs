using System.Data;
using System.Globalization;
using ErpCore.Infrastructure.Authorization;
using ErpCore.Infrastructure.Idempotency;
using ErpCore.Infrastructure.Persistence;
using ErpCore.Infrastructure.Tenancy;
using ErpCore.Modules.Catalog.Contracts;
using ErpCore.Modules.Identity.Contracts;
using ErpCore.Modules.Inventory.Application;
using ErpCore.Modules.Inventory.Contracts;
using ErpCore.Modules.Inventory.Domain;
using ErpCore.Modules.Sales.Contracts;
using ErpCore.SharedKernel;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Npgsql;
using Wolverine.EntityFrameworkCore;

namespace ErpCore.Modules.Inventory.Infrastructure;

/// <summary>Warehouses, settings, stock counts and the movement list over <see cref="InventoryDbContext"/>.</summary>
internal sealed class InventoryService(
    InventoryDbContext db,
    StockPostingService posting,
    ITenantContext tenant,
    IClock clock,
    ITenantProfileQuery profiles,
    IClosingDateLock closingDate,
    IEmployeeDirectory employees,
    IDbContextOutbox<InventoryDbContext> outbox,
    IIdempotencyRecorder idempotency,
    IProductQuery products,
    IWarehouseCodes codes,
    IDataScope dataScope,
    StockMoveDocuments moveDocuments,
    IProductCharacteristics characteristics,
    IUnpostedSalesQuery unpostedSales,
    StockCharacteristicUsage characteristicUsage,
    IEnumerable<ICharacteristicOrderQuery> characteristicOrders,
    ITenantAccessResolver access,
    TenantContext caller) : IInventoryService
{
    private const string WarehouseCodeIndex = "ux_warehouses_tenant_code";

    private const string SettingsTenantIndex = "ux_settings_tenant";

    private static readonly Error NotFound = new("inventory.not_found", "No warehouse or stock count has that id.");

    private static readonly Error CountPosted = new("inventory.count_posted", "The stock count is already posted.");

    private static readonly Error CountStale = new("inventory.count_stale", "The count changed since it was read; reload it and try again.");

    public async Task<Result<IReadOnlyList<WarehouseDto>>> ListWarehousesAsync(CancellationToken cancellationToken)
    {
        var warehouses = await db.Warehouses
            .AsNoTracking()
            .OrderBy(warehouse => warehouse.Code)
            .Select(warehouse => new WarehouseDto(
                warehouse.Id.Value,
                warehouse.Code,
                warehouse.Name,
                warehouse.IsActive,
                warehouse.Version,
                warehouse.Kind))
            .ToListAsync(cancellationToken);
        return Result.Success<IReadOnlyList<WarehouseDto>>(warehouses);
    }

    public async Task<Result<WarehouseDto>> CreateWarehouseAsync(WarehouseInput input, CancellationToken cancellationToken)
    {
        if (tenant.Current is not { } tenantId)
        {
            return Result.Failure<WarehouseDto>(TenantRequired);
        }

        if (string.IsNullOrWhiteSpace(input.Code))
        {
            return await CreateWithNextCodeAsync(tenantId, input, cancellationToken);
        }

        if (Problem(input) is { } invalid)
        {
            return Result.Failure<WarehouseDto>(invalid);
        }

        var warehouse = Warehouse.Create(
            tenantId, input.Code!, input.Name!, input.IsActive, input.Kind ?? WarehouseKinds.Warehouse, clock.UtcNow);
        db.Warehouses.Add(warehouse);

        try
        {
            if (warehouse.Kind == WarehouseKinds.Shop)
            {
                await outbox.PublishAsync(BecameShop(warehouse));
                await outbox.SaveChangesAndFlushMessagesAsync(cancellationToken);
            }
            else
            {
                await db.SaveChangesAsync(cancellationToken);
            }
        }
        catch (DbUpdateException exception) when (Taken(exception))
        {
            return Result.Failure<WarehouseDto>(await CodeTakenAsync(warehouse.Code, cancellationToken));
        }

        return Result.Success(View(warehouse));
    }

    /// <summary>Nobody typed a code, so the company's rule gives it. The day is read first: the counter is locked until the commit.</summary>
    private async Task<Result<WarehouseDto>> CreateWithNextCodeAsync(TenantId tenantId, WarehouseInput input, CancellationToken cancellationToken)
    {
        if ((NameProblem(input) ?? KindProblem(input)) is { } invalid)
        {
            return Result.Failure<WarehouseDto>(invalid);
        }

        var day = await profiles.TodayAsync(clock, cancellationToken);
        var kind = input.Kind ?? WarehouseKinds.Warehouse;
        var saved = await db.AddWithGeneratedCodeAsync(
            (transaction, token) => codes.AssignAsync(day, transaction, token),
            code => Result.Success(Warehouse.Create(tenantId, code, input.Name!, input.IsActive, kind, clock.UtcNow)),
            Taken,
            kind == WarehouseKinds.Shop ? CommitNewShopAsync : null,
            cancellationToken);

        return saved.IsFailure ? Result.Failure<WarehouseDto>(saved.Error!) : Result.Success(View(saved.Value));
    }

    /// <summary>The shop and its event commit together (ADR 0002), in the transaction the code was taken in.</summary>
    private async Task CommitNewShopAsync(Warehouse shop, CancellationToken cancellationToken)
    {
        await outbox.PublishAsync(BecameShop(shop));
        await outbox.SaveChangesAndFlushMessagesAsync(cancellationToken);
    }

    private WarehouseBecameShop BecameShop(Warehouse warehouse) => new(warehouse.Id.Value, warehouse.TenantId, tenant.UserId);

    public async Task<Result<WarehouseDto>> UpdateWarehouseAsync(Guid id, WarehouseInput input, CancellationToken cancellationToken)
    {
        var warehouse = await db.Warehouses.FirstOrDefaultAsync(entity => entity.Id == new WarehouseId(id), cancellationToken);
        if (warehouse is null)
        {
            return Result.Failure<WarehouseDto>(NotFound);
        }

        if (Problem(input) is { } invalid)
        {
            return Result.Failure<WarehouseDto>(invalid);
        }

        // A warehouse with goods still on the way, to it or from it, stays active. A send holds both warehouse rows until it commits,
        // so this lock waits for it and the look after the lock sees it; a send that comes later reads the warehouse as inactive.
        var deactivating = warehouse.IsActive && !input.IsActive;
        await using var transaction = deactivating ? await db.Database.BeginTransactionAsync(cancellationToken) : null;
        if (deactivating && await OpenTransfersAsync(warehouse.Id, cancellationToken) is { Count: > 0 } open)
        {
            var message = $"Goods are still on the way to or from this warehouse ({string.Join(", ", open)}); receive them first.";
            return Result.Failure<WarehouseDto>(new Error(
                "inventory.warehouse_has_open_transfers",
                message,
                new Dictionary<string, IReadOnlyList<string>> { ["/isActive"] = [message] },
                new Dictionary<string, object?> { ["documents"] = open }));
        }

        var name = warehouse.Name;
        var wasShop = warehouse.Kind == WarehouseKinds.Shop;
        var wasActive = warehouse.IsActive;
        warehouse.Update(input.Code!, input.Name!, input.IsActive, input.Kind ?? warehouse.Kind, clock.UtcNow);
        try
        {
            var renamed = warehouse.Name != name;
            // Also a shop switched on again: one made switched off got no buyer then. A buyer that exists is left alone.
            var becameShop = warehouse.Kind == WarehouseKinds.Shop && (!wasShop || (!wasActive && warehouse.IsActive));
            if (renamed)
            {
                await outbox.PublishAsync(new WarehouseRenamed(warehouse.Id.Value, warehouse.TenantId, tenant.UserId));
            }

            if (becameShop)
            {
                await outbox.PublishAsync(BecameShop(warehouse));
            }

            if (renamed || becameShop)
            {
                // Saves the warehouse with the event and commits, also the transaction a deactivation opened.
                await outbox.SaveChangesAndFlushMessagesAsync(cancellationToken);
            }
            else
            {
                await db.SaveChangesAsync(cancellationToken);
                if (transaction is not null)
                {
                    await transaction.CommitAsync(cancellationToken);
                }
            }
        }
        catch (DbUpdateConcurrencyException)
        {
            // Another update committed after this one read the warehouse, so its version no longer matches.
            db.ChangeTracker.Clear();
            return Result.Failure<WarehouseDto>(new Error(
                "inventory.warehouse_stale",
                "The warehouse changed since it was read; reload it and try again."));
        }
        catch (DbUpdateException exception) when (Taken(exception))
        {
            return Result.Failure<WarehouseDto>(await CodeTakenAsync(warehouse.Code, cancellationToken));
        }

        return Result.Success(View(warehouse));
    }

    /// <summary>The numbers of the open transfers from or to the warehouse, read after its row is locked in the caller's transaction.</summary>
    private async Task<List<string?>> OpenTransfersAsync(WarehouseId warehouse, CancellationToken cancellationToken)
    {
        var id = warehouse.Value;
        await db.Warehouses
            .FromSql($"SELECT * FROM inventory.warehouses WHERE id = {id} FOR UPDATE")
            .AsNoTracking()
            .ToListAsync(cancellationToken);
        return await db.Documents
            .Where(document => document.TransitState == StockTransitStates.Open
                && (document.WarehouseId == warehouse || document.TargetWarehouseId == warehouse))
            .OrderBy(document => document.Number)
            .Select(document => document.Number)
            .ToListAsync(cancellationToken);
    }

    public async Task<Result<InventorySettingsDto>> GetSettingsAsync(CancellationToken cancellationToken)
    {
        if (tenant.Current is not { } tenantId)
        {
            return Result.Failure<InventorySettingsDto>(TenantRequired);
        }

        var settings = await db.Settings.AsNoTracking()
            .FirstOrDefaultAsync(entity => entity.TenantId == tenantId, cancellationToken);
        return Result.Success(new InventorySettingsDto(
            settings?.AllowNegativeStock ?? false,
            settings?.RequireTransferReceipt ?? false,
            await characteristicUsage.IsOnAsync(cancellationToken)));
    }

    public async Task<Result<InventorySettingsDto>> SetSettingsAsync(
        InventorySettingsInput input,
        CancellationToken cancellationToken)
    {
        if (tenant.Current is not { } tenantId)
        {
            return Result.Failure<InventorySettingsDto>(TenantRequired);
        }

        // Changing the company switch waits for the postings under way and holds back new ones until it is saved.
        await using var transaction = input.UseCharacteristics is null
            ? null
            : await db.Database.BeginTransactionAsync(cancellationToken);
        if (transaction is not null)
        {
            await CharacteristicPostingLock.HoldForSwitchAsync(db, tenantId, cancellationToken);
        }

        var settings = await db.Settings.FirstOrDefaultAsync(entity => entity.TenantId == tenantId, cancellationToken);
        if (input.UseCharacteristics == false && settings is { UseCharacteristics: true }
            && await SwitchOffRefusalAsync(cancellationToken) is { } refused)
        {
            return Result.Failure<InventorySettingsDto>(refused);
        }

        if (settings is null)
        {
            settings = InventorySettings.Create(tenantId, input.AllowNegativeStock);
            db.Settings.Add(settings);
        }
        else
        {
            settings.Set(input.AllowNegativeStock);
        }

        if (input.RequireTransferReceipt is { } requireReceipt)
        {
            settings.SetTransferReceipt(requireReceipt);
        }

        // Left out, a switch stays as it is: a screen sends only what it changes.
        if (input.UseCharacteristics is { } useCharacteristics)
        {
            settings.SetCharacteristics(useCharacteristics);
        }

        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException exception) when (exception.InnerException is PostgresException
        {
            SqlState: PostgresErrorCodes.UniqueViolation,
            ConstraintName: SettingsTenantIndex,
        })
        {
            // Another request saved the company's first settings row after this one looked for it.
            db.ChangeTracker.Clear();
            return Result.Failure<InventorySettingsDto>(new Error(
                "inventory.write_contended",
                "The inventory settings were saved by another request at the same time; try again."));
        }

        if (transaction is not null)
        {
            await transaction.CommitAsync(cancellationToken);
        }

        return Result.Success(new InventorySettingsDto(
            settings.AllowNegativeStock, settings.RequireTransferReceipt, settings.UseCharacteristics));
    }

    /// <summary>
    /// Why the company keeps its characteristics: stock under a value could not be named any more, and an order that names one could
    /// not be finished.
    /// </summary>
    private async Task<Error?> SwitchOffRefusalAsync(CancellationToken cancellationToken)
    {
        var products = await characteristicUsage.ProductsHeldAsync(cancellationToken);
        if (products > 0)
        {
            return new Error(
                "inventory.characteristics_in_stock",
                $"There is stock under values of a characteristic (products: {products}). It has to be zero first.",
                Extensions: new Dictionary<string, object?> { ["products"] = products });
        }

        foreach (var holder in characteristicOrders)
        {
            if (await holder.NamingAsync(productId: null, take: 10, cancellationToken) is { Count: > 0 } numbers)
            {
                return new Error(
                    "inventory.characteristics_on_orders",
                    $"Unfinished orders name a value of a characteristic: {string.Join(", ", numbers)}. Finish or change them first.",
                    Extensions: new Dictionary<string, object?> { ["orders"] = numbers });
            }
        }

        return null;
    }

    public async Task<Result<StockCountView>> CreateCountAsync(CountInput input, CancellationToken cancellationToken)
    {
        if (tenant.Current is not { } tenantId)
        {
            return Result.Failure<StockCountView>(TenantRequired);
        }

        // Asked first: another location's warehouse is refused before anything about it is said.
        if (!(await dataScope.GetAsync(cancellationToken)).Allows(input.WarehouseId))
        {
            return Result.Failure<StockCountView>(InventoryScope.OutOfScope);
        }

        var warehouse = new WarehouseId(input.WarehouseId);
        if (!await db.Warehouses.AnyAsync(entity => entity.Id == warehouse && entity.IsActive, cancellationToken))
        {
            return Result.Failure<StockCountView>(StockPostingService.WarehouseNotFound("/warehouseId"));
        }

        if (input.Lines is { Count: > StockLimits.Lines })
        {
            return Result.Failure<StockCountView>(StockLimits.TooManyLines());
        }

        var (lines, tracked, faults, series) = await CheckCountLinesAsync(input.Lines ?? [], cancellationToken);

        // The draft and the answer to a keyed request commit together: a retry after a lost response replays this draft.
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        var count = StockCount.Create(tenantId, warehouse, clock.UtcNow);
        db.Counts.Add(count);
        var book = await BookAsync(warehouse, [.. lines.Select(line => line.ProductId)], tracked, cancellationToken);
        NothingWithoutValue(lines, tracked, book.Of, faults);
        if (faults.Count > 0)
        {
            return Result.Failure<StockCountView>(await CountNotSavedAsync(lines, faults, series, cancellationToken));
        }

        AddLines(count, lines, line => book.Of(line));
        await db.SaveChangesAsync(cancellationToken);

        var view = await ViewAsync(count.Id, cancellationToken);
        await idempotency.RecordAsync(db, view);
        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return Result.Success(view);
    }

    public async Task<Result<StockCountView>> SetCountLinesAsync(
        Guid id,
        IReadOnlyList<CountLineInput> lines,
        int? version,
        CancellationToken cancellationToken)
    {
        var scope = await dataScope.GetAsync(cancellationToken);

        // The row lock a posting takes too: the draft check, the version check and the write are one step, so a save cannot
        // replace the lines of a count that is being posted, and of two saves of one version only the first is taken.
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        var count = await LockCountAsync(id, cancellationToken);
        // Another location's count does not exist for this member, so nothing about its state is answered.
        if (count is null || !scope.Allows(count.WarehouseId.Value))
        {
            return Result.Failure<StockCountView>(NotFound);
        }

        if (!count.IsDraft)
        {
            return Result.Failure<StockCountView>(CountPosted);
        }

        if (count.IsStale(version))
        {
            return Result.Failure<StockCountView>(CountStale);
        }

        if (lines is { Count: > StockLimits.Lines })
        {
            return Result.Failure<StockCountView>(StockLimits.TooManyLines());
        }

        var (counted, tracked, faults, series) = await CheckCountLinesAsync(lines, cancellationToken);
        var existing = await db.CountLines.Where(line => line.StockCountId == count.Id).ToListAsync(cancellationToken);
        // A part already on the draft (a product, and its value when it is kept by one) keeps the book quantity it was first typed
        // against, whatever number is typed now; a line that kept none keeps none. Only a new line, or one counted again, reads the
        // balance (decision 121).
        var kept = existing
            .DistinctBy(line => (line.ProductId, line.CharacteristicId))
            .ToDictionary(line => (line.ProductId, line.CharacteristicId), line => line.ExpectedQuantity);
        bool ReadsBook(CountLineInput line) => line.Recounted || !kept.ContainsKey((line.ProductId, line.CharacteristicId));
        var book = await BookAsync(
            count.WarehouseId, [.. counted.Where(ReadsBook).Select(line => line.ProductId)], tracked, cancellationToken);
        decimal? Expected(CountLineInput line) => ReadsBook(line) ? book.Of(line) : kept[(line.ProductId, line.CharacteristicId)];
        NothingWithoutValue(counted, tracked, Expected, faults);
        if (faults.Count > 0)
        {
            return Result.Failure<StockCountView>(await CountNotSavedAsync(counted, faults, series, cancellationToken));
        }

        db.CountLines.RemoveRange(existing);
        AddLines(count, counted, Expected);
        count.Touch();
        await db.SaveChangesAsync(cancellationToken);
        var view = await ViewAsync(count.Id, cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return Result.Success(view);
    }

    public async Task<Result<UnpostedSalesInfo>> UnpostedSalesAsync(
        Guid warehouseId,
        IReadOnlyList<Guid>? productIds,
        CancellationToken cancellationToken)
    {
        // Sales documents of another location stay unseen: the warehouse is checked here, as for a new count.
        if (!(await dataScope.GetAsync(cancellationToken)).Allows(warehouseId))
        {
            return Result.Failure<UnpostedSalesInfo>(InventoryScope.OutOfScope);
        }

        if (productIds is not { Count: > 0 })
        {
            return Result.Success(new UnpostedSalesInfo(0, []));
        }

        if (productIds.Count > StockLimits.Lines)
        {
            return Result.Failure<UnpostedSalesInfo>(StockLimits.TooManyLines());
        }

        return Result.Success(await unpostedSales.HoldingAsync(
            warehouseId, [.. productIds.Distinct()], StockLimits.UnpostedNamed, cancellationToken));
    }

    public async Task<Result<StockCountList>> ListCountsAsync(CountFilter filter, CancellationToken cancellationToken)
    {
        StockCountStatus? status = filter.Status switch
        {
            "draft" => StockCountStatus.Draft,
            "posted" => StockCountStatus.Posted,
            _ => null,
        };
        if (filter.Status is not null && status is null)
        {
            return Result.Failure<StockCountList>(new Error(
                "inventory.request_invalid",
                "status is draft or posted.",
                new Dictionary<string, IReadOnlyList<string>> { ["/status"] = ["status is draft or posted."] }));
        }

        if (filter.From is { } start && filter.To is { } end && end < start)
        {
            return Result.Failure<StockCountList>(new Error(
                "inventory.request_invalid",
                "to is before from.",
                new Dictionary<string, IReadOnlyList<string>> { ["/to"] = ["to is before from."] }));
        }

        // Filtered before the filters, the cursor and the page, so nothing of another location is counted or pointed at.
        var visible = db.Counts.AsNoTracking().Seen(await dataScope.GetAsync(cancellationToken));
        var query = visible;
        if (status is { } wanted)
        {
            query = query.Where(count => count.Status == wanted);
        }

        if (filter.WarehouseId is { } warehouse)
        {
            var warehouseId = new WarehouseId(warehouse);
            query = query.Where(count => count.WarehouseId == warehouseId);
        }

        // The period goes by the date the journal shows: the document date, or the company's day the count started when it has none.
        var zone = (await profiles.GetCurrentAsync(cancellationToken))?.TimeZone ?? CompanyTime.Utc;
        if (filter.From is { } from)
        {
            var since = CompanyTime.StartOfDayUtc(from, zone);
            query = query.Where(count => count.DocumentDate != null ? count.DocumentDate >= from : count.CreatedAt >= since);
        }

        // The last representable day has no next day: it bounds nothing, so it adds no filter.
        if (filter.To is { } to && to < DateOnly.MaxValue)
        {
            var until = CompanyTime.StartOfDayUtc(to.AddDays(1), zone);
            query = query.Where(count => count.DocumentDate != null ? count.DocumentDate <= to : count.CreatedAt < until);
        }

        if (filter.Cursor is { } cursor)
        {
            var before = new StockCountId(cursor);
            var started = await visible
                .Where(count => count.Id == before)
                .Select(count => (DateTimeOffset?)count.CreatedAt)
                .SingleOrDefaultAsync(cancellationToken);
            if (started is not { } createdAt)
            {
                return Result.Failure<StockCountList>(Field(
                    "inventory.request_invalid",
                    "cursor is the Next-Cursor of an earlier page.",
                    "/cursor"));
            }

            query = query.Where(count => count.CreatedAt < createdAt || (count.CreatedAt == createdAt && count.Id < before));
        }

        // One row more than asked for tells whether another page follows.
        var counts = await query
            .OrderByDescending(count => count.CreatedAt)
            .ThenByDescending(count => count.Id)
            .Take(filter.Take + 1)
            .Select(count => new StockCountSummary(
                count.Id.Value,
                count.WarehouseId.Value,
                count.Status == StockCountStatus.Draft ? "draft" : "posted",
                count.DocumentId,
                count.CreatedAt,
                count.PostedAt,
                db.CountLines.Count(line => line.StockCountId == count.Id),
                count.Number,
                count.DocumentDate,
                count.EmployeeId,
                count.EmployeeName))
            .ToListAsync(cancellationToken);
        return Result.Success(counts.Count > filter.Take
            ? new StockCountList(counts[..filter.Take], counts[filter.Take - 1].Id)
            : new StockCountList(counts, null));
    }

    public async Task<Result<StockCountView>> GetCountAsync(Guid id, CancellationToken cancellationToken)
    {
        var countId = new StockCountId(id);
        var scope = await dataScope.GetAsync(cancellationToken);
        return await db.Counts.AsNoTracking().Seen(scope).AnyAsync(count => count.Id == countId, cancellationToken)
            ? Result.Success(await ViewAsync(countId, cancellationToken))
            : Result.Failure<StockCountView>(NotFound);
    }

    public async Task<Result<StockCountView>> PostCountAsync(Guid id, Guid? employeeId, int? version, CancellationToken cancellationToken)
    {
        // The employee is settled before the transaction: the own record is saved on Identity's connection.
        var employee = await EmployeeStamp.ResolveAsync(employees, employeeId, cancellationToken);
        if (employee.IsFailure)
        {
            return Result.Failure<StockCountView>(employee.Error!);
        }

        var scope = await dataScope.GetAsync(cancellationToken);

        // The row lock serialises two postings of one count: the second waits here, then reads the status the first one wrote, so
        // its adjustments never start. The draft check therefore lives inside the transaction, not before it. The company row is locked
        // before the count's: a closing waits for this count, or this count sees its date.
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        var closing = await closingDate.LockAsync(transaction.GetDbTransaction(), cancellationToken);

        var count = await LockCountAsync(id, cancellationToken);
        // Another location's count does not exist for this member, so nothing about its state is answered.
        if (count is null || !scope.Allows(count.WarehouseId.Value))
        {
            return Result.Failure<StockCountView>(NotFound);
        }

        if (!count.IsDraft)
        {
            return Result.Failure<StockCountView>(CountPosted);
        }

        if (count.IsStale(version))
        {
            return Result.Failure<StockCountView>(CountStale);
        }

        var profile = await profiles.GetCurrentAsync(cancellationToken);
        if (profile is null)
        {
            return Result.Failure<StockCountView>(TenantRequired);
        }

        count.StampEmployee(employee.Value.Id, employee.Value.Name);

        try
        {
            var posted = await posting.PostCountAsync(count, profile.BaseCurrency, profile.TimeZone, closing, cancellationToken);
            if (posted.IsFailure)
            {
                // Disposing the transaction rolls the new adjustment rows and the count's expected quantities back; the scope forgets
                // them too, so a retry starts from the count as stored (GH #38).
                db.ChangeTracker.Clear();
                return Result.Failure<StockCountView>(posted.Error!);
            }

            foreach (var stockMoved in posted.Value.Posting.Events)
            {
                await outbox.PublishAsync(stockMoved);
            }

            // The flush saves the count's expected quantities and status and commits this transaction.
            await outbox.SaveChangesAndFlushMessagesAsync(cancellationToken);
        }
        catch
        {
            // GH #38: after a fault the transaction rolls back, so nothing this attempt tracked (a posted status, adjustments,
            // balances) may stay in the scope for a retry to save or to read as the count's state.
            db.ChangeTracker.Clear();
            throw;
        }

        // Read after the commit: a warning about what was counted, which the count did not wait for and does not depend on.
        var view = await ViewAsync(count.Id, cancellationToken);
        return Result.Success(view with
        {
            OpenTransfers = await db.OpenTransfersOfAsync(
                scope, view.WarehouseId, [.. view.Lines.Select(line => line.ProductId).Distinct()], cancellationToken),
        });
    }

    public async Task<IReadOnlyList<OpenTransferView>> OpenTransfersAsync(
        Guid warehouseId, IReadOnlyCollection<Guid> productIds, CancellationToken cancellationToken) =>
        await db.OpenTransfersOfAsync(await dataScope.GetAsync(cancellationToken), warehouseId, productIds, cancellationToken);

    public async Task<Result<IReadOnlyList<StockQuantityView>>> StockQuantitiesAsync(
        IReadOnlyCollection<Guid> productIds,
        Guid? warehouseId,
        CancellationToken cancellationToken)
    {
        var wanted = productIds.Distinct().ToArray();
        if (ProductCountError(wanted.Length) is { } wrong)
        {
            return Result.Failure<IReadOnlyList<StockQuantityView>>(wrong);
        }

        var balances = db.Balances.AsNoTracking().Where(balance => wanted.Contains(balance.ProductId) && balance.Quantity != 0);
        if (warehouseId is { } warehouse)
        {
            balances = balances.Where(balance => balance.WarehouseId == new WarehouseId(warehouse));
        }

        // One picture: a posting committed between the balances and their parts would make the split disagree with the quantity.
        await using var snapshot = db.Database.CurrentTransaction is null
            ? await db.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, cancellationToken)
            : null;
        var rows = await balances
            .OrderBy(balance => balance.ProductId)
            .ThenBy(balance => balance.WarehouseId)
            .Select(balance => new StockQuantityView(balance.ProductId, balance.WarehouseId.Value, balance.Quantity))
            .ToListAsync(cancellationToken);
        var parts = db.BalanceParts.AsNoTracking().Where(part => wanted.Contains(part.ProductId));
        if (warehouseId is { } partsOf)
        {
            parts = parts.Where(part => part.WarehouseId == new WarehouseId(partsOf));
        }

        return Result.Success(await WithPartsAsync(rows, parts, cancellationToken));
    }

    public async Task<Result<IReadOnlyList<WarehouseGoodsView>>> WarehouseGoodsAsync(Guid warehouseId, CancellationToken cancellationToken)
    {
        if (!(await dataScope.GetAsync(cancellationToken)).Allows(warehouseId))
        {
            return Result.Failure<IReadOnlyList<WarehouseGoodsView>>(InventoryScope.OutOfScope);
        }

        var warehouse = new WarehouseId(warehouseId);

        // One picture, as in StockQuantitiesAsync.
        await using var snapshot = db.Database.CurrentTransaction is null
            ? await db.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, cancellationToken)
            : null;
        var rows = await db.Balances.AsNoTracking()
            .Where(balance => balance.WarehouseId == warehouse && balance.Quantity != 0)
            .OrderBy(balance => balance.ProductId)
            .Select(balance => new StockQuantityView(balance.ProductId, balance.WarehouseId.Value, balance.Quantity))
            .ToListAsync(cancellationToken);
        var stock = await WithPartsAsync(
            rows, db.BalanceParts.AsNoTracking().Where(part => part.WarehouseId == warehouse), cancellationToken);
        var labels = await products.GetLabelsAsync([.. stock.Select(row => row.ProductId)], cancellationToken);
        return Result.Success<IReadOnlyList<WarehouseGoodsView>>(
        [
            .. stock
                .Where(row => labels.ContainsKey(row.ProductId))
                .Select(row => new WarehouseGoodsView(row, labels[row.ProductId])),
        ]);
    }

    /// <summary>
    /// Adds the split by series and state to the rows that have one. The quantity of any warehouse is every reader's (decision 4);
    /// the split is given only for the member's own warehouses.
    /// </summary>
    private async Task<IReadOnlyList<StockQuantityView>> WithPartsAsync(
        List<StockQuantityView> rows,
        IQueryable<StockBalancePart> partsOfRows,
        CancellationToken cancellationToken)
    {
        if (rows.Count == 0 || tenant.Current is not { } tenantId)
        {
            return rows;
        }

        var newState = StockStateId.BuiltInNew(tenantId);
        var apart = partsOfRows.Where(part => part.Quantity != 0 && (part.StateId != newState || part.CharacteristicId != null));
        var scope = await dataScope.GetAsync(cancellationToken);
        if (scope.IsRestricted)
        {
            var own = scope.Warehouses();
            apart = apart.Where(part => own.Contains(part.WarehouseId));
        }

        var found = await apart
            .Select(part => new { part.ProductId, part.WarehouseId, part.CharacteristicId, part.StateId, part.Quantity })
            .ToListAsync(cancellationToken);
        if (found.Count == 0)
        {
            return rows;
        }

        StockStateId? Named(StockStateId state) => state == newState ? null : state;
        var name = await StockPartNames.LoadAsync(
            db, characteristics, [.. found.Select(part => (part.CharacteristicId, Named(part.StateId)))], cancellationToken);
        var split = found.ToLookup(
            part => (part.ProductId, WarehouseId: part.WarehouseId.Value),
            part => name(part.CharacteristicId, Named(part.StateId), part.Quantity));
        return
        [
            .. rows.Select(row =>
            {
                var parts = split[(row.ProductId, row.WarehouseId)].ToList();
                return parts.Count == 0
                    ? row
                    : row with
                    {
                        Parts = StockSplit.Of(row.Quantity, parts),
                        SellableQuantity = StockSplit.Sellable(row.Quantity, parts),
                    };
            }),
        ];
    }

    public async Task<Result<IReadOnlyList<CharacteristicStockView>>> CharacteristicStockAsync(
        IReadOnlyCollection<Guid> productIds,
        Guid? warehouseId,
        CancellationToken cancellationToken)
    {
        var wanted = productIds.Distinct().ToArray();
        if (ProductCountError(wanted.Length) is { } wrong)
        {
            return Result.Failure<IReadOnlyList<CharacteristicStockView>>(wrong);
        }

        var scope = await dataScope.GetAsync(cancellationToken);
        if (warehouseId is { } named && !scope.Allows(named))
        {
            return Result.Failure<IReadOnlyList<CharacteristicStockView>>(InventoryScope.OutOfScope);
        }

        if (tenant.Current is not { } tenantId)
        {
            return Result.Success<IReadOnlyList<CharacteristicStockView>>([]);
        }

        var newState = StockStateId.BuiltInNew(tenantId);
        var parts = db.BalanceParts.AsNoTracking().Where(part =>
            wanted.Contains(part.ProductId) && part.StateId == newState && part.CharacteristicId != null && part.Quantity != 0);
        if (warehouseId is { } warehouse)
        {
            parts = parts.Where(part => part.WarehouseId == new WarehouseId(warehouse));
        }
        else if (scope.IsRestricted)
        {
            var own = scope.Warehouses();
            parts = parts.Where(part => own.Contains(part.WarehouseId));
        }

        var rows = await parts
            .Select(part => new { part.ProductId, part.WarehouseId, part.CharacteristicId, part.Quantity })
            .ToListAsync(cancellationToken);
        var values = await characteristics.GetAsync([.. rows.Select(row => row.CharacteristicId!.Value)], cancellationToken);
        return Result.Success<IReadOnlyList<CharacteristicStockView>>(
        [
            .. rows
                .Where(row => values.ContainsKey(row.CharacteristicId!.Value))
                .Select(row => new CharacteristicStockView(
                    row.ProductId,
                    row.WarehouseId.Value,
                    row.CharacteristicId!.Value,
                    values[row.CharacteristicId!.Value].Value,
                    values[row.CharacteristicId!.Value].IsActive,
                    row.Quantity))
                .OrderBy(row => row.ProductId)
                .ThenBy(row => row.WarehouseId)
                .ThenBy(row => row.Characteristic, StringComparer.OrdinalIgnoreCase),
        ]);
    }

    private static Error? ProductCountError(int count) => count switch
    {
        0 => new Error("inventory.stock_products_required", "Name at least one product (productId)."),
        > StockQuantityView.MaxProducts => new Error(
            "inventory.stock_too_many_products",
            $"Ask for at most {StockQuantityView.MaxProducts} products at a time."),
        _ => null,
    };

    public async Task<Result<MovementList>> ListMovementsAsync(MovementFilter filter, CancellationToken cancellationToken)
    {
        var take = Math.Clamp(filter.Limit ?? 50, 1, filter.MaxLimit);
        var query = db.Movements.AsNoTracking().Seen(await dataScope.GetAsync(cancellationToken));
        if (filter.ProductId is { } product)
        {
            query = query.Where(movement => movement.ProductId == product);
        }

        if (filter.WarehouseId is { } warehouse)
        {
            query = query.Where(movement => movement.WarehouseId == new WarehouseId(warehouse));
        }

        if (filter.From is { } from)
        {
            // A movement without a stored date (before GH #53) belongs to the UTC day of occurred_at.
            var start = new DateTimeOffset(from.ToDateTime(TimeOnly.MinValue), TimeSpan.Zero);
            query = query.Where(movement => movement.MovementDate >= from
                || (movement.MovementDate == null && movement.OccurredAt >= start));
        }

        // The last representable day has no next day: it bounds nothing, so it adds no filter.
        if (filter.To is { } to && to < DateOnly.MaxValue)
        {
            var end = new DateTimeOffset(to.AddDays(1).ToDateTime(TimeOnly.MinValue), TimeSpan.Zero);
            query = query.Where(movement => movement.MovementDate <= to
                || (movement.MovementDate == null && movement.OccurredAt < end));
        }

        // One document's movements: a lookup on the unique (tenant, source key, line, warehouse) index.
        if (filter.SourceKey is { } sourceKey)
        {
            query = query.Where(movement => movement.SourceKey == sourceKey);
        }

        // Newest first: the ids are version-7 GUIDs, so the id order is the creation order, and the cursor is the last id of a page.
        if (filter.Cursor is { } before)
        {
            query = query.Where(movement => movement.Id < new StockMovementId(before));
        }

        // One row more than asked for is how "is there another page" costs nothing extra.
        var profile = await profiles.GetCurrentAsync(cancellationToken);
        var rows = await query.OrderByDescending(movement => movement.Id).Take(take + 1).ToListAsync(cancellationToken);
        var items = rows.Take(take)
            .Select(movement => new StockMovementDto(
                movement.Id.Value,
                movement.DocumentId,
                movement.LineNo,
                movement.Kind,
                movement.WarehouseId.Value,
                movement.ProductId,
                movement.Quantity,
                movement.UnitCost,
                new Money(movement.TotalCost, profile?.BaseCurrency ?? new Currency("XXX")),
                movement.OccurredAt,
                // A movement from before documents had dates belongs to the UTC day of its instant, as the filter above has it.
                movement.MovementDate ?? CompanyTime.Today(movement.OccurredAt, CompanyTime.Utc),
                movement.StateId?.Value,
                movement.CharacteristicId))
            .ToList();

        var next = rows.Count > take ? rows[take - 1].Id.Value : (Guid?)null;
        var warehouseIds = items.Select(movement => new WarehouseId(movement.WarehouseId)).Distinct().ToList();
        var names = await db.Warehouses.AsNoTracking()
            .Where(warehouse => warehouseIds.Contains(warehouse.Id))
            .ToDictionaryAsync(warehouse => warehouse.Id.Value, warehouse => warehouse.Name, cancellationToken);
        var documents = filter.Named
            ? await moveDocuments.OfMovementsAsync(
                db,
                [.. rows.Take(take).Select(row => (row.Id.Value, new StockMove(row.ProductId, row.DocumentId, row.SourceKey, row.OccurredAt)))],
                cancellationToken)
            : null;
        return Result.Success(new MovementList(items, next, names, documents));
    }

    /// <summary>
    /// What keeps one line of a count from being saved: the refusal it is by itself, the code it is listed under (finer than the refusal's
    /// where one refusal covers several faults), its field, and what is wrong and what to do. <c>Max</c> is the largest quantity a line of a
    /// too large one may hold and <c>First</c> the number of the line a part is already counted on, for a client that words the fault itself.
    /// </summary>
    private sealed record LineFault(Error Refusal, string Listed, string Field, string What, string? Max = null, int? First = null);

    /// <summary>
    /// Every line of a count is checked and every faulty one is kept (decision 174), the first fault of each. Every typed value is turned
    /// into its id (plan 58, part B); a typed value is found, or added to the product's list, and a save refused after that may leave an
    /// unused value. <c>Tracked</c> are the products kept by a value: none with the company's switch off, when no line names one and
    /// Catalog is not asked. <c>Series</c> are the values the lines name, by line.
    /// </summary>
    private async Task<(
        IReadOnlyList<CountLineInput> Lines,
        IReadOnlySet<Guid> Tracked,
        SortedDictionary<int, LineFault> Faults,
        Dictionary<int, string> Series)> CheckCountLinesAsync(
        IReadOnlyList<CountLineInput> lines,
        CancellationToken cancellationToken)
    {
        var faults = new SortedDictionary<int, LineFault>();
        var series = new Dictionary<int, string>();
        void Fault(int index, Error refusal, string listed, string field, string what) =>
            faults.TryAdd(index, new LineFault(refusal, listed, field, what));
        void Refused(int index, string code, string field, string what) =>
            Fault(index, new Error(code, what), code, field, what);
        static string At(CountLineInput line) => line.Characteristic is null ? "characteristicId" : "characteristic";

        foreach (var (index, line) in lines.Index())
        {
            if (!StockLimits.InRange(line.CountedQuantity))
            {
                var refusal = StockLimits.OutOfRange($"/lines/{index}/countedQuantity");
                faults.TryAdd(index, new LineFault(
                    refusal, "inventory.count_too_large", "countedQuantity",
                    $"the counted quantity is too large. {refusal.Message} Check what was typed.",
                    Max: StockLimits.Amount.ToString(CultureInfo.InvariantCulture)));
            }
            else if (line.CountedQuantity < 0)
            {
                // A shelf holds no less than nothing: zero is a count (the product is gone), below zero is a typing error.
                Fault(
                    index, new Error("inventory.posting_invalid", "A counted quantity is zero or more."), "inventory.count_negative",
                    "countedQuantity", "the counted quantity is below zero. Write 0 or more.");
            }
        }

        if (lines.Count > 0)
        {
            // ERPCO-312: every product a count names is a product of this company when the draft is saved, not only when posted.
            var known = await products.GetKindsAsync([.. lines.Select(line => line.ProductId).Distinct()], cancellationToken);
            foreach (var (index, line) in lines.Index())
            {
                if (!known.ContainsKey(line.ProductId))
                {
                    Refused(
                        index, "inventory.product_not_found", "productId",
                        "it was not found. Remove the line and add the product again.");
                }
            }
        }

        var naming = lines.Index()
            .Where(line => line.Item.CharacteristicId is not null || line.Item.Characteristic is not null)
            .ToList();
        foreach (var (index, line) in naming)
        {
            if (line.Characteristic is { } typed)
            {
                series[index] = typed;
            }

            if (line.CharacteristicId is not null && line.Characteristic is not null)
            {
                Fault(
                    index, new Error("inventory.posting_invalid", "Name the value by its id or by its text, not by both."),
                    "inventory.count_series_twice_named", At(line),
                    "the series is given both by its id and by its text. Send one of them.");
            }
        }

        var resolved = lines.ToList();
        IReadOnlySet<Guid> tracked = new HashSet<Guid>();
        if (!await db.Settings.AnyAsync(settings => settings.UseCharacteristics, cancellationToken))
        {
            foreach (var (index, line) in naming)
            {
                Refused(
                    index, "inventory.characteristics_off", At(line),
                    "the line names a series, but stock by series is switched off. Remove the line and add the product again, "
                    + "or ask an administrator to switch it on in the warehouse settings.");
            }
        }
        else
        {
            tracked = await characteristics.TrackedAsync([.. lines.Select(line => line.ProductId)], cancellationToken);
            var values = await characteristics.GetAsync(
                [.. naming.Where(line => line.Item.CharacteristicId is not null).Select(line => line.Item.CharacteristicId!.Value)],
                cancellationToken);
            foreach (var (index, line) in naming)
            {
                var value = line.CharacteristicId is { } id && values.TryGetValue(id, out var found) && found.ProductId == line.ProductId
                    ? found
                    : null;
                if (value is not null)
                {
                    series[index] = value.Value;
                }

                if (faults.ContainsKey(index))
                {
                    continue;
                }

                if (!tracked.Contains(line.ProductId))
                {
                    Refused(
                        index, "inventory.characteristic_not_tracked", At(line),
                        "the line names a series, but this product is not kept by series. Remove the line and add the product again.");
                }
                else if (line.CharacteristicId is not null && value is null)
                {
                    Refused(
                        index, "inventory.characteristic_not_found", At(line),
                        "the series on the line is not one of this product's. Remove the line and add the product again.");
                }
            }

            foreach (var (index, line) in naming.Where(line => line.Item.Characteristic is not null && !faults.ContainsKey(line.Index)))
            {
                var found = await characteristics.FindOrCreateAsync(line.ProductId, line.Characteristic, cancellationToken);
                if (found.IsFailure)
                {
                    Refused(
                        index, found.Error!.Code, "characteristic",
                        $"the series on the line was not accepted. {found.Error.Message} Choose another series or correct its name.");
                    continue;
                }

                resolved[index] = line with { CharacteristicId = found.Value, Characteristic = null };
            }
        }

        // A part (a product, and its value when it is kept by one) is counted on one line. Each line is measured against the stock as it
        // stands before any adjustment, so a second line for the same part would adjust it a second time and leave it below the count.
        var first = new Dictionary<(Guid, Guid?), int>();
        foreach (var (index, line) in resolved.Index())
        {
            if (line.Characteristic is not null || first.TryAdd((line.ProductId, line.CharacteristicId), index))
            {
                continue;
            }

            var (part, twice) = line.CharacteristicId is null
                ? ("product", "A product is counted on one line only.")
                : ("series", "A value is counted on one line only.");
            var counted = first[(line.ProductId, line.CharacteristicId)] + 1;
            faults.TryAdd(index, new LineFault(
                new Error("inventory.posting_invalid", twice), "inventory.count_twice", "productId",
                $"this {part} is already counted on line {counted}. Keep one line with the whole quantity and remove the other.",
                First: counted));
        }

        return (resolved, tracked, faults, series);
    }

    /// <summary>The refusal of a save: every faulty line, named with its number in what was sent and with its product.</summary>
    private async Task<Error> CountNotSavedAsync(
        IReadOnlyList<CountLineInput> lines,
        SortedDictionary<int, LineFault> faults,
        Dictionary<int, string> series,
        CancellationToken cancellationToken)
    {
        var named = await products.GetManyAsync([.. faults.Keys.Select(index => lines[index].ProductId).Distinct()], cancellationToken);
        var first = faults.Values.First().Refusal;
        return StockPostingService.CountRefusal(
            first.Code,
            "The count is not saved.",
            [
                .. faults.Select(fault => new StockPostingService.CountFault(
                    fault.Key,
                    lines[fault.Key].ProductId,
                    named.GetValueOrDefault(lines[fault.Key].ProductId),
                    series.GetValueOrDefault(fault.Key),
                    fault.Value.Listed,
                    fault.Value.Field,
                    fault.Value.What,
                    fault.Value.Max,
                    fault.Value.First)),
            ],
            fault => $"Line {fault.Line + 1}, {fault.Sentence}",
            first.Extensions);
    }

    private void AddLines(StockCount count, IReadOnlyList<CountLineInput> lines, Func<CountLineInput, decimal?> expected)
    {
        foreach (var line in lines)
        {
            db.CountLines.Add(StockCountLine.Create(
                count.TenantId, count.Id, line.ProductId, line.CountedQuantity, expected(line), line.CharacteristicId));
        }
    }

    /// <summary>
    /// A line of a product kept by a value names one. The exception is goods the books still hold without one (stock from before the
    /// product was marked): a line without a value may count those, and the post lets it count them only down.
    /// </summary>
    private static void NothingWithoutValue(
        IReadOnlyList<CountLineInput> lines,
        IReadOnlySet<Guid> tracked,
        Func<CountLineInput, decimal?> expected,
        SortedDictionary<int, LineFault> faults)
    {
        foreach (var (index, line) in lines.Index())
        {
            if (!faults.ContainsKey(index) && line.CharacteristicId is null && tracked.Contains(line.ProductId) && expected(line) == 0)
            {
                // The book quantity is not said: a count is taken without seeing it.
                const string what = "this product is kept by series and the line names none. "
                    + "Choose the series, or remove the line.";
                faults[index] = new LineFault(
                    new Error("inventory.characteristic_required", what), "inventory.characteristic_required", "characteristicId", what);
            }
        }
    }

    private Task<StockCount?> LockCountAsync(Guid id, CancellationToken cancellationToken) =>
        db.Counts
            .FromSql($"SELECT * FROM inventory.stock_counts WHERE id = {id} FOR UPDATE")
            .SingleOrDefaultAsync(cancellationToken);

    /// <summary>
    /// The book quantity of products in one warehouse now; a product with no balance row has nothing on hand. A product in
    /// <paramref name="tracked"/> is read part by part, and until it has parts all it holds is without a value.
    /// </summary>
    private async Task<CountBook> BookAsync(
        WarehouseId warehouse,
        IReadOnlyCollection<Guid> productIds,
        IReadOnlySet<Guid> tracked,
        CancellationToken cancellationToken)
    {
        var totals = await db.Balances
            .AsNoTracking()
            .Where(balance => balance.WarehouseId == warehouse && productIds.Contains(balance.ProductId))
            .ToDictionaryAsync(balance => balance.ProductId, balance => balance.Quantity, cancellationToken);
        var byValue = productIds.Where(tracked.Contains).Distinct().ToList();
        var parts = byValue.Count == 0
            ? []
            : await db.BalanceParts
                .AsNoTracking()
                .Where(part => part.WarehouseId == warehouse && byValue.Contains(part.ProductId))
                .Select(part => new { part.ProductId, part.CharacteristicId, part.Quantity })
                .ToListAsync(cancellationToken);
        var split = parts.Select(part => part.ProductId).ToHashSet();
        var values = parts
            .GroupBy(part => (part.ProductId, part.CharacteristicId))
            .ToDictionary(group => group.Key, group => group.Sum(part => part.Quantity));
        return new CountBook(totals, split, values);
    }

    private sealed record CountBook(
        Dictionary<Guid, decimal> Totals,
        HashSet<Guid> Split,
        Dictionary<(Guid Product, Guid? Characteristic), decimal> Parts)
    {
        public decimal? Of(CountLineInput line) =>
            Split.Contains(line.ProductId) ? Parts.GetValueOrDefault((line.ProductId, line.CharacteristicId))
            : line.CharacteristicId is null ? Totals.GetValueOrDefault(line.ProductId)
            : 0m;
    }

    private static WarehouseDto View(Warehouse warehouse) =>
        new(warehouse.Id.Value, warehouse.Code, warehouse.Name, warehouse.IsActive, warehouse.Version, warehouse.Kind);

    private async Task<StockCountView> ViewAsync(StockCountId id, CancellationToken cancellationToken)
    {
        var count = await db.Counts.AsNoTracking().FirstAsync(entity => entity.Id == id, cancellationToken);
        var lines = await db.CountLines
            .AsNoTracking()
            .Where(line => line.StockCountId == id)
            // The order the post refuses lines in (StockPostingService.AdjustAsync); the two change together.
            .OrderBy(line => line.ProductId)
            .ThenBy(line => line.CharacteristicId)
            // A draft does not show the book quantity it keeps: whoever counts is not told what the books say.
            .Select(line => new CountLineView(
                line.Id.Value,
                line.ProductId,
                line.CountedQuantity,
                count.IsDraft ? null : line.ExpectedQuantity,
                line.CharacteristicId))
            .ToListAsync(cancellationToken);

        return new StockCountView(
            count.Id.Value,
            count.WarehouseId.Value,
            count.IsDraft ? "draft" : "posted",
            count.DocumentId,
            count.Number,
            count.DocumentDate,
            lines,
            count.EmployeeId,
            count.EmployeeName,
            count.Version);
    }

    private async Task<bool> AllowNegativeStockAsync(CancellationToken cancellationToken)
    {
        if (tenant.Current is not { } tenantId)
        {
            return false;
        }

        return await db.Settings
            .AsNoTracking()
            .Where(settings => settings.TenantId == tenantId)
            .Select(settings => settings.AllowNegativeStock)
            .FirstOrDefaultAsync(cancellationToken);
    }

    private static Error? Problem(WarehouseInput input)
    {
        var code = input.Code?.Trim() ?? string.Empty;
        return code.Length is 0 or > 32
            ? Field("inventory.warehouse_invalid", "A warehouse code is 1 to 32 characters.", "/code")
            : NameProblem(input) ?? KindProblem(input);
    }

    private static Error? KindProblem(WarehouseInput input) =>
        input.Kind is null || WarehouseKinds.All.Contains(input.Kind, StringComparer.Ordinal)
            ? null
            : Field("inventory.warehouse_invalid", $"A warehouse's kind is {string.Join(" or ", WarehouseKinds.All)}.", "/kind");

    private static Error? NameProblem(WarehouseInput input)
    {
        var name = input.Name?.Trim() ?? string.Empty;
        return name.Length is 0 or > 200
            ? Field("inventory.warehouse_invalid", "A warehouse name is 1 to 200 characters.", "/name")
            : null;
    }

    /// <summary>
    /// The refusal of a code another warehouse has; it names that warehouse (decision 174) to who may read the warehouse list. The
    /// right to change warehouses does not include it.
    /// </summary>
    private async Task<Error> CodeTakenAsync(string code, CancellationToken cancellationToken)
    {
        db.ChangeTracker.Clear();
        var holder = await db.Warehouses.AsNoTracking()
            .Where(warehouse => warehouse.Code == code)
            .Select(warehouse => new { warehouse.Code, warehouse.Name, warehouse.IsActive })
            .FirstOrDefaultAsync(cancellationToken);

        // The holder may have been given another code since the save was refused.
        if (holder is null
            || !await AuthorizationSetup.HasPermissionAsync(access, caller, InventoryPermissions.Read, cancellationToken))
        {
            return Field("inventory.warehouse_code_taken", $"Another warehouse already has the code {code}.", "/code");
        }

        var inactive = holder.IsActive ? string.Empty : " (not active)";
        return Field("inventory.warehouse_code_taken", $"The warehouse \"{holder.Name}\"{inactive} already has the code {code}.", "/code") with
        {
            Extensions = new Dictionary<string, object?> { ["holder"] = holder },
        };
    }

    private static bool Taken(DbUpdateException exception) =>
        exception.InnerException is PostgresException
        {
            SqlState: PostgresErrorCodes.UniqueViolation,
            ConstraintName: WarehouseCodeIndex,
        };

    private static Error Field(string code, string message, string field) =>
        new(code, message, new Dictionary<string, IReadOnlyList<string>> { [field] = [message] });

    private static readonly Error TenantRequired = new("inventory.tenant_required", "Inventory is used inside a company.");
}
