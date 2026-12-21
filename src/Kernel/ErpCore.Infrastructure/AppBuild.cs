using System.Reflection;

namespace ErpCore.Infrastructure;

/// <summary>
/// The id of the build that is running. The image passes it as <c>APP_BUILD_ID</c> (deploy/docker/Dockerfile) and the SPA bakes the
/// same value into its bundle, so <c>GET /api/build</c> lets a tab notice that the server it talks to was upgraded under it.
/// Outside a container the assembly's informational version stands in.
/// </summary>
public static class AppBuild
{
    public static string Id { get; } = Resolve();

    private static string Resolve()
    {
        if (Environment.GetEnvironmentVariable("APP_BUILD_ID") is { Length: > 0 } configured)
        {
            return configured;
        }

        var assembly = Assembly.GetEntryAssembly() ?? typeof(AppBuild).Assembly;
        var informational = assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion;
        return string.IsNullOrWhiteSpace(informational) ? "dev" : informational;
    }
}
