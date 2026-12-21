using System.Net;
using ErpCore.IntegrationTests.Api;
using ErpCore.Contracts.V1;
using Microsoft.Extensions.DependencyInjection;

namespace ErpCore.IntegrationTests.Host;

public sealed class PluginTests(PostgresFixture postgres) : IClassFixture<PostgresFixture>
{
    [Fact]
    public async Task A_compatible_plugin_is_loaded_and_registered()
    {
        await using var plugins = new PluginDirectory(TestPluginDirectory());

        using var factory = new ApiFactory(postgres, plugins.Path);
        using var client = factory.CreateClient();

        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/alive", TestContext.Current.CancellationToken)).StatusCode);

        Assert.Contains(factory.Services.GetServices<IErpPlugin>(), plugin => plugin.Id == "test-plugin");
    }

    [Fact]
    public async Task A_plugin_for_newer_contracts_is_rejected_and_the_host_keeps_running()
    {
        await using var plugins = new PluginDirectory(TestPluginDirectory());

        using var factory = new ApiFactory(postgres, plugins.Path);
        using var client = factory.CreateClient();

        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/alive", TestContext.Current.CancellationToken)).StatusCode);
        // Only the compatible plugin registered itself; the 2.0 variant was rejected before Register ran.
        Assert.Equal(["test-plugin"], factory.Services.GetServices<IErpPlugin>().Select(plugin => plugin.Id));
    }

    [Fact]
    public async Task A_plugins_folder_that_does_not_exist_is_not_an_error()
    {
        using var factory = new ApiFactory(postgres, Path.Combine(Path.GetTempPath(), $"erpcore-missing-{Guid.NewGuid():N}"));
        using var client = factory.CreateClient();

        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/alive", TestContext.Current.CancellationToken)).StatusCode);
        Assert.Empty(factory.Services.GetServices<IErpPlugin>());
    }

    /// <summary>Copies the test plugin into <c>&lt;dir&gt;/test-plugin/test-plugin.dll</c> (one folder per plugin, as deployed).</summary>
    private static string TestPluginDirectory()
    {
        var assembly = typeof(ErpCore.TestPlugin.TestPlugin).Assembly.Location;
        var source = Path.GetDirectoryName(assembly)!;
        var target = Path.Combine(Path.GetTempPath(), $"erpcore-plugins-{Guid.NewGuid():N}", "test-plugin");
        Directory.CreateDirectory(target);
        foreach (var extension in new[] { ".dll", ".deps.json" })
        {
            var file = Path.Combine(source, $"ErpCore.TestPlugin{extension}");
            if (File.Exists(file))
            {
                File.Copy(file, Path.Combine(target, $"test-plugin{extension}"));
            }
        }

        return Path.GetDirectoryName(target)!;
    }

    private sealed class PluginDirectory(string path) : IAsyncDisposable
    {
        public string Path { get; } = path;

        public ValueTask DisposeAsync()
        {
            try
            {
                Directory.Delete(Path, recursive: true);
            }
            catch (IOException)
            {
                // A locked file must not fail the test run.
            }

            return ValueTask.CompletedTask;
        }
    }
}
