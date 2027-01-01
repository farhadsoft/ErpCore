using ErpCore.Infrastructure.Authorization;
using ErpCore.Infrastructure.Modules;
using ErpCore.Modules.Reporting.Application;
using ErpCore.Modules.Reporting.Contracts;
using ErpCore.Modules.Reporting.Endpoints;
using ErpCore.Modules.Reporting.Infrastructure;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace ErpCore.Modules.Reporting;

/// <summary>
/// The reports. It owns no schema and no DbContext: every figure comes from an owner module's query contract, composed in
/// <see cref="ReportService"/>, so nothing reads another module's tables (architecture rules 2 and 3).
/// </summary>
public sealed class ReportingModule : IModule
{
    public string Name => "Reporting";

    public void Register(IServiceCollection services, IConfiguration config)
    {
        services.AddPermissions(ReportingPermissions.All);
        services.AddScoped<IReportService, ReportService>();
        services.AddScoped<StockBooksComparison>();
        services.AddSingleton<StockBooksStatus>();
        services.AddSingleton<StockBooksCheck>();
        services.AddHostedService<StockBooksCheckService>();
        services.AddHealthChecks().AddCheck<StockBooksStatus>("stock_books", tags: ["ready"]);
        services.AddSingleton<ISharedDashboard, SharedDashboard>();
        services.AddScoped<IProductReports, ProductReports>();
        services.AddScoped<CostReads>();
        services.AddScoped<GlobalSearch>();
    }

    public void MapEndpoints(IEndpointRouteBuilder app)
    {
        app.MapGroup("/api/reporting").ScopeRefused().MapReporting().MapProductReports();
        app.MapGroup("/api/search").ScopeFiltered().MapSearch();
    }
}
