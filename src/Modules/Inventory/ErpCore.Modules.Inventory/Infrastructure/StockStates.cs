using System.Text;
using ErpCore.Infrastructure.Tenancy;
using ErpCore.Modules.Inventory.Application;
using ErpCore.Modules.Inventory.Contracts;
using ErpCore.Modules.Inventory.Domain;
using ErpCore.SharedKernel;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace ErpCore.Modules.Inventory.Infrastructure;

internal sealed class StockStates(InventoryDbContext db, ITenantContext tenant, IClock clock) : IStockStates
{
    private const string NameIndex = "ux_stock_states_tenant_name";

    private static readonly Error TenantRequired = new("inventory.tenant_required", "Inventory is used inside a company.");

    private static readonly Error NotFound = new("inventory.state_not_found", "No state has that id.");

    private static readonly Error NewIsFixed = new("inventory.state_new_fixed", "New is built in and cannot be changed.");

    private static readonly Error InUse = Field(
        "inventory.state_in_use",
        "Goods in this state are still in stock or on the way, so it cannot be deactivated.",
        "/isActive");

    private static readonly Error Stale = new("inventory.state_stale", "The state changed since it was read; reload it and try again.");

    public async Task<Result<IReadOnlyList<StockStateDto>>> ListAsync(CancellationToken cancellationToken)
    {
        if (tenant.Current is not { } tenantId)
        {
            return Result.Failure<IReadOnlyList<StockStateDto>>(TenantRequired);
        }

        var builtIn = StockStateId.BuiltInNew(tenantId);
        var added = await db.States
            .AsNoTracking()
            .Where(state => state.Id != builtIn)
            .OrderBy(state => state.NormalizedName)
            .ToListAsync(cancellationToken);
        return Result.Success<IReadOnlyList<StockStateDto>>(
            [new StockStateDto(builtIn.Value, StockState.BuiltInNewName, CanBeSold: true, IsActive: true, IsNew: true), .. added.Select(View)]);
    }

    public async Task<Result<StockStateDto>> CreateAsync(StockStateInput input, CancellationToken cancellationToken)
    {
        if (tenant.Current is not { } tenantId)
        {
            return Result.Failure<StockStateDto>(TenantRequired);
        }

        var read = Read(input);
        if (read.IsFailure)
        {
            return Result.Failure<StockStateDto>(read.Error!);
        }

        var (name, canBeSold, isActive) = read.Value;
        var state = StockState.Create(tenantId, name, canBeSold, isActive, clock.UtcNow);
        db.States.Add(state);
        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException exception) when (Taken(exception))
        {
            db.ChangeTracker.Clear();
            return Result.Failure<StockStateDto>(NameTaken(name));
        }

        return Result.Success(View(state));
    }

    public async Task<Result<StockStateDto>> UpdateAsync(Guid id, StockStateInput input, CancellationToken cancellationToken)
    {
        if (tenant.Current is not { } tenantId)
        {
            return Result.Failure<StockStateDto>(TenantRequired);
        }

        var stateId = new StockStateId(id);
        if (stateId == StockStateId.BuiltInNew(tenantId))
        {
            return Result.Failure<StockStateDto>(NewIsFixed);
        }

        var state = await db.States.FirstOrDefaultAsync(entity => entity.Id == stateId, cancellationToken);
        if (state is null)
        {
            return Result.Failure<StockStateDto>(NotFound);
        }

        var read = Read(input);
        if (read.IsFailure)
        {
            return Result.Failure<StockStateDto>(read.Error!);
        }

        var (name, canBeSold, isActive) = read.Value;
        // Goods are in a part or on the way, and a send or a receipt moves them from one to the other in one commit. The parts are
        // read on both sides of the transfers, so the goods are seen whichever of the two commits in between.
        if (state.IsActive && !isActive
            && (await HeldAsync(stateId, cancellationToken)
                || await OnTheWayAsync(stateId, cancellationToken)
                || await HeldAsync(stateId, cancellationToken)))
        {
            return Result.Failure<StockStateDto>(InUse);
        }

        state.Update(name, canBeSold, isActive, clock.UtcNow);
        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateConcurrencyException)
        {
            // Another update committed after this one read the state, so its version no longer matches.
            db.ChangeTracker.Clear();
            return Result.Failure<StockStateDto>(Stale);
        }
        catch (DbUpdateException exception) when (Taken(exception))
        {
            db.ChangeTracker.Clear();
            return Result.Failure<StockStateDto>(NameTaken(name));
        }

        return Result.Success(View(state));
    }

    private Task<bool> HeldAsync(StockStateId stateId, CancellationToken cancellationToken) =>
        db.BalanceParts.AnyAsync(part => part.StateId == stateId && part.Quantity != 0, cancellationToken);

    /// <summary>
    /// Whether a transfer that is still open sent goods in the state. A line already received, of a transfer with another line open,
    /// counts too.
    /// </summary>
    private async Task<bool> OnTheWayAsync(StockStateId stateId, CancellationToken cancellationToken)
    {
        var open = await db.Documents
            .Where(document => document.TransitState == StockTransitStates.Open)
            .Select(document => document.Id)
            .ToListAsync(cancellationToken);
        var ids = open.Select(id => id.Value).ToList();
        return await db.Movements.AnyAsync(
            movement => ids.Contains(movement.DocumentId)
                && movement.StateId == stateId
                && movement.Kind == StockMovementKinds.Transfer
                && movement.Quantity < 0m,
            cancellationToken);
    }

    private static Result<(string Name, bool CanBeSold, bool IsActive)> Read(StockStateInput input)
    {
        // A name prints on documents later, so it holds no control or invisible formatting character (a right-to-left override, say).
        var name = input.Name?.Trim() ?? string.Empty;
        if (StockText.HasHidden(name))
        {
            return Refused("A state name cannot hold control or invisible characters.", "/name");
        }

        name = name.Normalize(NormalizationForm.FormC);
        if (name.Length is 0 or > StockState.MaxNameLength)
        {
            return Refused($"A state name is 1 to {StockState.MaxNameLength} characters.", "/name");
        }

        if (StockState.IsBuiltInName(name))
        {
            return Result.Failure<(string, bool, bool)>(NameTaken(name));
        }

        // A missing flag must not silently mean "no": an old or mistyped body would deactivate a state.
        if (input.CanBeSold is not { } canBeSold)
        {
            return Refused("Say whether goods in this state may be sold.", "/canBeSold");
        }

        return input.IsActive is { } isActive
            ? Result.Success((name, canBeSold, isActive))
            : Refused("Say whether the state is active.", "/isActive");
    }

    private static Result<(string, bool, bool)> Refused(string message, string field) =>
        Result.Failure<(string, bool, bool)>(Field("inventory.state_invalid", message, field));

    private static Error NameTaken(string name) =>
        Field("inventory.state_name_taken", $"Another state already has the name {name}.", "/name");

    private static Error Field(string code, string message, string field) =>
        new(code, message, new Dictionary<string, IReadOnlyList<string>> { [field] = [message] });

    private static bool Taken(DbUpdateException exception) =>
        exception.InnerException is PostgresException
        {
            SqlState: PostgresErrorCodes.UniqueViolation,
            ConstraintName: NameIndex,
        };

    private static StockStateDto View(StockState state) =>
        new(state.Id.Value, state.Name, state.CanBeSold, state.IsActive, IsNew: false);
}
