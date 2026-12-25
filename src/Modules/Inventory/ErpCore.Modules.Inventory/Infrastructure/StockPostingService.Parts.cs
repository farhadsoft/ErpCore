using ErpCore.Modules.Inventory.Contracts;
using ErpCore.Modules.Inventory.Domain;
using ErpCore.SharedKernel;
using Microsoft.EntityFrameworkCore;

namespace ErpCore.Modules.Inventory.Infrastructure;

/// <summary>
/// The goods states of a posting (plan 58). A balance row stays the total and keeps the cost; its parts say how much of it is in which
/// state. New is empty everywhere but in a part row, where it is <see cref="StockStateId.BuiltInNew"/>.
/// </summary>
internal sealed partial class StockPostingService
{
    /// <summary>
    /// The company's stock switches, read with one statement. Parts are kept while the switch is on, and afterwards for as long as the
    /// company holds any: goods left in another state stay apart when the switch is off again, so New stays counted by itself.
    /// </summary>
    private sealed record StockRules(bool AllowNegative, bool RequireTransferReceipt, bool UseStates, bool HoldsParts)
    {
        public bool TracksParts => UseStates || HoldsParts;
    }

    private async Task<StockRules> RulesAsync(TenantId tenantId, CancellationToken cancellationToken) =>
        await db.Settings
            .Where(settings => settings.TenantId == tenantId)
            .Select(settings => new StockRules(
                settings.AllowNegativeStock, settings.RequireTransferReceipt, settings.UseStates, db.BalanceParts.Any()))
            .FirstOrDefaultAsync(cancellationToken)
        ?? new StockRules(AllowNegative: false, RequireTransferReceipt: false, UseStates: false, HoldsParts: false);

    /// <summary>
    /// Why a state named on a line cannot be taken: the company has not switched states on, the posting is one that is always New, or
    /// no state of this company has that id. With the switch on, New's own id is accepted wherever no state is.
    /// </summary>
    private async Task<Error?> StateRefusalAsync(
        string kind,
        IReadOnlyList<StockPostingLine> lines,
        TenantId tenantId,
        bool useStates,
        CancellationToken cancellationToken)
    {
        var named = lines.Index().Where(line => line.Item.StateId is not null).ToList();
        if (named.Count == 0)
        {
            return null;
        }

        if (!useStates)
        {
            return StateError("inventory.states_off", "Goods states are not switched on for this company.", named[0].Index);
        }

        var newState = StockStateId.BuiltInNew(tenantId).Value;
        var added = named.Where(line => line.Item.StateId != newState).ToList();
        if (added.Count == 0)
        {
            return null;
        }

        if (kind is not (StockMovementKinds.Issue or StockMovementKinds.Transfer))
        {
            return Invalid("Only an issue or a transfer names a state; every other posting is New.", $"/lines/{added[0].Index}/stateId");
        }

        var ids = added.Select(line => new StockStateId(line.Item.StateId!.Value)).Distinct().ToList();
        var known = await db.States
            .Where(state => ids.Contains(state.Id))
            .Select(state => state.Id)
            .ToListAsync(cancellationToken);
        foreach (var (index, line) in added)
        {
            if (!known.Contains(new StockStateId(line.StateId!.Value)))
            {
                return StateError("inventory.state_not_found", "No state has that id.", index);
            }
        }

        return null;
    }

    private static Error StateError(string code, string message, int index) =>
        new(code, message, new Dictionary<string, IReadOnlyList<string>> { [$"/lines/{index}/stateId"] = [message] });

    /// <summary>The one spelling of New on a line: empty, also when the caller sent New's own id.</summary>
    private static IReadOnlyList<StockPostingLine> EmptyForNew(IReadOnlyList<StockPostingLine> lines, TenantId tenantId)
    {
        var newState = StockStateId.BuiltInNew(tenantId).Value;
        return [.. lines.Select(line => line.StateId == newState ? line with { StateId = null } : line)];
    }

    /// <summary>
    /// The parts of the balances already locked. Every writer of a part holds its balance's lock, so this read, which comes after it,
    /// sees what the postings it waited for have committed.
    /// </summary>
    private async Task<LockedParts> PartsAsync(
        IReadOnlyList<(Guid Warehouse, Guid Product)> pairs,
        TenantId tenantId,
        StockRules rules,
        CancellationToken cancellationToken)
    {
        if (!rules.TracksParts)
        {
            return new LockedParts(db, tenantId, []);
        }

        // Every warehouse of the posting with every product of it, then only the pairs asked for: the other rows were not locked.
        var warehouses = pairs.Select(pair => new WarehouseId(pair.Warehouse)).Distinct().ToList();
        var productIds = pairs.Select(pair => pair.Product).Distinct().ToList();
        var wanted = pairs.ToHashSet();
        var read = await db.BalanceParts
            .Where(part => warehouses.Contains(part.WarehouseId) && productIds.Contains(part.ProductId))
            .ToListAsync(cancellationToken);
        var rows = read.Where(part => wanted.Contains((part.WarehouseId.Value, part.ProductId)));
        return new LockedParts(
            db,
            tenantId,
            rows.GroupBy(part => (part.WarehouseId.Value, part.ProductId)).ToDictionary(group => group.Key, group => group.ToList()));
    }

    /// <summary>
    /// The rule of a take. New follows the company's setting; goods in any other state are never taken below zero, whatever it says.
    /// </summary>
    private static bool IsShort(decimal available, decimal quantity, bool allowNegative, Guid? state) =>
        (state is not null || !allowNegative) && available - quantity < 0;

    /// <summary>
    /// The refusal of a take that the parts decide: it names the state asked for and what the other states hold, so New is never
    /// replaced by another state without the user choosing it. A balance that has no parts and is asked for New reads as before.
    /// </summary>
    private async Task<Error> ShortAsync(
        LockedParts parts,
        StockBalance balance,
        Guid? state,
        decimal requested,
        CancellationToken cancellationToken)
    {
        var available = parts.Available(balance, state);
        if (state is null && !parts.IsSplit(balance))
        {
            return await InsufficientAsync(balance.ProductId, available, requested, cancellationToken);
        }

        var names = await db.States.AsNoTracking()
            .ToDictionaryAsync(entry => entry.Id.Value, entry => entry.Name, cancellationToken);
        string Name(Guid? id) => id is { } added ? names.GetValueOrDefault(added, "?") : StockState.BuiltInNewName;

        var others = parts.Holdings(balance)
            .Where(holding => holding.State != state && holding.Quantity != 0)
            .Select(holding => (holding.State, Name: Name(holding.State), holding.Quantity))
            .OrderBy(holding => holding.State is not null)
            .ThenBy(holding => holding.Name, StringComparer.Ordinal)
            .ToList();
        return await InsufficientAsync(
            balance.ProductId,
            available,
            requested,
            cancellationToken,
            new StateShortage(state, Name(state), others));
    }

    private sealed record StateShortage(Guid? State, string Name, IReadOnlyList<(Guid? State, string Name, decimal Quantity)> Others);

    /// <summary>The parts of one posting's balances, changed in memory and saved with them.</summary>
    internal sealed class LockedParts(
        InventoryDbContext db,
        TenantId tenantId,
        Dictionary<(Guid Warehouse, Guid Product), List<StockBalancePart>> rows)
    {
        private readonly StockStateId _new = StockStateId.BuiltInNew(tenantId);

        public IEnumerable<StockBalancePart> All => rows.Values.SelectMany(parts => parts);

        public bool IsSplit(StockBalance balance) => rows.ContainsKey(Key(balance));

        /// <summary>What a balance holds in <paramref name="state"/>, empty being New.</summary>
        public decimal Available(StockBalance balance, Guid? state) =>
            rows.TryGetValue(Key(balance), out var parts)
                ? Find(parts, state)?.Quantity ?? 0m
                : state is null ? balance.Quantity : 0m;

        public IEnumerable<(Guid? State, decimal Quantity)> Holdings(StockBalance balance) =>
            rows.TryGetValue(Key(balance), out var parts)
                ? parts.Select(part => (part.StateId == _new ? (Guid?) null : part.StateId.Value, part.Quantity))
                : [(null, balance.Quantity)];

        /// <summary>
        /// Adds <paramref name="quantity"/>, negative for a take, to the part of <paramref name="state"/>. Called before the balance
        /// itself changes: the first state other than New makes a New part with what the balance holds now. A balance without parts
        /// that moves New gets none.
        /// </summary>
        public void Move(StockBalance balance, Guid? state, decimal quantity)
        {
            if (!rows.TryGetValue(Key(balance), out var parts))
            {
                if (state is null)
                {
                    return;
                }

                parts = rows[Key(balance)] = [];
                Add(parts, StockBalancePart.Create(balance, _new, balance.Quantity));
            }

            if (Find(parts, state) is { } part)
            {
                part.Add(quantity);
            }
            else
            {
                Add(parts, StockBalancePart.Create(balance, Id(state), quantity));
            }
        }

        private void Add(List<StockBalancePart> parts, StockBalancePart part)
        {
            db.BalanceParts.Add(part);
            parts.Add(part);
        }

        private StockStateId Id(Guid? state) => state is { } added ? new StockStateId(added) : _new;

        private StockBalancePart? Find(List<StockBalancePart> parts, Guid? state) => parts.Find(part => part.StateId == Id(state));

        private static (Guid Warehouse, Guid Product) Key(StockBalance balance) => (balance.WarehouseId.Value, balance.ProductId);
    }
}
