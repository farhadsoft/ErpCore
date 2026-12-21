using ErpCore.Contracts.V1;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace ErpCore.TestPlugin;

/// <summary>A plugin built against the current contracts: the host must load it.</summary>
public sealed class TestPlugin : IErpPlugin
{
    public string Id => "test-plugin";

    public string Name => "Test plugin";

    public Version Version => new(1, 0, 0);

    public Version RequiredContractsVersion => ContractsVersion.Current;

    // Registers itself through the shared contract type: the host (and tests) can enumerate what was loaded.
    public void Register(IServiceCollection services, IConfiguration configuration) =>
        services.AddSingleton<IErpPlugin>(this);
}

/// <summary>A plugin that asks for contracts 2.0: the host must reject it and keep running.</summary>
public sealed class NewerContractsTestPlugin : IErpPlugin
{
    public string Id => "newer-contracts";

    public string Name => "Test plugin for contracts 2.0";

    public Version Version => new(1, 0, 0);

    public Version RequiredContractsVersion => new(2, 0);

    public void Register(IServiceCollection services, IConfiguration configuration) =>
        services.AddSingleton<IErpPlugin>(this);
}
