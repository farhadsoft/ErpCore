using ErpCore.Modules.Catalog.Contracts;
using ErpCore.Modules.Inventory.Contracts;
using ErpCore.Modules.Inventory.Domain;
using Microsoft.EntityFrameworkCore;

namespace ErpCore.Modules.Inventory.Infrastructure;

/// <summary>Names the series and the state of split stock, for the report and the lookup.</summary>
internal static class StockPartNames
{
    /// <summary>
    /// Reads the states and series of <paramref name="pairs"/> once, and answers the part of each. A null state is New. A state that
    /// cannot be read counts as not sellable.
    /// </summary>
    public static async Task<Func<Guid?, StockStateId?, decimal, StockPart>> LoadAsync(
        InventoryDbContext db,
        IProductCharacteristics characteristics,
        IReadOnlyCollection<(Guid? CharacteristicId, StockStateId? StateId)> pairs,
        CancellationToken cancellationToken)
    {
        var stateIds = pairs.Select(pair => pair.StateId).OfType<StockStateId>().Distinct().ToList();
        var states = stateIds.Count == 0
            ? []
            : await db.States.AsNoTracking()
                .Where(state => stateIds.Contains(state.Id))
                .ToDictionaryAsync(state => state.Id, cancellationToken);
        var valueIds = pairs.Select(pair => pair.CharacteristicId).OfType<Guid>().Distinct().ToList();
        var values = valueIds.Count == 0
            ? null
            : await characteristics.GetAsync(valueIds, cancellationToken);

        return (characteristicId, stateId, quantity) =>
        {
            var series = characteristicId is { } value
                ? values?.GetValueOrDefault(value)?.Value ?? value.ToString()
                : null;
            if (stateId is not { } id)
            {
                return new StockPart(characteristicId, series, null, StockSplit.New, CanBeSold: true, quantity);
            }

            var state = states.GetValueOrDefault(id);
            return new StockPart(characteristicId, series, id.Value, state?.Name ?? id.ToString(), state?.CanBeSold ?? false, quantity);
        };
    }
}
