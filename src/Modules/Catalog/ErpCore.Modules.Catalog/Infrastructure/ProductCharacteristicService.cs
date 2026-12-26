using ErpCore.Infrastructure.Tenancy;
using ErpCore.Modules.Catalog.Application;
using ErpCore.Modules.Catalog.Contracts;
using ErpCore.Modules.Catalog.Domain;
using ErpCore.SharedKernel;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace ErpCore.Modules.Catalog.Infrastructure;

/// <summary>
/// The values of products' characteristics. Every read goes through the context, under row-level security: a foreign key check alone
/// would accept another company's product.
/// </summary>
internal sealed class ProductCharacteristicService(
    CatalogDbContext db,
    ITenantContext tenant,
    IClock clock,
    IEnumerable<ICharacteristicStockQuery> stock,
    IEnumerable<ICharacteristicOrderQuery> orders,
    ICharacteristicSwitchQuery companySwitch)
    : IProductCharacteristicService, IProductCharacteristics
{
    private const string ValueIndex = "ux_product_characteristics_product_value";

    /// <summary>How many values or orders a refusal names; the rest show once these are dealt with.</summary>
    private const int NamedInRefusal = 10;

    private static readonly Error TenantRequired = new("catalog.tenant_required", "A product's values are kept inside a company.");

    private static readonly Error ProductNotFound = new("catalog.not_found", "No product has that id.");

    private static readonly Error NotFound = new("catalog.characteristic_not_found", "This product has no value with that id.");

    private static readonly Error NotTracked = new(
        "catalog.characteristics_not_tracked",
        "This product does not track a characteristic.");

    private static readonly Error Stale = new(
        "catalog.characteristic_stale",
        "The value changed since it was read; reload it and try again.");

    private static readonly Error InStock = new(
        "catalog.characteristic_in_stock",
        "This value is still in stock or on the way, so it stays active.");

    public async Task<Result<CharacteristicTrackingView>> GetTrackingAsync(Guid productId, CancellationToken cancellationToken)
    {
        var id = new ProductId(productId);
        var tracked = await db.Products
            .Where(product => product.Id == id)
            .Select(product => (bool?)product.HasCharacteristics)
            .FirstOrDefaultAsync(cancellationToken);
        return tracked is { } marked
            ? Result.Success(new CharacteristicTrackingView(marked, await companySwitch.IsOnAsync(cancellationToken)))
            : Result.Failure<CharacteristicTrackingView>(ProductNotFound);
    }

    public async Task<Result<CharacteristicTrackingView>> SetTrackingAsync(
        Guid productId,
        CharacteristicTrackingInput input,
        CancellationToken cancellationToken)
    {
        var id = new ProductId(productId);
        var product = await db.Products.FirstOrDefaultAsync(entity => entity.Id == id, cancellationToken);
        if (product is null)
        {
            return Result.Failure<CharacteristicTrackingView>(ProductNotFound);
        }

        // A missing flag must not silently mean "no".
        if (input.IsTracked is not { } tracked)
        {
            const string Message = "Say whether the product is kept by its characteristic.";
            return Result.Failure<CharacteristicTrackingView>(new Error(
                "catalog.characteristic_invalid",
                Message,
                new Dictionary<string, IReadOnlyList<string>> { ["/isTracked"] = [Message] }));
        }

        var switchedOn = await companySwitch.IsOnAsync(cancellationToken);
        var changed = product.SetCharacteristicTracking(tracked, clock.UtcNow, tenant.UserId);
        if (changed.IsFailure)
        {
            return Result.Failure<CharacteristicTrackingView>(changed.Error!);
        }

        if (!changed.Value)
        {
            return Result.Success(new CharacteristicTrackingView(tracked, switchedOn));
        }

        if (tracked && !switchedOn)
        {
            return Result.Failure<CharacteristicTrackingView>(new Error(
                "inventory.characteristics_off", "Characteristics are not switched on for this company."));
        }

        // Waits for the postings under way and holds back new ones, so the check below still holds when the mark is saved.
        if (tenant.Current is not { } tenantId)
        {
            return Result.Failure<CharacteristicTrackingView>(TenantRequired);
        }

        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        await CharacteristicMarkLock.HoldAsync(db, tenantId, cancellationToken);

        if (!tracked && await UntrackRefusalAsync(id, cancellationToken) is { } refused)
        {
            return Result.Failure<CharacteristicTrackingView>(refused);
        }

        try
        {
            await db.SaveChangesAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);
        }
        catch (DbUpdateConcurrencyException)
        {
            db.ChangeTracker.Clear();
            return Result.Failure<CharacteristicTrackingView>(new Error(
                "catalog.write_contended",
                "Another change to this product happened at the same time; try again."));
        }

        return Result.Success(new CharacteristicTrackingView(tracked, switchedOn));
    }

    /// <summary>
    /// Why the mark stays: stock under one of the product's values would be out of reach, and an order that names one could not be
    /// finished.
    /// </summary>
    private async Task<Error?> UntrackRefusalAsync(ProductId id, CancellationToken cancellationToken)
    {
        var values = await db.ProductCharacteristics.AsNoTracking()
            .Where(value => value.ProductId == id)
            .OrderBy(value => value.NormalizedValue)
            .Select(value => new { value.Id, value.Value })
            .ToListAsync(cancellationToken);
        var ids = values.ConvertAll(value => value.Id.Value);
        var held = new HashSet<Guid>();
        foreach (var holder in stock)
        {
            held.UnionWith(await holder.HeldAsync(ids, cancellationToken));
        }

        if (held.Count > 0)
        {
            string[] series = [.. values.Where(value => held.Contains(value.Id.Value)).Take(NamedInRefusal).Select(value => value.Value)];
            return new Error(
                "catalog.tracking_in_stock",
                $"There is stock under these values: {string.Join(", ", series)}. It has to be zero first.",
                Extensions: new Dictionary<string, object?> { ["values"] = series });
        }

        foreach (var holder in orders)
        {
            // All of them: a caller without sales rights is told how many there are.
            if (await holder.NamingAsync(id.Value, int.MaxValue, cancellationToken) is { Count: > 0 } all)
            {
                var numbers = all.Take(NamedInRefusal).ToList();
                return new Error(
                    "catalog.tracking_on_orders",
                    $"Unfinished orders name a value of this product: {string.Join(", ", numbers)}. Finish or change them first.",
                    Extensions: new Dictionary<string, object?> { ["orders"] = numbers, ["orderCount"] = all.Count });
            }
        }

        return null;
    }

    public async Task<Result<IReadOnlyList<ProductCharacteristicView>>> ListAsync(Guid productId, CancellationToken cancellationToken)
    {
        var id = new ProductId(productId);
        if (!await db.Products.AnyAsync(product => product.Id == id, cancellationToken))
        {
            return Result.Failure<IReadOnlyList<ProductCharacteristicView>>(ProductNotFound);
        }

        var values = await db.ProductCharacteristics
            .AsNoTracking()
            .Where(value => value.ProductId == id)
            .OrderBy(value => value.NormalizedValue)
            .ToListAsync(cancellationToken);
        return Result.Success<IReadOnlyList<ProductCharacteristicView>>([.. values.Select(View)]);
    }

    public async Task<Result<ProductCharacteristicView>> CreateAsync(
        Guid productId,
        ProductCharacteristicInput input,
        CancellationToken cancellationToken)
    {
        if (tenant.Current is not { } tenantId)
        {
            return Result.Failure<ProductCharacteristicView>(TenantRequired);
        }

        var id = new ProductId(productId);
        if (await TrackedProblemAsync(id, cancellationToken) is { } problem)
        {
            return Result.Failure<ProductCharacteristicView>(problem);
        }

        var cleaned = ProductCharacteristic.Clean(input.Value);
        if (cleaned.IsFailure)
        {
            return Result.Failure<ProductCharacteristicView>(cleaned.Error!);
        }

        var created = ProductCharacteristic.Create(tenantId, id, cleaned.Value, clock.UtcNow);
        return await TryAddAsync(created, cancellationToken)
            ? Result.Success(View(created))
            : Result.Failure<ProductCharacteristicView>(Taken(cleaned.Value));
    }

    public async Task<Result<ProductCharacteristicView>> UpdateAsync(
        Guid productId,
        Guid id,
        ProductCharacteristicChange input,
        CancellationToken cancellationToken)
    {
        var product = new ProductId(productId);
        var valueId = new ProductCharacteristicId(id);
        var value = await db.ProductCharacteristics
            .FirstOrDefaultAsync(entity => entity.Id == valueId && entity.ProductId == product, cancellationToken);
        if (value is null)
        {
            return Result.Failure<ProductCharacteristicView>(NotFound);
        }

        var cleaned = ProductCharacteristic.Clean(input.Value);
        if (cleaned.IsFailure)
        {
            return Result.Failure<ProductCharacteristicView>(cleaned.Error!);
        }

        // A missing flag must not silently mean "no": an old or mistyped body would deactivate a value.
        if (input.IsActive is not { } isActive)
        {
            const string Message = "Say whether the value is active.";
            return Result.Failure<ProductCharacteristicView>(new Error(
                "catalog.characteristic_invalid",
                Message,
                new Dictionary<string, IReadOnlyList<string>> { ["/isActive"] = [Message] }));
        }

        // An old card must not rename a value, or switch a deactivated one back on. A missing version is 0, so it is stale too.
        if (value.Version != input.Version)
        {
            return Result.Failure<ProductCharacteristicView>(Stale);
        }

        // Deactivating waits for the postings under way and holds back new ones, so no goods arrive under the value after the check.
        var deactivates = value.IsActive && !isActive;
        if (deactivates && tenant.Current is null)
        {
            return Result.Failure<ProductCharacteristicView>(TenantRequired);
        }

        await using var transaction = deactivates ? await db.Database.BeginTransactionAsync(cancellationToken) : null;
        if (deactivates)
        {
            await CharacteristicMarkLock.HoldAsync(db, tenant.Current!.Value, cancellationToken);
            foreach (var holder in stock)
            {
                if ((await holder.HeldAsync([id], cancellationToken)).Count > 0)
                {
                    return Result.Failure<ProductCharacteristicView>(InStock);
                }
            }
        }

        value.Update(cleaned.Value, isActive, clock.UtcNow);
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
            // Another update committed after this one read the value, so its version no longer matches.
            db.ChangeTracker.Clear();
            return Result.Failure<ProductCharacteristicView>(Stale);
        }
        catch (DbUpdateException exception) when (ValueTaken(exception))
        {
            db.ChangeTracker.Clear();
            return Result.Failure<ProductCharacteristicView>(Taken(cleaned.Value));
        }

        return Result.Success(View(value));
    }

    public async Task<Result<Guid>> FindOrCreateAsync(Guid productId, string? text, CancellationToken cancellationToken)
    {
        if (tenant.Current is not { } tenantId)
        {
            return Result.Failure<Guid>(TenantRequired);
        }

        var id = new ProductId(productId);
        if (await TrackedProblemAsync(id, cancellationToken) is { } problem)
        {
            return Result.Failure<Guid>(problem);
        }

        var cleaned = ProductCharacteristic.Clean(text);
        if (cleaned.IsFailure)
        {
            return Result.Failure<Guid>(cleaned.Error!);
        }

        var key = ProductCharacteristic.Key(cleaned.Value);
        if (await FindAsync(id, key, cancellationToken) is { } existing)
        {
            return Found(existing);
        }

        var created = ProductCharacteristic.Create(tenantId, id, cleaned.Value, clock.UtcNow);
        if (await TryAddAsync(created, cancellationToken))
        {
            return Result.Success(created.Id.Value);
        }

        // Another save created the same value after the read above. It is there now, unless a third request already renamed it.
        return await FindAsync(id, key, cancellationToken) is { } winner
            ? Found(winner)
            : Result.Failure<Guid>(Stale);
    }

    public async Task<IReadOnlySet<Guid>> TrackedAsync(IReadOnlyCollection<Guid> productIds, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(productIds);
        var wanted = productIds.Distinct().Select(id => new ProductId(id)).ToArray();
        var found = await db.Products
            .Where(product => wanted.Contains(product.Id) && product.HasCharacteristics)
            .Select(product => product.Id)
            .ToListAsync(cancellationToken);
        return found.Select(id => id.Value).ToHashSet();
    }

    public async Task<IReadOnlyDictionary<Guid, CharacteristicValue>> GetAsync(
        IReadOnlyCollection<Guid> ids,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(ids);
        if (ids.Count == 0)
        {
            return new Dictionary<Guid, CharacteristicValue>();
        }

        var wanted = ids.Distinct().Select(id => new ProductCharacteristicId(id)).ToArray();
        var found = await db.ProductCharacteristics.AsNoTracking()
            .Where(value => wanted.Contains(value.Id))
            .ToListAsync(cancellationToken);
        return found.ToDictionary(
            value => value.Id.Value,
            value => new CharacteristicValue(value.ProductId.Value, value.Value, value.IsActive));
    }

    public async Task<IReadOnlyList<Result<CharacteristicMatch>>> MatchAsync(
        IReadOnlyList<(Guid ProductId, string? Text)> asked,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(asked);
        if (asked.Count == 0)
        {
            return [];
        }

        var products = asked.Select(question => question.ProductId).Distinct().Select(id => new ProductId(id)).ToArray();
        var values = await db.ProductCharacteristics.AsNoTracking()
            .Where(value => products.Contains(value.ProductId))
            .ToListAsync(cancellationToken);
        var known = values.ToDictionary(value => (value.ProductId.Value, value.NormalizedValue));
        return [.. asked.Select(question => Match(question.ProductId, question.Text))];

        Result<CharacteristicMatch> Match(Guid product, string? text)
        {
            var cleaned = ProductCharacteristic.Clean(text);
            if (cleaned.IsFailure)
            {
                return Result.Failure<CharacteristicMatch>(cleaned.Error!);
            }

            var key = ProductCharacteristic.Key(cleaned.Value);
            if (!known.TryGetValue((product, key), out var value))
            {
                return Result.Success(new CharacteristicMatch(null, cleaned.Value, key));
            }

            var found = Found(value);
            return found.IsSuccess
                ? Result.Success(new CharacteristicMatch(found.Value, value.Value, key))
                : Result.Failure<CharacteristicMatch>(found.Error!);
        }
    }

    private async Task<Error?> TrackedProblemAsync(ProductId id, CancellationToken cancellationToken) =>
        await db.Products
            .Where(product => product.Id == id)
            .Select(product => (bool?)product.HasCharacteristics)
            .FirstOrDefaultAsync(cancellationToken) switch
        {
            null => ProductNotFound,
            false => NotTracked,
            true => null,
        };

    private Task<ProductCharacteristic?> FindAsync(ProductId product, string key, CancellationToken cancellationToken) =>
        db.ProductCharacteristics
            .AsNoTracking()
            .FirstOrDefaultAsync(value => value.ProductId == product && value.NormalizedValue == key, cancellationToken);

    /// <summary>False when the product already has the value; the refused entry leaves the context as it was.</summary>
    private async Task<bool> TryAddAsync(ProductCharacteristic value, CancellationToken cancellationToken)
    {
        db.ProductCharacteristics.Add(value);
        try
        {
            await db.SaveChangesAsync(cancellationToken);
            return true;
        }
        catch (DbUpdateException exception) when (ValueTaken(exception))
        {
            db.Entry(value).State = EntityState.Detached;
            return false;
        }
    }

    private static Result<Guid> Found(ProductCharacteristic value)
    {
        if (value.IsActive)
        {
            return Result.Success(value.Id.Value);
        }

        var message = $"The value {value.Value} is deactivated; reactivate it on the product card.";
        return Result.Failure<Guid>(new Error(
            "catalog.characteristic_inactive",
            message,
            new Dictionary<string, IReadOnlyList<string>> { ["/value"] = [message] }));
    }

    private static Error Taken(string value)
    {
        var message = $"This product already has the value {value}.";
        return new Error(
            "catalog.characteristic_value_taken",
            message,
            new Dictionary<string, IReadOnlyList<string>> { ["/value"] = [message] });
    }

    private static bool ValueTaken(DbUpdateException exception) =>
        exception.InnerException is PostgresException
        {
            SqlState: PostgresErrorCodes.UniqueViolation,
            ConstraintName: ValueIndex,
        };

    private static ProductCharacteristicView View(ProductCharacteristic value) => new(value.Id.Value, value.Value, value.IsActive, value.Version);
}
