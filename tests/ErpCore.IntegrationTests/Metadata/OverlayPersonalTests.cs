using System.Net;
using ErpCore.IntegrationTests.Auth;

namespace ErpCore.IntegrationTests.Metadata;

/// <summary>
/// A custom field declared personal stays personal: the audit trail blanks its values out, and a later admin cannot take that back by
/// flipping one flag. The other direction is allowed: a field may become personal once its values exist.
/// </summary>
public sealed class OverlayPersonalTests(PostgresFixture postgres) : IAsyncLifetime, IClassFixture<PostgresFixture>
{
    private BffHarness _harness = null!;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync()
    {
        _harness = new BffHarness(postgres);
        await _harness.InitializeAsync();
        var admin = $"personal-{Guid.NewGuid():N}@example.com";
        await _harness.SignUpAsync(admin, "Acme");
        await _harness.ConfirmAsync(admin);
        await _harness.LoginAsync(admin);
    }

    public async ValueTask DisposeAsync() => await _harness.DisposeAsync();

    [Fact]
    public async Task A_field_may_become_personal_but_never_stop_being_personal()
    {
        var declared = await _harness.PostJsonAsync(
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
                            name = "x_secret",
                            type = "string",
                            label = new { en = "Secret" },
                            personal = true,
                        },
                    },
                },
            });
        Assert.Equal(HttpStatusCode.Created, declared.StatusCode);

        var downgraded = await _harness.PostJsonAsync(
            "/api/metadata/entities/customer/overlay",
            new { baseVersion = 1, patch = new object[] { new { op = "replace", path = "/customFields/0/personal", value = false } } });

        Assert.Equal(HttpStatusCode.BadRequest, downgraded.StatusCode);
        Assert.Equal("metadata.personal_downgrade_refused", await OverlayVersioningTests.CodeAsync(downgraded));

        // The refused change wrote nothing: version 1 is still the active one.
        var versions = await _harness.Client.GetAsync("/api/metadata/entities/customer/versions", Ct);
        Assert.Equal(HttpStatusCode.OK, versions.StatusCode);
        Assert.Contains("\"activeVersion\":1", await versions.Content.ReadAsStringAsync(Ct), StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_field_may_be_declared_personal_later()
    {
        Assert.Equal(
            HttpStatusCode.Created,
            (await _harness.PostJsonAsync(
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
                            value = new { name = "x_note", type = "string", label = new { en = "Note" } },
                        },
                    },
                })).StatusCode);

        var upgraded = await _harness.PostJsonAsync(
            "/api/metadata/entities/customer/overlay",
            new { baseVersion = 1, patch = new object[] { new { op = "add", path = "/customFields/0/personal", value = true } } });

        Assert.Equal(HttpStatusCode.Created, upgraded.StatusCode);
    }
}
