using System.Reflection;
using System.Runtime.Loader;
using ErpCore.Contracts.V1;
using Microsoft.Extensions.Logging;

namespace ErpCore.Api.Plugins;

/// <summary>
/// Loads plugins from <c>Plugins:Path</c>, one subfolder per plugin (<c>&lt;name&gt;/&lt;name&gt;.dll</c> plus its own dependencies).
/// Each plugin gets its own <see cref="AssemblyLoadContext"/>; the assemblies that define the contract types are shared with the
/// host so a plugin's <c>IErpPlugin</c> is the host's <c>IErpPlugin</c>.
/// </summary>
internal static partial class PluginLoader
{
    public sealed record Result(IReadOnlyList<IErpPlugin> Loaded, IReadOnlyList<string> Rejected);

    public static Result Load(IConfiguration configuration, ILogger logger)
    {
        var path = Path.GetFullPath(configuration["Plugins:Path"] ?? "/plugins");
        if (!Directory.Exists(path))
        {
            LogNoPlugins(logger, path);
            return new Result([], []);
        }

        var loaded = new List<IErpPlugin>();
        var rejected = new List<string>();
        foreach (var directory in Directory.EnumerateDirectories(path).Order(StringComparer.Ordinal))
        {
            var name = Path.GetFileName(directory);
            var assemblyPath = Path.Combine(directory, $"{name}.dll");
            if (!File.Exists(assemblyPath))
            {
                continue;
            }

            try
            {
                LoadAssembly(assemblyPath, loaded, rejected, logger);
            }
            catch (Exception exception)
            {
                // A broken plugin must not stop the host: log it and carry on.
                LogPluginFailed(logger, name, assemblyPath, exception);
                rejected.Add(name);
            }
        }

        if (loaded.Count == 0)
        {
            LogNoPlugins(logger, path);
        }

        return new Result(loaded, rejected);
    }

    /// <summary>A plugin loads when the contract major version matches and it does not ask for a newer minor version.</summary>
    internal static bool IsCompatible(Version required) =>
        required.Major == ContractsVersion.Current.Major && required <= ContractsVersion.Current;

    private static void LoadAssembly(string assemblyPath, List<IErpPlugin> loaded, List<string> rejected, ILogger logger)
    {
        var context = new PluginLoadContext(assemblyPath);
        var assembly = context.LoadFromAssemblyPath(assemblyPath);

        foreach (var type in assembly.GetTypes().Where(t => t is { IsAbstract: false, IsInterface: false } && typeof(IErpPlugin).IsAssignableFrom(t)))
        {
            var plugin = (IErpPlugin)Activator.CreateInstance(type)!;
            if (!IsCompatible(plugin.RequiredContractsVersion))
            {
                LogIncompatiblePlugin(logger, plugin.Id, plugin.RequiredContractsVersion, ContractsVersion.Current);
                rejected.Add(plugin.Id);
                continue;
            }

            loaded.Add(plugin);
            LogLoadedPlugin(logger, plugin.Id, plugin.Version);
        }
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "No plugins found in {Path}")]
    private static partial void LogNoPlugins(ILogger logger, string path);

    [LoggerMessage(Level = LogLevel.Information, Message = "Loaded plugin {Id} {Version}")]
    private static partial void LogLoadedPlugin(ILogger logger, string id, Version version);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Plugin {Id} requires contracts {Required}, host provides {Current}")]
    private static partial void LogIncompatiblePlugin(ILogger logger, string id, Version required, Version current);

    [LoggerMessage(Level = LogLevel.Error, Message = "Plugin {Plugin} could not be loaded from {Path}")]
    private static partial void LogPluginFailed(ILogger logger, string plugin, string path, Exception exception);

    private sealed class PluginLoadContext(string pluginPath)
        : AssemblyLoadContext(name: Path.GetFileNameWithoutExtension(pluginPath), isCollectible: false)
    {
        private readonly AssemblyDependencyResolver _resolver = new(pluginPath);

        protected override Assembly? Load(AssemblyName assemblyName) =>
            SharesTypesWithHost(assemblyName.Name)
                ? null // Fall back to the default context: one IErpPlugin type for host and plugin.
                : _resolver.ResolveAssemblyToPath(assemblyName) is { } path ? LoadFromAssemblyPath(path) : null;

        protected override IntPtr LoadUnmanagedDll(string unmanagedDllName) =>
            _resolver.ResolveUnmanagedDllToPath(unmanagedDllName) is { } path ? LoadUnmanagedDllFromPath(path) : IntPtr.Zero;

        private static bool SharesTypesWithHost(string? assemblyName) =>
            assemblyName is not null
            && (assemblyName.StartsWith("ErpCore.Contracts", StringComparison.Ordinal)
                || assemblyName.StartsWith("ErpCore.SharedKernel", StringComparison.Ordinal)
                || assemblyName.StartsWith("Microsoft.Extensions.", StringComparison.Ordinal)
                || assemblyName.StartsWith("System.", StringComparison.Ordinal));
    }
}
