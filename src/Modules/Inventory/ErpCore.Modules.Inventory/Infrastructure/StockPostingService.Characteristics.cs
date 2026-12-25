using ErpCore.Modules.Inventory.Application;
using ErpCore.Modules.Inventory.Contracts;
using ErpCore.SharedKernel;

namespace ErpCore.Modules.Inventory.Infrastructure;

/// <summary>The characteristic named on the lines of a posting (plan 58, part B): a series, say. Its values are Catalog's.</summary>
internal sealed partial class StockPostingService
{
    /// <summary>
    /// Why the values named or left out on the lines cannot be taken. With the company's switch off no line names one and Catalog is not
    /// asked. With it on, a line of a product that tracks a characteristic names one of that product's values, and no other line does.
    /// A deactivated value is received no more, and still leaves the warehouses it is in. A sales return may leave it out: it carries
    /// none until the screen that asks for it (plan 58, PR C4). A count's own lines are checked where they are posted
    /// (<see cref="AdjustAsync"/>).
    /// </summary>
    private async Task<Error?> CharacteristicRefusalAsync(
        StockPosting posting,
        bool useCharacteristics,
        CancellationToken cancellationToken)
    {
        var named = posting.Lines.Index().Where(line => line.Item.CharacteristicId is not null).ToList();
        if (!useCharacteristics)
        {
            return named.Count == 0
                ? null
                : CharacteristicError(
                    "inventory.characteristics_off", "Characteristics are not switched on for this company.", named[0].Index);
        }

        var tracked = await characteristics.TrackedAsync(
            [.. posting.Lines.Select(line => line.ProductId)], cancellationToken);
        var values = await characteristics.GetAsync(
            [.. named.Select(line => line.Item.CharacteristicId!.Value)], cancellationToken);
        var mayLeaveOut = posting.Kind == StockMovementKinds.Receipt
            && posting.SourceKey?.StartsWith(MovementSources.SalesReturnKeyPrefix, StringComparison.Ordinal) == true;

        foreach (var (index, line) in posting.Lines.Index())
        {
            var takes = tracked.Contains(line.ProductId);
            if (line.CharacteristicId is not { } id)
            {
                if (takes && !mayLeaveOut)
                {
                    return CharacteristicError(
                        "inventory.characteristic_required", "This product is kept by its characteristic: name it.", index);
                }

                continue;
            }

            if (!takes)
            {
                return CharacteristicError(
                    "inventory.characteristic_not_tracked", "This product does not track a characteristic.", index);
            }

            if (!values.TryGetValue(id, out var value) || value.ProductId != line.ProductId)
            {
                return CharacteristicError("inventory.characteristic_not_found", "This product has no value with that id.", index);
            }

            var inbound = posting.Kind is StockMovementKinds.Receipt or StockMovementKinds.Opening
                || (posting.Kind == StockMovementKinds.CountAdjustment && line.Quantity > 0);
            if (inbound && !value.IsActive)
            {
                return CharacteristicError(
                    "inventory.characteristic_inactive", $"The value '{value.Value}' is deactivated; nothing is received under it.", index);
            }
        }

        return null;
    }

    private static Error CharacteristicError(string code, string message, int index) =>
        new(code, message, new Dictionary<string, IReadOnlyList<string>> { [$"/lines/{index}/characteristicId"] = [message] });
}
