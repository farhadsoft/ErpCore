using ErpCore.Infrastructure.Authorization;
using ErpCore.Infrastructure.Tenancy;
using ErpCore.Modules.Ai.Contracts;
using ErpCore.Modules.Ai.Tests.Assistant;
using ErpCore.Modules.Metadata.Contracts;
using ErpCore.SharedKernel;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace ErpCore.Modules.Ai.Tests;

public sealed class AiModuleTests
{
    [Fact]
    public void Module_is_named_after_its_folder() => Assert.Equal("Ai", new AiModule().Name);

    [Fact]
    public async Task With_no_provider_configured_the_registered_assistant_answers_not_configured()
    {
        var previewer = new AssistantHarness.QueuedPreviewer([]);
        await using var provider = Services(previewer);
        await using var scope = provider.CreateAsyncScope();

        var assistant = scope.ServiceProvider.GetRequiredService<IConfigurationAssistant>();
        var result = await assistant.ProposeAsync(AssistantHarness.Request("Add a VIN field"), TestContext.Current.CancellationToken);

        Assert.Equal(ConfigurationAssistantErrors.NotConfigured, result.Error?.Code);
        Assert.Empty(previewer.Patches);
    }

    /// <summary>The module as the host registers it, with the Metadata contracts and the tenancy pieces it needs stubbed.</summary>
    private static ServiceProvider Services(IOverlayPreviewer previewer)
    {
        var config = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?> { ["ConnectionStrings:erpcore"] = "Host=localhost;Database=not-used-by-this-test" })
            .Build();
        var services = new ServiceCollection();
        services.AddSingleton<IConfiguration>(config);
        services.AddSingleton<ILoggerFactory>(NullLoggerFactory.Instance);
        services.AddSingleton(typeof(ILogger<>), typeof(Logger<>));
        services.AddScoped(_ => new TenantContext { Current = AssistantHarness.Company, UserId = AssistantHarness.User });
        services.AddSingleton<ITenantAccessResolver, AdminAccess>();
        services.AddSingleton(previewer);
        services.AddSingleton<IEntityConfigurationReader, AssistantHarness.FixedReader>();
        new AiModule().Register(services, config);
        return services.BuildServiceProvider(new ServiceProviderOptions { ValidateScopes = true, ValidateOnBuild = true });
    }

    private sealed class AdminAccess : ITenantAccessResolver
    {
        public ValueTask<TenantAccess> GetAsync(Guid userId, TenantId tenantId, CancellationToken cancellationToken) =>
            ValueTask.FromResult(new TenantAccess(true, [MetadataPermissions.DefinitionsManage]));
    }
}
