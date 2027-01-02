using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using ErpCore.Infrastructure.Idempotency;
using ErpCore.IntegrationTests.Auth;
using ErpCore.IntegrationTests.Payments;
using ErpCore.IntegrationTests.Sales;
using ErpCore.Modules.Inventory.Infrastructure;
using ErpCore.Modules.Payments.Infrastructure;
using ErpCore.Modules.Sales.Infrastructure;
using Npgsql;

namespace ErpCore.IntegrationTests.Idempotency;

/// <summary>
/// Every route that accepts an <c>Idempotency-Key</c>, with what one company needs before it can be called and how to count what it
/// did. The crash theory, the lock theory, the refusal theory and the coverage test all read this one table.
/// </summary>
internal sealed record IdempotentRoute(
    string Name,
    string Module,
    Type Context,
    string Route,
    HttpStatusCode Success,
    string IdProperty,
    string IdTable,
    Func<RouteWorld, Task<RouteCall>> Prepare)
{
    public override string ToString() => Name;
}

/// <summary>One prepared call: where, what (a text is sent as a CSV file, anything else as JSON), and the count of the command's effect in the company.</summary>
internal sealed record RouteCall(string Path, object Body, Func<Task<long>> Effect);

internal static class IdempotentRoutes
{
    public const string Today = "2026-11-28";

    public static readonly IReadOnlyList<IdempotentRoute> All =
    [
        new("payments", "payments", typeof(PaymentsDbContext), "POST /api/payments/payments", HttpStatusCode.Created, "id", "payments.payments",
            async world =>
            {
                var invoice = await world.PostedInvoiceAsync();
                return new RouteCall(
                    "/api/payments/payments",
                    new { invoiceId = invoice, amount = "10.00", method = "bank", paymentDate = Today },
                    () => world.CountAsync($"SELECT count(*) FROM payments.payments WHERE tenant_id = '{world.Tenant}' AND invoice_id = '{invoice}'"));
            }),
        new("payment-undos", "payments", typeof(PaymentsDbContext), "POST /api/payments/payments/{id:guid}/reverse", HttpStatusCode.Created, "id", "payments.payments",
            async world =>
            {
                var payment = await world.PaymentAsync();
                return new RouteCall(
                    $"/api/payments/payments/{payment}/reverse",
                    new { date = Today, reason = "Typed twice" },
                    () => world.CountAsync($"SELECT count(*) FROM payments.payments WHERE tenant_id = '{world.Tenant}' AND reverses_payment_id = '{payment}'"));
            }),
        new("refunds", "payments", typeof(PaymentsDbContext), "POST /api/payments/refunds", HttpStatusCode.Created, "id", "payments.refunds",
            async world =>
            {
                var invoice = await world.OwedInvoiceAsync();
                return new RouteCall(
                    "/api/payments/refunds",
                    new { invoiceId = invoice, amount = "10.00", method = "bank", refundDate = Today },
                    () => world.CountAsync($"SELECT count(*) FROM payments.refunds WHERE tenant_id = '{world.Tenant}' AND invoice_id = '{invoice}'"));
            }),
        new("refund-undos", "payments", typeof(PaymentsDbContext), "POST /api/payments/refunds/{id:guid}/reverse", HttpStatusCode.Created, "id", "payments.refunds",
            async world =>
            {
                var refund = await world.RefundAsync();
                return new RouteCall(
                    $"/api/payments/refunds/{refund}/reverse",
                    new { date = Today, reason = "Typed twice" },
                    () => world.CountAsync($"SELECT count(*) FROM payments.refunds WHERE tenant_id = '{world.Tenant}' AND reverses_refund_id = '{refund}'"));
            }),
        new("expenses", "payments", typeof(PaymentsDbContext), "POST /api/payments/expenses", HttpStatusCode.Created, "id", "payments.money_out",
            world => Task.FromResult(new RouteCall(
                "/api/payments/expenses",
                new { date = Today, category = "other", method = "bank", amount = "10.00" },
                () => world.CountAsync($"SELECT count(*) FROM payments.money_out WHERE tenant_id = '{world.Tenant}'")))),
        new("expense-undos", "payments", typeof(PaymentsDbContext), "POST /api/payments/expenses/{id:guid}/reverse", HttpStatusCode.Created, "id", "payments.money_out",
            async world =>
            {
                var expense = await world.ExpenseAsync();
                return new RouteCall(
                    $"/api/payments/expenses/{expense}/reverse",
                    new { date = Today, reason = "Typed twice" },
                    () => world.CountAsync($"SELECT count(*) FROM payments.money_out WHERE tenant_id = '{world.Tenant}' AND reverses_id = '{expense}'"));
            }),
        new("money-transfers", "payments", typeof(PaymentsDbContext), "POST /api/payments/transfers", HttpStatusCode.Created, "id", "payments.money_out",
            world => Task.FromResult(new RouteCall(
                "/api/payments/transfers",
                new { date = Today, fromMethod = "cash", toMethod = "bank", amount = "10.00" },
                () => world.CountAsync($"SELECT count(*) FROM payments.money_out WHERE tenant_id = '{world.Tenant}'")))),
        new("money-transfer-undos", "payments", typeof(PaymentsDbContext), "POST /api/payments/transfers/{id:guid}/reverse", HttpStatusCode.Created, "id", "payments.money_out",
            async world =>
            {
                var transfer = await world.TransferAsync();
                return new RouteCall(
                    $"/api/payments/transfers/{transfer}/reverse",
                    new { date = Today, reason = "Typed twice" },
                    () => world.CountAsync($"SELECT count(*) FROM payments.money_out WHERE tenant_id = '{world.Tenant}' AND reverses_id = '{transfer}'"));
            }),
        new("owner-money", "payments", typeof(PaymentsDbContext), "POST /api/payments/owner-money", HttpStatusCode.Created, "id", "payments.money_out",
            world => Task.FromResult(new RouteCall(
                "/api/payments/owner-money",
                new { date = Today, direction = "in", method = "bank", amount = "10.00" },
                () => world.CountAsync($"SELECT count(*) FROM payments.money_out WHERE tenant_id = '{world.Tenant}'")))),
        new("owner-money-undos", "payments", typeof(PaymentsDbContext), "POST /api/payments/owner-money/{id:guid}/reverse", HttpStatusCode.Created, "id", "payments.money_out",
            async world =>
            {
                var money = await world.OwnerMoneyAsync();
                return new RouteCall(
                    $"/api/payments/owner-money/{money}/reverse",
                    new { date = Today, reason = "Typed twice" },
                    () => world.CountAsync($"SELECT count(*) FROM payments.money_out WHERE tenant_id = '{world.Tenant}' AND reverses_id = '{money}'"));
            }),
        new("supplier-payments", "payments", typeof(PaymentsDbContext), "POST /api/payments/supplier-payments", HttpStatusCode.Created, "id", "payments.money_out",
            async world => new RouteCall(
                SupplierPaymentCalls.SupplierPayments,
                SupplierPaymentCalls.PaymentBody(await world.OwedSupplierAsync(), "10.00", "10.00", Today),
                () => world.CountAsync($"SELECT count(*) FROM payments.money_out WHERE tenant_id = '{world.Tenant}'"))),
        new("supplier-payment-undos", "payments", typeof(PaymentsDbContext), "POST /api/payments/supplier-payments/{id:guid}/reverse", HttpStatusCode.Created, "id", "payments.money_out",
            async world =>
            {
                var payment = await world.SupplierPaymentAsync();
                return new RouteCall(
                    $"{SupplierPaymentCalls.SupplierPayments}/{payment}/reverse",
                    new { date = Today, reason = "Typed twice" },
                    () => world.CountAsync($"SELECT count(*) FROM payments.money_out WHERE tenant_id = '{world.Tenant}' AND reverses_id = '{payment}'"));
            }),
        new("supplier-opening-debts", "payments", typeof(PaymentsDbContext), "POST /api/payments/supplier-opening-debts", HttpStatusCode.Created, "rows", "payments.supplier_opening_debts",
            async world => new RouteCall(
                SupplierPaymentCalls.OpeningDebts,
                SupplierPaymentCalls.OpeningDebtsBody((await world.SupplierWithoutDebtAsync(), "10.00")),
                () => world.CountAsync($"SELECT count(*) FROM payments.supplier_opening_debts WHERE tenant_id = '{world.Tenant}'"))),
        new("supplier-opening-debts-file", "payments", typeof(PaymentsDbContext), "POST /api/payments/supplier-opening-debts/import/apply", HttpStatusCode.OK, "counts", "payments.supplier_opening_debts",
            async world =>
            {
                await world.SupplierWithoutDebtAsync();
                return new RouteCall(
                    $"{SupplierPaymentCalls.OpeningDebts}/import/apply",
                    RouteWorld.SupplierDebtFile,
                    () => world.CountAsync($"SELECT count(*) FROM payments.supplier_opening_debts WHERE tenant_id = '{world.Tenant}'"));
            }),
        new("supplier-opening-debt-undos", "payments", typeof(PaymentsDbContext), "POST /api/payments/supplier-opening-debts/{id:guid}/reverse", HttpStatusCode.Created, "id", "payments.supplier_opening_debts",
            async world =>
            {
                var debt = await world.SupplierOpeningDebtAsync();
                return new RouteCall(
                    $"{SupplierPaymentCalls.OpeningDebts}/{debt}/reverse",
                    new { reason = "Typed wrong" },
                    () => world.CountAsync($"SELECT count(*) FROM payments.supplier_opening_debts WHERE tenant_id = '{world.Tenant}' AND reverses_debt_id = '{debt}'"));
            }),
        new("shop-expenses", "payments", typeof(PaymentsDbContext), "POST /api/payments/shop-expenses", HttpStatusCode.Created, "id", "payments.money_out",
            async world =>
            {
                await world.WarehouseAsync();
                await world.Sales.OpenForShopsAsync("other");
                return new RouteCall(
                    "/api/payments/shop-expenses",
                    new { category = "other", amount = "10.00" },
                    () => world.CountAsync($"SELECT count(*) FROM payments.money_out WHERE tenant_id = '{world.Tenant}'"));
            }),
        new("advances", "payments", typeof(PaymentsDbContext), "POST /api/payments/orders/{orderId:guid}/advances", HttpStatusCode.Created, "id", "payments.order_advances",
            async world =>
            {
                var order = await world.AdvanceOrderAsync();
                return new RouteCall(
                    $"/api/payments/orders/{order}/advances",
                    new { method = "bank", amount = "5.00" },
                    () => world.CountAsync($"SELECT count(*) FROM payments.order_advances WHERE tenant_id = '{world.Tenant}' AND order_id = '{order}'"));
            }),
        new("advance-refunds", "payments", typeof(PaymentsDbContext), "POST /api/payments/orders/{orderId:guid}/advances/refunds", HttpStatusCode.Created, "id", "payments.order_advances",
            async world =>
            {
                var (order, _) = await world.AdvanceAsync();
                return new RouteCall(
                    $"/api/payments/orders/{order}/advances/refunds",
                    new { method = "bank", amount = "2.00", reason = "Order cancelled" },
                    () => world.CountAsync($"SELECT count(*) FROM payments.order_advances WHERE tenant_id = '{world.Tenant}' AND kind = 'refund'"));
            }),
        new("advance-undos", "payments", typeof(PaymentsDbContext), "POST /api/payments/advances/{id:guid}/reverse", HttpStatusCode.Created, "id", "payments.order_advances",
            async world =>
            {
                var (_, advance) = await world.AdvanceAsync();
                return new RouteCall(
                    $"/api/payments/advances/{advance}/reverse",
                    new { reason = "Typed twice" },
                    () => world.CountAsync($"SELECT count(*) FROM payments.order_advances WHERE tenant_id = '{world.Tenant}' AND reverses_id = '{advance}'"));
            }),
        new("openings", "payments", typeof(PaymentsDbContext), "POST /api/payments/openings", HttpStatusCode.Created, "id", "payments.money_openings",
            async world =>
            {
                await world.StartedAsync();
                return new RouteCall(
                    "/api/payments/openings",
                    new { method = "bank", amount = "10.00" },
                    () => world.CountAsync($"SELECT count(*) FROM payments.money_openings WHERE tenant_id = '{world.Tenant}'"));
            }),
        new("opening-undos", "payments", typeof(PaymentsDbContext), "POST /api/payments/openings/{id:guid}/reverse", HttpStatusCode.Created, "id", "payments.money_openings",
            async world =>
            {
                var opening = await world.OpeningMoneyAsync();
                return new RouteCall(
                    $"/api/payments/openings/{opening}/reverse",
                    new { reason = "Typed wrong" },
                    () => world.CountAsync($"SELECT count(*) FROM payments.money_openings WHERE tenant_id = '{world.Tenant}' AND reverses_id = '{opening}'"));
            }),
        new("till-counts", "payments", typeof(PaymentsDbContext), "POST /api/payments/till-counts", HttpStatusCode.Created, "id", "payments.till_counts",
            async world => new RouteCall(
                "/api/payments/till-counts",
                new { warehouseId = await world.WarehouseAsync(), counted = "10.00" },
                () => world.CountAsync($"SELECT count(*) FROM payments.till_counts WHERE tenant_id = '{world.Tenant}'"))),
        // Its answer is the count with the reason in it, so the id is the count's.
        new("till-count-reasons", "payments", typeof(PaymentsDbContext), "POST /api/payments/till-counts/{id:guid}/reason", HttpStatusCode.Created, "id", "payments.till_counts",
            async world => new RouteCall(
                $"/api/payments/till-counts/{await world.TillCountAsync()}/reason",
                new { reason = "Change for the taxi" },
                () => world.CountAsync($"SELECT count(*) FROM payments.till_count_reasons WHERE tenant_id = '{world.Tenant}'"))),
        new("opening-debts", "payments", typeof(PaymentsDbContext), "POST /api/payments/opening-debts", HttpStatusCode.Created, "rows", "payments.customer_opening_debts",
            async world =>
            {
                var customer = await world.OwingFromBeforeAsync();
                return new RouteCall(
                    "/api/payments/opening-debts",
                    RouteWorld.OldDebt(customer),
                    () => world.CountAsync($"SELECT count(*) FROM payments.customer_opening_debts WHERE tenant_id = '{world.Tenant}'"));
            }),
        new("opening-debts-file", "payments", typeof(PaymentsDbContext), "POST /api/payments/opening-debts/import/apply", HttpStatusCode.OK, "counts", "payments.customer_opening_debts",
            async world =>
            {
                await world.OwingFromBeforeAsync();
                return new RouteCall(
                    "/api/payments/opening-debts/import/apply",
                    RouteWorld.OldDebtFile,
                    () => world.CountAsync($"SELECT count(*) FROM payments.customer_opening_debts WHERE tenant_id = '{world.Tenant}'"));
            }),
        new("opening-debt-undos", "payments", typeof(PaymentsDbContext), "POST /api/payments/opening-debts/{id:guid}/reverse", HttpStatusCode.Created, "id", "payments.customer_opening_debts",
            async world =>
            {
                var debt = await world.OpeningDebtAsync();
                return new RouteCall(
                    $"/api/payments/opening-debts/{debt}/reverse",
                    new { reason = "Typed wrong" },
                    () => world.CountAsync($"SELECT count(*) FROM payments.customer_opening_debts WHERE tenant_id = '{world.Tenant}' AND reverses_debt_id = '{debt}'"));
            }),
        new("opening-advances", "payments", typeof(PaymentsDbContext), "POST /api/payments/opening-advances", HttpStatusCode.Created, "rows", "payments.customer_opening_advances",
            async world =>
            {
                var customer = await world.OwingFromBeforeAsync();
                return new RouteCall(
                    "/api/payments/opening-advances",
                    RouteWorld.OldDebt(customer),
                    () => world.CountAsync($"SELECT count(*) FROM payments.customer_opening_advances WHERE tenant_id = '{world.Tenant}'"));
            }),
        new("opening-advance-undos", "payments", typeof(PaymentsDbContext), "POST /api/payments/opening-advances/{id:guid}/reverse", HttpStatusCode.Created, "id", "payments.customer_opening_advances",
            async world =>
            {
                var advance = await world.OpeningAdvanceAsync();
                return new RouteCall(
                    $"/api/payments/opening-advances/{advance}/reverse",
                    new { reason = "Typed wrong" },
                    () => world.CountAsync($"SELECT count(*) FROM payments.customer_opening_advances WHERE tenant_id = '{world.Tenant}' AND reverses_id = '{advance}'"));
            }),
        new("opening-advance-uses", "payments", typeof(PaymentsDbContext), "POST /api/payments/opening-advances/{id:guid}/uses", HttpStatusCode.Created, "id", "payments.advance_applications",
            async world =>
            {
                var (advance, invoice) = await world.OpeningAdvanceWithInvoiceAsync();
                return new RouteCall(
                    $"/api/payments/opening-advances/{advance}/uses",
                    new { invoiceId = invoice, amount = "1.00" },
                    () => world.CountAsync($"SELECT count(*) FROM payments.advance_applications WHERE tenant_id = '{world.Tenant}' AND opening_advance_id = '{advance}'"));
            }),
        new("opening-advance-refunds", "payments", typeof(PaymentsDbContext), "POST /api/payments/opening-advances/{id:guid}/refunds", HttpStatusCode.Created, "id", "payments.order_advances",
            async world =>
            {
                var advance = await world.OpeningAdvanceAsync();
                return new RouteCall(
                    $"/api/payments/opening-advances/{advance}/refunds",
                    new { method = "bank", amount = "1.00", reason = "Customer left" },
                    () => world.CountAsync($"SELECT count(*) FROM payments.order_advances WHERE tenant_id = '{world.Tenant}' AND opening_advance_id = '{advance}'"));
            }),
        new("customer-payments", "payments", typeof(PaymentsDbContext), "POST /api/payments/customers/{id:guid}/payment", HttpStatusCode.Created, "rows", "payments.payments",
            async world =>
            {
                var (customer, invoice) = await world.CustomerOwingAsync();
                return new RouteCall(
                    $"/api/payments/customers/{customer}/payment",
                    new { method = "bank", amount = "10.00" },
                    () => world.CountAsync($"SELECT count(*) FROM payments.payments WHERE tenant_id = '{world.Tenant}' AND invoice_id = '{invoice}'"));
            }),
        new("advance-take-backs", "payments", typeof(PaymentsDbContext), "POST /api/payments/advance-applications/{id:guid}/reverse", HttpStatusCode.Created, "id", "payments.advance_applications",
            async world =>
            {
                var application = await world.UsedAdvanceAsync();
                return new RouteCall(
                    $"/api/payments/advance-applications/{application}/reverse",
                    new { reason = "Typed twice" },
                    () => world.CountAsync($"SELECT count(*) FROM payments.advance_applications WHERE tenant_id = '{world.Tenant}' AND reverses_id = '{application}'"));
            }),
        new("orders", "sales", typeof(SalesDbContext), "POST /api/sales/orders", HttpStatusCode.Created, "id", "sales.orders",
            async world =>
            {
                var customer = await world.CustomerAsync();
                var product = await world.ProductAsync();
                return new RouteCall(
                    "/api/sales/orders",
                    new
                    {
                        customerId = customer,
                        orderDate = Today,
                        lines = new[] { new { productId = product, quantity = "1", unitPrice = "10.00", discountPercent = "0" } },
                    },
                    () => world.CountAsync($"SELECT count(*) FROM sales.orders WHERE tenant_id = '{world.Tenant}'"));
            }),
        new("order-sales", "sales", typeof(SalesDbContext), "POST /api/sales/orders/{id:guid}/invoice", HttpStatusCode.Created, "id", "sales.invoices",
            async world =>
            {
                var order = await world.OrderAsync();
                var warehouse = await world.WarehouseAsync();
                return new RouteCall(
                    $"/api/sales/orders/{order}/invoice",
                    new { issueDate = Today, warehouseId = warehouse },
                    () => world.CountAsync($"SELECT count(*) FROM sales.invoices WHERE tenant_id = '{world.Tenant}' AND order_id = '{order}'"));
            }),
        new("order-transfers", "sales", typeof(SalesDbContext), "POST /api/sales/orders/{id:guid}/transfer", HttpStatusCode.Created, "documentId", "sales.order_transfers",
            async world =>
            {
                var (warehouse, product) = await world.StockAsync();
                var order = await world.ShopOrderAsync();
                return new RouteCall(
                    $"/api/sales/orders/{order}/transfer",
                    new { fromWarehouseId = warehouse, lines = new[] { new { productId = product, quantity = "1" } } },
                    () => world.CountAsync($"SELECT count(*) FROM sales.order_transfers WHERE tenant_id = '{world.Tenant}' AND order_id = '{order}'"));
            }),
        new("invoices", "sales", typeof(SalesDbContext), "POST /api/sales/invoices", HttpStatusCode.Created, "id", "sales.invoices",
            async world =>
            {
                var customer = await world.CustomerAsync();
                var warehouse = await world.WarehouseAsync();
                var product = await world.ProductAsync();
                return new RouteCall(
                    "/api/sales/invoices",
                    new
                    {
                        customerId = customer,
                        issueDate = Today,
                        warehouseId = warehouse,
                        lines = new[] { new { productId = product, quantity = "1", unitPrice = "10.00", discountPercent = "0" } },
                    },
                    () => world.CountAsync($"SELECT count(*) FROM sales.invoices WHERE tenant_id = '{world.Tenant}'"));
            }),
        new("credit-notes", "sales", typeof(SalesDbContext), "POST /api/sales/invoices/{id:guid}/credit-notes", HttpStatusCode.Created, "id", "sales.invoices",
            async world =>
            {
                var invoice = await world.PostedInvoiceAsync();
                return new RouteCall(
                    $"/api/sales/invoices/{invoice}/credit-notes",
                    new { lines = new[] { new { invoiceLineId = world.PostedLine, quantity = "1" } } },
                    () => world.CountAsync($"SELECT count(*) FROM sales.invoices WHERE tenant_id = '{world.Tenant}' AND corrects_invoice_id = '{invoice}'"));
            }),
        new("post", "sales", typeof(SalesDbContext), "POST /api/sales/invoices/{id:guid}/post", HttpStatusCode.OK, "id", "sales.invoices",
            async world =>
            {
                var draft = await world.DraftAsync(3m);
                return new RouteCall($"/api/sales/invoices/{draft}/post", new { }, world.InvoiceNumbersAsync);
            }),
        new("vat-statuses", "sales", typeof(SalesDbContext), "POST /api/sales/vat-statuses", HttpStatusCode.Created, "id", "sales.vat_statuses",
            world => Task.FromResult(new RouteCall(
                "/api/sales/vat-statuses",
                new { effectiveFrom = Today, isVatPayer = false },
                () => world.CountAsync($"SELECT count(*) FROM sales.vat_statuses WHERE tenant_id = '{world.Tenant}'")))),
        new("receipts", "inventory", typeof(InventoryDbContext), "POST /api/inventory/receipts", HttpStatusCode.Created, "documentId", "inventory.stock_movements",
            async world =>
            {
                var warehouse = await world.WarehouseAsync();
                var product = await world.ProductAsync();
                return new RouteCall(
                    "/api/inventory/receipts",
                    new { warehouseId = warehouse, lines = new[] { new { productId = product, quantity = "5", unitCost = "10.00" } } },
                    world.MovementsAsync);
            }),
        new("opening-stock", "inventory", typeof(InventoryDbContext), "POST /api/inventory/opening-stock", HttpStatusCode.Created, "documentId", "inventory.stock_movements",
            async world =>
            {
                // Opening stock is only for a product the warehouse has never moved, so nothing is received first.
                var warehouse = await world.WarehouseAsync();
                var product = await world.ProductAsync();
                await world.MoveToAzerbaijanAsync();
                return new RouteCall(
                    "/api/inventory/opening-stock",
                    new { warehouseId = warehouse, asOf = "2026-01-01", lines = new[] { new { productId = product, quantity = "5", unitCost = "10.00" } } },
                    world.MovementsAsync);
            }),
        new("opening-stock-file", "inventory", typeof(InventoryDbContext), "POST /api/inventory/opening-stock/import/apply", HttpStatusCode.OK, "documents", "inventory.stock_movements",
            async world =>
            {
                await world.WarehouseAsync();
                await world.ProductAsync();
                await world.MoveToAzerbaijanAsync();
                return new RouteCall("/api/inventory/opening-stock/import/apply?asOf=2026-01-01", RouteWorld.OpeningFile, world.MovementsAsync);
            }),
        new("opening-stock-cancel", "inventory", typeof(InventoryDbContext), "POST /api/inventory/opening-stock/{id:guid}/cancel", HttpStatusCode.OK, "id", "inventory.stock_documents",
            async world =>
            {
                var opening = await world.OpeningAsync();
                return new RouteCall($"/api/inventory/opening-stock/{opening}/cancel", new { }, world.MovementsAsync);
            }),
        new("receipt-cancel", "inventory", typeof(InventoryDbContext), "POST /api/inventory/receipts/{id:guid}/cancel", HttpStatusCode.OK, "id", "inventory.stock_documents",
            async world =>
            {
                var receipt = await world.ReceiptAsync();
                return new RouteCall($"/api/inventory/receipts/{receipt}/cancel", new { reason = "Wrong supplier" }, world.MovementsAsync);
            }),
        new("issues", "inventory", typeof(InventoryDbContext), "POST /api/inventory/issues", HttpStatusCode.Created, "documentId", "inventory.stock_movements",
            async world =>
            {
                var (warehouse, product) = await world.StockAsync();
                return new RouteCall(
                    "/api/inventory/issues",
                    new { warehouseId = warehouse, lines = new[] { new { productId = product, quantity = "2" } } },
                    world.MovementsAsync);
            }),
        new("transfers", "inventory", typeof(InventoryDbContext), "POST /api/inventory/transfers", HttpStatusCode.Created, "documentId", "inventory.stock_movements",
            async world =>
            {
                var (warehouse, product) = await world.StockAsync();
                var target = await world.SecondWarehouseAsync();
                return new RouteCall(
                    "/api/inventory/transfers",
                    new { warehouseId = warehouse, targetWarehouseId = target, lines = new[] { new { productId = product, quantity = "2" } } },
                    world.MovementsAsync);
            }),
        new("stock-drafts", "inventory", typeof(InventoryDbContext), "POST /api/inventory/documents/drafts", HttpStatusCode.Created, "id", "inventory.stock_documents",
            async world =>
            {
                var warehouse = await world.WarehouseAsync();
                var product = await world.ProductAsync();
                return new RouteCall(
                    "/api/inventory/documents/drafts",
                    new { kind = "receipt", warehouseId = warehouse, lines = new[] { new { productId = product, quantity = "5" } } },
                    () => world.CountAsync($"SELECT count(*) FROM inventory.stock_documents WHERE tenant_id = '{world.Tenant}'"));
            }),
        new("stock-draft-post", "inventory", typeof(InventoryDbContext), "POST /api/inventory/documents/drafts/{id:guid}/post", HttpStatusCode.Created, "documentId", "inventory.stock_movements",
            async world =>
            {
                var draft = await world.StockDraftAsync();
                return new RouteCall($"/api/inventory/documents/drafts/{draft}/post", new { version = 1 }, world.MovementsAsync);
            }),
        new("counts", "inventory", typeof(InventoryDbContext), "POST /api/inventory/counts", HttpStatusCode.Created, "id", "inventory.stock_counts",
            async world =>
            {
                var warehouse = await world.WarehouseAsync();
                var product = await world.ProductAsync();
                return new RouteCall(
                    "/api/inventory/counts",
                    new { warehouseId = warehouse, lines = new[] { new { productId = product, countedQuantity = "3" } } },
                    () => world.CountAsync($"SELECT count(*) FROM inventory.stock_counts WHERE tenant_id = '{world.Tenant}'"));
            }),
        new("transfer-receipts", "inventory", typeof(InventoryDbContext), "POST /api/inventory/documents/{id:guid}/receipts", HttpStatusCode.OK, "receipts", "inventory.stock_transfer_receipts",
            async world =>
            {
                var transfer = await world.TransferOnTheWayAsync();
                return new RouteCall(
                    $"/api/inventory/documents/{transfer}/receipts",
                    new { lines = new[] { new { lineNo = 1, good = "2" } } },
                    world.ReceiptsAsync);
            }),
        new("transfer-return-confirmations", "inventory", typeof(InventoryDbContext), "POST /api/inventory/documents/{id:guid}/return-confirmations", HttpStatusCode.OK, "receipts", "inventory.stock_transfer_receipts",
            async world =>
            {
                var transfer = await world.TransferGoingBackAsync();
                return new RouteCall(
                    $"/api/inventory/documents/{transfer}/return-confirmations",
                    new { lines = new[] { new { lineNo = 1, quantity = "2" } } },
                    world.ReceiptsAsync);
            }),
        new("transfer-returns", "inventory", typeof(InventoryDbContext), "POST /api/inventory/documents/{id:guid}/returns", HttpStatusCode.OK, "receipts", "inventory.stock_transfer_receipts",
            async world =>
            {
                var transfer = await world.TransferOnTheWayAsync();
                return new RouteCall(
                    $"/api/inventory/documents/{transfer}/returns",
                    new { lines = new[] { new { lineNo = 1, quantity = "2" } } },
                    world.ReceiptsAsync);
            }),
        new("transfer-write-offs", "inventory", typeof(InventoryDbContext), "POST /api/inventory/documents/{id:guid}/write-offs", HttpStatusCode.OK, "receipts", "inventory.stock_transfer_receipts",
            async world =>
            {
                var transfer = await world.TransferOnTheWayAsync();
                return new RouteCall(
                    $"/api/inventory/documents/{transfer}/write-offs",
                    new { lines = new[] { new { lineNo = 1, neverArrived = "2" } } },
                    world.ReceiptsAsync);
            }),
    ];

    public static TheoryData<string> Names => [.. All.Select(route => route.Name)];

    public static IdempotentRoute Named(string name) => All.Single(route => route.Name == name);

    /// <summary>Sends one keyed call in the company's browser.</summary>
    public static Task<HttpResponseMessage> SendAsync(SalesHarness company, RouteCall call, string key) => SendAsync(company.Client, call, key);

    /// <summary>The same, from a browser of the caller's: another member's, say.</summary>
    public static async Task<HttpResponseMessage> SendAsync(HttpClient client, RouteCall call, string key)
    {
        if (call.Body is not string csv)
        {
            return await BffHarness.PostJsonAsync(client, call.Path, call.Body, new Dictionary<string, string> { ["Idempotency-Key"] = key });
        }

        using var request = new HttpRequestMessage(HttpMethod.Post, call.Path) { Content = new StringContent(csv, Encoding.UTF8, "text/csv") };
        request.Headers.Add("X-XSRF-TOKEN", await BffHarness.XsrfTokenAsync(client));
        request.Headers.Add("Idempotency-Key", key);
        return await client.SendAsync(request, TestContext.Current.CancellationToken);
    }
}

/// <summary>
/// What one company holds before a route is called: a warehouse with ten units of one product received at 10.00, a customer, and on
/// demand a second warehouse, a draft, and a posted invoice of three units at 20.00 (73.80 gross).
/// </summary>
internal sealed class RouteWorld(SalesHarness sales)
{
    /// <summary>An opening stock file of the product and the warehouse a world creates.</summary>
    public const string OpeningFile = "warehouse,code,quantity,unitCost\nMAIN,P-1,5,10.00\n";

    public const string OpeningFileWithoutCost = "warehouse,code,quantity,unitCost\nMAIN,P-1,5,0\n";

    /// <summary>10.00 of <see cref="CustomerAsync"/>, as <see cref="OldDebt"/> types it.</summary>
    public const string OldDebtFile = "customer,number,documentDate,amount\nAcme Sp. z o.o.,N-1,2026-01-15,10.00\n";

    /// <summary>10.00 to <see cref="SupplierWithoutDebtAsync"/>.</summary>
    public const string SupplierDebtFile = "supplier,amount\nAlfa MMC,10.00\n";

    private Guid? _warehouse;

    private Guid? _secondWarehouse;

    private Guid? _customer;

    private Guid? _product;

    private bool _stocked;

    private Guid? _posted;

    private bool _owed;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public SalesHarness Sales => sales;

    public Guid Tenant => sales.Tenant.Value;

    /// <summary>
    /// Opening stock is offered in Azerbaijan and Ukraine only, and the harness signs up a Polish company. Create products first: the
    /// harness gives them a Polish VAT rate, which an Azerbaijani company refuses.
    /// </summary>
    public Task MoveToAzerbaijanAsync() => MoveToAsync("AZ");

    private async Task MoveToAsync(string country)
    {
        await using var owner = await TestDatabase.OpenOwnerConnectionAsync(sales.Handler.OwnerConnectionString, Ct);
        Assert.Equal(1, await TestDatabase.ExecuteAsync(owner, $"UPDATE identity.tenants SET country_code = '{country}' WHERE id = '{Tenant}'", Ct));
    }

    /// <summary>The first line of <see cref="PostedInvoiceAsync"/>, once it exists.</summary>
    public Guid PostedLine { get; private set; }

    public async Task<Guid> WarehouseAsync() => _warehouse ??= await sales.CreateWarehouseAsync("MAIN");

    public async Task<Guid> SecondWarehouseAsync() => _secondWarehouse ??= await sales.CreateWarehouseAsync("SECOND");

    public async Task<Guid> CustomerAsync() => _customer ??= await sales.CreateCustomerAsync();

    public async Task<Guid> ProductAsync() => _product ??= await sales.CreateProductAsync();

    /// <summary>A draft order of one unit of the product.</summary>
    public async Task<Guid> OrderAsync() => await OrderForAsync(await WarehouseAsync());

    /// <summary>The same order for the second warehouse, so that the first can send it the goods.</summary>
    public async Task<Guid> ShopOrderAsync() => await OrderForAsync(await SecondWarehouseAsync());

    private async Task<Guid> OrderForAsync(Guid shop)
    {
        var response = await sales.PostJsonAsync(
            "/api/sales/orders",
            new
            {
                customerId = await CustomerAsync(),
                orderDate = IdempotentRoutes.Today,
                warehouseId = shop,
                lines = new[] { new { productId = await ProductAsync(), quantity = "1", unitPrice = "10.00", discountPercent = "0" } },
            });
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("id").GetGuid();
    }

    public async Task<Guid> OrderLineAsync(Guid order)
    {
        var read = await sales.Client.GetFromJsonAsync<JsonElement>($"/api/sales/orders/{order}", Ct);
        return read.GetProperty("lines")[0].GetProperty("id").GetGuid();
    }

    /// <summary>An opening stock document of one product, in a company moved to Azerbaijan, which may enter one.</summary>
    public async Task<Guid> OpeningAsync()
    {
        var warehouse = await WarehouseAsync();
        var product = await ProductAsync();
        await MoveToAzerbaijanAsync();
        var response = await sales.PostJsonAsync(
            "/api/inventory/opening-stock",
            new { warehouseId = warehouse, asOf = "2026-01-01", lines = new[] { new { productId = product, quantity = "5", unitCost = "10.00" } } });
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("documentId").GetGuid();
    }

    /// <summary>A receipt saved and ready to be posted.</summary>
    public async Task<Guid> StockDraftAsync()
    {
        var response = await sales.PostJsonAsync(
            "/api/inventory/documents/drafts",
            new
            {
                kind = "receipt",
                warehouseId = await WarehouseAsync(),
                lines = new[] { new { productId = await ProductAsync(), quantity = "5", unitCost = "10.00" } },
            });
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("id").GetGuid();
    }

    /// <summary>A receipt of 5 units nobody has sold: it can be cancelled.</summary>
    public async Task<Guid> ReceiptAsync()
    {
        var (warehouse, product) = await StockAsync();
        var received = await sales.PostJsonAsync(
            "/api/inventory/receipts",
            new { warehouseId = warehouse, lines = new[] { new { productId = product, quantity = "5", unitCost = "10.00" } } });
        Assert.Equal(HttpStatusCode.Created, received.StatusCode);
        return (await received.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("documentId").GetGuid();
    }

    /// <summary>A receipt of 5 units, with 12 of the 15 in stock issued afterwards: it cannot be cancelled any more.</summary>
    public async Task<Guid> ReceiptSoldAfterwardsAsync()
    {
        var (warehouse, product) = await StockAsync();
        var received = await sales.PostJsonAsync(
            "/api/inventory/receipts",
            new { warehouseId = warehouse, lines = new[] { new { productId = product, quantity = "5", unitCost = "10.00" } } });
        Assert.Equal(HttpStatusCode.Created, received.StatusCode);
        var issued = await sales.PostJsonAsync(
            "/api/inventory/issues",
            new { warehouseId = warehouse, lines = new[] { new { productId = product, quantity = "12" } } });
        Assert.Equal(HttpStatusCode.Created, issued.StatusCode);
        return (await received.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("documentId").GetGuid();
    }

    public async Task<(Guid Warehouse, Guid Product)> StockAsync()
    {
        var warehouse = await WarehouseAsync();
        var product = await ProductAsync();
        if (!_stocked)
        {
            await sales.ReceiveAsync(warehouse, product, 10m, 10.00m);
            _stocked = true;
        }

        return (warehouse, product);
    }

    /// <summary>A transfer of two units, sent in two steps and not yet received. The switch has no settings API yet.</summary>
    public async Task<Guid> TransferOnTheWayAsync()
    {
        var (warehouse, product) = await StockAsync();
        var target = await SecondWarehouseAsync();
        var settings = await sales.PutJsonAsync("/api/inventory/settings", new { allowNegativeStock = false });
        Assert.Equal(HttpStatusCode.OK, settings.StatusCode);
        await using var owner = await TestDatabase.OpenOwnerConnectionAsync(sales.Handler.OwnerConnectionString, Ct);
        Assert.Equal(1, await TestDatabase.ExecuteAsync(owner, $"UPDATE inventory.settings SET require_transfer_receipt = true WHERE tenant_id = '{Tenant}'", Ct));
        var sent = await sales.PostJsonAsync(
            "/api/inventory/transfers",
            new { warehouseId = warehouse, targetWarehouseId = target, lines = new[] { new { productId = product, quantity = "2" } } });
        Assert.Equal(HttpStatusCode.Created, sent.StatusCode);
        return (await sent.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("documentId").GetGuid();
    }

    /// <summary>A transfer on the way whose two units the receiving side has sent back.</summary>
    public async Task<Guid> TransferGoingBackAsync()
    {
        var transfer = await TransferOnTheWayAsync();
        using var sent = await BffHarness.PostJsonAsync(
            sales.Client,
            $"/api/inventory/documents/{transfer}/receipts",
            new { lines = new[] { new { lineNo = 1, good = "0", damagedBack = "2" } } },
            new Dictionary<string, string> { ["Idempotency-Key"] = Guid.NewGuid().ToString() });
        Assert.Equal(HttpStatusCode.OK, sent.StatusCode);
        return transfer;
    }

    public Task<long> ReceiptsAsync() => CountAsync($"SELECT count(*) FROM inventory.stock_transfer_receipts WHERE tenant_id = '{Tenant}'");

    public async Task<Guid> DraftAsync(decimal quantity, string issueDate = IdempotentRoutes.Today)
    {
        var (warehouse, product) = await StockAsync();
        return await sales.DraftAsync(await CustomerAsync(), warehouse, product, quantity, 20.00m, issueDate);
    }

    public async Task<Guid> PostedInvoiceAsync()
    {
        if (_posted is { } posted)
        {
            return posted;
        }

        var draft = await DraftAsync(3m);
        var invoice = await sales.PostAndReadAsync(draft);
        PostedLine = invoice.GetProperty("lines")[0].GetProperty("id").GetGuid();
        _posted = draft;
        return draft;
    }

    /// <summary>A customer of their own who owes one posted invoice of 73.80, and the invoice.</summary>
    public async Task<(Guid Customer, Guid Invoice)> CustomerOwingAsync()
    {
        var (warehouse, product) = await StockAsync();
        var customer = await CustomerAsync();
        var invoice = await sales.DraftAsync(customer, warehouse, product, 3m, 20.00m, IdempotentRoutes.Today);
        await sales.PostAndReadAsync(invoice);
        return (customer, invoice);
    }

    /// <summary>A payment of 10.00 on the posted invoice; <paramref name="undone"/> takes it back at once.</summary>
    public async Task<Guid> PaymentAsync(bool undone = false)
    {
        var recorded = await sales.PostJsonAsync(
            "/api/payments/payments",
            new { invoiceId = await PostedInvoiceAsync(), amount = "10.00", method = "bank", paymentDate = IdempotentRoutes.Today });
        Assert.Equal(HttpStatusCode.Created, recorded.StatusCode);
        var payment = (await recorded.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("id").GetGuid();
        if (undone)
        {
            var undo = await sales.PostJsonAsync(
                $"/api/payments/payments/{payment}/reverse",
                new { date = IdempotentRoutes.Today, reason = "Typed twice" });
            Assert.Equal(HttpStatusCode.Created, undo.StatusCode);
        }

        return payment;
    }

    /// <summary>The posted invoice of 73.80, paid in full and one of its three pieces returned: the company owes the buyer 24.60.</summary>
    public async Task<Guid> OwedInvoiceAsync()
    {
        if (_owed)
        {
            return await PostedInvoiceAsync();
        }

        var invoice = await PostedInvoiceAsync();
        var paid = await sales.PostJsonAsync(
            "/api/payments/payments",
            new { invoiceId = invoice, amount = "73.80", method = "bank", paymentDate = IdempotentRoutes.Today });
        Assert.Equal(HttpStatusCode.Created, paid.StatusCode);
        var note = await sales.PostJsonAsync(
            $"/api/sales/invoices/{invoice}/credit-notes",
            new { issueDate = IdempotentRoutes.Today, lines = new[] { new { invoiceLineId = PostedLine, quantity = "1" } } });
        Assert.Equal(HttpStatusCode.Created, note.StatusCode);
        await sales.PostAndReadAsync((await note.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("id").GetGuid());
        _owed = true;
        return invoice;
    }

    /// <summary>A refund of 10.00 of the 24.60 the buyer is owed; <paramref name="undone"/> takes it back at once.</summary>
    public async Task<Guid> RefundAsync(bool undone = false)
    {
        var refund = await PostKeyedAsync(
            "/api/payments/refunds",
            new { invoiceId = await OwedInvoiceAsync(), amount = "10.00", method = "bank", refundDate = IdempotentRoutes.Today });
        if (undone)
        {
            await PostKeyedAsync($"/api/payments/refunds/{refund}/reverse", new { date = IdempotentRoutes.Today, reason = "Typed twice" });
        }

        return refund;
    }

    /// <summary>An order of 10.00 of a company that may take money in advance: its chart has the account and it pays no VAT.</summary>
    public async Task<Guid> AdvanceOrderAsync()
    {
        var order = await OrderAsync();
        await MoveToAzerbaijanAsync();
        await sales.StopVatAsync("2026-01-01");
        return order;
    }

    /// <summary>5.00 taken in advance on such an order; <paramref name="undone"/> takes it back at once.</summary>
    public async Task<(Guid Order, Guid Advance)> AdvanceAsync(bool undone = false)
    {
        var order = await AdvanceOrderAsync();
        var advance = await PostKeyedAsync($"/api/payments/orders/{order}/advances", new { method = "bank", amount = "5.00" });
        if (undone)
        {
            await PostKeyedAsync($"/api/payments/advances/{advance}/reverse", new { reason = "Typed twice" });
        }

        return (order, advance);
    }

    /// <summary>The day the company starts to keep its money here.</summary>
    public Task StartedAsync() => sales.StartedAsync(DateOnly.ParseExact(IdempotentRoutes.Today, "yyyy-MM-dd", CultureInfo.InvariantCulture));

    /// <summary>10.00 the bank held on that day, posted to the ledger; <paramref name="undone"/> takes it back at once.</summary>
    public async Task<Guid> OpeningMoneyAsync(bool undone = false)
    {
        await sales.MapOpeningsAsync();
        await StartedAsync();
        var opening = await sales.OpenedAsync("10.00", "bank");
        if (undone)
        {
            await sales.OpeningUndoneAsync(opening);
        }

        return opening;
    }

    /// <summary>A count of an empty till that found 10.00, with its reason when <paramref name="explained"/>.</summary>
    public async Task<Guid> TillCountAsync(bool explained = false)
    {
        var counted = await BffHarness.PostJsonAsync(sales.Client, "/api/payments/till-counts", new { warehouseId = await WarehouseAsync(), counted = "10.00" }, Key());
        Assert.True(counted.StatusCode == HttpStatusCode.Created, await counted.Content.ReadAsStringAsync(Ct));
        var id = (await counted.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("id").GetGuid();
        if (explained)
        {
            var given = await BffHarness.PostJsonAsync(sales.Client, $"/api/payments/till-counts/{id}/reason", new { reason = "Change" }, Key());
            Assert.True(given.StatusCode == HttpStatusCode.Created, await given.Content.ReadAsStringAsync(Ct));
        }

        return id;

        static Dictionary<string, string> Key() => new() { ["Idempotency-Key"] = Guid.NewGuid().ToString("N") };
    }

    /// <summary>A company that may type old debts, and its customer.</summary>
    public async Task<Guid> OwingFromBeforeAsync()
    {
        await sales.MapOpeningsAsync();
        var customer = await CustomerAsync();
        await MoveToAzerbaijanAsync();
        await sales.StopVatAsync("2025-01-01");
        await StartedAsync();
        return customer;
    }

    /// <summary>One line of 10.00 the customer owed from before the start date.</summary>
    public static object OldDebt(Guid customer) =>
        new { lines = new[] { new { customerId = customer, number = "N-1", documentDate = "2026-01-15", amount = "10.00" } } };

    /// <summary>Such a debt, posted to the ledger; <paramref name="undone"/> takes it back at once.</summary>
    public Task<Guid> OpeningDebtAsync(bool undone = false) => FromBeforeAsync("/api/payments/opening-debts", undone);

    /// <summary>The same line as money the customer had paid in advance.</summary>
    public Task<Guid> OpeningAdvanceAsync(bool undone = false) => FromBeforeAsync("/api/payments/opening-advances", undone);

    /// <summary>An old advance of 10.00 and a posted invoice of the same customer that owes more.</summary>
    public async Task<(Guid Advance, Guid Invoice)> OpeningAdvanceWithInvoiceAsync()
    {
        var customer = await OwingFromBeforeAsync();
        var advance = await FromBeforeAsync("/api/payments/opening-advances", undone: false, customer);

        // The advance is typed; the invoice is posted where the company's currency and the product's VAT rate belong.
        await MoveToAsync("PL");
        var warehouse = await sales.CreateWarehouseAsync("ADV");
        var service = await sales.CreateProductAsync("S-ADV", kind: "service");
        var invoice = await sales.DraftAsync(customer, warehouse, service, 1m, 100.00m, sales.Today);
        await sales.TrackedAsync(() => sales.PostAndReadAsync(invoice));
        return (advance, invoice);
    }

    private async Task<Guid> FromBeforeAsync(string path, bool undone, Guid? of = null)
    {
        var customer = of ?? await OwingFromBeforeAsync();
        var row = Guid.Empty;
        await sales.TrackedAsync(async () =>
        {
            var response = await BffHarness.PostJsonAsync(
                sales.Client, path, OldDebt(customer), new Dictionary<string, string> { ["Idempotency-Key"] = Guid.NewGuid().ToString("N") });
            Assert.True(response.StatusCode == HttpStatusCode.Created, await response.Content.ReadAsStringAsync(Ct));
            row = (await response.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("rows")[0].GetProperty("id").GetGuid();
        });
        if (undone)
        {
            await sales.TrackedAsync(() => PostKeyedAsync($"{path}/{row}/reverse", new { reason = "Typed wrong" }));
        }

        return row;
    }

    /// <summary>5.00 of such an order's money that its posted invoice used; <paramref name="undone"/> takes it back at once.</summary>
    public async Task<Guid> UsedAdvanceAsync(bool undone = false)
    {
        await StockAsync();
        var (order, _) = await AdvanceAsync();

        // The money is taken; the invoice is posted where the company's currency and the product's VAT rate belong.
        await MoveToAsync("PL");

        var (_, application) = await sales.UsedAsync(order, "1");
        if (undone)
        {
            await PostKeyedAsync($"/api/payments/advance-applications/{application}/reverse", new { reason = "Typed twice" });
        }

        return application;
    }

    /// <summary>An expense of 10.00 the ledger has posted; <paramref name="undone"/> takes it back at once.</summary>
    public async Task<Guid> ExpenseAsync(bool undone = false)
    {
        await sales.MapExpensesAsync();
        var expense = await sales.SpentAsync(IdempotentRoutes.Today);
        if (undone)
        {
            Assert.Equal(HttpStatusCode.Created, (await sales.UndoExpenseAsync(expense, IdempotentRoutes.Today)).StatusCode);
        }

        return expense;
    }

    /// <summary>A transfer of 10.00 from the till to the bank the ledger has posted; <paramref name="undone"/> takes it back at once.</summary>
    public async Task<Guid> TransferAsync(bool undone = false)
    {
        var transfer = await sales.MovedAsync(Place.Till(), Place.Bank, date: IdempotentRoutes.Today);
        if (undone)
        {
            await sales.MoveUndoneAsync(MoneyMoveCalls.Transfers, transfer, IdempotentRoutes.Today);
        }

        return transfer;
    }

    /// <summary>10.00 of the owner's the ledger has posted; <paramref name="undone"/> takes it back at once.</summary>
    public async Task<Guid> OwnerMoneyAsync(bool undone = false)
    {
        await sales.MapOwnerMoneyAsync();
        var money = await sales.OwnerMovedAsync("in", method: "bank", date: IdempotentRoutes.Today);
        if (undone)
        {
            await sales.MoveUndoneAsync(MoneyMoveCalls.OwnerMoney, money, IdempotentRoutes.Today);
        }

        return money;
    }

    /// <summary>A supplier of a company that is not a VAT payer and has a start date.</summary>
    public async Task<Guid> SupplierWithoutDebtAsync()
    {
        await sales.StopVatAsync("2026-01-01");
        await sales.MapOpeningsAsync();
        await StartedAsync();
        return await sales.SupplierAsync();
    }

    /// <summary>The same supplier with an opening debt of 10.00 the ledger has posted.</summary>
    public async Task<Guid> OwedSupplierAsync()
    {
        var supplier = await SupplierWithoutDebtAsync();
        await sales.OwedBeforeAsync(supplier, "10.00");
        return supplier;
    }

    /// <summary>An opening debt of 10.00 the ledger has posted; <paramref name="undone"/> takes it back at once.</summary>
    public async Task<Guid> SupplierOpeningDebtAsync(bool undone = false)
    {
        var debt = await sales.OwedBeforeAsync(await SupplierWithoutDebtAsync(), "10.00");
        if (undone)
        {
            await sales.OwedUndoneAsync(debt);
        }

        return debt;
    }

    /// <summary>10.00 paid to a supplier; <paramref name="undone"/> takes it back at once.</summary>
    public async Task<Guid> SupplierPaymentAsync(bool undone = false)
    {
        var payment = await sales.PaidSupplierAsync(await OwedSupplierAsync(), "10.00", "10.00", date: IdempotentRoutes.Today);
        if (undone)
        {
            await sales.MoveUndoneAsync(SupplierPaymentCalls.SupplierPayments, payment, IdempotentRoutes.Today);
        }

        return payment;
    }

    private async Task<Guid> PostKeyedAsync(string path, object body)
    {
        var response = await BffHarness.PostJsonAsync(
            sales.Client, path, body, new Dictionary<string, string> { ["Idempotency-Key"] = Guid.NewGuid().ToString("N") });
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("id").GetGuid();
    }

    /// <summary>The invoice numbers the company has taken: the FV series' counter, which a posting moves once.</summary>
    public Task<long> InvoiceNumbersAsync() =>
        CountAsync($"SELECT coalesce(max(last_value), 0)::bigint FROM numbering.number_series WHERE tenant_id = '{Tenant}' AND code = 'FV'");

    /// <summary>A count read through the owner connection: what was committed, past row-level security.</summary>
    public async Task<long> CountAsync(string sql)
    {
        await using var owner = new NpgsqlConnection(sales.Handler.OwnerConnectionString);
        await owner.OpenAsync(Ct);
        return await TestDatabase.CountAsync(owner, sql, Ct);
    }

    /// <summary>The stock documents of the company: one per posting, however many movements it wrote.</summary>
    public Task<long> MovementsAsync() =>
        CountAsync($"SELECT count(DISTINCT document_id) FROM inventory.stock_movements WHERE tenant_id = '{Tenant}'");

    /// <summary>
    /// The key locks of one module held by any session in this class's database: a lock left on a pooled connection shows only here.
    /// </summary>
    public Task<long> KeyLocksAsync(string module) =>
        CountAsync(
            "SELECT count(*) FROM pg_locks WHERE locktype = 'advisory' AND objsubid = 2 "
            + $"AND classid = hashtext('{IdempotencyLock.ClassText(module)}')::oid AND {TestDatabase.InThisDatabase}");

    /// <summary>The key rows of one key: those that carry an answer, and those that do not.</summary>
    public async Task<(long Answered, long Bodyless, int? Status)> KeyRowsAsync(string module, string key)
    {
        await using var owner = new NpgsqlConnection(sales.Handler.OwnerConnectionString);
        await owner.OpenAsync(Ct);
        await using var command = new NpgsqlCommand(
            $"""
             SELECT count(*) FILTER (WHERE body IS NOT NULL), count(*) FILTER (WHERE body IS NULL), max(status)
             FROM {module}.idempotency_keys WHERE tenant_id = @tenant AND key = @key
             """,
            owner);
        command.Parameters.AddWithValue("tenant", Tenant);
        command.Parameters.AddWithValue("key", key);
        await using var reader = await command.ExecuteReaderAsync(Ct);
        await reader.ReadAsync(Ct);
        return (reader.GetInt64(0), reader.GetInt64(1), reader.IsDBNull(2) ? null : reader.GetInt32(2));
    }

    /// <summary>The id the answer names, and whether the command's own row carries it.</summary>
    public async Task<bool> PersistedAsync(IdempotentRoute route, HttpResponseMessage response)
    {
        var body = await response.Content.ReadFromJsonAsync<JsonElement>(Ct);
        var named = body.GetProperty(route.IdProperty);
        if (named.ValueKind == JsonValueKind.Object)
        {
            // A file of debts is answered with its totals.
            var loaded = named.GetProperty("amount").GetString();
            return await CountAsync($"SELECT count(*) FROM (SELECT sum(amount) AS total FROM {route.IdTable} WHERE tenant_id = '{Tenant}') AS written WHERE total = {loaded}") > 0;
        }

        var id = named.ValueKind == JsonValueKind.Array ? named[0].GetProperty("id").GetGuid() : named.GetGuid();
        var column = route.IdTable is "inventory.stock_movements" or "sales.order_transfers" ? "document_id" : "id";
        return await CountAsync($"SELECT count(*) FROM {route.IdTable} WHERE {column} = '{id}'") > 0;
    }
}
