using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using ErpCore.IntegrationTests.Auth;

namespace ErpCore.IntegrationTests.Metadata;

/// <summary>
/// The options of an enum field that records use (GH #14). A record stores the option's value, so a value some record holds
/// cannot be removed (<c>metadata.option_in_use</c>), by a change or by a rollback; adding, relabelling and removing an unused
/// option are allowed. Checked for both places records live: <c>metadata.records</c> and a module's own table.
/// </summary>
public sealed class EnumOptionsInUseTests(PostgresFixture postgres) : IAsyncLifetime, IClassFixture<PostgresFixture>
{
    private BffHarness _harness = null!;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync()
    {
        _harness = new BffHarness(postgres);
        await _harness.InitializeAsync();
        var admin = $"options-{Guid.NewGuid():N}@example.com";
        _ = await _harness.SignUpAsync(admin, "Acme");
        await _harness.ConfirmAsync(admin);
        await _harness.LoginAsync(admin);
    }

    public async ValueTask DisposeAsync() => await _harness.DisposeAsync();

    [Theory]
    [InlineData("x_contract")]
    [InlineData("customer")]
    [InlineData("supplier")]
    [InlineData("product")]
    public async Task An_option_a_record_holds_cannot_be_removed(string entity)
    {
        await ExpectAsync(HttpStatusCode.Created, ApplyAsync(entity, 0, AddField("red", "green", "blue")));
        var created = await _harness.PostJsonAsync($"/api/metadata/records/{entity}", new { data = Record(entity, "red") });
        Assert.True(created.StatusCode == HttpStatusCode.Created, await created.Content.ReadAsStringAsync(Ct));
        var id = (await created.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("id").GetGuid();

        // Removing the held value is refused, in the preview and in the apply.
        await RefusedAsync(_harness.PostJsonAsync(
            $"/api/metadata/entities/{entity}/overlay/preview",
            SetOptions(1, "green", "blue")), "red");
        await RefusedAsync(ApplyAsync(entity, 1, SetOptions(1, "green", "blue")), "red");

        // An option nothing holds may go, and a new one may come.
        await ExpectAsync(HttpStatusCode.Created, ApplyAsync(entity, 1, SetOptions(1, "red", "green", "black")));

        // The record takes the new option; going back to a version that does not have it would strand the value.
        var updated = await _harness.PutJsonAsync(
            $"/api/metadata/records/{entity}/{id}",
            new { version = 1, data = Record(entity, "black") });
        Assert.True(updated.StatusCode == HttpStatusCode.OK, await updated.Content.ReadAsStringAsync(Ct));

        await RefusedAsync(_harness.PostJsonAsync(
            $"/api/metadata/entities/{entity}/overlay/rollback",
            new { baseVersion = 2, toVersion = 1 }), "black");

        // The value no record holds any more may now be removed.
        await ExpectAsync(HttpStatusCode.Created, ApplyAsync(entity, 2, SetOptions(2, "black")));
    }

    private Task<HttpResponseMessage> ApplyAsync(string entity, int baseVersion, object change) =>
        _harness.PostJsonAsync($"/api/metadata/entities/{entity}/overlay", change);

    private static object AddField(params string[] values) => new
    {
        baseVersion = 0,
        patch = new object[]
        {
            new
            {
                op = "add",
                path = "/customFields/-",
                value = new { name = "x_colour", type = "enum", label = new { en = "Colour" }, options = Choices(values) },
            },
        },
    };

    private static object SetOptions(int baseVersion, params string[] values) => new
    {
        baseVersion,
        patch = new object[] { new { op = "add", path = "/customFields/0/options", value = Choices(values) } },
    };

    private static object[] Choices(string[] values) =>
        [.. values.Select(value => (object)new { value, label = new { en = value } })];

    private static Dictionary<string, object?> Record(string entity, string colour)
    {
        var data = entity switch
        {
            "customer" or "supplier" => new Dictionary<string, object?>
            {
                ["name"] = "Beta",
                ["kind"] = "legal",
                ["country"] = "PL",
            },
            "product" => new Dictionary<string, object?>
            {
                ["code"] = "P-1",
                ["name"] = "Paint",
                ["kind"] = "goods",
                ["unit"] = "C62",
                ["vatRate"] = "23",
                ["isActive"] = true,
            },
            _ => [],
        };
        data["x_colour"] = colour;
        return data;
    }

    private static async Task ExpectAsync(HttpStatusCode expected, Task<HttpResponseMessage> request)
    {
        var response = await request;
        Assert.True(response.StatusCode == expected, await response.Content.ReadAsStringAsync(Ct));
    }

    private static async Task RefusedAsync(Task<HttpResponseMessage> request, string option)
    {
        var response = await request;
        Assert.True(response.StatusCode == HttpStatusCode.BadRequest, await response.Content.ReadAsStringAsync(Ct));
        Assert.Equal("metadata.option_in_use", await OverlayVersioningTests.CodeAsync(response));
        var refused = (await response.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("refusedField");
        Assert.Equal("x_colour", refused.GetProperty("name").GetString());
        Assert.Equal(option, refused.GetProperty("option").GetString());
    }
}
