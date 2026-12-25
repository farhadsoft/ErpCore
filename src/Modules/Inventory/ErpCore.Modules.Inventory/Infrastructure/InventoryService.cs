using ErpCore.Infrastructure.Idempotency;
using ErpCore.Infrastructure.Persistence;
using ErpCore.Infrastructure.Tenancy;
using ErpCore.Modules.Catalog.Contracts;
using ErpCore.Modules.Identity.Contracts;
using ErpCore.Modules.Inventory.Application;
using ErpCore.Modules.Inventory.Contracts;
using ErpCore.Modules.Inventory.Domain;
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
    IWarehouseCodes codes) : IInventoryService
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
            .Select(warehouse => new WarehouseDto(warehouse.Id.Value, warehouse.Code, warehouse.Name, warehouse.IsActive, warehouse.Version))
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

        var warehouse = Warehouse.Create(tenantId, input.Code!, input.Name!, input.IsActive, clock.UtcNow);
        db.Warehouses.Add(warehouse);

        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException exception) when (Taken(exception))
        {
            db.ChangeTracker.Clear();
            return Result.Failure<WarehouseDto>(Field(
                "inventory.warehouse_code_taken",
                $"Another warehouse already has the code {warehouse.Code}.",
                "/code"));
        }

        return Result.Success(View(warehouse));
    }

    /// <summary>Nobody typed a code, so the company's rule gives it. The day is read first: the counter is locked until the commit.</summary>
    private async Task<Result<WarehouseDto>> CreateWithNextCodeAsync(TenantId tenantId, WarehouseInput input, CancellationToken cancellationToken)
    {
        if (NameProblem(input) is { } invalid)
        {
            return Result.Failure<WarehouseDto>(invalid);
        }

        var day = await profiles.TodayAsync(clock, cancellationToken);
        var saved = await db.AddWithGeneratedCodeAsync(
            (transaction, token) => codes.AssignAsync(day, transaction, token),
            code => Result.Success(Warehouse.Create(tenantId, code, input.Name!, input.IsActive, clock.UtcNow)),
            Taken,
            cancellationToken);
        return saved.IsSuccess ? Result.Success(View(saved.Value)) : Result.Failure<WarehouseDto>(saved.Error!);
    }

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

        warehouse.Update(input.Code!, input.Name!, input.IsActive, clock.UtcNow);
        try
        {
            await db.SaveChangesAsync(cancellationToken);
            if (transaction is not null)
            {
                await transaction.CommitAsync(cancellationToken);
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
            db.ChangeTracker.Clear();
            return Result.Failure<WarehouseDto>(Field(
                "inventory.warehouse_code_taken",
                $"Another warehouse already has the code {warehouse.Code}.",
                "/code"));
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

    public async Task<Result<InventorySettingsDto>> GetSettingsAsync(CancellationToken cancellationToken) =>
        Result.Success(new InventorySettingsDto(await AllowNegativeStockAsync(cancellationToken)));

    public async Task<Result<InventorySettingsDto>> SetSettingsAsync(
        InventorySettingsInput input,
        CancellationToken cancellationToken)
    {
        if (tenant.Current is not { } tenantId)
        {
            return Result.Failure<InventorySettingsDto>(TenantRequired);
        }

        var settings = await db.Settings.FirstOrDefaultAsync(entity => entity.TenantId == tenantId, cancellationToken);
        if (settings is null)
        {
            settings = InventorySettings.Create(tenantId, input.AllowNegativeStock);
            db.Settings.Add(settings);
        }
        else
        {
            settings.Set(input.AllowNegativeStock);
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
        return Result.Success(new InventorySettingsDto(settings.AllowNegativeStock));
    }

    public async Task<Result<StockCountView>> CreateCountAsync(CountInput input, CancellationToken cancellationToken)
    {
        if (tenant.Current is not { } tenantId)
        {
            return Result.Failure<StockCountView>(TenantRequired);
        }

        var warehouse = new WarehouseId(input.WarehouseId);
        if (!await db.Warehouses.AnyAsync(entity => entity.Id == warehouse && entity.IsActive, cancellationToken))
        {
            return Result.Failure<StockCountView>(new Error(
                "inventory.warehouse_not_found",
                $"No active warehouse has the id {input.WarehouseId}."));
        }

        if ((InvalidLines(input.Lines) ?? await UnknownProductAsync(input.Lines, cancellationToken)) is { } invalid)
        {
            return Result.Failure<StockCountView>(invalid);
        }

        // The draft and the answer to a keyed request commit together: a retry after a lost response replays this draft.
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        var count = StockCount.Create(tenantId, warehouse, clock.UtcNow);
        db.Counts.Add(count);
        var book = await BookAsync(warehouse, [.. (input.Lines ?? []).Select(line => line.ProductId)], cancellationToken);
        AddLines(count, input.Lines, line => book.GetValueOrDefault(line.ProductId));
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
        // The row lock a posting takes too: the draft check, the version check and the write are one step, so a save cannot
        // replace the lines of a count that is being posted, and of two saves of one version only the first is taken.
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        var count = await LockCountAsync(id, cancellationToken);
        if (count is null)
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

        if ((InvalidLines(lines) ?? await UnknownProductAsync(lines, cancellationToken)) is { } invalid)
        {
            return Result.Failure<StockCountView>(invalid);
        }

        var existing = await db.CountLines.Where(line => line.StockCountId == count.Id).ToListAsync(cancellationToken);
        // A product already on the draft keeps the book quantity it was first typed against, whatever number is typed now; a line
        // that kept none keeps none. Only a new line, or one counted again, reads the balance (decision 121).
        var kept = existing.DistinctBy(line => line.ProductId).ToDictionary(line => line.ProductId, line => line.ExpectedQuantity);
        bool ReadsBook(CountLineInput line) => line.Recounted || !kept.ContainsKey(line.ProductId);
        var book = await BookAsync(count.WarehouseId, [.. lines.Where(ReadsBook).Select(line => line.ProductId)], cancellationToken);

        db.CountLines.RemoveRange(existing);
        AddLines(count, lines, line => ReadsBook(line) ? book.GetValueOrDefault(line.ProductId) : kept[line.ProductId]);
        count.Touch();
        await db.SaveChangesAsync(cancellationToken);
        var view = await ViewAsync(count.Id, cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return Result.Success(view);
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

        var query = db.Counts.AsNoTracking();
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
            var started = await db.Counts.AsNoTracking()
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
        return await db.Counts.AsNoTracking().AnyAsync(count => count.Id == countId, cancellationToken)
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

        // The row lock serialises two postings of one count: the second waits here, then reads the status the first one wrote, so
        // its adjustments never start. The draft check therefore lives inside the transaction, not before it. The company row is locked
        // before the count's: a closing waits for this count, or this count sees its date.
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        var closing = await closingDate.LockAsync(transaction.GetDbTransaction(), cancellationToken);

        var count = await LockCountAsync(id, cancellationToken);
        if (count is null)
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

        return Result.Success(await ViewAsync(count.Id, cancellationToken));
    }

    public async Task<Result<IReadOnlyList<StockQuantityView>>> StockQuantitiesAsync(
        IReadOnlyCollection<Guid> productIds,
        Guid? warehouseId,
        CancellationToken cancellationToken)
    {
        var wanted = productIds.Distinct().ToArray();
        if (wanted.Length == 0)
        {
            return Result.Failure<IReadOnlyList<StockQuantityView>>(new Error(
                "inventory.stock_products_required",
                "Name at least one product (productId)."));
        }

        if (wanted.Length > StockQuantityView.MaxProducts)
        {
            return Result.Failure<IReadOnlyList<StockQuantityView>>(new Error(
                "inventory.stock_too_many_products",
                $"Ask for at most {StockQuantityView.MaxProducts} products at a time."));
        }

        var balances = db.Balances.AsNoTracking().Where(balance => wanted.Contains(balance.ProductId) && balance.Quantity != 0);
        if (warehouseId is { } warehouse)
        {
            balances = balances.Where(balance => balance.WarehouseId == new WarehouseId(warehouse));
        }

        var rows = await balances
            .OrderBy(balance => balance.ProductId)
            .ThenBy(balance => balance.WarehouseId)
            .Select(balance => new StockQuantityView(balance.ProductId, balance.WarehouseId.Value, balance.Quantity))
            .ToListAsync(cancellationToken);
        return Result.Success<IReadOnlyList<StockQuantityView>>(rows);
    }

    public async Task<Result<MovementList>> ListMovementsAsync(MovementFilter filter, CancellationToken cancellationToken)
    {
        var take = Math.Clamp(filter.Limit ?? 50, 1, filter.MaxLimit);
        var query = db.Movements.AsNoTracking();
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
                movement.StateId?.Value))
            .ToList();

        var next = rows.Count > take ? rows[take - 1].Id.Value : (Guid?)null;
        var warehouseIds = items.Select(movement => new WarehouseId(movement.WarehouseId)).Distinct().ToList();
        var names = await db.Warehouses.AsNoTracking()
            .Where(warehouse => warehouseIds.Contains(warehouse.Id))
            .ToDictionaryAsync(warehouse => warehouse.Id.Value, warehouse => warehouse.Name, cancellationToken);
        return Result.Success(new MovementList(items, next, names));
    }

    /// <summary>The first line a count may not hold: a negative counted quantity, then a product counted twice.</summary>
    private static Error? InvalidLines(IReadOnlyList<CountLineInput>? lines) =>
        Unbounded(lines) ?? NegativeCount(lines) ?? DuplicateProduct(lines);

    /// <summary>A count holds what its columns hold, and no more lines than a posting.</summary>
    private static Error? Unbounded(IReadOnlyList<CountLineInput>? lines)
    {
        if (lines is { Count: > StockLimits.Lines })
        {
            return StockLimits.TooManyLines();
        }

        foreach (var (index, line) in (lines ?? []).Index())
        {
            if (!StockLimits.InRange(line.CountedQuantity))
            {
                return StockLimits.OutOfRange($"/lines/{index}/countedQuantity");
            }
        }

        return null;
    }

    /// <summary>
    /// A shelf holds no less than nothing. Zero is a count (the product is gone); below zero is a typing error, and refusing it here names
    /// the field instead of leaving it to a stock refusal at posting.
    /// </summary>
    private static Error? NegativeCount(IReadOnlyList<CountLineInput>? lines)
    {
        foreach (var (index, line) in (lines ?? []).Index())
        {
            if (line.CountedQuantity < 0)
            {
                return Field(
                    "inventory.posting_invalid",
                    "A counted quantity is zero or more.",
                    $"/lines/{index}/countedQuantity");
            }
        }

        return null;
    }

    /// <summary>
    /// A product is counted on one line. Each line is measured against the balance as it stands before any adjustment, so a second line
    /// for the same product would adjust it a second time and leave the stock below the count.
    /// </summary>
    private static Error? DuplicateProduct(IReadOnlyList<CountLineInput>? lines)
    {
        var seen = new HashSet<Guid>();
        foreach (var (index, line) in (lines ?? []).Index())
        {
            if (!seen.Add(line.ProductId))
            {
                return Field("inventory.posting_invalid", "A product is counted on one line only.", $"/lines/{index}/productId");
            }
        }

        return null;
    }

    /// <summary>ERPCO-312: every product a count names is a product of this company when the draft is saved, not only when posted.</summary>
    private async Task<Error?> UnknownProductAsync(IReadOnlyList<CountLineInput>? lines, CancellationToken cancellationToken)
    {
        if (lines is not { Count: > 0 })
        {
            return null;
        }

        var known = await products.GetKindsAsync([.. lines.Select(line => line.ProductId).Distinct()], cancellationToken);
        foreach (var (index, line) in lines.Index())
        {
            if (!known.ContainsKey(line.ProductId))
            {
                return Field("inventory.product_not_found", "The product is not a product of this company.", $"/lines/{index}/productId");
            }
        }

        return null;
    }

    private void AddLines(StockCount count, IReadOnlyList<CountLineInput>? lines, Func<CountLineInput, decimal?> expected)
    {
        foreach (var line in lines ?? [])
        {
            db.CountLines.Add(StockCountLine.Create(count.TenantId, count.Id, line.ProductId, line.CountedQuantity, expected(line)));
        }
    }

    private Task<StockCount?> LockCountAsync(Guid id, CancellationToken cancellationToken) =>
        db.Counts
            .FromSql($"SELECT * FROM inventory.stock_counts WHERE id = {id} FOR UPDATE")
            .SingleOrDefaultAsync(cancellationToken);

    /// <summary>The book quantity of products in one warehouse now; a product with no balance row has nothing on hand.</summary>
    private async Task<Dictionary<Guid, decimal>> BookAsync(
        WarehouseId warehouse,
        IReadOnlyCollection<Guid> productIds,
        CancellationToken cancellationToken) =>
        await db.Balances
            .AsNoTracking()
            .Where(balance => balance.WarehouseId == warehouse && productIds.Contains(balance.ProductId))
            .ToDictionaryAsync(balance => balance.ProductId, balance => balance.Quantity, cancellationToken);

    private static WarehouseDto View(Warehouse warehouse) =>
        new(warehouse.Id.Value, warehouse.Code, warehouse.Name, warehouse.IsActive, warehouse.Version);

    private async Task<StockCountView> ViewAsync(StockCountId id, CancellationToken cancellationToken)
    {
        var count = await db.Counts.AsNoTracking().FirstAsync(entity => entity.Id == id, cancellationToken);
        var lines = await db.CountLines
            .AsNoTracking()
            .Where(line => line.StockCountId == id)
            .OrderBy(line => line.ProductId)
            // A draft does not show the book quantity it keeps: whoever counts is not told what the books say.
            .Select(line => new CountLineView(
                line.Id.Value,
                line.ProductId,
                line.CountedQuantity,
                count.IsDraft ? null : line.ExpectedQuantity))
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
            : NameProblem(input);
    }

    private static Error? NameProblem(WarehouseInput input)
    {
        var name = input.Name?.Trim() ?? string.Empty;
        return name.Length is 0 or > 200
            ? Field("inventory.warehouse_invalid", "A warehouse name is 1 to 200 characters.", "/name")
            : null;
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
