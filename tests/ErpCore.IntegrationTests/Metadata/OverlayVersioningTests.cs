using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using ErpCore.IntegrationTests.Auth;

namespace ErpCore.IntegrationTests.Metadata;

/// <summary>
/// Overlay versions through the API: two admins editing the same entity from the same version cannot both win, and a rollback brings
/// back exactly the definition a version produced, without deleting anything.
/// </summary>
public sealed class OverlayVersioningTests(PostgresFixture postgres) : IAsyncLifetime, IClassFixture<PostgresFixture>
{
    private BffHarness _harness = null!;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync()
    {
        _harness = new BffHarness(postgres);
        await _harness.InitializeAsync();
        var admin = $"overlay-{Guid.NewGuid():N}@example.com";
        await _harness.SignUpAsync(admin, "Acme");
        await _harness.ConfirmAsync(admin);
        await _harness.LoginAsync(admin);
    }

    public async ValueTask DisposeAsync() => await _harness.DisposeAsync();

    [Fact]
    public async Task Two_admins_applying_from_the_same_version_leave_exactly_one_winner()
    {
        var client = _harness.Client;

        // Version 1 exists first, so both editors edit a real version: the second one's lock waits for the first, then sees the
        // head it did not expect.
        Assert.Equal(
            HttpStatusCode.Created,
            (await _harness.PostJsonAsync(
                "/api/metadata/entities/customer/overlay",
                new { baseVersion = 0, patch = new object[] { new { op = "add", path = "/label", value = new { en = "Base" } } } }))
            .StatusCode);

        var token = await BffHarness.XsrfTokenAsync(client);

        async Task<HttpResponseMessage> ApplyAsync(string label)
        {
            using var request = new HttpRequestMessage(HttpMethod.Post, "/api/metadata/entities/customer/overlay")
            {
                Content = JsonContent.Create(new
                {
                    baseVersion = 1,
                    patch = new object[]
                    {
                        new { op = "replace", path = "/label", value = new { en = label } },
                    },
                }),
            };
            request.Headers.Add("X-XSRF-TOKEN", token);
            return await client.SendAsync(request, Ct);
        }

        var first = ApplyAsync("First");
        var second = ApplyAsync("Second");
        var responses = await Task.WhenAll(first, second);

        Assert.Single(responses, response => response.StatusCode == HttpStatusCode.Created);
        var loser = Assert.Single(responses, response => response.StatusCode == HttpStatusCode.Conflict);
        Assert.Equal("metadata.overlay_stale", await CodeAsync(loser));

        // Nothing was lost or forked: two versions, the second one active.
        using var versions = JsonDocument.Parse(await client.GetStringAsync("/api/metadata/entities/customer/versions", Ct));
        Assert.Equal(2, versions.RootElement.GetProperty("activeVersion").GetInt32());
        Assert.Equal(2, versions.RootElement.GetProperty("versions").GetArrayLength());
    }

    [Fact]
    public async Task A_rollback_restores_the_effective_definition_of_the_version_byte_for_byte()
    {
        var client = _harness.Client;
        var applied = await _harness.PostJsonAsync(
            "/api/metadata/entities/customer/overlay",
            Patch.AddCustomField(0, "x_discount_percent", "number", "Discount, %"));
        Assert.Equal(HttpStatusCode.Created, applied.StatusCode);

        var first = await client.GetStringAsync("/api/metadata/entities/customer", Ct);

        var relabelled = await _harness.PostJsonAsync(
            "/api/metadata/entities/customer/overlay",
            new { baseVersion = 1, patch = new object[] { new { op = "add", path = "/label", value = new { en = "Client" } } } });
        Assert.Equal(HttpStatusCode.Created, relabelled.StatusCode);
        Assert.NotEqual(first, await client.GetStringAsync("/api/metadata/entities/customer", Ct));

        var rollback = await _harness.PostJsonAsync(
            "/api/metadata/entities/customer/overlay/rollback",
            new { baseVersion = 2, toVersion = 1 });
        Assert.Equal(HttpStatusCode.OK, rollback.StatusCode);

        Assert.Equal(first, await client.GetStringAsync("/api/metadata/entities/customer", Ct));

        // Both versions stay in the history; the rollback wrote nothing.
        using var versions = JsonDocument.Parse(await client.GetStringAsync("/api/metadata/entities/customer/versions", Ct));
        Assert.Equal(1, versions.RootElement.GetProperty("activeVersion").GetInt32());
        Assert.Equal(2, versions.RootElement.GetProperty("versions").GetArrayLength());
    }

    [Fact]
    public async Task A_preview_diff_is_the_change_the_patch_makes_not_the_whole_definition()
    {
        // Nothing changes, so nothing is shown: the effective definition travels in its own member.
        var empty = await _harness.PostJsonAsync(
            "/api/metadata/entities/customer/overlay/preview",
            new { baseVersion = 0, patch = Array.Empty<object>() });
        Assert.Equal(HttpStatusCode.OK, empty.StatusCode);
        using var emptyBody = JsonDocument.Parse(await empty.Content.ReadAsStringAsync(Ct));
        Assert.Equal(0, emptyBody.RootElement.GetProperty("diff").GetArrayLength());

        var applied = await _harness.PostJsonAsync(
            "/api/metadata/entities/customer/overlay",
            Patch.AddCustomField(0, "x_discount_percent", "number", "Discount, %"));
        Assert.Equal(HttpStatusCode.Created, applied.StatusCode);

        // One label change on top of version 1: the diff names that change and nothing about the base definition.
        var preview = await _harness.PostJsonAsync(
            "/api/metadata/entities/customer/overlay/preview",
            new
            {
                baseVersion = 1,
                patch = new object[] { new { op = "add", path = "/label", value = new { en = "Client" } } },
            });
        Assert.Equal(HttpStatusCode.OK, preview.StatusCode);

        using var body = JsonDocument.Parse(await preview.Content.ReadAsStringAsync(Ct));
        var diff = body.RootElement.GetProperty("diff").EnumerateArray().ToList();
        var operation = Assert.Single(diff);
        Assert.Equal("add", operation.GetProperty("op").GetString());
        Assert.Equal("/label", operation.GetProperty("path").GetString());
        Assert.Equal("Client", operation.GetProperty("value").GetProperty("en").GetString());

        // The merged definition is still there, so a client can render the result without a second call.
        Assert.Contains(
            "x_discount_percent",
            body.RootElement.GetProperty("effective").GetProperty("fields").EnumerateArray()
                .Select(field => field.GetProperty("name").GetString()),
            StringComparer.Ordinal);
    }

    [Fact]
    public async Task The_definition_of_an_unknown_entity_is_not_found_and_the_version_is_its_etag()
    {
        var client = _harness.Client;

        var missing = await client.GetAsync("/api/metadata/entities/doesNotExist", Ct);
        Assert.Equal(HttpStatusCode.NotFound, missing.StatusCode);
        Assert.Equal("metadata.entity_not_found", await CodeAsync(missing));

        var response = await client.GetAsync("/api/metadata/entities/customer", Ct);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("\"0\"", response.Headers.ETag!.Tag.ToString());
    }

    internal static async Task<string?> CodeAsync(HttpResponseMessage response)
    {
        using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync(Ct));
        return document.RootElement.TryGetProperty("code", out var code) ? code.GetString() : null;
    }

    /// <summary>The overlay bodies the tests send.</summary>
    internal static class Patch
    {
        public static object AddCustomField(int baseVersion, string name, string type, string label) => new
        {
            baseVersion,
            patch = new object[]
            {
                new
                {
                    op = "add",
                    path = "/customFields/-",
                    value = new { name, type, label = new { en = label }, filterable = true, sortable = true },
                },
            },
        };
    }
}
