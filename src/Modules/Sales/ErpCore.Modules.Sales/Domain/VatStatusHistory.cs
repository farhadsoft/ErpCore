namespace ErpCore.Modules.Sales.Domain;

/// <summary>Which VAT status applies on a document date, from the company's recorded history.</summary>
internal static class VatStatusHistory
{
    /// <summary>
    /// The row with the greatest <see cref="VatStatus.EffectiveFrom"/> on or before <paramref name="date"/> decides; of rows on the
    /// same date the latest recorded wins (then the higher id). With no such row the company is a VAT payer.
    /// </summary>
    public static bool IsPayerOn(IEnumerable<VatStatus> rows, DateOnly date)
    {
        ArgumentNullException.ThrowIfNull(rows);

        var inForce = rows
            .Where(row => row.EffectiveFrom <= date)
            .OrderByDescending(row => row.EffectiveFrom)
            .ThenByDescending(row => row.RecordedAt)
            .ThenByDescending(row => row.Id)
            .FirstOrDefault();

        return inForce?.IsVatPayer ?? true;
    }
}
