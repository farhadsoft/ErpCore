using ErpCore.Modules.Inventory.Contracts;
using ErpCore.Modules.Ledger.Contracts;
using ErpCore.Modules.Parties.Contracts;
using ErpCore.Modules.Payments.Contracts;
using ErpCore.Modules.Sales.Contracts;
using ErpCore.SharedKernel;

namespace ErpCore.IntegrationTests.Messaging;

/// <summary>
/// Every event as a release stored it, with what it means. A release that changes the shape of an event adds its own sample and
/// leaves the older ones: a company can upgrade with messages of any of them still waiting.
/// The 0.1.6 samples were not captured from a running 0.1.6: they are its events (unchanged since that release) as Wolverine's
/// serializer writes them without settings of ours, which is how 0.1.6 stored them.
/// The expenses and the customer advances first ship in 0.1.8, where nothing publishes the advances yet. The customers' old debts
/// first ship in 0.1.9, the opening money in 0.1.10, the money moves, the owner's money and what suppliers are paid in 0.1.11, and so
/// does the receipt cancel's receipt cost, where nothing publishes it yet.
/// The warehouse rename (the retail buyer of a shop follows it) first ships in 0.1.11 as well.
/// A payment of an old debt, with no invoice, ships in 0.1.11 too.
/// </summary>
internal static class StoredEvents
{
    private static readonly Currency Azn = new("AZN");
    private static readonly TenantId Company = new(new Guid("0199f000-0000-7000-8000-000000000001"));
    private static readonly DateOnly Day = new(2026, 12, 24);
    private static readonly DateTimeOffset At = new(2026, 12, 24, 21, 30, 0, TimeSpan.FromHours(4));

    public static IReadOnlyList<(string Release, object Event, string Json)> All { get; } =
    [
        (
            "0.1.6",
            new StockMoved(new Guid("0199f000-0000-7000-8000-000000000002"), Company, new Guid("0199f000-0000-7000-8000-000000000003"), "sale", new Guid("0199f000-0000-7000-8000-000000000004"), new Guid("0199f000-0000-7000-8000-000000000005"), -2.5m, new Money(-25.00m, Azn), At, "sales:invoice:0199f000-0000-7000-8000-000000000006", new Guid("0199f000-0000-7000-8000-000000000009"), Day, new Guid("0199f000-0000-7000-8000-000000000007")),
            """
            {"movementId":"0199f000-0000-7000-8000-000000000002","tenantId":{"value":"0199f000-0000-7000-8000-000000000001"},"documentId":"0199f000-0000-7000-8000-000000000003","kind":"sale","warehouseId":"0199f000-0000-7000-8000-000000000004","productId":"0199f000-0000-7000-8000-000000000005","quantity":-2.5,"totalCost":{"amount":-25.00,"currency":{"code":"AZN"}},"occurredAt":"2026-12-24T21:30:00+04:00","sourceKey":"sales:invoice:0199f000-0000-7000-8000-000000000006","actorUserId":"0199f000-0000-7000-8000-000000000009","documentDate":"2026-12-24","reversesMovementId":"0199f000-0000-7000-8000-000000000007"}
            """),
        (
            "0.1.11",
            new StockMoved(new Guid("0199f000-0000-7000-8000-000000000002"), Company, new Guid("0199f000-0000-7000-8000-000000000003"), StockMovementKinds.ReceiptCancel, new Guid("0199f000-0000-7000-8000-000000000004"), new Guid("0199f000-0000-7000-8000-000000000005"), -10m, new Money(-150.00m, Azn), At, null, new Guid("0199f000-0000-7000-8000-000000000009"), Day, null, new Money(200.00m, Azn)),
            """
            {"movementId":"0199f000-0000-7000-8000-000000000002","tenantId":{"value":"0199f000-0000-7000-8000-000000000001"},"documentId":"0199f000-0000-7000-8000-000000000003","kind":"receipt_cancel","warehouseId":"0199f000-0000-7000-8000-000000000004","productId":"0199f000-0000-7000-8000-000000000005","quantity":-10,"totalCost":{"amount":-150.00,"currency":{"code":"AZN"}},"occurredAt":"2026-12-24T21:30:00+04:00","sourceKey":null,"actorUserId":"0199f000-0000-7000-8000-000000000009","documentDate":"2026-12-24","reversesMovementId":null,"receiptCost":{"amount":200.00,"currency":{"code":"AZN"}}}
            """),
        (
            "0.1.6",
            new JournalEntryPosted(new Guid("0199f000-0000-7000-8000-000000000002"), Company, new Guid("0199f000-0000-7000-8000-000000000009")),
            """
            {"entryId":"0199f000-0000-7000-8000-000000000002","tenantId":{"value":"0199f000-0000-7000-8000-000000000001"},"actorUserId":"0199f000-0000-7000-8000-000000000009"}
            """),
        (
            "0.1.6",
            new PartyCreated(new Guid("0199f000-0000-7000-8000-000000000002"), Company, IsCustomer: true, IsSupplier: true, new Guid("0199f000-0000-7000-8000-000000000009")),
            """
            {"partyId":"0199f000-0000-7000-8000-000000000002","tenantId":{"value":"0199f000-0000-7000-8000-000000000001"},"isCustomer":true,"isSupplier":true,"actorUserId":"0199f000-0000-7000-8000-000000000009"}
            """),
        (
            "0.1.6",
            new PaymentRecorded(new Guid("0199f000-0000-7000-8000-000000000002"), Company, new Guid("0199f000-0000-7000-8000-000000000003"), Day, "bank", new Money(118.00m, Azn), new Guid("0199f000-0000-7000-8000-000000000009")),
            """
            {"paymentId":"0199f000-0000-7000-8000-000000000002","tenantId":{"value":"0199f000-0000-7000-8000-000000000001"},"invoiceId":"0199f000-0000-7000-8000-000000000003","paymentDate":"2026-12-24","method":"bank","amount":{"amount":118.00,"currency":{"code":"AZN"}},"actorUserId":"0199f000-0000-7000-8000-000000000009"}
            """),
        (
            "0.1.6",
            new PaymentRefunded(new Guid("0199f000-0000-7000-8000-000000000002"), Company, new Guid("0199f000-0000-7000-8000-000000000003"), Day, "bank", new Money(118.00m, Azn), new Guid("0199f000-0000-7000-8000-000000000009")),
            """
            {"refundId":"0199f000-0000-7000-8000-000000000002","tenantId":{"value":"0199f000-0000-7000-8000-000000000001"},"invoiceId":"0199f000-0000-7000-8000-000000000003","refundDate":"2026-12-24","method":"bank","amount":{"amount":118.00,"currency":{"code":"AZN"}},"actorUserId":"0199f000-0000-7000-8000-000000000009"}
            """),
        (
            "0.1.6",
            new PaymentReversed(new Guid("0199f000-0000-7000-8000-000000000002"), Company, new Guid("0199f000-0000-7000-8000-000000000003"), new Guid("0199f000-0000-7000-8000-000000000004"), Day, "bank", new Money(118.00m, Azn), new Guid("0199f000-0000-7000-8000-000000000009")),
            """
            {"reversalId":"0199f000-0000-7000-8000-000000000002","tenantId":{"value":"0199f000-0000-7000-8000-000000000001"},"originalPaymentId":"0199f000-0000-7000-8000-000000000003","invoiceId":"0199f000-0000-7000-8000-000000000004","reversalDate":"2026-12-24","method":"bank","amount":{"amount":118.00,"currency":{"code":"AZN"}},"actorUserId":"0199f000-0000-7000-8000-000000000009"}
            """),
        (
            "0.1.6",
            new RefundReversed(new Guid("0199f000-0000-7000-8000-000000000002"), Company, new Guid("0199f000-0000-7000-8000-000000000003"), new Guid("0199f000-0000-7000-8000-000000000004"), Day, "bank", new Money(118.00m, Azn), new Guid("0199f000-0000-7000-8000-000000000009")),
            """
            {"reversalId":"0199f000-0000-7000-8000-000000000002","tenantId":{"value":"0199f000-0000-7000-8000-000000000001"},"originalRefundId":"0199f000-0000-7000-8000-000000000003","invoiceId":"0199f000-0000-7000-8000-000000000004","reversalDate":"2026-12-24","method":"bank","amount":{"amount":118.00,"currency":{"code":"AZN"}},"actorUserId":"0199f000-0000-7000-8000-000000000009"}
            """),
        (
            "0.1.6",
            new SalesInvoicePosted(new Guid("0199f000-0000-7000-8000-000000000002"), Company, "FV 1/12/2026", Day, new Guid("0199f000-0000-7000-8000-000000000003"), new Money(100.00m, Azn), new Money(18.00m, Azn), new Money(118.00m, Azn), [new SalesPostingLine("goods", "18", new Money(100.00m, Azn), new Money(18.00m, Azn))], new Money(60.00m, Azn), new Guid("0199f000-0000-7000-8000-000000000009")),
            """
            {"invoiceId":"0199f000-0000-7000-8000-000000000002","tenantId":{"value":"0199f000-0000-7000-8000-000000000001"},"number":"FV 1/12/2026","issueDate":"2026-12-24","customerId":"0199f000-0000-7000-8000-000000000003","net":{"amount":100.00,"currency":{"code":"AZN"}},"vat":{"amount":18.00,"currency":{"code":"AZN"}},"gross":{"amount":118.00,"currency":{"code":"AZN"}},"lines":[{"productKind":"goods","vatRateCode":"18","net":{"amount":100.00,"currency":{"code":"AZN"}},"vat":{"amount":18.00,"currency":{"code":"AZN"}}}],"costOfGoods":{"amount":60.00,"currency":{"code":"AZN"}},"actorUserId":"0199f000-0000-7000-8000-000000000009"}
            """),
        (
            "0.1.6",
            new SalesCreditNotePosted(new Guid("0199f000-0000-7000-8000-000000000002"), new Guid("0199f000-0000-7000-8000-000000000004"), Company, "KOR 1/12/2026", Day, new Guid("0199f000-0000-7000-8000-000000000003"), new Money(100.00m, Azn), new Money(18.00m, Azn), new Money(118.00m, Azn), [new SalesPostingLine("goods", "18", new Money(100.00m, Azn), new Money(18.00m, Azn))], new Money(60.00m, Azn), new Guid("0199f000-0000-7000-8000-000000000009")),
            """
            {"creditNoteId":"0199f000-0000-7000-8000-000000000002","invoiceId":"0199f000-0000-7000-8000-000000000004","tenantId":{"value":"0199f000-0000-7000-8000-000000000001"},"number":"KOR 1/12/2026","issueDate":"2026-12-24","customerId":"0199f000-0000-7000-8000-000000000003","net":{"amount":100.00,"currency":{"code":"AZN"}},"vat":{"amount":18.00,"currency":{"code":"AZN"}},"gross":{"amount":118.00,"currency":{"code":"AZN"}},"lines":[{"productKind":"goods","vatRateCode":"18","net":{"amount":100.00,"currency":{"code":"AZN"}},"vat":{"amount":18.00,"currency":{"code":"AZN"}}}],"costOfGoods":{"amount":60.00,"currency":{"code":"AZN"}},"actorUserId":"0199f000-0000-7000-8000-000000000009"}
            """),
        (
            "0.1.8",
            new ExpenseRecorded(new Guid("0199f000-0000-7000-8000-000000000002"), Company, "XR/2026/0001", "rent", Day, "cash", new Money(118.00m, Azn), new Guid("0199f000-0000-7000-8000-000000000009")),
            """
            {"expenseId":"0199f000-0000-7000-8000-000000000002","tenantId":{"value":"0199f000-0000-7000-8000-000000000001"},"number":"XR/2026/0001","category":"rent","expenseDate":"2026-12-24","method":"cash","amount":{"amount":118.00,"currency":{"code":"AZN"}},"actorUserId":"0199f000-0000-7000-8000-000000000009"}
            """),
        (
            "0.1.8",
            new ExpenseReversed(new Guid("0199f000-0000-7000-8000-000000000002"), Company, new Guid("0199f000-0000-7000-8000-000000000003"), Day, "cash", new Money(118.00m, Azn), new Guid("0199f000-0000-7000-8000-000000000009")),
            """
            {"reversalId":"0199f000-0000-7000-8000-000000000002","tenantId":{"value":"0199f000-0000-7000-8000-000000000001"},"originalExpenseId":"0199f000-0000-7000-8000-000000000003","reversalDate":"2026-12-24","method":"cash","amount":{"amount":118.00,"currency":{"code":"AZN"}},"actorUserId":"0199f000-0000-7000-8000-000000000009"}
            """),
        (
            "0.1.11",
            new MoneyTransferred(new Guid("0199f000-0000-7000-8000-000000000002"), Company, "PK/2026/0001", Day, "cash", "bank", new Money(118.00m, Azn), new Guid("0199f000-0000-7000-8000-000000000009")),
            """
            {"transferId":"0199f000-0000-7000-8000-000000000002","tenantId":{"value":"0199f000-0000-7000-8000-000000000001"},"number":"PK/2026/0001","transferDate":"2026-12-24","fromMethod":"cash","toMethod":"bank","amount":{"amount":118.00,"currency":{"code":"AZN"}},"actorUserId":"0199f000-0000-7000-8000-000000000009"}
            """),
        (
            "0.1.11",
            new MoneyTransferReversed(new Guid("0199f000-0000-7000-8000-000000000002"), Company, new Guid("0199f000-0000-7000-8000-000000000003"), Day, "cash", "bank", new Money(118.00m, Azn), new Guid("0199f000-0000-7000-8000-000000000009")),
            """
            {"reversalId":"0199f000-0000-7000-8000-000000000002","tenantId":{"value":"0199f000-0000-7000-8000-000000000001"},"originalTransferId":"0199f000-0000-7000-8000-000000000003","reversalDate":"2026-12-24","fromMethod":"cash","toMethod":"bank","amount":{"amount":118.00,"currency":{"code":"AZN"}},"actorUserId":"0199f000-0000-7000-8000-000000000009"}
            """),
        (
            "0.1.11",
            new OwnerMoneyRecorded(new Guid("0199f000-0000-7000-8000-000000000002"), Company, "SP/2026/0001", Day, true, "cash", new Money(118.00m, Azn), new Guid("0199f000-0000-7000-8000-000000000009")),
            """
            {"ownerMoneyId":"0199f000-0000-7000-8000-000000000002","tenantId":{"value":"0199f000-0000-7000-8000-000000000001"},"number":"SP/2026/0001","moneyDate":"2026-12-24","moneyIn":true,"method":"cash","amount":{"amount":118.00,"currency":{"code":"AZN"}},"actorUserId":"0199f000-0000-7000-8000-000000000009"}
            """),
        (
            "0.1.11",
            new OwnerMoneyReversed(new Guid("0199f000-0000-7000-8000-000000000002"), Company, new Guid("0199f000-0000-7000-8000-000000000003"), Day, true, "cash", new Money(118.00m, Azn), new Guid("0199f000-0000-7000-8000-000000000009")),
            """
            {"reversalId":"0199f000-0000-7000-8000-000000000002","tenantId":{"value":"0199f000-0000-7000-8000-000000000001"},"originalOwnerMoneyId":"0199f000-0000-7000-8000-000000000003","reversalDate":"2026-12-24","moneyIn":true,"method":"cash","amount":{"amount":118.00,"currency":{"code":"AZN"}},"actorUserId":"0199f000-0000-7000-8000-000000000009"}
            """),
        (
            "0.1.11",
            new SupplierPaid(new Guid("0199f000-0000-7000-8000-000000000002"), Company, new Guid("0199f000-0000-7000-8000-000000000003"), "TO/2026/0001", Day, "cash", new Money(118.00m, Azn), new Guid("0199f000-0000-7000-8000-000000000009")),
            """
            {"paymentId":"0199f000-0000-7000-8000-000000000002","tenantId":{"value":"0199f000-0000-7000-8000-000000000001"},"supplierId":"0199f000-0000-7000-8000-000000000003","number":"TO/2026/0001","paymentDate":"2026-12-24","method":"cash","amount":{"amount":118.00,"currency":{"code":"AZN"}},"actorUserId":"0199f000-0000-7000-8000-000000000009"}
            """),
        (
            "0.1.11",
            new SupplierPaymentReversed(new Guid("0199f000-0000-7000-8000-000000000002"), Company, new Guid("0199f000-0000-7000-8000-000000000003"), new Guid("0199f000-0000-7000-8000-000000000004"), Day, "cash", new Money(118.00m, Azn), new Guid("0199f000-0000-7000-8000-000000000009")),
            """
            {"reversalId":"0199f000-0000-7000-8000-000000000002","tenantId":{"value":"0199f000-0000-7000-8000-000000000001"},"originalPaymentId":"0199f000-0000-7000-8000-000000000003","supplierId":"0199f000-0000-7000-8000-000000000004","reversalDate":"2026-12-24","method":"cash","amount":{"amount":118.00,"currency":{"code":"AZN"}},"actorUserId":"0199f000-0000-7000-8000-000000000009"}
            """),
        (
            "0.1.11",
            new SupplierOpeningDebtRecorded(new Guid("0199f000-0000-7000-8000-000000000002"), Company, new Guid("0199f000-0000-7000-8000-000000000003"), Day, new Money(118.00m, Azn), new Guid("0199f000-0000-7000-8000-000000000009")),
            """
            {"debtId":"0199f000-0000-7000-8000-000000000002","tenantId":{"value":"0199f000-0000-7000-8000-000000000001"},"supplierId":"0199f000-0000-7000-8000-000000000003","entryDate":"2026-12-24","amount":{"amount":118.00,"currency":{"code":"AZN"}},"actorUserId":"0199f000-0000-7000-8000-000000000009"}
            """),
        (
            "0.1.11",
            new SupplierOpeningDebtReversed(new Guid("0199f000-0000-7000-8000-000000000002"), Company, new Guid("0199f000-0000-7000-8000-000000000003"), Day, new Money(118.00m, Azn), new Guid("0199f000-0000-7000-8000-000000000009")),
            """
            {"reversalId":"0199f000-0000-7000-8000-000000000002","tenantId":{"value":"0199f000-0000-7000-8000-000000000001"},"originalDebtId":"0199f000-0000-7000-8000-000000000003","reversalDate":"2026-12-24","amount":{"amount":118.00,"currency":{"code":"AZN"}},"actorUserId":"0199f000-0000-7000-8000-000000000009"}
            """),
        (
            "0.1.8",
            new AdvanceReceived(new Guid("0199f000-0000-7000-8000-000000000002"), Company, new Guid("0199f000-0000-7000-8000-000000000003"), Day, "cash", new Money(50.00m, Azn), new Guid("0199f000-0000-7000-8000-000000000009")),
            """
            {"advanceId":"0199f000-0000-7000-8000-000000000002","tenantId":{"value":"0199f000-0000-7000-8000-000000000001"},"orderId":"0199f000-0000-7000-8000-000000000003","advanceDate":"2026-12-24","method":"cash","amount":{"amount":50.00,"currency":{"code":"AZN"}},"actorUserId":"0199f000-0000-7000-8000-000000000009"}
            """),
        (
            "0.1.8",
            new AdvanceRefunded(new Guid("0199f000-0000-7000-8000-000000000002"), Company, new Guid("0199f000-0000-7000-8000-000000000003"), Day, "cash", new Money(50.00m, Azn), new Guid("0199f000-0000-7000-8000-000000000009")),
            """
            {"refundId":"0199f000-0000-7000-8000-000000000002","tenantId":{"value":"0199f000-0000-7000-8000-000000000001"},"orderId":"0199f000-0000-7000-8000-000000000003","refundDate":"2026-12-24","method":"cash","amount":{"amount":50.00,"currency":{"code":"AZN"}},"actorUserId":"0199f000-0000-7000-8000-000000000009"}
            """),
        (
            "0.1.8",
            new AdvanceReversed(new Guid("0199f000-0000-7000-8000-000000000002"), Company, new Guid("0199f000-0000-7000-8000-000000000003"), "received", new Guid("0199f000-0000-7000-8000-000000000004"), Day, "cash", new Money(50.00m, Azn), new Guid("0199f000-0000-7000-8000-000000000009")),
            """
            {"reversalId":"0199f000-0000-7000-8000-000000000002","tenantId":{"value":"0199f000-0000-7000-8000-000000000001"},"originalAdvanceId":"0199f000-0000-7000-8000-000000000003","originalKind":"received","orderId":"0199f000-0000-7000-8000-000000000004","reversalDate":"2026-12-24","method":"cash","amount":{"amount":50.00,"currency":{"code":"AZN"}},"actorUserId":"0199f000-0000-7000-8000-000000000009"}
            """),
        (
            "0.1.8",
            new AdvanceApplied(new Guid("0199f000-0000-7000-8000-000000000002"), Company, new Guid("0199f000-0000-7000-8000-000000000003"), new Guid("0199f000-0000-7000-8000-000000000004"), Day, new Money(50.00m, Azn), new Guid("0199f000-0000-7000-8000-000000000009")),
            """
            {"applicationId":"0199f000-0000-7000-8000-000000000002","tenantId":{"value":"0199f000-0000-7000-8000-000000000001"},"orderId":"0199f000-0000-7000-8000-000000000003","invoiceId":"0199f000-0000-7000-8000-000000000004","applicationDate":"2026-12-24","amount":{"amount":50.00,"currency":{"code":"AZN"}},"actorUserId":"0199f000-0000-7000-8000-000000000009"}
            """),
        (
            "0.1.8",
            new AdvanceApplicationReversed(new Guid("0199f000-0000-7000-8000-000000000002"), Company, new Guid("0199f000-0000-7000-8000-000000000003"), new Guid("0199f000-0000-7000-8000-000000000004"), new Guid("0199f000-0000-7000-8000-000000000005"), Day, new Money(50.00m, Azn), new Guid("0199f000-0000-7000-8000-000000000009")),
            """
            {"reversalId":"0199f000-0000-7000-8000-000000000002","tenantId":{"value":"0199f000-0000-7000-8000-000000000001"},"originalApplicationId":"0199f000-0000-7000-8000-000000000003","orderId":"0199f000-0000-7000-8000-000000000004","invoiceId":"0199f000-0000-7000-8000-000000000005","reversalDate":"2026-12-24","amount":{"amount":50.00,"currency":{"code":"AZN"}},"actorUserId":"0199f000-0000-7000-8000-000000000009"}
            """),
        (
            "0.1.18",
            new AdvanceRefunded(new Guid("0199f000-0000-7000-8000-000000000002"), Company, null, Day, "cash", new Money(50.00m, Azn), new Guid("0199f000-0000-7000-8000-000000000009"), new Guid("0199f000-0000-7000-8000-000000000005")),
            """
            {"refundId":"0199f000-0000-7000-8000-000000000002","tenantId":{"value":"0199f000-0000-7000-8000-000000000001"},"orderId":null,"refundDate":"2026-12-24","method":"cash","amount":{"amount":50.00,"currency":{"code":"AZN"}},"actorUserId":"0199f000-0000-7000-8000-000000000009","openingAdvanceId":"0199f000-0000-7000-8000-000000000005"}
            """),
        (
            "0.1.18",
            new AdvanceReversed(new Guid("0199f000-0000-7000-8000-000000000002"), Company, new Guid("0199f000-0000-7000-8000-000000000003"), "refund", null, Day, "cash", new Money(50.00m, Azn), new Guid("0199f000-0000-7000-8000-000000000009"), new Guid("0199f000-0000-7000-8000-000000000005")),
            """
            {"reversalId":"0199f000-0000-7000-8000-000000000002","tenantId":{"value":"0199f000-0000-7000-8000-000000000001"},"originalAdvanceId":"0199f000-0000-7000-8000-000000000003","originalKind":"refund","orderId":null,"reversalDate":"2026-12-24","method":"cash","amount":{"amount":50.00,"currency":{"code":"AZN"}},"actorUserId":"0199f000-0000-7000-8000-000000000009","openingAdvanceId":"0199f000-0000-7000-8000-000000000005"}
            """),
        (
            "0.1.18",
            new AdvanceApplied(new Guid("0199f000-0000-7000-8000-000000000002"), Company, null, new Guid("0199f000-0000-7000-8000-000000000004"), Day, new Money(50.00m, Azn), new Guid("0199f000-0000-7000-8000-000000000009"), new Guid("0199f000-0000-7000-8000-000000000005")),
            """
            {"applicationId":"0199f000-0000-7000-8000-000000000002","tenantId":{"value":"0199f000-0000-7000-8000-000000000001"},"orderId":null,"invoiceId":"0199f000-0000-7000-8000-000000000004","applicationDate":"2026-12-24","amount":{"amount":50.00,"currency":{"code":"AZN"}},"actorUserId":"0199f000-0000-7000-8000-000000000009","openingAdvanceId":"0199f000-0000-7000-8000-000000000005"}
            """),
        (
            "0.1.18",
            new AdvanceApplicationReversed(new Guid("0199f000-0000-7000-8000-000000000002"), Company, new Guid("0199f000-0000-7000-8000-000000000003"), null, new Guid("0199f000-0000-7000-8000-000000000005"), Day, new Money(50.00m, Azn), new Guid("0199f000-0000-7000-8000-000000000009"), new Guid("0199f000-0000-7000-8000-000000000006")),
            """
            {"reversalId":"0199f000-0000-7000-8000-000000000002","tenantId":{"value":"0199f000-0000-7000-8000-000000000001"},"originalApplicationId":"0199f000-0000-7000-8000-000000000003","orderId":null,"invoiceId":"0199f000-0000-7000-8000-000000000005","reversalDate":"2026-12-24","amount":{"amount":50.00,"currency":{"code":"AZN"}},"actorUserId":"0199f000-0000-7000-8000-000000000009","openingAdvanceId":"0199f000-0000-7000-8000-000000000006"}
            """),
        (
            "0.1.10",
            new OpeningMoneyRecorded(new Guid("0199f000-0000-7000-8000-000000000002"), Company, Day, "cash", new Money(120.50m, Azn), new Guid("0199f000-0000-7000-8000-000000000009")),
            """
            {"openingId":"0199f000-0000-7000-8000-000000000002","tenantId":{"value":"0199f000-0000-7000-8000-000000000001"},"openingDate":"2026-12-24","method":"cash","amount":{"amount":120.50,"currency":{"code":"AZN"}},"actorUserId":"0199f000-0000-7000-8000-000000000009"}
            """),
        (
            "0.1.10",
            new OpeningMoneyReversed(new Guid("0199f000-0000-7000-8000-000000000002"), Company, new Guid("0199f000-0000-7000-8000-000000000003"), Day, "cash", new Money(120.50m, Azn), new Guid("0199f000-0000-7000-8000-000000000009")),
            """
            {"reversalId":"0199f000-0000-7000-8000-000000000002","tenantId":{"value":"0199f000-0000-7000-8000-000000000001"},"originalOpeningId":"0199f000-0000-7000-8000-000000000003","reversalDate":"2026-12-24","method":"cash","amount":{"amount":120.50,"currency":{"code":"AZN"}},"actorUserId":"0199f000-0000-7000-8000-000000000009"}
            """),
        (
            "0.1.11",
            new PaymentRecorded(new Guid("0199f000-0000-7000-8000-000000000002"), Company, null, Day, "cash", new Money(50.00m, Azn), new Guid("0199f000-0000-7000-8000-000000000009"), new Guid("0199f000-0000-7000-8000-000000000003")),
            """
            {"paymentId":"0199f000-0000-7000-8000-000000000002","tenantId":{"value":"0199f000-0000-7000-8000-000000000001"},"invoiceId":null,"paymentDate":"2026-12-24","method":"cash","amount":{"amount":50.00,"currency":{"code":"AZN"}},"actorUserId":"0199f000-0000-7000-8000-000000000009","openingDebtId":"0199f000-0000-7000-8000-000000000003"}
            """),
        (
            "0.1.11",
            new PaymentReversed(new Guid("0199f000-0000-7000-8000-000000000002"), Company, new Guid("0199f000-0000-7000-8000-000000000003"), null, Day, "cash", new Money(50.00m, Azn), new Guid("0199f000-0000-7000-8000-000000000009"), new Guid("0199f000-0000-7000-8000-000000000004")),
            """
            {"reversalId":"0199f000-0000-7000-8000-000000000002","tenantId":{"value":"0199f000-0000-7000-8000-000000000001"},"originalPaymentId":"0199f000-0000-7000-8000-000000000003","invoiceId":null,"reversalDate":"2026-12-24","method":"cash","amount":{"amount":50.00,"currency":{"code":"AZN"}},"actorUserId":"0199f000-0000-7000-8000-000000000009","openingDebtId":"0199f000-0000-7000-8000-000000000004"}
            """),
        (
            "0.1.9",
            new CustomerOpeningDebtRecorded(new Guid("0199f000-0000-7000-8000-000000000002"), Company, new Guid("0199f000-0000-7000-8000-000000000003"), "INV-17", Day, new Money(50.00m, Azn), new Guid("0199f000-0000-7000-8000-000000000009")),
            """
            {"debtId":"0199f000-0000-7000-8000-000000000002","tenantId":{"value":"0199f000-0000-7000-8000-000000000001"},"customerId":"0199f000-0000-7000-8000-000000000003","number":"INV-17","entryDate":"2026-12-24","amount":{"amount":50.00,"currency":{"code":"AZN"}},"actorUserId":"0199f000-0000-7000-8000-000000000009"}
            """),
        (
            "0.1.9",
            new CustomerOpeningDebtReversed(new Guid("0199f000-0000-7000-8000-000000000002"), Company, new Guid("0199f000-0000-7000-8000-000000000003"), Day, new Money(50.00m, Azn), new Guid("0199f000-0000-7000-8000-000000000009")),
            """
            {"reversalId":"0199f000-0000-7000-8000-000000000002","tenantId":{"value":"0199f000-0000-7000-8000-000000000001"},"originalDebtId":"0199f000-0000-7000-8000-000000000003","reversalDate":"2026-12-24","amount":{"amount":50.00,"currency":{"code":"AZN"}},"actorUserId":"0199f000-0000-7000-8000-000000000009"}
            """),
        (
            "0.1.18",
            new CustomerOpeningAdvanceRecorded(new Guid("0199f000-0000-7000-8000-000000000002"), Company, new Guid("0199f000-0000-7000-8000-000000000003"), "AV-17", Day, new Money(50.00m, Azn), new Guid("0199f000-0000-7000-8000-000000000009")),
            """
            {"advanceId":"0199f000-0000-7000-8000-000000000002","tenantId":{"value":"0199f000-0000-7000-8000-000000000001"},"customerId":"0199f000-0000-7000-8000-000000000003","number":"AV-17","entryDate":"2026-12-24","amount":{"amount":50.00,"currency":{"code":"AZN"}},"actorUserId":"0199f000-0000-7000-8000-000000000009"}
            """),
        (
            "0.1.18",
            new CustomerOpeningAdvanceReversed(new Guid("0199f000-0000-7000-8000-000000000002"), Company, new Guid("0199f000-0000-7000-8000-000000000003"), Day, new Money(50.00m, Azn), new Guid("0199f000-0000-7000-8000-000000000009")),
            """
            {"reversalId":"0199f000-0000-7000-8000-000000000002","tenantId":{"value":"0199f000-0000-7000-8000-000000000001"},"originalAdvanceId":"0199f000-0000-7000-8000-000000000003","reversalDate":"2026-12-24","amount":{"amount":50.00,"currency":{"code":"AZN"}},"actorUserId":"0199f000-0000-7000-8000-000000000009"}
            """),
        (
            "0.1.11",
            new WarehouseRenamed(new Guid("0199f000-0000-7000-8000-000000000002"), Company, new Guid("0199f000-0000-7000-8000-000000000009")),
            """
            {"warehouseId":"0199f000-0000-7000-8000-000000000002","tenantId":{"value":"0199f000-0000-7000-8000-000000000001"},"actorUserId":"0199f000-0000-7000-8000-000000000009"}
            """),
        (
            "0.1.13",
            new WarehouseBecameShop(new Guid("0199f000-0000-7000-8000-000000000002"), Company, new Guid("0199f000-0000-7000-8000-000000000009")),
            """
            {"warehouseId":"0199f000-0000-7000-8000-000000000002","tenantId":{"value":"0199f000-0000-7000-8000-000000000001"},"actorUserId":"0199f000-0000-7000-8000-000000000009"}
            """),
    ];
}
