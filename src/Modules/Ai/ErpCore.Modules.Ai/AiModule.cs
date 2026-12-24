using ErpCore.Infrastructure.Authorization;
using ErpCore.Contracts.V1;
using ErpCore.Infrastructure.Modules;
using ErpCore.Infrastructure.Persistence;
using ErpCore.Modules.Ai.Application;
using ErpCore.Modules.Ai.Contracts;
using ErpCore.Modules.Ai.Endpoints;
using ErpCore.Modules.Ai.Infrastructure;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace ErpCore.Modules.Ai;

public sealed class AiModule : IModule
{
    public string Name => "Ai";

    public void Register(IServiceCollection services, IConfiguration config)
    {
        services.AddModuleDbContext<AiDbContext>(config);

        services.AddOptions<AiLimits>()
            .Bind(config.GetSection(AiLimits.Section))
            .Validate(limits => limits.IsValid, "Every Ai:Limits value must be greater than 0.")
            .ValidateOnStart();
        services.TryAddSingleton(TimeProvider.System);

        // The instance's provider from Ai:Provider (per company in 6.2). With none configured the source returns nothing,
        // the assistant answers ai.not_configured, and no fake ever answers in production. Plugins add providers as IAiModelProvider.
        services.TryAddSingleton<OpenAiCompatibleTransport>();
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IAiModelProvider, OpenAiCompatibleProvider>());
        services.TryAddScoped<IChatClientSource, InstanceChatClientSource>();
        services.TryAddScoped<IConfigurationAssistant, ConfigurationAssistant>();

        // Authorizes, then previews a compiled patch (Design 4); the assistant is its only caller.
        services.TryAddScoped<PatchVerifier>();

        // Counts proposals per user and per company in memory, for the whole instance (Design 11).
        services.TryAddSingleton<ProposalLimiter>();
    }

    public void MapEndpoints(IEndpointRouteBuilder app) => app.MapGroup("/api/ai").ScopeRefused().MapAi();
}
