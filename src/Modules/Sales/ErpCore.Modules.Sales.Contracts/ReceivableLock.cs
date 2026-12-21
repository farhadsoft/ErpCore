namespace ErpCore.Modules.Sales.Contracts;

/// <summary>
/// The advisory lock one invoice's receivable is read and written under. A payment and a credit note on the same invoice both decide
/// from the outstanding amount, so they must queue for one key: the key is the contract, not an implementation detail of either
/// module.
/// </summary>
public static class ReceivableLock
{
    public static string Key(Guid invoiceId) => $"receivable:{invoiceId}";
}
