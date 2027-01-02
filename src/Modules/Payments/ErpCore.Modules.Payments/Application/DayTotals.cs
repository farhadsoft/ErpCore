using ErpCore.Modules.Payments.Contracts;

namespace ErpCore.Modules.Payments.Application;

/// <summary>How many rows were undone, and what that adds to the money: undoing money taken lowers it, undoing money given back raises it.</summary>
internal sealed record UndoneFigure(int Count, decimal Amount);

/// <summary>
/// The money of one method. <see cref="In"/> and <see cref="Back"/> are what was recorded, both positive and whether or not it was undone
/// later; the undos dated the same day stand apart, so a mistake and its correction both stay visible.
/// </summary>
internal sealed record MethodFigures(decimal In, decimal Back, UndoneFigure Undone)
{
    public decimal Result => In - Back + Undone.Amount;

    /// <summary>The figures of <paramref name="method"/> in rows whose amounts are signed as the payment list signs them.</summary>
    public static MethodFigures Of(IEnumerable<PaymentView> rows, string method)
    {
        var ofMethod = rows.Where(row => row.Method == method).ToList();
        var recorded = ofMethod.Where(row => row.ReversesId is null).ToList();
        var undos = ofMethod.Where(row => row.ReversesId is not null).ToList();
        return new MethodFigures(
            recorded.Where(row => PaymentKinds.IsTaken(row.Kind)).Sum(row => row.Amount),
            -recorded.Where(row => !PaymentKinds.IsTaken(row.Kind)).Sum(row => row.Amount),
            new UndoneFigure(undos.Count, undos.Sum(row => row.Amount)));
    }
}

/// <summary>The three methods side by side.</summary>
internal sealed record MoneyFigures(MethodFigures Cash, MethodFigures Card, MethodFigures Bank)
{
    public static MoneyFigures Of(IReadOnlyCollection<PaymentView> rows) =>
        new(MethodFigures.Of(rows, PaymentMethods.Cash), MethodFigures.Of(rows, PaymentMethods.Card), MethodFigures.Of(rows, PaymentMethods.Bank));
}

/// <summary>What one person recorded at one till; an undo counts for who undid, not for who made the row it takes back.</summary>
internal sealed record PersonFigures(Guid? CreatedBy, Guid? WarehouseId, MoneyFigures Figures);

/// <summary>
/// The money recorded for one date. The totals and the people are summed from <see cref="Rows"/>, so the three always agree.
/// <see cref="OtherDate"/> holds what was entered during that day but dated another one; it is in neither.
/// <see cref="PaidFromAdvances"/> is what invoices used of each order's money that day less what was taken back, and
/// <see cref="PaidFromOpeningAdvances"/> the same of each old advance: no money moved, so no total counts either.
/// </summary>
internal sealed record DayTotals(
    DateOnly Date,
    string Currency,
    MoneyFigures Totals,
    IReadOnlyList<PersonFigures> People,
    IReadOnlyList<PaymentView> Rows,
    IReadOnlyList<PaymentView> OtherDate,
    IReadOnlyList<OrderAmount> PaidFromAdvances,
    IReadOnlyList<OpeningAdvanceAmount> PaidFromOpeningAdvances)
{
    public static DayTotals Of(
        DateOnly date,
        string currency,
        IReadOnlyList<PaymentView> rows,
        IReadOnlyList<PaymentView> otherDate,
        IReadOnlyList<OrderAmount> paidFromAdvances,
        IReadOnlyList<OpeningAdvanceAmount> paidFromOpeningAdvances) => new(
        date,
        currency,
        MoneyFigures.Of(rows),
        [
            .. rows
                .GroupBy(row => (row.CreatedBy, row.WarehouseId))
                .OrderBy(group => group.Key.CreatedBy)
                .ThenBy(group => group.Key.WarehouseId)
                .Select(group => new PersonFigures(group.Key.CreatedBy, group.Key.WarehouseId, MoneyFigures.Of([.. group]))),
        ],
        rows,
        otherDate,
        paidFromAdvances,
        paidFromOpeningAdvances);
}
