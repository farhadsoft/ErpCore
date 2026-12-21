using System.Net;
using ErpCore.IntegrationTests.Auth;

namespace ErpCore.IntegrationTests.Metadata;

/// <summary>
/// The per-company limits, with small values so a test does not have to write 200 fields: an entity's custom fields, the number of a
/// company's own entities, and one overlay's size. Each is configuration (<c>Metadata:Limits</c>), so an operator can tune it.
/// </summary>
public sealed class OverlayLimitsTests(PostgresFixture postgres) : IAsyncLifetime, IClassFixture<PostgresFixture>
{
    private BffHarness _harness = null!;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync()
    {
        _harness = new BffHarness(
            postgres,
            new Dictionary<string, string?>
            {
                ["Metadata__Limits__MaxCustomFieldsPerEntity"] = "2",
                ["Metadata__Limits__MaxCustomEntitiesPerTenant"] = "1",
            });
        await _harness.InitializeAsync();
        var admin = $"limits-{Guid.NewGuid():N}@example.com";
        await _harness.SignUpAsync(admin, "Acme");
        await _harness.ConfirmAsync(admin);
        await _harness.LoginAsync(admin);
    }

    public async ValueTask DisposeAsync() => await _harness.DisposeAsync();

    [Fact]
    public async Task An_entity_cannot_take_more_custom_fields_than_the_limit()
    {
        var response = await _harness.PostJsonAsync(
            "/api/metadata/entities/customer/overlay",
            new
            {
                baseVersion = 0,
                patch = new object[]
                {
                    Field("x_a"),
                    Field("x_b"),
                    Field("x_c"),
                },
            });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("metadata.limit_exceeded", await OverlayVersioningTests.CodeAsync(response));
    }

    [Fact]
    public async Task A_company_cannot_create_more_entities_than_the_limit()
    {
        var first = await _harness.PostJsonAsync(
            "/api/metadata/entities/x_alpha/overlay",
            new { baseVersion = 0, patch = new object[] { Field("x_code") } });
        Assert.Equal(HttpStatusCode.Created, first.StatusCode);

        var second = await _harness.PostJsonAsync(
            "/api/metadata/entities/x_beta/overlay",
            new { baseVersion = 0, patch = new object[] { Field("x_code") } });

        Assert.Equal(HttpStatusCode.BadRequest, second.StatusCode);
        Assert.Equal("metadata.limit_exceeded", await OverlayVersioningTests.CodeAsync(second));
    }

    [Fact]
    public async Task An_overlay_larger_than_the_byte_limit_is_refused()
    {
        await using var small = new BffHarness(
            postgres,
            new Dictionary<string, string?>
            {
                ["Metadata__Limits__MaxOverlayBytes"] = "200",
            });
        await small.InitializeAsync();
        var admin = $"bytes-{Guid.NewGuid():N}@example.com";
        await small.SignUpAsync(admin, "Acme");
        await small.ConfirmAsync(admin);
        await small.LoginAsync(admin);

        var response = await small.PostJsonAsync(
            "/api/metadata/entities/customer/overlay",
            new
            {
                baseVersion = 0,
                patch = new object[]
                {
                    new
                    {
                        op = "add",
                        path = "/label",
                        value = new { en = new string('x', 300) },
                    },
                },
            });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("metadata.limit_exceeded", await OverlayVersioningTests.CodeAsync(response));
    }

    private static object Field(string name) => new
    {
        op = "add",
        path = "/customFields/-",
        value = new { name, type = "string", label = new { en = name } },
    };
}
