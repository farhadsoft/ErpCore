namespace ErpCore.Modules.Inventory.Contracts;

/// <summary>The dates of the company's goods receipts, for the module that sets the day its money and supplier debts start.</summary>
public interface IGoodsReceiptDates
{
    /// <summary>The earliest date before <paramref name="day"/> that a posted receipt carries, or null when there is none.</summary>
    Task<DateOnly?> EarliestBeforeAsync(DateOnly day, CancellationToken cancellationToken);
}
