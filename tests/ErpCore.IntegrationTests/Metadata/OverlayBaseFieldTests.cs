using System.Net;
using System.Text.Json.Nodes;
using ErpCore.IntegrationTests.Auth;

namespace ErpCore.IntegrationTests.Metadata;

/// <summary>
/// Studio hides or renames a built-in field by setting one property of its entry. The first such change meets an overlay that has
/// no entry for the field yet, and a later one must keep what the field already overrides.
/// </summary>
public sealed class OverlayBaseFieldTests(PostgresFixture postgres) : IAsyncLifetime, IClassFixture<PostgresFixture>
{
    private BffHarness _harness = null!;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync()
    {
        _harness = new BffHarness(postgres);
        await _harness.InitializeAsync();
        var admin = $"base-field-{Guid.NewGuid():N}@example.com";
        await _harness.SignUpAsync(admin, "Acme");
        await _harness.ConfirmAsync(admin);
        await _harness.LoginAsync(admin);
    }

    public async ValueTask DisposeAsync() => await _harness.DisposeAsync();

    [Fact]
    public async Task The_first_hide_and_rename_of_a_built_in_field_preview_and_apply_and_keep_each_other()
    {
        var hide = new { baseVersion = 0, patch = new object[] { new { op = "add", path = "/baseFields/phone/hidden", value = true } } };

        var preview = await _harness.PostJsonAsync("/api/metadata/entities/customer/overlay/preview", hide);
        Assert.Equal(HttpStatusCode.OK, preview.StatusCode);
        Assert.Equal(HttpStatusCode.Created, (await _harness.PostJsonAsync("/api/metadata/entities/customer/overlay", hide)).StatusCode);

        var rename = new
        {
            baseVersion = 1,
            patch = new object[] { new { op = "add", path = "/baseFields/phone/label", value = new { en = "Mobile" } } },
        };
        Assert.Equal(HttpStatusCode.Created, (await _harness.PostJsonAsync("/api/metadata/entities/customer/overlay", rename)).StatusCode);

        var overlay = await _harness.Client.GetAsync("/api/metadata/entities/customer/overlay", Ct);
        Assert.Equal(HttpStatusCode.OK, overlay.StatusCode);
        var phone = JsonNode.Parse(await overlay.Content.ReadAsStringAsync(Ct))!["overlay"]?["baseFields"]?["phone"];
        Assert.True(phone?["hidden"]?.GetValue<bool>());
        Assert.Equal("Mobile", phone?["label"]?["en"]?.GetValue<string>());
    }
}
