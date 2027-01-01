using Microsoft.AspNetCore.Http;

namespace ErpCore.Api.Hosting;

/// <summary>
/// The container's healthcheck (<c>--healthcheck</c>): the chiseled image has no curl, so the app asks its own <c>/alive</c>, on the port
/// it was told to listen on.
/// </summary>
internal static class HealthcheckProbe
{
    /// <summary>0 when <c>/alive</c> answers with success, else 1.</summary>
    /// <param name="alive">The address of <c>/alive</c> with the default port.</param>
    /// <param name="urls">The value of <c>ASPNETCORE_URLS</c>.</param>
    /// <param name="httpPorts">The value of <c>ASPNETCORE_HTTP_PORTS</c>.</param>
    public static async Task<int> RunAsync(Uri alive, string? urls, string? httpPorts)
    {
        using var client = new HttpClient { Timeout = TimeSpan.FromSeconds(5) };
        try
        {
            using var response = await client.GetAsync(AliveAddress(alive, urls, httpPorts));
            return response.IsSuccessStatusCode ? 0 : 1;
        }
        catch (HttpRequestException)
        {
            return 1;
        }
        catch (TaskCanceledException)
        {
            return 1;
        }
    }

    /// <summary>As ASP.NET Core chooses: when <c>ASPNETCORE_URLS</c> is set, <c>ASPNETCORE_HTTP_PORTS</c> is not used.</summary>
    public static Uri AliveAddress(Uri alive, string? urls, string? httpPorts)
    {
        var port = string.IsNullOrWhiteSpace(urls)
            ? Entries(httpPorts).Select(entry => int.TryParse(entry, out var number) ? number : 0).FirstOrDefault(number => number > 0)
            : Entries(urls).Select(BindingAddress.Parse).FirstOrDefault(address => address.Scheme == Uri.UriSchemeHttp)?.Port ?? 0;
        return new UriBuilder(alive) { Port = port > 0 ? port : alive.Port }.Uri;
    }

    private static string[] Entries(string? list) =>
        (list ?? "").Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
}
