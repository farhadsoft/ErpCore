using System.Net;
using System.Text.Json;
using ErpCore.IntegrationTests.Auth;
using ErpCore.IntegrationTests.Payments;
using ErpCore.IntegrationTests.Sales;
using ErpCore.Modules.Audit.Contracts;
using Microsoft.Extensions.DependencyInjection;
using static ErpCore.IntegrationTests.Auth.LocationScopeSetup;

namespace ErpCore.IntegrationTests.Audit;

/// <summary>
/// A cost is no more visible in the audit log than on the screens (ERPCO-816): goods costs need <c>inventory.cost.read</c>, journal
/// amounts <c>ledger.read</c>, money paid out <c>payments.out</c>. The company received 100 pieces at 7.1234 and sold 3 of them.
/// </summary>
public sealed class AuditCostMaskTests(PostgresFixture postgres, RefundHost host)
    : IAsyncLifetime, IClassFixture<PostgresFixture>, IClassFixture<RefundHost>
{
    private const string Cost = "inventory.cost.read";

    private const string Journal = "ledger.read";

    private const string MoneyPaidOut = "payments.out";

    private const string Secret = "7.5555";

    private SalesHarness _sales = null!;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync()
    {
        await host.EnsureStartedAsync(postgres);
        _sales = SalesHarness.OnHost(host.Harness, "audit-cost");
        await _sales.InitializeAsync();
    }

    public async ValueTask DisposeAsync() => await _sales.DisposeAsync();

    [Fact]
    public async Task What_a_receipt_and_a_sale_cost_is_hidden_in_the_log_from_a_member_who_may_not_see_it()
    {
        var shop = await _sales.CreateWarehouseAsync();
        var product = await _sales.CreateProductAsync();
        await _sales.TrackedAsync(() => _sales.ReceiveAsync(shop, product, 100m, 7.1234m));
        var draft = await _sales.DraftAsync(await _sales.CreateCustomerAsync(), shop, product, 3m, 50m, _sales.Today);
        await _sales.TrackedAsync(() => _sales.PostAndReadAsync(draft));

        using var without = await MemberWithAsync("audit.entries.read");
        using var cost = await MemberWithAsync("audit.entries.read", Cost);
        using var journal = await MemberWithAsync("audit.entries.read", Journal);

        (string Entity, string[] Fields, HttpClient With)[] cases =
        [
            ("StockMovement", ["UnitCost", "TotalCost"], cost),
            ("StockBalance", ["TotalCost", "LastUnitCost"], cost),
            ("Invoice", ["CostAmount"], cost),
            ("InvoiceLine", ["UnitCost"], cost),
            ("JournalLineRow", ["Debit", "Credit"], journal),
        ];
        foreach (var (entity, fields, with) in cases)
        {
            foreach (var field in fields)
            {
                var shown = await ValuesAsync(with, entity, field);
                Assert.True(shown.Any(value => value.Any(char.IsAsciiDigit)), $"{entity}.{field} is not in the log.");
                Assert.DoesNotContain(AuditFieldMask.Hidden, shown);

                var hidden = await ValuesAsync(without, entity, field);
                Assert.True(shown.Count == hidden.Count, $"{entity}.{field}: {shown.Count} values, {hidden.Count} without the right.");
                Assert.All(hidden, value => Assert.Equal(AuditFieldMask.Hidden, value));
            }
        }

        // Only the cost is hidden: how much was moved, and at what price it was sold, stays readable.
        Assert.DoesNotContain(AuditFieldMask.Hidden, await ValuesAsync(without, "StockMovement", "Quantity"));
        Assert.DoesNotContain(AuditFieldMask.Hidden, await ValuesAsync(without, "InvoiceLine", "UnitPrice"));

        var file = await TextAsync(without, "/api/audit/entries/export?format=csv");
        Assert.DoesNotContain("7.1234", file, StringComparison.Ordinal);
        Assert.Contains("7.1234", await TextAsync(cost, "/api/audit/entries/export?format=csv"), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("StockDocumentDraftLine", "UnitCost", Cost)]
    [InlineData("StockTransferReceiptLine", "Cost", Cost)]
    [InlineData("SupplierOpeningDebt", "Amount", Cost)]
    [InlineData("MoneyOut", "Amount", MoneyPaidOut)]
    [InlineData("TillCount", "Counted", MoneyPaidOut)]
    [InlineData("TillCount", "Expected", MoneyPaidOut)]
    [InlineData("PostingFailure", "Payload", Journal)]
    [InlineData("PostingFailure", "ErrorMessage", Journal)]
    public async Task A_cost_that_came_another_way_is_hidden_too(string entity, string field, string right)
    {
        await using (var owner = await TestDatabase.OpenOwnerConnectionAsync(postgres.MigrationsConnectionString, Ct))
        {
            var changes = $$"""[{"field":"{{field}}","old":"{{Secret}}","new":null},{"field":"LineNo","old":"1","new":null}]""";
            Assert.Equal(1, await TestDatabase.ExecuteAsync(
                owner,
                "INSERT INTO audit.entries (id, tenant_id, entity_type, entity_id, action, changes, occurred_at) "
                    + $"VALUES (gen_random_uuid(), '{_sales.Tenant.Value}', '{entity}', '{Guid.NewGuid()}', 'Deleted', '{changes}'::jsonb, now())",
                Ct));
        }

        using var without = await MemberWithAsync("audit.entries.read");
        using var with = await MemberWithAsync("audit.entries.read", right);
        Assert.Equal([AuditFieldMask.Hidden], await ValuesAsync(without, entity, field));
        Assert.Equal(["1"], await ValuesAsync(without, entity, "LineNo"));
        Assert.Equal([Secret], await ValuesAsync(with, entity, field));
    }

    [Fact]
    public void Every_stored_cost_has_its_mask()
    {
        var masks = host.Harness.Factory.Services.GetServices<AuditFieldMask>().Where(mask => mask.Permission == Cost).ToList();
        var costs = AppDomain.CurrentDomain.GetAssemblies()
            .Where(assembly => assembly.GetName().Name is { } name && name.StartsWith("ErpCore.Modules.", StringComparison.Ordinal))
            .SelectMany(assembly => assembly.GetTypes())
            .Where(type => type is { IsClass: true, IsAbstract: false } && type.GetInterfaces().Any(contract => contract.Name == "ITenantOwned"))
            .SelectMany(type => type.GetProperties()
                .Where(property => (Nullable.GetUnderlyingType(property.PropertyType) ?? property.PropertyType) == typeof(decimal)
                    && property.Name.Contains("Cost", StringComparison.Ordinal))
                .Select(property => (Entity: type.Name, Field: property.Name)))
            .ToList();

        Assert.Contains(("StockMovement", "UnitCost"), costs);
        Assert.Contains(("Invoice", "CostAmount"), costs);
        Assert.All(costs, cost => Assert.Contains(masks, mask => mask.EntityType == cost.Entity && mask.Fields.Contains(cost.Field)));
    }

    /// <summary>The old and new values the log shows this member for one field of one entity type, newest first.</summary>
    private static async Task<List<string>> ValuesAsync(HttpClient browser, string entity, string field)
    {
        var page = BffHarness.Json(await TextAsync(browser, $"/api/audit/entries?take=100&entityType={entity}"));
        return
        [
            .. page.GetProperty("items").EnumerateArray()
                .SelectMany(item => item.GetProperty("changes").EnumerateArray())
                .Where(change => change.GetProperty("field").GetString() == field)
                .SelectMany(change => new[] { change.GetProperty("old"), change.GetProperty("new") })
                .Where(value => value.ValueKind == JsonValueKind.String)
                .Select(value => value.GetString()!),
        ];
    }

    private static async Task<string> TextAsync(HttpClient browser, string path)
    {
        var response = await browser.GetAsync(path, Ct);
        var body = await response.Content.ReadAsStringAsync(Ct);
        Assert.True(response.StatusCode == HttpStatusCode.OK, $"{path}: {(int)response.StatusCode} {body}");
        return body;
    }

    /// <summary>A member whose one role holds just these permissions.</summary>
    private async Task<HttpClient> MemberWithAsync(params string[] permissions)
    {
        var role = $"r-{Guid.NewGuid():N}";
        await using (var owner = await TestDatabase.OpenOwnerConnectionAsync(postgres.MigrationsConnectionString, Ct))
        {
            await TestDatabase.ExecuteAsync(
                owner,
                $"INSERT INTO identity.tenant_roles (id, tenant_id, name) VALUES (gen_random_uuid(), '{_sales.Tenant.Value}', '{role}')",
                Ct);
            foreach (var permission in permissions)
            {
                await TestDatabase.ExecuteAsync(
                    owner,
                    $"INSERT INTO identity.tenant_role_permissions (role_id, permission, tenant_id) SELECT id, '{permission}', tenant_id FROM identity.tenant_roles WHERE name = '{role}'",
                    Ct);
            }
        }

        return (await MemberAsync(host.Harness, _sales.Client, role)).Browser;
    }
}
