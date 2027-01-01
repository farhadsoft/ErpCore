using ErpCore.Infrastructure.Authorization;
using ErpCore.Infrastructure.Import;
using ErpCore.Infrastructure.Modules;
using ErpCore.Infrastructure.Persistence;
using ErpCore.Modules.Metadata.Application;
using ErpCore.Modules.Metadata.Application.Import;
using ErpCore.Modules.Metadata.Contracts;
using ErpCore.Modules.Metadata.Endpoints;
using ErpCore.Modules.Metadata.Infrastructure;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace ErpCore.Modules.Metadata;

public sealed class MetadataModule : IModule
{
    public string Name => "Metadata";

    public void Register(IServiceCollection services, IConfiguration config)
    {
        services.AddModuleDbContext<MetadataDbContext>(config);
        services.AddPermissions(MetadataPermissions.All);
        // One instance behind both registrations: the pipeline needs the overlay schema validation an edge does not.
        services.AddSingleton<MetadataValidator>();
        services.AddSingleton<IMetadataValidator>(provider => provider.GetRequiredService<MetadataValidator>());
        services.Configure<MetadataLimits>(config.GetSection(MetadataLimits.SectionName));
        services.AddScoped<IOverlayStore, OverlayStore>();
        services.AddScoped<EffectiveDefinitions>();
        services.AddScoped<OverlayChangeService>();
        services.AddScoped<IEntityConfigurationReader, EntityConfigurationReader>();
        services.AddScoped<IOverlayPreviewer, OverlayPreviewer>();
        services.AddScoped<RecordSchemas>();
        services.AddScoped<IRecordStore, RecordStore>();
        services.AddScoped<RecordService>();
        // Shared with every module that loads files: one slot for the whole process.
        services.TryAddSingleton<ImportLock>();
        services.TryAddSingleton<ImportSlot>();
        services.AddScoped<IImportMemory, ImportMemoryStore>();
        services.AddScoped<RecordImportService>();
        services.AddScoped<ImportTemplateService>();
    }

    public void MapEndpoints(IEndpointRouteBuilder app) =>
        app.MapGroup("/api/metadata").ScopeNotLocationData("definitions and the records of products, customers and suppliers, shared by every location").MapEntityDefinitions().MapRecords().MapRecordExports().MapRecordImports();
}
