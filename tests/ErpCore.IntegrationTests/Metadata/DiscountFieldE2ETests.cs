using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using ErpCore.IntegrationTests.Auth;

namespace ErpCore.IntegrationTests.Metadata;

/// <summary>
/// The acceptance path of Phase 3 in one test: an admin adds a custom field, it reaches the definition, the record schema, a write
/// and a filtered list; a rollback takes it out of all three while the stored value stays, and a later write does not lose it.
/// </summary>
public sealed class DiscountFieldE2ETests(PostgresFixture postgres) : IAsyncLifetime, IClassFixture<PostgresFixture>
{
    private const string Field = "x_discount_percent";

    private BffHarness _harness = null!;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync()
    {
        _harness = new BffHarness(postgres);
        await _harness.InitializeAsync();
        var admin = $"e2e-{Guid.NewGuid():N}@example.com";
        await _harness.SignUpAsync(admin, "Acme");
        await _harness.ConfirmAsync(admin);
        await _harness.LoginAsync(admin);
    }

    public async ValueTask DisposeAsync() => await _harness.DisposeAsync();

    [Fact]
    public async Task A_custom_discount_field_reaches_the_definition_the_schema_the_records_and_a_list()
    {
        var added = await _harness.PostJsonAsync(
            "/api/metadata/entities/customer/overlay",
            new
            {
                baseVersion = 0,
                patch = new object[]
                {
                    new
                    {
                        op = "add",
                        path = "/customFields/-",
                        value = new
                        {
                            name = Field,
                            type = "number",
                            precision = 2,
                            label = new { en = "Discount, %" },
                            filterable = true,
                            sortable = true,
                        },
                    },
                },
            });
        Assert.Equal(HttpStatusCode.Created, added.StatusCode);

        Assert.Contains(Field, await DefinitionFieldsAsync());
        Assert.True(await SchemaHasFieldAsync(Field));

        var created = await _harness.PostJsonAsync(
            "/api/metadata/records/customer",
            new
            {
                data = new Dictionary<string, object?>
                {
                    ["name"] = "Acme",
                    ["country"] = "PL",
                    [Field] = "12.5",
                },
            });
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var recordId = (await created.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("id").GetGuid();

        var listed = await _harness.Client.GetStringAsync(
            $"/api/metadata/records/customer?where={Uri.EscapeDataString($$"""[{ "field": "{{Field}}", "op": "gte", "value": "10" }]""")}",
            Ct);
        Assert.Contains(recordId.ToString(), listed, StringComparison.Ordinal);

        var rolledBack = await _harness.PostJsonAsync(
            "/api/metadata/entities/customer/overlay/rollback",
            new { baseVersion = 1, toVersion = 0 });
        Assert.Equal(HttpStatusCode.OK, rolledBack.StatusCode);

        Assert.DoesNotContain(Field, await DefinitionFieldsAsync());
        Assert.False(await SchemaHasFieldAsync(Field));

        var record = await _harness.Client.GetFromJsonAsync<JsonElement>($"/api/metadata/records/customer/{recordId}", Ct);
        Assert.False(record.GetProperty("data").TryGetProperty(Field, out _));

        // The value is still there, and a write that no longer knows the field keeps it.
        Assert.Equal("12.5", await StoredDiscountAsync(recordId));
        var updated = await _harness.PutJsonAsync(
            $"/api/metadata/records/customer/{recordId}",
            new
            {
                version = 1,
                data = new Dictionary<string, object?> { ["name"] = "Acme Ltd", ["country"] = "PL" },
            });
        Assert.Equal(HttpStatusCode.OK, updated.StatusCode);
        Assert.Equal("12.5", await StoredDiscountAsync(recordId));
    }

    private async Task<List<string>> DefinitionFieldsAsync()
    {
        var definition = await _harness.Client.GetFromJsonAsync<JsonElement>("/api/metadata/entities/customer", Ct);
        return
        [
            .. definition.GetProperty("fields").EnumerateArray()
                .Select(field => field.GetProperty("name").GetString()!),
        ];
    }

    private async Task<bool> SchemaHasFieldAsync(string field)
    {
        var schema = await _harness.Client.GetFromJsonAsync<JsonElement>("/api/metadata/entities/customer/schema", Ct);
        return schema.GetProperty("properties").TryGetProperty(field, out _);
    }

    private async Task<string?> StoredDiscountAsync(Guid recordId)
    {
        await using var owner = await TestDatabase.OpenOwnerConnectionAsync(postgres.MigrationsConnectionString, Ct);
        var values = await TestDatabase.StringsAsync(
            owner,
            $"SELECT custom->>'{Field}' FROM parties.parties WHERE id = '{recordId}'",
            Ct);
        return values.Single();
    }
}
