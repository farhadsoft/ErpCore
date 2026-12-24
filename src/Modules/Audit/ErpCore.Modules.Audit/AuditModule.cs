using ErpCore.Infrastructure.Auditing;
using ErpCore.Infrastructure.Authorization;
using ErpCore.Infrastructure.Modules;
using ErpCore.Infrastructure.Persistence;
using ErpCore.Modules.Audit.Application;
using ErpCore.Modules.Audit.Contracts;
using ErpCore.Modules.Audit.Endpoints;
using ErpCore.Modules.Audit.Infrastructure;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace ErpCore.Modules.Audit;

/// <summary>Who changed what and when: the append-only trail of every module's writes.</summary>
public sealed class AuditModule : IModule
{
    public string Name => "Audit";

    public void Register(IServiceCollection services, IConfiguration config)
    {
        // Its own writes are not audited: a trail of the trail would grow without end.
        services.AddModuleDbContext<AuditDbContext>(config, audited: false);
        services.AddScoped<IAuditSink, AuditSink>();
        services.AddScoped<IAuditTrail, AuditTrail>();
        services.AddScoped<AuditMasking>();
        services.AddScoped<IAuditQuery, AuditQuery>();
        services.AddPermissions(AuditPermissions.All);
    }

    public void MapEndpoints(IEndpointRouteBuilder app) => app.MapGroup("/api/audit").ScopeRefused().MapAudit();
}
