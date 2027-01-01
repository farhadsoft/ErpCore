using ErpCore.Api.Hosting;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;

namespace ErpCore.IntegrationTests.Api;

/// <summary>
/// The container's healthcheck asks the port the app listens on (ERPCO-885): it always asked 8080, so an app told to listen elsewhere
/// stayed "unhealthy" while it served.
/// </summary>
public sealed class HealthcheckProbeTests
{
    private static readonly Uri Default = new("http://localhost:8080/alive");

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Theory]
    [InlineData(null, null, 8080)]
    [InlineData(null, "8080", 8080)]
    [InlineData(null, "18739", 18739)]
    [InlineData("", "18739;18740", 18739)]
    [InlineData("http://+:9000", "8080", 9000)]
    [InlineData("https://*:8443;http://[::]:9001", null, 9001)]
    [InlineData("https://*:8443", "9002", 8080)]
    public void It_asks_the_port_the_app_was_told_to_listen_on(string? urls, string? httpPorts, int port) =>
        Assert.Equal(new Uri($"http://localhost:{port}/alive"), HealthcheckProbe.AliveAddress(Default, urls, httpPorts));

    [Theory]
    [InlineData(StatusCodes.Status200OK, 0)]
    [InlineData(StatusCodes.Status503ServiceUnavailable, 1)]
    public async Task An_app_on_another_port_is_asked_there(int status, int exitCode)
    {
        var builder = WebApplication.CreateSlimBuilder();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        await using var app = builder.Build();
        app.MapGet("/alive", () => Results.StatusCode(status));
        await app.StartAsync(Ct);
        var port = new Uri(app.Urls.Single()).Port;

        Assert.Equal(exitCode, await HealthcheckProbe.RunAsync(Default, null, port.ToString(System.Globalization.CultureInfo.InvariantCulture)));
    }
}
