using ErpCore.Infrastructure.Persistence;
using ErpCore.Modules.Inventory.Contracts;
using ErpCore.SharedKernel;
using Microsoft.AspNetCore.Identity;

namespace ErpCore.Modules.Inventory.Domain;

/// <summary>A draft has no number and moves no stock; a posted document has its movements and never changes again.</summary>
internal enum StockDocumentStatus
{
    Draft,
    Posted,
}

/// <summary>The kinds a stock document can have.</summary>
internal static class StockDocumentKinds
{
    /// <summary>A document older than the headers whose movements did not tell what it was.</summary>
    public const string Legacy = "legacy";

    public static IReadOnlyList<string> All { get; } =
        [StockMovementKinds.Receipt, StockMovementKinds.Issue, StockMovementKinds.Transfer, StockMovementKinds.Opening, Legacy];
}

/// <summary>
/// Where the goods of a transfer sent with "receiving must be confirmed" are. A transfer posted in one step, and every other
/// document, has none: it reads as received.
/// </summary>
internal static class StockTransitStates
{
    /// <summary>Some of what was sent is in no warehouse yet.</summary>
    public const string Open = "open";

    /// <summary>Everything that was sent has been closed.</summary>
    public const string Closed = "closed";
}

/// <summary>The number series of the stock documents; a series is also its own prefix (<c>MD/2026/0001</c>).</summary>
internal static class StockDocumentSeries
{
    public const string Receipt = "MD";

    public const string Issue = "MX";

    public const string Transfer = "YR";

    public const string Count = "IV";

    public const string Opening = "IQ";

    public static string Of(string kind) => kind switch
    {
        StockMovementKinds.Receipt => Receipt,
        StockMovementKinds.Issue => Issue,
        StockMovementKinds.Transfer => Transfer,
        StockMovementKinds.Opening => Opening,
        _ => throw new ArgumentOutOfRangeException(
            nameof(kind), kind, "Only a receipt, an issue, a transfer or opening stock is a stock document."),
    };
}

/// <summary>
/// The header of a receipt, an issue, a transfer or opening stock; its id is the document id its movements carry. Once posted, its number, kind, date,
/// warehouses, supplier, comment and status cannot change, its transit state only goes from open to closed, and the row cannot be deleted: the trigger <c>guard_stock_documents</c> refuses it for every role.
/// A document older than the headers has no number, and the kind <c>legacy</c> when its movements did not tell which one it was.
/// </summary>
internal sealed class StockDocument : ITenantOwned
{
    private StockDocument()
    {
        Kind = string.Empty;
    }

    public StockDocumentId Id { get; private set; }

    public TenantId TenantId { get; private set; }

    public string Kind { get; private set; }

    public StockDocumentStatus Status { get; private set; }

    public string? Number { get; private set; }

    /// <summary>The company's date of posting, or the one chosen for a receipt; a draft without a chosen date has the company's day it was last saved.</summary>
    public DateOnly DocumentDate { get; private set; }

    public WarehouseId WarehouseId { get; private set; }

    /// <summary>The receiving warehouse of a transfer; the other kinds have none.</summary>
    public WarehouseId? TargetWarehouseId { get; private set; }

    /// <summary>
    /// The supplier the goods of a receipt came from (GH #81): a party of the same company, checked at posting.
    /// </summary>
    public Guid? SupplierId { get; private set; }

    /// <summary>The supplier's name as it was at posting, so a posted receipt reads the same after the contact is renamed.</summary>
    [PersonalData]
    public string? SupplierName { get; private set; }

    /// <summary>The number on the supplier's own paper, as typed. Free text, so it may name a person.</summary>
    [PersonalData]
    public string? SupplierDocumentNumber { get; private set; }

    /// <summary>Free text, so it may name a person. Fixed at posting.</summary>
    [PersonalData]
    public string? Comment { get; private set; }

    public bool DeletionMarked { get; private set; }

    public Guid? CreatedBy { get; private set; }

    public DateTimeOffset CreatedAt { get; private set; }

    public Guid? PostedBy { get; private set; }

    public DateTimeOffset? PostedAt { get; private set; }

    /// <summary>
    /// What another module posted a transfer for (<see cref="TransferSourceKinds"/>), with <see cref="SourceId"/>; a transfer of the
    /// inventory routes and every other document has none. Fixed at posting.
    /// </summary>
    public string? SourceKind { get; private set; }

    public Guid? SourceId { get; private set; }

    /// <summary>
    /// Set together and only once, and only on an opening document or a goods receipt (check <c>ck_stock_documents_cancel</c> and the
    /// guard trigger): the document stays posted and its stock is taken back by the movements of <see cref="ReversalDocumentId"/>, which
    /// has no header.
    /// </summary>
    public DateTimeOffset? CancelledAt { get; private set; }

    public Guid? CancelledBy { get; private set; }

    public Guid? ReversalDocumentId { get; private set; }

    /// <summary>The employee who cancelled the opening document, chosen or the signed-in user's own; set with <see cref="CancelledAt"/>.</summary>
    public Guid? CancelledEmployeeId { get; private set; }

    /// <summary>The cancelling employee's name as it was when the document was cancelled.</summary>
    [PersonalData]
    public string? CancelledEmployeeName { get; private set; }

    /// <summary>
    /// Marks an opening document cancelled; <paramref name="reversalDocumentId"/> is the document id of the movements that take its stock
    /// back. The caller holds the row lock and has seen <see cref="CancelledAt"/> empty.
    /// </summary>
    public void Cancel(Guid userId, DateTimeOffset at, Guid reversalDocumentId, Guid employeeId, string employeeName)
    {
        CancelledAt = at;
        CancelledBy = userId;
        ReversalDocumentId = reversalDocumentId;
        CancelledEmployeeId = employeeId;
        CancelledEmployeeName = employeeName;
    }

    /// <summary>
    /// Why a receipt was cancelled (1 to 500 characters); set only with <see cref="CancelledAt"/> on a receipt. The guard trigger lets it
    /// be erased afterwards, never changed.
    /// </summary>
    [PersonalData]
    public string? CancelReason { get; private set; }

    /// <summary>Marks a receipt cancelled, like <see cref="Cancel"/>, and keeps the reason the user gave.</summary>
    public void CancelReceipt(Guid userId, DateTimeOffset at, Guid reversalDocumentId, Guid employeeId, string employeeName, string reason)
    {
        Cancel(userId, at, reversalDocumentId, employeeId, employeeName);
        CancelReason = reason;
    }

    /// <summary>The employee who did the document, chosen or the signed-in user's own; fixed at posting.</summary>
    public Guid? EmployeeId { get; private set; }

    /// <summary>The employee's name as it was when the document was posted; a later rename does not change it.</summary>
    [PersonalData]
    public string? EmployeeName { get; private set; }

    /// <summary>
    /// <see cref="StockTransitStates"/> of a transfer sent in two steps, else empty. It is the one thing that changes on a posted
    /// document besides a cancellation, from open to closed, and only under the row lock of an action on it.
    /// </summary>
    public string? TransitState { get; private set; }

    /// <summary>Every sent quantity is closed. The caller holds the row lock and has seen the state open.</summary>
    public void CloseTransit() => TransitState = StockTransitStates.Closed;

    /// <summary>Goes up with every change of a draft and with its posting, so a screen that holds an older one is refused.</summary>
    public int Version { get; private set; } = 1;

    public bool IsDraft => Status == StockDocumentStatus.Draft;

    /// <summary>
    /// A receipt or a transfer that is saved and not posted: it has no number, moves no stock, and its lines are
    /// <see cref="StockDocumentDraftLine"/>. The context leaves it out of every read that does not ask for it.
    /// </summary>
    public static StockDocument CreateDraft(
        TenantId tenantId,
        string kind,
        StockDraftHeader header,
        Guid? userId,
        DateTimeOffset now)
    {
        if (!StockDraftKinds.Contains(kind))
        {
            throw new ArgumentOutOfRangeException(nameof(kind), kind, "Only a receipt or a transfer is saved as a draft.");
        }

        var draft = new StockDocument
        {
            Id = StockDocumentId.New(),
            TenantId = tenantId,
            Kind = kind,
            Status = StockDocumentStatus.Draft,
            CreatedBy = userId,
            CreatedAt = now,
        };
        draft.Take(header);
        return draft;
    }

    /// <summary>Replaces what the draft says. The caller holds the row lock and has checked the version.</summary>
    public void Change(StockDraftHeader header)
    {
        RequireDraft();
        Take(header);
        Version++;
    }

    /// <summary>Marks the draft for deletion or takes the mark off; asking for what is already so changes nothing.</summary>
    public void SetDeletionMark(bool marked)
    {
        RequireDraft();
        if (DeletionMarked != marked)
        {
            DeletionMarked = marked;
            Version++;
        }
    }

    /// <summary>
    /// The draft becomes the posted document, under the same id: its movements carry it. Who saved it first, and when, stays. The
    /// caller holds the row lock and posted the stock on the same transaction.
    /// </summary>
    public void Post(
        string number,
        DateOnly documentDate,
        Guid? userId,
        DateTimeOffset postedAt,
        Guid employeeId,
        string employeeName,
        string? supplierName,
        bool onTheWay)
    {
        RequireDraft();
        if (DeletionMarked)
        {
            throw new InvalidOperationException("A draft marked for deletion is not posted.");
        }

        Status = StockDocumentStatus.Posted;
        Number = number;
        DocumentDate = documentDate;
        PostedBy = userId;
        PostedAt = postedAt;
        EmployeeId = employeeId;
        EmployeeName = employeeName;
        SupplierName = supplierName;
        TransitState = onTheWay ? StockTransitStates.Open : null;
        Version++;
    }

    private void Take(StockDraftHeader header)
    {
        DocumentDate = header.Date;
        WarehouseId = header.WarehouseId;
        TargetWarehouseId = header.TargetWarehouseId;
        SupplierId = header.SupplierId;
        SupplierName = header.SupplierName;
        SupplierDocumentNumber = header.SupplierDocumentNumber;
        Comment = header.Comment;
        EmployeeId = header.EmployeeId;
        EmployeeName = header.EmployeeName;
    }

    private void RequireDraft()
    {
        if (!IsDraft)
        {
            throw new InvalidOperationException("A posted stock document does not change.");
        }
    }

    /// <summary>A document created and posted in one step.</summary>
    public static StockDocument CreatePosted(
        StockDocumentId id,
        TenantId tenantId,
        string kind,
        string number,
        DateOnly documentDate,
        WarehouseId warehouseId,
        WarehouseId? targetWarehouseId,
        Guid? userId,
        DateTimeOffset postedAt,
        Guid employeeId,
        string employeeName,
        Guid? supplierId,
        string? supplierName,
        string? supplierDocumentNumber,
        string? comment,
        bool onTheWay = false,
        TransferSource? source = null) =>
        new()
        {
            Id = id,
            TenantId = tenantId,
            Kind = kind,
            Status = StockDocumentStatus.Posted,
            Number = number,
            DocumentDate = documentDate,
            WarehouseId = warehouseId,
            TargetWarehouseId = targetWarehouseId,
            CreatedBy = userId,
            CreatedAt = postedAt,
            PostedBy = userId,
            PostedAt = postedAt,
            EmployeeId = employeeId,
            EmployeeName = employeeName,
            TransitState = onTheWay ? StockTransitStates.Open : null,
            SupplierId = supplierId,
            SupplierName = supplierName,
            SupplierDocumentNumber = supplierDocumentNumber,
            Comment = comment,
            SourceKind = source?.Kind,
            SourceId = source?.Id,
        };
}
