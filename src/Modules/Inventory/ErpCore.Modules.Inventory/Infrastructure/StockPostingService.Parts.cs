using ErpCore.Modules.Catalog.Contracts;
using ErpCore.Modules.Inventory.Contracts;
using ErpCore.Modules.Inventory.Domain;
using ErpCore.SharedKernel;
using Microsoft.EntityFrameworkCore;

namespace ErpCore.Modules.Inventory.Infrastructure;

/// <summary>
/// The parts of a posting's balances (plan 58). A balance row stays the total and keeps the cost; its parts say how much of it is of
/// which characteristic and in which state. New is empty everywhere but in a part row, where it is <see cref="StockStateId.BuiltInNew"/>;
/// goods without a characteristic are empty everywhere.
/// </summary>
internal sealed partial class StockPostingService
{
    /// <summary>
    /// The company's stock switches, read with one statement. Parts are kept while the switch is on, and afterwards for as long as the
    /// company holds any: goods left in another state, or under a characteristic, stay apart when the switch is off again.
    /// </summary>
    private sealed record StockRules(
        bool AllowNegative, bool RequireTransferReceipt, bool UseStates, bool UseCharacteristics, bool HoldsParts)
    {
        public bool TracksParts => UseStates || UseCharacteristics || HoldsParts;
    }

    /// <summary>
    /// Read under the shared <see cref="CharacteristicLock"/>, held until the posting's transaction ends: the switch and the marks
    /// stay as read while the goods are written.
    /// </summary>
    private async Task<StockRules> RulesAsync(TenantId tenantId, CancellationToken cancellationToken)
    {
        await CharacteristicPostingLock.HoldForPostingAsync(db, tenantId, cancellationToken);
        return await ReadRulesAsync(tenantId, cancellationToken);
    }

    private async Task<StockRules> ReadRulesAsync(TenantId tenantId, CancellationToken cancellationToken)
    {
        return await db.Settings
            .Where(settings => settings.TenantId == tenantId)
            .Select(settings => new StockRules(
                settings.AllowNegativeStock, settings.RequireTransferReceipt, settings.UseStates, settings.UseCharacteristics,
                db.BalanceParts.Any()))
            .FirstOrDefaultAsync(cancellationToken)
            ?? new StockRules(
                AllowNegative: false, RequireTransferReceipt: false, UseStates: false, UseCharacteristics: false, HoldsParts: false);
    }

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
    /// sees what the postings it waited for have committed. A check reads them <paramref name="readOnly"/>: nothing it moves is saved.
    /// </summary>
    private async Task<LockedParts> PartsAsync(
        IReadOnlyList<(Guid Warehouse, Guid Product)> pairs,
        TenantId tenantId,
        StockRules rules,
        CancellationToken cancellationToken,
        bool readOnly = false)
    {
        var writes = readOnly ? null : db;
        if (!rules.TracksParts)
        {
            return new LockedParts(writes, tenantId, []);
        }

        // Every warehouse of the posting with every product of it, then only the pairs asked for: the other rows were not locked.
        var warehouses = pairs.Select(pair => new WarehouseId(pair.Warehouse)).Distinct().ToList();
        var productIds = pairs.Select(pair => pair.Product).Distinct().ToList();
        var wanted = pairs.ToHashSet();
        var read = await (readOnly ? db.BalanceParts.AsNoTracking() : db.BalanceParts)
            .Where(part => warehouses.Contains(part.WarehouseId) && productIds.Contains(part.ProductId))
            .ToListAsync(cancellationToken);
        var rows = read.Where(part => wanted.Contains((part.WarehouseId.Value, part.ProductId)));
        return new LockedParts(
            writes,
            tenantId,
            rows.GroupBy(part => (part.WarehouseId.Value, part.ProductId)).ToDictionary(group => group.Key, group => group.ToList()));
    }

    /// <summary>
    /// The rule of a take. New follows the company's setting, with a characteristic or without; goods in any other state are never
    /// taken below zero, whatever it says.
    /// </summary>
    private static bool IsShort(decimal available, decimal quantity, bool allowNegative, Guid? state) =>
        (state is not null || !allowNegative) && available - quantity < 0;

    /// <summary>
    /// The refusal of a take that the parts decide: it names the characteristic and the state asked for and what the other states of
    /// that characteristic hold, so New is never replaced by another state without the user choosing it. A balance that has no parts
    /// and is asked for New reads as before.
    /// </summary>
    private async Task<Error> ShortAsync(
        LockedParts parts,
        StockBalance balance,
        Guid? characteristic,
        Guid? state,
        decimal requested,
        CancellationToken cancellationToken)
    {
        var available = parts.Available(balance, characteristic, state);
        var value = characteristic is { } asked
            ? (await characteristics.GetAsync([asked], cancellationToken)).GetValueOrDefault(asked)?.Value
            : null;
        var holdings = parts.Holdings(balance, characteristic)
            .Where(holding => holding.State != state && holding.Quantity != 0)
            .ToList();
        if (state is null && (!parts.IsSplit(balance) || (characteristic is not null && holdings.Count == 0)))
        {
            return await InsufficientAsync(
                balance.ProductId, available, requested, cancellationToken, characteristic: (characteristic, value));
        }

        var names = await db.States.AsNoTracking()
            .ToDictionaryAsync(entry => entry.Id.Value, entry => entry.Name, cancellationToken);
        string Name(Guid? id) => id is { } added ? names.GetValueOrDefault(added, "?") : StockState.BuiltInNewName;

        var others = holdings
            .Select(holding => (holding.State, Name: Name(holding.State), holding.Quantity))
            .OrderBy(holding => holding.State is not null)
            .ThenBy(holding => holding.Name, StringComparer.Ordinal)
            .ToList();
        return await InsufficientAsync(
            balance.ProductId,
            available,
            requested,
            cancellationToken,
            new StateShortage(state, Name(state), others),
            (characteristic, value));
    }

    private sealed record StateShortage(Guid? State, string Name, IReadOnlyList<(Guid? State, string Name, decimal Quantity)> Others);

    /// <summary>The parts of one posting's balances, changed in memory and saved with them.</summary>
    internal sealed class LockedParts(
        InventoryDbContext? db,
        TenantId tenantId,
        Dictionary<(Guid Warehouse, Guid Product), List<StockBalancePart>> rows)
    {
        private readonly StockStateId _new = StockStateId.BuiltInNew(tenantId);

        public IEnumerable<StockBalancePart> All => rows.Values.SelectMany(parts => parts);

        public bool IsSplit(StockBalance balance) => rows.ContainsKey(Key(balance));

        /// <summary>
        /// What a balance holds of <paramref name="characteristic"/> in <paramref name="state"/>, empty being without one and New.
        /// </summary>
        public decimal Available(StockBalance balance, Guid? characteristic, Guid? state) =>
            rows.TryGetValue(Key(balance), out var parts)
                ? Find(parts, characteristic, state)?.Quantity ?? 0m
                : characteristic is null && state is null ? balance.Quantity : 0m;

        /// <summary>What a balance holds of <paramref name="characteristic"/>, state by state.</summary>
        public IEnumerable<(Guid? State, decimal Quantity)> Holdings(StockBalance balance, Guid? characteristic) =>
            rows.TryGetValue(Key(balance), out var parts)
                ? parts.Where(part => part.CharacteristicId == characteristic)
                    .Select(part => (part.StateId == _new ? (Guid?) null : part.StateId.Value, part.Quantity))
                : characteristic is null ? [(null, balance.Quantity)] : [];

        /// <summary>
        /// Adds <paramref name="quantity"/>, negative for a take, to the part of <paramref name="characteristic"/> and
        /// <paramref name="state"/>. Called before the balance itself changes: the first characteristic, or state other than New,
        /// makes a New part without a characteristic with what the balance holds now. A balance without parts that moves neither gets
        /// none.
        /// </summary>
        public void Move(StockBalance balance, Guid? characteristic, Guid? state, decimal quantity)
        {
            if (!rows.TryGetValue(Key(balance), out var parts))
            {
                if (characteristic is null && state is null)
                {
                    return;
                }

                parts = rows[Key(balance)] = [];
                Add(parts, StockBalancePart.Create(balance, null, _new, balance.Quantity));
            }

            if (Find(parts, characteristic, state) is { } part)
            {
                part.Add(quantity);
            }
            else
            {
                Add(parts, StockBalancePart.Create(balance, characteristic, Id(state), quantity));
            }
        }

        private void Add(List<StockBalancePart> parts, StockBalancePart part)
        {
            db?.BalanceParts.Add(part);
            parts.Add(part);
        }

        private StockStateId Id(Guid? state) => state is { } added ? new StockStateId(added) : _new;

        private StockBalancePart? Find(List<StockBalancePart> parts, Guid? characteristic, Guid? state) =>
            parts.Find(part => part.CharacteristicId == characteristic && part.StateId == Id(state));

        private static (Guid Warehouse, Guid Product) Key(StockBalance balance) => (balance.WarehouseId.Value, balance.ProductId);
    }
}
