using System.Net;
using System.Net.Sockets;
using ErpCore.Api.Demo;
using ErpCore.IntegrationTests.Auth;

namespace ErpCore.IntegrationTests.Api;

/// <summary>
/// The demo seed against the running application (GH #1121). It calls the application's own address, so the host listens on a real port.
/// The German company is one whose standard price lists are not named in Azerbaijani.
/// </summary>
public sealed class DemoSeederTests(PostgresFixture postgres) : IClassFixture<PostgresFixture>
{
    [Fact]
    public async Task The_demo_company_is_seeded_to_the_end_and_its_sale_and_wholesale_lists_are_filled()
    {
        var ct = TestContext.Current.CancellationToken;
        var port = FreePort();
        var origin = $"http://localhost:{port}";
        await using var factory = new ApiFactory(
            postgres,
            ApiFactory.EmptyPluginsDirectory(),
            environmentVariables: new Dictionary<string, string?>
            {
                ["Demo__Seed"] = "true",
                ["Demo__Locale"] = "de",
                ["Identity__PublicOrigin"] = origin,
                ["Identity__Bff__BackchannelBaseUrl"] = origin,
            });
        factory.UseKestrel(port);
        factory.StartServer();

        // The seed posts its credit note last, so with it everything before it is there too.
        await using var owner = await TestDatabase.OpenOwnerConnectionAsync(postgres.MigrationsConnectionString, ct);
        await Eventually.UntilAsync(
            token => TestDatabase.CountAsync(owner, "SELECT count(*) FROM sales.invoices WHERE kind = 'credit_note' AND status = 'posted'", token),
            count => count == 1,
            "the demo seed never posted its credit note",
            ct,
            timeout: TestTimeouts.Scaled(TimeSpan.FromSeconds(60)));

        var products = DemoPlan.Products.Count;
        Assert.Equal(
            ["Cost|cost|0", $"Sales|sale|{products}", $"Wholesale|wholesale|{products}"],
            await TestDatabase.StringsAsync(
                owner,
                "SELECT list.name || '|' || list.standard_kind || '|' || count(item.id) FROM catalog.price_lists list LEFT JOIN catalog.price_list_items item ON item.price_list_id = list.id GROUP BY list.id ORDER BY list.name",
                ct));
    }

    private static int FreePort()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        return ((IPEndPoint)listener.LocalEndpoint).Port;
    }
}
