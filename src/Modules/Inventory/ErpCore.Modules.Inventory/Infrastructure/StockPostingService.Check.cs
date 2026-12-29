using ErpCore.Modules.Inventory.Contracts;
using ErpCore.Modules.Inventory.Domain;
using ErpCore.SharedKernel;
using Microsoft.EntityFrameworkCore;

namespace ErpCore.Modules.Inventory.Infrastructure;

/// <summary>
/// Whether an issue would find the goods, asked before any money is taken (ERPCO-801). The test and the refusal are the posting's
/// own; the balances are read as they are, without a lock and without a row written, so posting asks again.
/// </summary>
internal sealed partial class StockPostingService
{
    public async Task<Result> CheckIssueAsync(
        Guid warehouseId,
        IReadOnlyList<StockPostingLine> lines,
        DateOnly saleDate,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(lines);
        var company = await CompanyAsync(cancellationToken);
        if (company.IsFailure)
        {
            return Result.Failure(company.Error!);
        }

        var (tenantId, _, timeZone) = company.Value;

        if (lines.Count > StockLimits.Lines)
        {
            return Result.Failure(StockLimits.TooManyLines());
        }

        var rules = await ReadRulesAsync(tenantId, cancellationToken);
        // As posting does, before it counts: a line that has yet to name its series is not told that nothing is in stock.
        if (await CharacteristicRules.RefusalAsync(
                characteristics,
                rules.UseCharacteristics,
                [.. lines.Select(line => new NamedLine(line.ProductId, line.CharacteristicId, Inbound: false, MayLeaveOut: false))],
                cancellationToken) is { } wrongValue)
        {
            return Result.Failure(wrongValue);
        }

        var warehouse = new WarehouseId(warehouseId);
        var productIds = lines.Select(line => line.ProductId).Distinct().ToList();
        var stored = await db.Balances.AsNoTracking()
            .Where(balance => balance.WarehouseId == warehouse && productIds.Contains(balance.ProductId))
            .ToDictionaryAsync(balance => balance.ProductId, cancellationToken);
        // Every goods of the lines has a balance, as under the posting's locks: empty where the warehouse never had it.
        var balances = productIds.ToDictionary(
            product => (warehouseId, product),
            product => stored.GetValueOrDefault(product) ?? StockBalance.Empty(tenantId, warehouse, product));
        var parts = await PartsAsync(
            [.. productIds.Select(product => (warehouseId, product))], tenantId, rules, cancellationToken, readOnly: true);

        // The date is judged before today's stock, as posting does: the two refusals advise different things.
        var sale = new StockPosting(
            StockMovementKinds.Issue, warehouseId, TargetWarehouseId: null, lines, SourceKey: null, DocumentDate: saleDate);
        if (await SaleDateRefusalAsync(
                sale, lines, saleDate, CompanyTime.Today(clock.UtcNow, timeZone), timeZone, balances, parts, rules.AllowNegative,
                cancellationToken) is { } wrongDate)
        {
            return Result.Failure(wrongDate);
        }

        var shortages = new List<(int Line, Error Refusal)>();
        foreach (var (index, line) in lines.Index())
        {
            var balance = balances[(warehouseId, line.ProductId)];
            if (IsShort(parts.Available(balance, line.CharacteristicId, line.StateId), line.Quantity, rules.AllowNegative, line.StateId))
            {
                shortages.Add((index, await ShortAsync(
                    parts, balance, line.CharacteristicId, line.StateId, line.Quantity, cancellationToken)));
                continue;
            }

            // Taken in memory, so the next line of the same goods finds what is left, as in the posting.
            parts.Move(balance, line.CharacteristicId, line.StateId, -line.Quantity);
            balance.Apply(StockCosting.Issue(balance.State, line.Quantity).Balance);
        }

        return shortages.Count > 0 ? Result.Failure(Shortages(shortages, byLine: true)) : Result.Success();
    }
}
