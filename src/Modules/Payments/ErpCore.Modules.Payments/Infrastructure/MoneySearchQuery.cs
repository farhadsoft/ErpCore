using ErpCore.Infrastructure.Authorization;
using ErpCore.Infrastructure.Records;
using ErpCore.Modules.Payments.Application;
using ErpCore.Modules.Payments.Contracts;
using ErpCore.Modules.Payments.Domain;
using Microsoft.EntityFrameworkCore;

namespace ErpCore.Modules.Payments.Infrastructure;

/// <summary>The <c>IMoneySearchQuery</c>.</summary>
internal sealed class MoneySearchQuery(PaymentsDbContext db, IDataScope dataScope, IExpenseService expenses) : IMoneySearchQuery
{
    public async Task<IReadOnlyList<MoneySearchHit>> SupplierPaymentsAsync(string text, int limit, CancellationToken cancellationToken)
    {
        if ((await dataScope.GetAsync(cancellationToken)).IsRestricted)
        {
            return [];
        }

        return await HitsAsync(db.MoneyOut.Where(row => row.Kind == MoneyOutKinds.Supplier), text, limit, cancellationToken);
    }

    public async Task<IReadOnlyList<MoneySearchHit>> ExpensesAsync(string text, int limit, CancellationToken cancellationToken)
    {
        var rows = db.MoneyOut.Where(row => row.Kind == MoneyOutKinds.Expense);
        var scope = await dataScope.GetAsync(cancellationToken);
        if (scope.IsRestricted)
        {
            var own = scope.WarehouseIds.ToList();
            rows = rows.Where(row => row.WarehouseId != null && own.Contains(row.WarehouseId.Value));
        }

        return await HitsAsync(rows, text, limit, cancellationToken);
    }

    public async Task<IReadOnlyList<MoneySearchHit>> ShopExpensesAsync(string text, int limit, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(text);

        // The shop's list itself, so its rules are not written twice: it holds one day of one shop. A member without an own shop
        // has no such list and finds nothing.
        var list = await expenses.ListAtShopAsync(cancellationToken);
        if (list.IsFailure)
        {
            return [];
        }

        var needle = LikePattern.Fold(text);
        return
        [
            .. list.Value.Rows
                .Where(row => row.ReversesId is null && LikePattern.Fold(row.Number).Contains(needle, StringComparison.OrdinalIgnoreCase))
                .Take(limit)
                .Select(row => new MoneySearchHit(row.Id, row.Number, row.Date)),
        ];
    }

    public async Task<IReadOnlyList<MoneySearchHit>> TransfersAsync(string text, int limit, CancellationToken cancellationToken) =>
        await HitsAsync(
            await OneEndSeenAsync(db.MoneyOut.Where(row => row.Kind == MoneyOutKinds.Transfer), cancellationToken),
            text,
            limit,
            cancellationToken);

    public async Task<IReadOnlyList<MoneySearchHit>> OwnerMoneyAsync(string text, int limit, CancellationToken cancellationToken) =>
        await HitsAsync(
            await OneEndSeenAsync(
                db.MoneyOut.Where(row => row.Kind == MoneyOutKinds.OwnerIn || row.Kind == MoneyOutKinds.OwnerOut),
                cancellationToken),
            text,
            limit,
            cancellationToken);

    /// <summary>As the lists of moves: one end in a till of the member's own is enough to see it.</summary>
    private async Task<IQueryable<MoneyOut>> OneEndSeenAsync(IQueryable<MoneyOut> rows, CancellationToken cancellationToken)
    {
        var scope = await dataScope.GetAsync(cancellationToken);
        if (!scope.IsRestricted)
        {
            return rows;
        }

        var own = scope.WarehouseIds.ToList();
        return rows.Where(row => (row.WarehouseId != null && own.Contains(row.WarehouseId.Value))
            || (row.TargetWarehouseId != null && own.Contains(row.TargetWarehouseId.Value)));
    }

    private static async Task<IReadOnlyList<MoneySearchHit>> HitsAsync(
        IQueryable<MoneyOut> rows,
        string text,
        int limit,
        CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(text);
        var pattern = LikePattern.ContainsFolded(text);
        var found = await rows.AsNoTracking()
            .Where(row => row.ReversesId == null && EF.Functions.ILike(row.Number.Replace("ı", "i").Replace("İ", "i"), pattern, "\\"))
            .OrderByDescending(row => row.Date)
            .ThenByDescending(row => row.CreatedAt)
            .Take(limit)
            .Select(row => new { row.Id, row.Number, row.Date, row.SupplierName })
            .ToListAsync(cancellationToken);
        return [.. found.Select(row => new MoneySearchHit(row.Id.Value, row.Number, row.Date, row.SupplierName))];
    }
}
