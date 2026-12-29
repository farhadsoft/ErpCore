using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using ErpCore.IntegrationTests.Auth;

namespace ErpCore.IntegrationTests.Metadata;

/// <summary>
/// A custom field's name is a key records store values under, and a rollback does not take those values away: the name may come back
/// with the type it had (its values reappear), never with another type, and a write that omits it keeps the stored value.
/// </summary>
public sealed class FieldNamePermanenceTests(PostgresFixture postgres) : IAsyncLifetime, IClassFixture<PostgresFixture>
{
    private BffHarness _harness = null!;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync()
    {
        _harness = new BffHarness(postgres);
        await _harness.InitializeAsync();
        var admin = $"permanence-{Guid.NewGuid():N}@example.com";
        _ = await _harness.SignUpAsync(admin, "Acme");
        await _harness.ConfirmAsync(admin);
        await _harness.LoginAsync(admin);
    }

    public async ValueTask DisposeAsync() => await _harness.DisposeAsync();

    [Fact]
    public async Task A_rolled_back_field_keeps_its_values_and_its_name_may_only_return_with_its_type()
    {
        var recordId = await AddFieldAndRecordAsync();

        Assert.Equal(HttpStatusCode.OK, (await RollbackAsync()).StatusCode);
        Assert.DoesNotContain("x_a", await DefinitionFieldNamesAsync());
        Assert.False((await RecordDataAsync(recordId)).ContainsKey("x_a"));
        Assert.Equal("5", (await StoredDataAsync(recordId)).GetProperty("x_a").GetString());

        var refused = await _harness.PostJsonAsync(
            "/api/metadata/entities/x_contract/overlay",
            AddField("x_a", "boolean", 0));
        Assert.Equal(HttpStatusCode.BadRequest, refused.StatusCode);
        Assert.Equal("metadata.field_name_reused", await OverlayVersioningTests.CodeAsync(refused));
        Assert.Contains(
            "\"refusedField\":{\"name\":\"x_a\",\"type\":\"boolean\",\"earlierType\":\"number\"}",
            await refused.Content.ReadAsStringAsync(TestContext.Current.CancellationToken),
            StringComparison.Ordinal);

        // The rolled-back head is version 0, so the change applies on top of the base definition.
        var accepted = await _harness.PostJsonAsync(
            "/api/metadata/entities/x_contract/overlay",
            AddField("x_a", "number", 0));
        Assert.Equal(HttpStatusCode.Created, accepted.StatusCode);

        // Same name, same type: the values that were held under it are readable again.
        Assert.Equal("5", (await RecordDataAsync(recordId))["x_a"].GetString());
    }

    [Fact]
    public async Task An_update_that_omits_a_rolled_back_field_keeps_the_stored_value()
    {
        var recordId = await AddFieldAndRecordAsync();
        Assert.Equal(HttpStatusCode.OK, (await RollbackAsync()).StatusCode);

        var updated = await _harness.PutJsonAsync(
            $"/api/metadata/records/x_contract/{recordId}",
            new
            {
                version = 1,
                data = new Dictionary<string, object?>(),
            });

        Assert.Equal(HttpStatusCode.OK, updated.StatusCode);
        var body = await updated.Content.ReadFromJsonAsync<JsonElement>(Ct);
        Assert.Equal(2, body.GetProperty("version").GetInt32());
        Assert.False(body.GetProperty("data").TryGetProperty("x_a", out _));

        // The value is not lost: the write kept every key the definition no longer holds.
        var stored = await StoredDataAsync(recordId);
        Assert.Equal("5", stored.GetProperty("x_a").GetString());
    }

    private Task<HttpResponseMessage> RollbackAsync() =>
        _harness.PostJsonAsync(
            "/api/metadata/entities/x_contract/overlay/rollback",
            new { baseVersion = 1, toVersion = 0 });

    private static object AddField(string name, string type, int baseVersion) => new
    {
        baseVersion,
        patch = new object[]
        {
            new
            {
                op = "add",
                path = "/customFields/-",
                value = new { name, type, label = new { en = name } },
            },
        },
    };

    private async Task<Guid> AddFieldAndRecordAsync()
    {
        var overlay = await _harness.PostJsonAsync(
            "/api/metadata/entities/x_contract/overlay",
            AddField("x_a", "number", 0));
        Assert.Equal(HttpStatusCode.Created, overlay.StatusCode);

        var created = await _harness.PostJsonAsync(
            "/api/metadata/records/x_contract",
            new
            {
                data = new Dictionary<string, object?>
                {
                    ["x_a"] = "5",
                },
            });
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        return (await created.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("id").GetGuid();
    }

    private async Task<IReadOnlyList<string>> DefinitionFieldNamesAsync()
    {
        var definition = await _harness.Client.GetFromJsonAsync<JsonElement>("/api/metadata/entities/x_contract", Ct);
        return [.. definition.GetProperty("fields").EnumerateArray()
            .Select(field => field.GetProperty("name").GetString()!)];
    }

    private async Task<Dictionary<string, JsonElement>> RecordDataAsync(Guid recordId)
    {
        var record = await _harness.Client.GetFromJsonAsync<JsonElement>($"/api/metadata/records/x_contract/{recordId}", Ct);
        return record.GetProperty("data").EnumerateObject().ToDictionary(property => property.Name, property => property.Value);
    }

    private async Task<JsonElement> StoredDataAsync(Guid recordId)
    {
        await using var owner = await TestDatabase.OpenOwnerConnectionAsync(postgres.MigrationsConnectionString, Ct);
        var json = (await TestDatabase.StringsAsync(
            owner,
            $"SELECT data::text FROM metadata.records WHERE id = '{recordId}'",
            Ct)).Single();
        return JsonDocument.Parse(json).RootElement;
    }
}
