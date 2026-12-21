using ErpCore.Api.Plugins;
using ErpCore.Contracts.V1;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;

namespace ErpCore.IntegrationTests.Host;

/// <summary>The loader on its own: folder layout, contract version check, broken plugin isolation.</summary>
public sealed class PluginLoaderTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), $"erpcore-loader-{Guid.NewGuid():N}");

    public void Dispose()
    {
        try
        {
            Directory.Delete(_root, recursive: true);
        }
        catch (IOException)
        {
            // A locked file must not fail the run.
        }
    }

    [Fact]
    public void A_compatible_plugin_is_loaded_and_an_incompatible_one_is_rejected()
    {
        var plugins = DeployTestPlugin("test-plugin");

        var result = PluginLoader.Load(Configuration(plugins), NullLogger.Instance);

        Assert.Equal(["test-plugin"], result.Loaded.Select(p => p.Id));
        Assert.Equal(["newer-contracts"], result.Rejected);
    }

    [Fact]
    public void A_missing_folder_is_not_an_error()
    {
        var result = PluginLoader.Load(Configuration(Path.Combine(_root, "absent")), NullLogger.Instance);

        Assert.Empty(result.Loaded);
        Assert.Empty(result.Rejected);
    }

    [Fact]
    public void A_broken_plugin_is_reported_without_stopping_the_others()
    {
        var plugins = DeployTestPlugin("test-plugin");
        var broken = Path.Combine(plugins, "broken");
        Directory.CreateDirectory(broken);
        File.WriteAllText(Path.Combine(broken, "broken.dll"), "not an assembly");

        var result = PluginLoader.Load(Configuration(plugins), NullLogger.Instance);

        Assert.Equal(["test-plugin"], result.Loaded.Select(p => p.Id));
        Assert.Contains("broken", result.Rejected);
    }

    [Theory]
    [InlineData(1, 0, true)]
    [InlineData(1, 5, false)]
    [InlineData(2, 0, false)]
    public void Compatibility_is_the_contract_major_and_a_minor_not_newer_than_the_host(int major, int minor, bool expected) =>
        Assert.Equal(expected, PluginLoader.IsCompatible(new Version(major, minor)));

    private static IConfiguration Configuration(string pluginsPath) =>
        new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?> { ["Plugins:Path"] = pluginsPath })
            .Build();

    /// <summary>Copies the test plugin as <c>&lt;root&gt;/&lt;name&gt;/&lt;name&gt;.dll</c>, the deployed layout.</summary>
    private string DeployTestPlugin(string name)
    {
        var source = Path.GetDirectoryName(typeof(ErpCore.TestPlugin.TestPlugin).Assembly.Location)!;
        var target = Path.Combine(_root, name);
        Directory.CreateDirectory(target);
        foreach (var extension in new[] { ".dll", ".deps.json" })
        {
            var file = Path.Combine(source, $"ErpCore.TestPlugin{extension}");
            if (File.Exists(file))
            {
                File.Copy(file, Path.Combine(target, $"{name}{extension}"));
            }
        }

        return _root;
    }

    private static class Contracts
    {
        public static Version Current => ContractsVersion.Current;
    }
}
