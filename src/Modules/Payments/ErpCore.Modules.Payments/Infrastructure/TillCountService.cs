using ErpCore.Infrastructure.Authorization;
using ErpCore.Infrastructure.Idempotency;
using ErpCore.Infrastructure.Tenancy;
using ErpCore.Modules.Identity.Contracts;
using ErpCore.Modules.Payments.Application;
using ErpCore.Modules.Payments.Contracts;
using ErpCore.Modules.Payments.Domain;
using ErpCore.SharedKernel;
using Microsoft.EntityFrameworkCore;

namespace ErpCore.Modules.Payments.Infrastructure;

/// <summary>
/// Writes the counts of the tills (decision 208). A count takes neither the closing date lock nor the till's: it moves no money, and the
/// one statement that sums the till sees either all of another command or nothing of it.
/// </summary>
internal sealed class TillCountService(
    PaymentsDbContext db,
    ITenantContext tenant,
    TenantContext caller,
    IClock clock,
    ITenantProfileQuery profiles,
    TillReader tills,
    IDataScope dataScope,
    ITenantAccessResolver access,
    IIdempotencyRecorder idempotency) : ITillCountService
{
    private static readonly Error NotFound = new("payments.count_not_found", "This count was not found.");

    public async Task<Result<TillCountView>> CountAsync(Guid? warehouseId, string? counted, CancellationToken cancellationToken)
    {
        if (tenant.Current is not { } tenantId || await profiles.GetCurrentAsync(cancellationToken) is not { } profile)
        {
            return Result.Failure<TillCountView>(PaymentsService.TenantRequired);
        }

        if (tenant.UserId is not { } actor)
        {
            return Result.Failure<TillCountView>(PaymentsService.ActorRequired);
        }

        var till = await TillAsync(warehouseId, cancellationToken);
        if (till.IsFailure)
        {
            return Result.Failure<TillCountView>(till.Error!);
        }

        (Guid Id, string Name)? shop = till.Value is { } id ? (id, await tills.NameAsync(id, cancellationToken)) : null;
        if (AmountRefusal(counted, shop?.Name, out var amount) is { } refused)
        {
            return Result.Failure<TillCountView>(refused);
        }

        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        var expected = await db.TillBalanceAsync(shop?.Id, cancellationToken);
        var now = clock.UtcNow;
        var count = TillCount.Record(
            tenantId, shop, CompanyTime.Today(now, profile.TimeZone), amount, expected, profile.BaseCurrency, now, actor);
        db.TillCounts.Add(count);
        var view = View(count, reason: null, actor);
        await idempotency.RecordAsync(db, view);
        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return Result.Success(view);
    }

    public async Task<Result<TillCountView>> GiveReasonAsync(Guid id, string? reason, CancellationToken cancellationToken)
    {
        if (tenant.Current is null)
        {
            return Result.Failure<TillCountView>(PaymentsService.TenantRequired);
        }

        if (tenant.UserId is not { } actor)
        {
            return Result.Failure<TillCountView>(PaymentsService.ActorRequired);
        }

        // The count never changes, so what is read here is still true under the lock.
        var countId = new TillCountId(id);
        if (await db.TillCounts.AsNoTracking().SingleOrDefaultAsync(row => row.Id == countId, cancellationToken) is not { } count)
        {
            return Result.Failure<TillCountView>(NotFound);
        }

        var scope = await dataScope.GetAsync(cancellationToken);
        if (scope.IsRestricted && !(count.WarehouseId is { } shop && scope.Allows(shop)))
        {
            return Result.Failure<TillCountView>(PaymentsService.OutOfScope);
        }

        if (count.CreatedBy != actor)
        {
            return Result.Failure<TillCountView>(OfCount(count, "payments.count_not_yours", counted =>
                $"Only the person who counted {counted} gives the reason. Ask them, or count the till again."));
        }

        if (count.Difference == 0m)
        {
            return Result.Failure<TillCountView>(OfCount(count, "payments.count_matches", counted =>
                $"The count of {counted} agrees with the program, so there is nothing to explain."));
        }

        if (PaymentsService.Reason(reason) is not { } why)
        {
            return Result.Failure<TillCountView>(PaymentsService.ReasonInvalid with
            {
                Fields = new Dictionary<string, IReadOnlyList<string>> { ["/reason"] = [PaymentsService.ReasonInvalid.Message] },
            });
        }

        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);

        // The runtime role may not lock an append-only row, so two reasons at once wait for each other here.
        await db.Database.ExecuteSqlAsync($"SELECT pg_advisory_xact_lock(hashtext({"payments.till_count:" + id}))", cancellationToken);
        if (await db.TillCountReasons.AnyAsync(row => row.CountId == countId, cancellationToken))
        {
            return Result.Failure<TillCountView>(OfCount(count, "payments.count_reason_exists", counted =>
                $"The count of {counted} already has a reason, and it does not change. If the cash is different now, count the till again."));
        }

        db.TillCountReasons.Add(TillCountReason.Give(count, why, clock.UtcNow, actor));
        var view = View(count, why, actor);
        await idempotency.RecordAsync(db, view);
        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return Result.Success(view);
    }

    public async Task<Result<TillCountPage>> ListAsync(
        Guid? warehouseId, int size, PaymentCursor? after, CancellationToken cancellationToken)
    {
        if (tenant.Current is null)
        {
            return Result.Failure<TillCountPage>(PaymentsService.TenantRequired);
        }

        if (tenant.UserId is not { } reader)
        {
            return Result.Failure<TillCountPage>(PaymentsService.ActorRequired);
        }

        var counts = db.TillCounts.AsNoTracking();
        var scope = await dataScope.GetAsync(cancellationToken);
        if (warehouseId is { } named)
        {
            if (scope.IsRestricted && !scope.Allows(named))
            {
                return Result.Failure<TillCountPage>(PaymentsService.OutOfScope);
            }

            if (!await ExistsAsync(named, cancellationToken))
            {
                return Result.Failure<TillCountPage>(TillService.TillUnknown);
            }

            counts = counts.Where(row => row.WarehouseId == named);
        }

        // Whoever may see the cash of a till sees every count of it: a member limited to the shop, and whoever may see money paid out.
        // Anyone else sees what they counted themselves.
        if (scope.IsRestricted)
        {
            var own = scope.WarehouseIds.Select(shop => (Guid?)shop).ToList();
            counts = counts.Where(row => own.Contains(row.WarehouseId));
        }
        else if (!await AuthorizationSetup.HasPermissionAsync(access, caller, PaymentsPermissions.Out, cancellationToken))
        {
            counts = counts.Where(row => row.CreatedBy == reader);
        }

        // As in the list of payments: one row more than the page proves there is another one, and rows of the same moment
        // are told apart by their id here.
        var found = new List<TillCount>();
        if (after is not null)
        {
            found = [.. (await counts.Where(row => row.Date == after.Date && row.CreatedAt == after.CreatedAt).ToListAsync(cancellationToken))
                .Where(row => row.Id.Value.CompareTo(after.Id) < 0)
                .OrderByDescending(row => row.Id.Value)
                .Take(size + 1)];
            counts = counts.Where(row => row.Date <= after.Date && (row.Date < after.Date || row.CreatedAt < after.CreatedAt));
        }

        found.AddRange(await counts
            .OrderByDescending(row => row.Date)
            .ThenByDescending(row => row.CreatedAt)
            .ThenByDescending(row => row.Id)
            .Take(size + 1 - found.Count)
            .ToListAsync(cancellationToken));

        var rows = found.Take(size).ToList();
        var ids = rows.Select(row => row.Id).ToList();
        var reasons = await db.TillCountReasons.AsNoTracking()
            .Where(row => ids.Contains(row.CountId))
            .ToDictionaryAsync(row => row.CountId, row => row.Reason, cancellationToken);
        var next = found.Count > size ? new PaymentCursor(rows[^1].Date, rows[^1].CreatedAt, rows[^1].Id.Value) : null;
        return Result.Success(new TillCountPage([.. rows.Select(row => View(row, reasons.GetValueOrDefault(row.Id), reader))], next));
    }

    /// <summary>The till that was counted: an active shop the member may work in, or null in a company without a shop.</summary>
    private async Task<Result<Guid?>> TillAsync(Guid? named, CancellationToken cancellationToken)
    {
        var scope = await dataScope.GetAsync(cancellationToken);
        if (named is not { } shop)
        {
            return scope.IsRestricted
                ? await tills.ResolveOwnAsync(null, cancellationToken)
                : await tills.ResolveAsync(PaymentMethods.Cash, named: null, documentShop: null, cancellationToken);
        }

        if (scope.IsRestricted && !scope.Allows(shop))
        {
            return Result.Failure<Guid?>(PaymentsService.OutOfScope);
        }

        foreach (var till in await tills.ListAsync([shop], cancellationToken))
        {
            if (till.Id == shop)
            {
                return till.Active ? Result.Success<Guid?>(shop) : Result.Failure<Guid?>(OfTill(
                    "payments.count_till_closed",
                    $"{till.Name} is closed, so its till is not counted. Choose a shop that is in use, or ask an administrator to open this one again.",
                    till.Name,
                    "/warehouseId"));
            }
        }

        return Result.Failure<Guid?>(TillService.TillUnknown);
    }

    private async Task<bool> ExistsAsync(Guid shop, CancellationToken cancellationToken) =>
        (await tills.ListAsync([shop], cancellationToken)).Any(till => till.Id == shop);

    /// <summary>What is wrong with the counted sum, each fault with a code of its own, or null. Zero is a count too: an empty till.</summary>
    private static Error? AmountRefusal(string? text, string? shop, out decimal amount)
    {
        var till = shop is null ? "the till" : $"the till of {shop}";
        amount = 0m;
        if (string.IsNullOrWhiteSpace(text))
        {
            return Sum("payments.count_missing", $"Enter the cash you counted in {till}. If it is empty, enter 0.");
        }

        if (!DecimalText.TryParse(text, out amount))
        {
            return Sum("payments.amount_format", $"The cash counted in {till} is not a number. Enter it like 120.50.");
        }

        if (amount < 0m)
        {
            return Sum("payments.count_negative", $"The cash counted in {till} cannot be below zero. If it is empty, enter 0.");
        }

        if (decimal.Round(amount, 2) != amount)
        {
            return Sum("payments.count_decimals", $"The cash counted in {till} has more than two decimals. Enter it like 120.50.");
        }

        return amount > PaymentsService.MaxAmount
            ? Sum("payments.count_too_large", $"The cash counted in {till} is too large. Check the number.")
            : null;

        Error Sum(string code, string message) => OfTill(code, message, shop, "/counted");
    }

    /// <summary>A refused reason: it names the till and the day of the count (decision 174), and neither a sum nor a person.</summary>
    private static Error OfCount(TillCount count, string code, Func<string, string> message)
    {
        var till = count.WarehouseName is { } shop ? $"the till of {shop}" : "the till";
        var refusal = OfTill(code, message($"{till} on {count.Date:yyyy-MM-dd}"), count.WarehouseName, "/reason");
        return refusal with
        {
            Extensions = new Dictionary<string, object?>(refusal.Extensions ?? new Dictionary<string, object?>()) { ["date"] = count.Date },
        };
    }

    private static Error OfTill(string code, string message, string? shop, string field) => new(
        code,
        message,
        new Dictionary<string, IReadOnlyList<string>> { [field] = [message] },
        shop is null ? null : new Dictionary<string, object?> { ["shopName"] = shop });

    private static TillCountView View(TillCount count, string? reason, Guid reader) => new(
        count.Id.Value,
        count.WarehouseId,
        count.WarehouseName,
        count.Date,
        count.Counted,
        count.Expected,
        count.Difference,
        count.Currency,
        reason,
        reason is null && count.Difference != 0m && count.CreatedBy == reader,
        count.CreatedAt,
        count.CreatedBy);
}
