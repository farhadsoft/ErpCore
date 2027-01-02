using System.Net;
using ErpCore.Infrastructure.Idempotency;
using ErpCore.IntegrationTests.Payments;
using ErpCore.IntegrationTests.Sales;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;

namespace ErpCore.IntegrationTests.Idempotency;

/// <summary>
/// The key of every idempotent route is answered inside the command's own transaction: a process that dies right after the
/// commit leaves the answer behind, so the retry replays it instead of running the command a second time; the command runs on the
/// session that holds the key; and a refusal commits nothing, so storing it after the command is safe and a repeat replays it.
/// </summary>
public sealed class IdempotencyRouteTests(PostgresFixture postgres, IdempotencyHost host) : IAsyncLifetime, IClassFixture<IdempotencyHost>, IClassFixture<PostgresFixture>
{
    private SalesHarness _company = null!;

    private RouteWorld _world = null!;

    public static TheoryData<string> Routes => IdempotentRoutes.Names;

    public static TheoryData<string> Refusals => [.. RefusalCases.Keys];

    /// <summary>One refusal per route, each produced before any write or inside a transaction that rolls back.</summary>
    private static readonly Dictionary<string, Func<RouteWorld, Task<(string Route, RouteCall Call)>>> RefusalCases = new(StringComparer.Ordinal)
    {
        // Inside the payment's transaction, after the receivable lock: the invoice owes 73.80.
        ["payments"] = async world =>
        {
            var invoice = await world.PostedInvoiceAsync();
            return ("payments", new RouteCall(
                "/api/payments/payments",
                new { invoiceId = invoice, amount = "100.00", method = "bank", paymentDate = IdempotentRoutes.Today },
                () => world.CountAsync($"SELECT count(*) FROM payments.payments WHERE tenant_id = '{world.Tenant}'")));
        },
        // Inside the customer payment's transaction, after the locks of every invoice: the customer owes 73.80.
        ["customer-payments"] = async world =>
        {
            var (customer, _) = await world.CustomerOwingAsync();
            return ("customer-payments", new RouteCall(
                $"/api/payments/customers/{customer}/payment",
                new { method = "bank", amount = "100.00" },
                () => world.CountAsync($"SELECT count(*) FROM payments.payments WHERE tenant_id = '{world.Tenant}'")));
        },
        // Inside the undo's transaction, after the receivable lock: the payment is already taken back.
        ["payment-undos"] = async world =>
        {
            var payment = await world.PaymentAsync(undone: true);
            return ("payment-undos", new RouteCall(
                $"/api/payments/payments/{payment}/reverse",
                new { date = IdempotentRoutes.Today, reason = "Typed twice" },
                () => world.CountAsync($"SELECT count(*) FROM payments.payments WHERE tenant_id = '{world.Tenant}'")));
        },
        // Inside the refund's transaction, after the receivable lock: the company owes the buyer 24.60.
        ["refunds"] = async world =>
        {
            var invoice = await world.OwedInvoiceAsync();
            return ("refunds", new RouteCall(
                "/api/payments/refunds",
                new { invoiceId = invoice, amount = "30.00", method = "bank", refundDate = IdempotentRoutes.Today },
                () => world.CountAsync($"SELECT count(*) FROM payments.refunds WHERE tenant_id = '{world.Tenant}'")));
        },
        ["refund-undos"] = async world =>
        {
            var refund = await world.RefundAsync(undone: true);
            return ("refund-undos", new RouteCall(
                $"/api/payments/refunds/{refund}/reverse",
                new { date = IdempotentRoutes.Today, reason = "Typed twice" },
                () => world.CountAsync($"SELECT count(*) FROM payments.refunds WHERE tenant_id = '{world.Tenant}'")));
        },
        // Inside the expense's transaction, after the company row is locked: the date is after today.
        ["expenses"] = world => Task.FromResult(("expenses", new RouteCall(
            "/api/payments/expenses",
            new { date = "2099-01-01", category = "other", method = "bank", amount = "10.00" },
            () => world.CountAsync($"SELECT count(*) FROM payments.money_out WHERE tenant_id = '{world.Tenant}'")))),
        // Inside the undo's transaction, after its lock: the expense is already taken back.
        ["expense-undos"] = async world =>
        {
            var expense = await world.ExpenseAsync(undone: true);
            return ("expense-undos", new RouteCall(
                $"/api/payments/expenses/{expense}/reverse",
                new { date = IdempotentRoutes.Today, reason = "Typed twice" },
                () => world.CountAsync($"SELECT count(*) FROM payments.money_out WHERE tenant_id = '{world.Tenant}'")));
        },
        // As the expense and its undo above: a date after today, and a row already taken back.
        ["money-transfers"] = world => Task.FromResult(("money-transfers", new RouteCall(
            "/api/payments/transfers",
            new { date = "2099-01-01", fromMethod = "cash", toMethod = "bank", amount = "10.00" },
            () => world.CountAsync($"SELECT count(*) FROM payments.money_out WHERE tenant_id = '{world.Tenant}'")))),
        ["money-transfer-undos"] = async world =>
        {
            var transfer = await world.TransferAsync(undone: true);
            return ("money-transfer-undos", new RouteCall(
                $"/api/payments/transfers/{transfer}/reverse",
                new { date = IdempotentRoutes.Today, reason = "Typed twice" },
                () => world.CountAsync($"SELECT count(*) FROM payments.money_out WHERE tenant_id = '{world.Tenant}'")));
        },
        ["owner-money"] = world => Task.FromResult(("owner-money", new RouteCall(
            "/api/payments/owner-money",
            new { date = "2099-01-01", direction = "in", method = "bank", amount = "10.00" },
            () => world.CountAsync($"SELECT count(*) FROM payments.money_out WHERE tenant_id = '{world.Tenant}'")))),
        ["owner-money-undos"] = async world =>
        {
            var money = await world.OwnerMoneyAsync(undone: true);
            return ("owner-money-undos", new RouteCall(
                $"/api/payments/owner-money/{money}/reverse",
                new { date = IdempotentRoutes.Today, reason = "Typed twice" },
                () => world.CountAsync($"SELECT count(*) FROM payments.money_out WHERE tenant_id = '{world.Tenant}'")));
        },
        // All four inside the transaction, after the supplier's lock.
        ["supplier-payments"] = async world => ("supplier-payments", new RouteCall(
            SupplierPaymentCalls.SupplierPayments,
            SupplierPaymentCalls.PaymentBody(await world.OwedSupplierAsync(), "10.01", "10.00", IdempotentRoutes.Today),
            () => world.CountAsync($"SELECT count(*) FROM payments.money_out WHERE tenant_id = '{world.Tenant}'"))),
        ["supplier-payment-undos"] = async world => ("supplier-payment-undos", new RouteCall(
            $"{SupplierPaymentCalls.SupplierPayments}/{await world.SupplierPaymentAsync(undone: true)}/reverse",
            new { date = IdempotentRoutes.Today, reason = "Typed twice" },
            () => world.CountAsync($"SELECT count(*) FROM payments.money_out WHERE tenant_id = '{world.Tenant}'"))),
        ["supplier-opening-debts"] = async world => ("supplier-opening-debts", new RouteCall(
            SupplierPaymentCalls.OpeningDebts,
            SupplierPaymentCalls.OpeningDebtsBody((await world.OwedSupplierAsync(), "10.00")),
            () => world.CountAsync($"SELECT count(*) FROM payments.supplier_opening_debts WHERE tenant_id = '{world.Tenant}'"))),
        ["supplier-opening-debts-file"] = async world =>
        {
            await world.OwedSupplierAsync();
            return ("supplier-opening-debts-file", new RouteCall(
                $"{SupplierPaymentCalls.OpeningDebts}/import/apply",
                RouteWorld.SupplierDebtFile,
                () => world.CountAsync($"SELECT count(*) FROM payments.supplier_opening_debts WHERE tenant_id = '{world.Tenant}'")));
        },
        ["supplier-opening-debt-undos"] = async world => ("supplier-opening-debt-undos", new RouteCall(
            $"{SupplierPaymentCalls.OpeningDebts}/{await world.SupplierOpeningDebtAsync(undone: true)}/reverse",
            new { reason = "Typed wrong" },
            () => world.CountAsync($"SELECT count(*) FROM payments.supplier_opening_debts WHERE tenant_id = '{world.Tenant}'"))),
        // All four inside the transaction, after the order's lock: the order is worth 10.00, and 5.00 is held on it.
        ["advances"] = async world =>
        {
            var order = await world.AdvanceOrderAsync();
            return ("advances", new RouteCall(
                $"/api/payments/orders/{order}/advances",
                new { method = "bank", amount = "10.01" },
                () => world.CountAsync($"SELECT count(*) FROM payments.order_advances WHERE tenant_id = '{world.Tenant}'")));
        },
        ["advance-refunds"] = async world =>
        {
            var (order, _) = await world.AdvanceAsync();
            return ("advance-refunds", new RouteCall(
                $"/api/payments/orders/{order}/advances/refunds",
                new { method = "bank", amount = "5.01", reason = "Order cancelled" },
                () => world.CountAsync($"SELECT count(*) FROM payments.order_advances WHERE tenant_id = '{world.Tenant}'")));
        },
        ["advance-undos"] = async world =>
        {
            var (_, advance) = await world.AdvanceAsync(undone: true);
            return ("advance-undos", new RouteCall(
                $"/api/payments/advances/{advance}/reverse",
                new { reason = "Typed twice" },
                () => world.CountAsync($"SELECT count(*) FROM payments.order_advances WHERE tenant_id = '{world.Tenant}'")));
        },
        // Inside the opening's transaction, after the company row is locked: the bank already has its figure.
        ["openings"] = async world =>
        {
            await world.OpeningMoneyAsync();
            return ("openings", new RouteCall(
                "/api/payments/openings",
                new { method = "bank", amount = "10.00" },
                () => world.CountAsync($"SELECT count(*) FROM payments.money_openings WHERE tenant_id = '{world.Tenant}'")));
        },
        ["opening-undos"] = async world =>
        {
            var opening = await world.OpeningMoneyAsync(undone: true);
            return ("opening-undos", new RouteCall(
                $"/api/payments/openings/{opening}/reverse",
                new { reason = "Typed wrong" },
                () => world.CountAsync($"SELECT count(*) FROM payments.money_openings WHERE tenant_id = '{world.Tenant}'")));
        },
        ["till-counts"] = async world => ("till-counts", new RouteCall(
            "/api/payments/till-counts",
            new { warehouseId = await world.WarehouseAsync(), counted = "-0.01" },
            () => world.CountAsync($"SELECT count(*) FROM payments.till_counts WHERE tenant_id = '{world.Tenant}'"))),
        // Inside the reason's transaction, after its lock: the count is explained already.
        ["till-count-reasons"] = async world => ("till-count-reasons", new RouteCall(
            $"/api/payments/till-counts/{await world.TillCountAsync(explained: true)}/reason",
            new { reason = "Another one" },
            () => world.CountAsync($"SELECT count(*) FROM payments.till_count_reasons WHERE tenant_id = '{world.Tenant}'"))),
        // Inside the debt's transaction, after the customer is locked: the number is already written.
        ["opening-debts"] = async world =>
        {
            await world.OpeningDebtAsync();
            var customer = await world.CustomerAsync();
            return ("opening-debts", new RouteCall(
                "/api/payments/opening-debts",
                RouteWorld.OldDebt(customer),
                () => world.CountAsync($"SELECT count(*) FROM payments.customer_opening_debts WHERE tenant_id = '{world.Tenant}'")));
        },
        ["opening-debts-file"] = async world =>
        {
            await world.OpeningDebtAsync();
            return ("opening-debts-file", new RouteCall(
                "/api/payments/opening-debts/import/apply",
                RouteWorld.OldDebtFile,
                () => world.CountAsync($"SELECT count(*) FROM payments.customer_opening_debts WHERE tenant_id = '{world.Tenant}'")));
        },
        ["opening-debt-undos"] = async world =>
        {
            var debt = await world.OpeningDebtAsync(undone: true);
            return ("opening-debt-undos", new RouteCall(
                $"/api/payments/opening-debts/{debt}/reverse",
                new { reason = "Typed wrong" },
                () => world.CountAsync($"SELECT count(*) FROM payments.customer_opening_debts WHERE tenant_id = '{world.Tenant}'")));
        },
        ["opening-advances"] = async world =>
        {
            await world.OpeningAdvanceAsync();
            var customer = await world.CustomerAsync();
            return ("opening-advances", new RouteCall(
                "/api/payments/opening-advances",
                RouteWorld.OldDebt(customer),
                () => world.CountAsync($"SELECT count(*) FROM payments.customer_opening_advances WHERE tenant_id = '{world.Tenant}'")));
        },
        ["opening-advance-undos"] = async world =>
        {
            var advance = await world.OpeningAdvanceAsync(undone: true);
            return ("opening-advance-undos", new RouteCall(
                $"/api/payments/opening-advances/{advance}/reverse",
                new { reason = "Typed wrong" },
                () => world.CountAsync($"SELECT count(*) FROM payments.customer_opening_advances WHERE tenant_id = '{world.Tenant}'")));
        },
        ["opening-advance-uses"] = async world =>
        {
            var (advance, invoice) = await world.OpeningAdvanceWithInvoiceAsync();
            return ("opening-advance-uses", new RouteCall(
                $"/api/payments/opening-advances/{advance}/uses",
                new { invoiceId = invoice, amount = "1000.00" },
                () => world.CountAsync($"SELECT count(*) FROM payments.advance_applications WHERE tenant_id = '{world.Tenant}'")));
        },
        ["opening-advance-refunds"] = async world =>
        {
            var advance = await world.OpeningAdvanceAsync();
            return ("opening-advance-refunds", new RouteCall(
                $"/api/payments/opening-advances/{advance}/refunds",
                new { method = "bank", amount = "1000.00", reason = "Customer left" },
                () => world.CountAsync($"SELECT count(*) FROM payments.order_advances WHERE tenant_id = '{world.Tenant}'")));
        },
        ["advance-take-backs"] = async world =>
        {
            var application = await world.UsedAdvanceAsync(undone: true);
            return ("advance-take-backs", new RouteCall(
                $"/api/payments/advance-applications/{application}/reverse",
                new { reason = "Typed twice" },
                () => world.CountAsync($"SELECT count(*) FROM payments.advance_applications WHERE tenant_id = '{world.Tenant}'")));
        },
        ["orders"] = async world =>
        {
            var product = await world.ProductAsync();
            return ("orders", new RouteCall(
                "/api/sales/orders",
                new
                {
                    customerId = Guid.NewGuid(),
                    orderDate = IdempotentRoutes.Today,
                    lines = new[] { new { productId = product, quantity = "1", unitPrice = "10.00", discountPercent = "0" } },
                },
                () => world.CountAsync($"SELECT count(*) FROM sales.orders WHERE tenant_id = '{world.Tenant}'")));
        },
        // Refused under the order's lock: more than the order's one unit.
        ["order-sales"] = async world =>
        {
            var order = await world.OrderAsync();
            var line = await world.OrderLineAsync(order);
            return ("order-sales", new RouteCall(
                $"/api/sales/orders/{order}/invoice",
                new { issueDate = IdempotentRoutes.Today, lines = new[] { new { orderLineId = line, quantity = "5" } } },
                () => world.CountAsync($"SELECT count(*) FROM sales.invoices WHERE tenant_id = '{world.Tenant}'")));
        },
        ["invoices"] = async world =>
        {
            var warehouse = await world.WarehouseAsync();
            var product = await world.ProductAsync();
            return ("invoices", new RouteCall(
                "/api/sales/invoices",
                new
                {
                    customerId = Guid.NewGuid(),
                    issueDate = IdempotentRoutes.Today,
                    warehouseId = warehouse,
                    lines = new[] { new { productId = product, quantity = "1", unitPrice = "10.00", discountPercent = "0" } },
                },
                () => world.CountAsync($"SELECT count(*) FROM sales.invoices WHERE tenant_id = '{world.Tenant}'")));
        },
        ["credit-notes"] = async world =>
        {
            var invoice = await world.PostedInvoiceAsync();
            return ("credit-notes", new RouteCall(
                $"/api/sales/invoices/{invoice}/credit-notes",
                new { lines = new[] { new { invoiceLineId = world.PostedLine, quantity = "5" } } },
                () => world.CountAsync($"SELECT count(*) FROM sales.invoices WHERE tenant_id = '{world.Tenant}'")));
        },

        // Refused after NextAsync took FV/2 inside the posting's transaction: the counter must stay at 1, or the series has a gap.
        ["post-out-of-order"] = async world =>
        {
            await world.PostedInvoiceAsync();
            var draft = await world.DraftAsync(1m, "2026-11-20");
            return ("post", new RouteCall($"/api/sales/invoices/{draft}/post", new { }, world.InvoiceNumbersAsync));
        },

        // Refused by the stock service on the posting's transaction, after the number was taken: no number, no movement.
        ["post-short"] = async world =>
        {
            var draft = await world.DraftAsync(100m);
            return ("post", new RouteCall(
                $"/api/sales/invoices/{draft}/post",
                new { },
                async () => await world.InvoiceNumbersAsync() + await world.MovementsAsync()));
        },
        // Refused before the record's transaction opens: nothing starts before 2000.
        ["vat-statuses"] = world => Task.FromResult(("vat-statuses", new RouteCall(
            "/api/sales/vat-statuses",
            new { effectiveFrom = "1999-12-31", isVatPayer = false },
            () => world.CountAsync($"SELECT count(*) FROM sales.vat_statuses WHERE tenant_id = '{world.Tenant}'")))),
        ["receipts"] = async world =>
        {
            var warehouse = await world.WarehouseAsync();
            return ("receipts", new RouteCall(
                "/api/inventory/receipts",
                new { warehouseId = warehouse, lines = new[] { new { productId = Guid.NewGuid(), quantity = "5", unitCost = "10.00" } } },
                world.MovementsAsync));
        },

        // Refused inside the posting's transaction, after the balances were locked: the product has already moved.
        ["opening-stock"] = async world =>
        {
            await world.ProductAsync();
            await world.MoveToAzerbaijanAsync();
            var (warehouse, product) = await world.StockAsync();
            return ("opening-stock", new RouteCall(
                "/api/inventory/opening-stock",
                new { warehouseId = warehouse, asOf = "2026-01-01", lines = new[] { new { productId = product, quantity = "5", unitCost = "10.00" } } },
                world.MovementsAsync));
        },

        // A refusal for a file, found under the balance locks: a row that would add stock names no cost.
        ["opening-stock-file"] = async world =>
        {
            await world.ProductAsync();
            await world.MoveToAzerbaijanAsync();
            await world.StockAsync();
            return ("opening-stock-file", new RouteCall(
                "/api/inventory/opening-stock/import/apply?asOf=2026-01-01",
                RouteWorld.OpeningFileWithoutCost,
                world.MovementsAsync));
        },

        // Refused inside the cancel's transaction, after the header and the balances were locked: the product has moved since.
        ["opening-stock-cancel"] = async world =>
        {
            var opening = await world.OpeningAsync();
            await world.StockAsync();
            return ("opening-stock-cancel", new RouteCall(
                $"/api/inventory/opening-stock/{opening}/cancel",
                new { },
                world.MovementsAsync));
        },

        // Refused inside the cancel's transaction, after the header and the balances were locked: less is left than the receipt brought.
        ["receipt-cancel"] = async world =>
        {
            var receipt = await world.ReceiptSoldAfterwardsAsync();
            return ("receipt-cancel", new RouteCall(
                $"/api/inventory/receipts/{receipt}/cancel",
                new { reason = "Wrong supplier" },
                world.MovementsAsync));
        },

        // Short stock is found inside the posting's transaction, after the balances were locked and their placeholders written.
        ["issues"] = async world =>
        {
            var (warehouse, product) = await world.StockAsync();
            return ("issues", new RouteCall(
                "/api/inventory/issues",
                new { warehouseId = warehouse, lines = new[] { new { productId = product, quantity = "50" } } },
                world.MovementsAsync));
        },
        ["transfers"] = async world =>
        {
            var (warehouse, product) = await world.StockAsync();
            var target = await world.SecondWarehouseAsync();
            return ("transfers", new RouteCall(
                "/api/inventory/transfers",
                new { warehouseId = warehouse, targetWarehouseId = target, lines = new[] { new { productId = product, quantity = "50" } } },
                world.MovementsAsync));
        },

        // Refused inside the receipt's transaction, after the document was locked: more than is on the way.
        ["transfer-receipts"] = async world =>
        {
            var transfer = await world.TransferOnTheWayAsync();
            return ("transfer-receipts", new RouteCall(
                $"/api/inventory/documents/{transfer}/receipts",
                new { lines = new[] { new { lineNo = 1, good = "5" } } },
                world.ReceiptsAsync));
        },

        // Refused before the count's transaction opens: the warehouse is not one of the company's.
        ["counts"] = world => Task.FromResult(("counts", new RouteCall(
            "/api/inventory/counts",
            new { warehouseId = Guid.NewGuid(), lines = Array.Empty<object>() },
            () => world.CountAsync($"SELECT count(*) FROM inventory.stock_counts WHERE tenant_id = '{world.Tenant}'")))),
    };

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync()
    {
        _company = await host.OpenCompanyAsync(postgres);
        _world = new RouteWorld(_company);
    }

    public async ValueTask DisposeAsync() => await _company.DisposeAsync();

    [Theory]
    [MemberData(nameof(Routes))]
    public async Task A_crash_after_the_commit_is_replayed_not_repeated(string name)
    {
        var route = IdempotentRoutes.Named(name);
        var call = await route.Prepare(_world);
        var key = Guid.NewGuid().ToString();
        var before = await call.Effect();

        host.Probe.CrashAfterCommit(key, route.Context);
        var crashed = await IdempotentRoutes.SendAsync(_company, call, key);
        Assert.Equal(HttpStatusCode.InternalServerError, crashed.StatusCode);

        var retry = await IdempotentRoutes.SendAsync(_company, call, key);

        Assert.Equal(before + 1, await call.Effect());
        Assert.Equal(route.Success, retry.StatusCode);
        Assert.Equal("true", Assert.Single(retry.Headers.GetValues("Idempotent-Replay")));
        Assert.True(await _world.PersistedAsync(route, retry), "the replayed answer names the command the crashed request committed");
        var rows = await _world.KeyRowsAsync(route.Module, key);
        Assert.Equal((1L, 0L), (rows.Answered, rows.Bodyless));
    }

    [Fact]
    public void Every_idempotent_route_is_crash_tested()
    {
        var keyed = host.Harness.Factory.Services
            .GetServices<EndpointDataSource>()
            .SelectMany(source => source.Endpoints)
            .OfType<RouteEndpoint>()
            .Where(endpoint => endpoint.Metadata.GetMetadata<IdempotentEndpointMetadata>() is not null)
            .Select(endpoint => $"{endpoint.Metadata.GetMetadata<IHttpMethodMetadata>()!.HttpMethods.Single()} /{endpoint.RoutePattern.RawText!.TrimStart('/')}")
            .Order(StringComparer.Ordinal)
            .ToList();

        Assert.Equal([.. IdempotentRoutes.All.Select(route => route.Route).Order(StringComparer.Ordinal)], keyed);
    }

    [Theory]
    [MemberData(nameof(Routes))]
    public async Task The_key_is_held_on_the_command_connection(string name)
    {
        var route = IdempotentRoutes.Named(name);
        var call = await route.Prepare(_world);
        var key = Guid.NewGuid().ToString();
        host.Probe.LookAtLock(key, route.Context, route.Module);

        var answered = await IdempotentRoutes.SendAsync(_company, call, key);

        Assert.Equal(route.Success, answered.StatusCode);
        Assert.True(host.Probe.LockSeen(key), "the command's transaction runs on the session that holds the key");
        TestContext.Current.TestOutputHelper?.WriteLine($"{name}: at most {host.Probe.MostConnections(key)} connection(s) open at once");
    }

    [Theory]
    [MemberData(nameof(Refusals))]
    public async Task A_refusal_commits_nothing_and_is_replayed(string refusal)
    {
        var (name, call) = await RefusalCases[refusal](_world);
        var route = IdempotentRoutes.Named(name);
        var key = Guid.NewGuid().ToString();
        var before = await call.Effect();

        var refused = await IdempotentRoutes.SendAsync(_company, call, key);
        var body = await refused.Content.ReadAsStringAsync(Ct);

        Assert.InRange((int) refused.StatusCode, StatusCodes.Status400BadRequest, StatusCodes.Status499ClientClosedRequest);
        if (refusal == "opening-stock")
        {
            // An earlier check (the company's country) would refuse too, before the transaction this case is about.
            Assert.Contains("inventory.opening_stock_moved", body, StringComparison.Ordinal);
        }

        if (refusal == "opening-stock-file")
        {
            Assert.Contains("inventory.opening_row_cost", body, StringComparison.Ordinal);
        }

        if (refusal == "opening-debts-file")
        {
            Assert.Contains("payments.opening_debt_duplicate", body, StringComparison.Ordinal);
        }

        if (refusal == "supplier-opening-debts-file")
        {
            Assert.Contains("payments.supplier_debt_exists", body, StringComparison.Ordinal);
        }

        if (refusal == "opening-stock-cancel")
        {
            Assert.Contains("inventory.opening_cancel_moved", body, StringComparison.Ordinal);
        }

        if (refusal == "receipt-cancel")
        {
            Assert.Contains("inventory.cancel_not_enough_stock", body, StringComparison.Ordinal);
        }

        Assert.Equal(before, await call.Effect());
        var rows = await _world.KeyRowsAsync(route.Module, key);
        Assert.Equal((1L, 0L, (int?) refused.StatusCode), (rows.Answered, rows.Bodyless, rows.Status));

        var repeat = await IdempotentRoutes.SendAsync(_company, call, key);

        Assert.Equal(refused.StatusCode, repeat.StatusCode);
        Assert.Equal("true", Assert.Single(repeat.Headers.GetValues("Idempotent-Replay")));
        Assert.Equal(body, await repeat.Content.ReadAsStringAsync(Ct));
        Assert.Equal(before, await call.Effect());
    }
}
