using System.Net;
using System.Text.Json;
using ErpCore.SharedKernel;

namespace ErpCore.IntegrationTests.Auth;

/// <summary>
/// A refusal of a taken code, tax ID or article names who has it (decision 174), but only to a member who may read that list: the write
/// right does not include the read right.
/// </summary>
public sealed class HolderNameRightTests(PostgresFixture postgres) : IAsyncLifetime, IClassFixture<PostgresFixture>
{
    private const string Products = "/api/metadata/records/product";
    private const string Suppliers = "/api/metadata/records/supplier";
    private const string Warehouses = "/api/inventory/warehouses";
    private const string Secret = "Hidden holder";

    private static readonly string[] Writes = ["catalog.write", "parties.write", "inventory.write"];
    private static readonly string[] Reads = ["catalog.read", "parties.read", "inventory.read"];

    private BffHarness _harness = null!;
    private TenantId _tenant;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync()
    {
        _harness = new BffHarness(postgres);
        await _harness.InitializeAsync();
        var admin = $"holder-{Guid.NewGuid():N}@example.com";
        _tenant = await _harness.SignUpAsync(admin, "Acme");
        await _harness.ConfirmAsync(admin);
        await _harness.LoginAsync(admin);
    }

    public async ValueTask DisposeAsync() => await _harness.DisposeAsync();

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task The_holder_is_named_only_to_a_member_who_may_read_it(bool reads)
    {
        Assert.Equal(HttpStatusCode.OK, (await _harness.PutJsonAsync("/api/catalog/settings/article", new { uniqueArticle = true })).StatusCode);
        await CreatedAsync(Products, Product("H-1", "ART-1"));
        await CreatedAsync(Suppliers, Supplier());
        await CreatedAsync(Warehouses, Warehouse());
        using var member = await MemberAsync(reads ? [.. Writes, .. Reads] : Writes);

        var refused = new (string Code, string Path, object Body)[]
        {
            ("catalog.code_taken", Products, Product("H-1", "ART-2")),
            ("catalog.article_taken", Products, Product("H-2", "ART-1")),
            ("parties.tax_id_taken", Suppliers, Supplier()),
            ("inventory.warehouse_code_taken", Warehouses, Warehouse()),
        };

        var told = new List<string>();
        foreach (var (code, path, body) in refused)
        {
            var response = await BffHarness.PostJsonAsync(member, path, body);
            var text = await response.Content.ReadAsStringAsync(Ct);
            Assert.True(response.StatusCode == HttpStatusCode.Conflict, text);
            using var problem = JsonDocument.Parse(text);
            Assert.Equal(code, problem.RootElement.GetProperty("code").GetString());
            Assert.NotEmpty(problem.RootElement.GetProperty("errors").EnumerateObject());
            Assert.Equal(reads && code == "parties.tax_id_taken", problem.RootElement.TryGetProperty("existingPartyId", out _));
            told.Add($"{code}: {text.Contains(Secret, StringComparison.Ordinal)}");
        }

        Assert.Equal(refused.Select(one => $"{one.Code}: {reads}"), told);
    }

    private static object Product(string code, string article) => new
    {
        data = new { code, article, name = Secret, kind = "goods", unit = "C62", vatRate = "23", isActive = true },
    };

    private static object Supplier() => new { data = new { name = Secret, country = "PL", taxId = "1111111111" } };

    private static object Warehouse() => new { code = "MAIN-9", name = Secret, isActive = true };

    private async Task CreatedAsync(string path, object body)
    {
        var created = await _harness.PostJsonAsync(path, body);
        Assert.True(created.StatusCode == HttpStatusCode.Created, await created.Content.ReadAsStringAsync(Ct));
    }

    /// <summary>A member whose only role holds exactly <paramref name="permissions"/>, signed in in a browser of its own.</summary>
    private async Task<HttpClient> MemberAsync(string[] permissions)
    {
        var role = $"r-{Guid.NewGuid():N}";
        await using (var owner = await TestDatabase.OpenOwnerConnectionAsync(postgres.MigrationsConnectionString, Ct))
        {
            await TestDatabase.ExecuteAsync(
                owner,
                $"INSERT INTO identity.tenant_roles (id, tenant_id, name) VALUES (gen_random_uuid(), '{_tenant.Value}', '{role}')",
                Ct);
            foreach (var permission in permissions)
            {
                await TestDatabase.ExecuteAsync(
                    owner,
                    $"INSERT INTO identity.tenant_role_permissions (role_id, permission, tenant_id) SELECT id, '{permission}', tenant_id FROM identity.tenant_roles WHERE name = '{role}'",
                    Ct);
            }
        }

        var email = $"member-{Guid.NewGuid():N}@example.com";
        Assert.Equal(HttpStatusCode.Created, (await _harness.InviteAsync(email, [role])).StatusCode);
        await _harness.AcceptInvitationAsync(email);
        var browser = _harness.NewBrowser();
        await BffHarness.LoginAsync(browser, email);
        return browser;
    }
}
