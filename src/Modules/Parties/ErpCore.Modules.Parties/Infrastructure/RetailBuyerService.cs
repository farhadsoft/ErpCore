using ErpCore.Infrastructure.Tenancy;
using ErpCore.Modules.Identity.Contracts;
using ErpCore.Modules.Inventory.Contracts;
using ErpCore.Modules.Parties.Application;
using ErpCore.Modules.Parties.Contracts;
using ErpCore.Modules.Parties.Domain;
using ErpCore.Modules.Parties.Handlers;
using ErpCore.SharedKernel;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using Wolverine.EntityFrameworkCore;

namespace ErpCore.Modules.Parties.Infrastructure;

/// <summary>
/// The retail buyers over <see cref="PartiesDbContext"/>. A write that loses to another one, on the one-per-warehouse index or on the
/// record's version, reads the record again and applies what it was asked for: two taps at once end in one record.
/// </summary>
internal sealed class RetailBuyerService(
    PartiesDbContext db,
    ITenantContext tenant,
    IClock clock,
    IDbContextOutbox<PartiesDbContext> outbox,
    IWarehouseQuery warehouses,
    ITenantProfileQuery profiles) : IRetailBuyerService, IRetailBuyerNaming
{
    /// <summary>More losses in a row than any real use produces; the last one surfaces instead of looping.</summary>
    private const int Attempts = 5;

    private static readonly Error WarehouseInvalid = new(
        "parties.retail_buyer_warehouse_invalid",
        "No active warehouse of this company has that id.");

    public async Task<IReadOnlyList<RetailBuyerView>> ListAsync(CancellationToken cancellationToken) =>
        await db.Parties
            .AsNoTracking()
            .Where(party => party.RetailWarehouseId != null)
            .OrderBy(party => party.Name)
            .ThenBy(party => party.Id)
            .Select(party => new RetailBuyerView(party.Id.Value, party.Name, party.RetailWarehouseId!.Value, party.IsActive))
            .ToListAsync(cancellationToken);

    public Task<Result<RetailBuyerView?>> SetAsync(Guid warehouseId, bool offered, CancellationToken cancellationToken) =>
        WriteAsync(warehouseId, offered, createOnly: false, cancellationToken);

    private async Task<Result<RetailBuyerView?>> WriteAsync(
        Guid warehouseId, bool offered, bool createOnly, CancellationToken cancellationToken)
    {
        if (tenant.Current is not { } tenantId)
        {
            return Result.Failure<RetailBuyerView?>(new Error("parties.tenant_required", "A retail buyer is set inside a company."));
        }

        // Row-level security keeps the list to this company, so another company's warehouse is not in it.
        if (!(await warehouses.ListActiveIdsAsync(cancellationToken)).Contains(warehouseId))
        {
            return Result.Failure<RetailBuyerView?>(WarehouseInvalid);
        }

        for (var attempt = 1; ; attempt++)
        {
            try
            {
                if (!await ApplyAsync(tenantId, warehouseId, offered, createOnly, cancellationToken))
                {
                    return Result.Success<RetailBuyerView?>(null);
                }

                break;
            }
            catch (DbUpdateException exception) when (attempt < Attempts && LostToAnotherWrite(exception))
            {
                // The outbox opens a transaction for a message something listens to, and a lost insert leaves it open: a later
                // save would join it and never be committed.
                if (db.Database.CurrentTransaction is not null)
                {
                    await db.Database.RollbackTransactionAsync(cancellationToken);
                }

                db.ChangeTracker.Clear();
            }
        }

        // A rename that committed while the record was being made found no record to rename; read the name once more.
        db.ChangeTracker.Clear();
        await RefreshNameAsync(warehouseId, cancellationToken);
        var buyer = await db.Parties.AsNoTracking()
            .FirstAsync(party => party.RetailWarehouseId == warehouseId, cancellationToken);
        return Result.Success<RetailBuyerView?>(new RetailBuyerView(buyer.Id.Value, buyer.Name, warehouseId, buyer.IsActive));
    }

    public async Task EnsureAsync(Guid warehouseId, CancellationToken cancellationToken)
    {
        if (await db.Parties.AnyAsync(party => party.RetailWarehouseId == warehouseId, cancellationToken))
        {
            return;
        }

        // A warehouse no longer active gets none: the refusal is the whole answer, and nobody waits for it. A record made since
        // the look above is left as it is, so an admin's "off" is not undone.
        await WriteAsync(warehouseId, offered: true, createOnly: true, cancellationToken);
    }

    public async Task RefreshNameAsync(Guid warehouseId, CancellationToken cancellationToken)
    {
        for (var attempt = 1; ; attempt++)
        {
            // The record first, the name second: a change of the record after this read makes the save below lose and start over.
            var buyer = await db.Parties.FirstOrDefaultAsync(party => party.RetailWarehouseId == warehouseId, cancellationToken);
            if (buyer is null)
            {
                return;
            }

            var name = await NameAsync(warehouseId, cancellationToken);
            if (!buyer.Rename(name, clock.UtcNow, tenant.UserId))
            {
                return;
            }

            try
            {
                await db.SaveChangesAsync(cancellationToken);

                // A rename of the warehouse does not touch the record, so a rename and a rename back can both pass between the
                // reads and this save: look once more, until the name is the current one.
                if (attempt >= Attempts)
                {
                    return;
                }
            }
            catch (DbUpdateConcurrencyException) when (attempt < Attempts)
            {
            }

            db.ChangeTracker.Clear();
        }
    }

    /// <summary>One try; false when there is no record and none was asked for.</summary>
    private async Task<bool> ApplyAsync(
        TenantId tenantId, Guid warehouseId, bool offered, bool createOnly, CancellationToken cancellationToken)
    {
        var buyer = await db.Parties.FirstOrDefaultAsync(party => party.RetailWarehouseId == warehouseId, cancellationToken);
        if (buyer is not null)
        {
            if (!createOnly && buyer.Offer(offered, clock.UtcNow, tenant.UserId))
            {
                await db.SaveChangesAsync(cancellationToken);
            }

            return true;
        }

        if (!offered)
        {
            return false;
        }

        var profile = await ProfileAsync(cancellationToken);
        var created = Party.CreateRetailBuyer(
            tenantId, warehouseId, await NameAsync(warehouseId, cancellationToken), profile.CountryCode, clock.UtcNow, tenant.UserId);
        db.Parties.Add(created.Value);
        await outbox.PublishAsync(new PartyCreated(created.Value.Id.Value, tenantId, IsCustomer: true, IsSupplier: false, tenant.UserId));
        await outbox.SaveChangesAndFlushMessagesAsync(cancellationToken);
        return true;
    }

    private async Task<string> NameAsync(Guid warehouseId, CancellationToken cancellationToken)
    {
        var profile = await ProfileAsync(cancellationToken);
        var names = await warehouses.GetNamesAsync([warehouseId], cancellationToken);
        return RetailBuyerName.For(profile.CountryCode, names[warehouseId]);
    }

    private async Task<TenantProfile> ProfileAsync(CancellationToken cancellationToken) =>
        await profiles.GetCurrentAsync(cancellationToken)
        ?? throw new InvalidOperationException("A retail buyer is named inside a company.");

    private static bool LostToAnotherWrite(DbUpdateException exception) =>
        exception is DbUpdateConcurrencyException
        || exception.InnerException is PostgresException
        {
            SqlState: PostgresErrorCodes.UniqueViolation,
            ConstraintName: PartiesDbContext.RetailWarehouseIndex,
        };
}
