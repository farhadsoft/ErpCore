using ErpCore.Infrastructure.Persistence;
using ErpCore.SharedKernel;
using Microsoft.AspNetCore.Identity;

namespace ErpCore.Modules.Inventory.Domain;

/// <summary>The actions that close what a transfer has on the way.</summary>
internal static class TransferReceiptKinds
{
    /// <summary>The receiving side records what arrived.</summary>
    public const string Received = "received";

    /// <summary>The sending side confirms goods that came back or never left.</summary>
    public const string Returned = "returned";

    /// <summary>The goods are lost.</summary>
    public const string WrittenOff = "written_off";

    public static IReadOnlyList<string> All { get; } = [Received, Returned, WrittenOff];
}

/// <summary>What happened to a quantity of a sent line in one action.</summary>
internal static class TransferOutcomes
{
    /// <summary>Arrived in good condition and is in the receiving warehouse's stock.</summary>
    public const string Good = "good";

    /// <summary>Arrived damaged and was taken into stock.</summary>
    public const string DamagedIn = "damaged_in";

    /// <summary>Arrived damaged and was sent back: it stays on the way, going back.</summary>
    public const string DamagedBack = "damaged_back";

    /// <summary>Did not arrive: it stays on the way.</summary>
    public const string Short = "short";

    /// <summary>More than was sent, or a wrong item: noted only, it moves no stock.</summary>
    public const string Extra = "extra";

    public const string BackMarked = "back_marked";

    public const string BackUnmarked = "back_unmarked";

    public const string LostOpen = "lost_open";

    public const string LostGoingBack = "lost_going_back";

    public static IReadOnlyList<string> All { get; } =
        [Good, DamagedIn, DamagedBack, Short, Extra, BackMarked, BackUnmarked, LostOpen, LostGoingBack];

    /// <summary>The outcomes that close a quantity: it is no longer on the way.</summary>
    public static IReadOnlyList<string> Closing { get; } = [Good, DamagedIn, BackMarked, BackUnmarked, LostOpen, LostGoingBack];
}

/// <summary>Why a line differed; chosen by the person, never required.</summary>
internal static class TransferReasons
{
    public const string Short = "short";

    public const string Damaged = "damaged";

    public const string WrongGoods = "wrong_goods";

    public const string Extra = "extra";

    public static IReadOnlyList<string> All { get; } = [Short, Damaged, WrongGoods, Extra];
}

/// <summary>
/// One action on a transfer whose goods are on the way: who did what and when. Append-only, like a movement: the table grants the
/// runtime role no UPDATE or DELETE and a trigger refuses both. It keeps no idempotency key; the key table does.
/// </summary>
internal sealed class StockTransferReceipt : ITenantOwned
{
    private StockTransferReceipt()
    {
        Kind = string.Empty;
    }

    public StockTransferReceiptId Id { get; private set; }

    public TenantId TenantId { get; private set; }

    public StockDocumentId DocumentId { get; private set; }

    public string Kind { get; private set; }

    /// <summary>The company's date of the day the action was pressed.</summary>
    public DateOnly ReceiptDate { get; private set; }

    public Guid? RecordedBy { get; private set; }

    public DateTimeOffset RecordedAt { get; private set; }

    /// <summary>The employee who did the action, chosen or the signed-in user's own, as a document records its own.</summary>
    public Guid EmployeeId { get; private set; }

    /// <summary>The employee's name as it was at the action.</summary>
    [PersonalData]
    public string EmployeeName { get; private set; } = string.Empty;

    /// <summary>Free text, so it may name a person.</summary>
    [PersonalData]
    public string? Note { get; private set; }

    public static StockTransferReceipt Create(
        TenantId tenantId,
        StockDocumentId documentId,
        string kind,
        DateOnly receiptDate,
        Guid? userId,
        DateTimeOffset recordedAt,
        Guid employeeId,
        string employeeName,
        string? note) =>
        new()
        {
            Id = StockTransferReceiptId.New(),
            TenantId = tenantId,
            DocumentId = documentId,
            Kind = kind,
            ReceiptDate = receiptDate,
            RecordedBy = userId,
            RecordedAt = recordedAt,
            EmployeeId = employeeId,
            EmployeeName = employeeName,
            Note = note,
        };
}
