using System.Net;
using System.Text.Json.Nodes;
using ErpCore.Infrastructure.Tenancy;
using ErpCore.IntegrationTests.Auth;
using ErpCore.Modules.Metadata.Contracts;
using ErpCore.SharedKernel;
using Microsoft.Extensions.DependencyInjection;

namespace ErpCore.IntegrationTests.Metadata;

/// <summary>
/// The two Metadata contracts another module (the AI configuration assistant) reads through, against a real database:
/// <see cref="IEntityConfigurationReader"/> stays inside the caller's company, and <see cref="IOverlayPreviewer"/> writes nothing.
/// </summary>
public sealed class MetadataContractsTests(PostgresFixture postgres) : IAsyncLifetime, IClassFixture<PostgresFixture>
{
    private BffHarness _harness = null!;
    private TenantId _companyA;
    private TenantId _companyB;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync()
    {
        _harness = new BffHarness(postgres);
        await _harness.InitializeAsync();
        var admin = $"contracts-a-{Guid.NewGuid():N}@example.com";
        _companyA = await _harness.SignUpAsync(admin, "Acme");
        await _harness.ConfirmAsync(admin);
        await _harness.LoginAsync(admin);
        _companyB = await _harness.SignUpAsync($"contracts-b-{Guid.NewGuid():N}@example.com", "Beta");
    }

    public async ValueTask DisposeAsync() => await _harness.DisposeAsync();

    [Fact]
    public async Task The_reader_never_shows_one_company_the_overlay_of_another()
    {
        Assert.Equal(HttpStatusCode.Created, (await ApplyAsync("customer", "x_secret_a")).StatusCode);
        Assert.Equal(HttpStatusCode.Created, (await ApplyAsync("x_gadget", "x_code")).StatusCode);

        var a = await InCompanyAsync(_companyA, (reader, _) => reader.ReadAsync("customer", Ct));
        var b = await InCompanyAsync(_companyB, (reader, _) => reader.ReadAsync("customer", Ct));

        Assert.True(a.IsSuccess, a.Error?.Message);
        Assert.Equal(1, a.Value.Version);
        Assert.Contains("x_secret_a", a.Value.Overlay.ToJsonString(), StringComparison.Ordinal);
        Assert.Contains("x_secret_a", FieldNames(a.Value.Definition));

        Assert.True(b.IsSuccess, b.Error?.Message);
        Assert.Equal(0, b.Value.Version);
        Assert.DoesNotContain("x_secret_a", b.Value.Overlay.ToJsonString(), StringComparison.Ordinal);
        Assert.DoesNotContain("x_secret_a", FieldNames(b.Value.Definition));

        var listA = await InCompanyAsync(_companyA, (reader, _) => reader.ListAsync(Ct));
        var listB = await InCompanyAsync(_companyB, (reader, _) => reader.ListAsync(Ct));
        Assert.Contains(listA, entity => entity is { Name: "x_gadget", Custom: true });
        Assert.DoesNotContain(listB, entity => entity.Name == "x_gadget");
        Assert.Contains(listB, entity => entity is { Name: "customer", Custom: false });

        // Any x_ name is a well-formed entity for every company, so only row-level security keeps A's entity from B.
        var gadgetA = await InCompanyAsync(_companyA, (reader, _) => reader.ReadAsync("x_gadget", Ct));
        var gadgetB = await InCompanyAsync(_companyB, (reader, _) => reader.ReadAsync("x_gadget", Ct));
        Assert.Equal(1, gadgetA.Value.Version);
        Assert.True(gadgetB.IsSuccess, gadgetB.Error?.Message);
        Assert.Equal(0, gadgetB.Value.Version);
        Assert.DoesNotContain("x_code", gadgetB.Value.Overlay.ToJsonString(), StringComparison.Ordinal);
        Assert.DoesNotContain("x_code", FieldNames(gadgetB.Value.Definition));
    }

    [Fact]
    public async Task The_reader_refuses_to_read_outside_a_company()
    {
        await using var scope = _harness.Factory.Services.CreateAsyncScope();

        var result = await scope.ServiceProvider.GetRequiredService<IEntityConfigurationReader>().ReadAsync("customer", Ct);

        Assert.Equal("metadata.tenant_required", result.Error?.Code);
    }

    [Fact]
    public async Task Preview_through_the_contract_writes_nothing()
    {
        Assert.Equal(HttpStatusCode.Created, (await ApplyAsync("customer", "x_first")).StatusCode);
        var before = await VersionsAsync();

        var preview = await InCompanyAsync(_companyA, (_, previewer) => previewer.PreviewAsync(
            "customer",
            1,
            JsonNode.Parse("""[{ "op": "add", "path": "/customFields/-", "value": { "name": "x_vin", "type": "string", "label": { "en": "VIN" } } }]""")!,
            Ct));

        Assert.True(preview.IsSuccess, preview.Error?.Message);
        Assert.Contains("x_vin", FieldNames(preview.Value.Effective));
        Assert.Equal(before, await VersionsAsync());

        var read = await InCompanyAsync(_companyA, (reader, _) => reader.ReadAsync("customer", Ct));
        Assert.Equal(1, read.Value.Version);
        Assert.DoesNotContain("x_vin", FieldNames(read.Value.Definition));
    }

    private async Task<T> InCompanyAsync<T>(TenantId tenant, Func<IEntityConfigurationReader, IOverlayPreviewer, Task<T>> call)
    {
        await using var scope = _harness.Factory.Services.CreateAsyncScope();
        scope.ServiceProvider.GetRequiredService<TenantContext>().Current = tenant;
        return await call(
            scope.ServiceProvider.GetRequiredService<IEntityConfigurationReader>(),
            scope.ServiceProvider.GetRequiredService<IOverlayPreviewer>());
    }

    private Task<HttpResponseMessage> ApplyAsync(string entity, string field) =>
        _harness.PostJsonAsync(
            $"/api/metadata/entities/{entity}/overlay",
            new
            {
                baseVersion = 0,
                patch = new object[]
                {
                    new { op = "add", path = "/customFields/-", value = new { name = field, type = "string", label = new { en = field } } },
                },
            });

    private async Task<string> VersionsAsync()
    {
        var response = await _harness.Client.GetAsync("/api/metadata/entities/customer/versions", Ct);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return await response.Content.ReadAsStringAsync(Ct);
    }

    private static List<string> FieldNames(JsonObject definition) =>
        [.. definition["fields"]!.AsArray().OfType<JsonObject>().Select(field => field["name"]!.GetValue<string>())];
}
