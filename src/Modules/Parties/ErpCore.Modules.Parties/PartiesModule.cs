using ErpCore.Infrastructure.Authorization;
using ErpCore.Infrastructure.Modules;
using ErpCore.Infrastructure.Persistence;
using ErpCore.Infrastructure.Records;
using ErpCore.Infrastructure.Tenancy;
using ErpCore.Modules.Parties.Application;
using ErpCore.Modules.Parties.Contracts;
using ErpCore.Modules.Parties.Endpoints;
using ErpCore.Modules.Parties.Handlers;
using ErpCore.Modules.Parties.Infrastructure;
using ErpCore.SharedKernel;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Wolverine.EntityFrameworkCore;

namespace ErpCore.Modules.Parties;

public sealed class PartiesModule : IModule
{
    public string Name => "Parties";

    public void Register(IServiceCollection services, IConfiguration config)
    {
        services.AddModuleDbContext<PartiesDbContext>(config);
        services.AddPermissions(PartiesPermissions.All);
        services.AddScoped<IPartyService, PartyService>();
        services.AddScoped<IPartyQuery, PartyQuery>();
        services.AddScoped<IPartyNameQuery, PartyQuery>();
        services.AddScoped<IPartyGroupService, PartyGroupService>();
        services.AddScoped<IRetailBuyerService, RetailBuyerService>();
        services.AddScoped<IRetailBuyerNaming, RetailBuyerService>();

        // One provider per definition, both over the same table: a party is a customer, a supplier or both.
        services.AddScoped<IRecordProvider>(provider => new PartyRecordProvider(
            provider.GetRequiredService<PartiesDbContext>(),
            provider.GetRequiredService<ITenantContext>(),
            provider.GetRequiredService<IClock>(),
            provider.GetRequiredService<IDbContextOutbox<PartiesDbContext>>(),
            provider.GetRequiredService<ITenantAccessResolver>(),
            provider.GetRequiredService<TenantContext>(),
            customer: true));
        services.AddScoped<IRecordProvider>(provider => new PartyRecordProvider(
            provider.GetRequiredService<PartiesDbContext>(),
            provider.GetRequiredService<ITenantContext>(),
            provider.GetRequiredService<IClock>(),
            provider.GetRequiredService<IDbContextOutbox<PartiesDbContext>>(),
            provider.GetRequiredService<ITenantAccessResolver>(),
            provider.GetRequiredService<TenantContext>(),
            customer: false));
    }

    public void MapEndpoints(IEndpointRouteBuilder app) => app.MapGroup("/api/parties").ScopeNotLocationData("customers and suppliers are shared by every location; no balance or document is read here").MapPartyGroups().MapParties().MapRetailBuyers();
}
