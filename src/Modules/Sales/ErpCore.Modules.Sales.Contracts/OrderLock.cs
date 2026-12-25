namespace ErpCore.Modules.Sales.Contracts;

/// <summary>
/// The advisory lock a customer order, and whatever hangs on it, is written under: a part sale, an edit, a deletion, a deletion mark,
/// and every edit, mark and posting of an invoice made from it. Each of them reads what is sold and what is left only after taking
/// it. Any module that writes against an order queues for this same key.
/// </summary>
public static class OrderLock
{
    public static string Key(Guid orderId) => $"order:{orderId}";
}
