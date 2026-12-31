using ErpCore.Modules.Audit.Contracts;
using ErpCore.Modules.Inventory.Contracts;
using ErpCore.Modules.Sales.Contracts;
using ErpCore.Infrastructure.Authorization;
using ErpCore.Infrastructure.Modules;
using ErpCore.Infrastructure.Persistence;
using ErpCore.Modules.Ledger.Application;
using ErpCore.Modules.Ledger.Contracts;
using ErpCore.Modules.Ledger.Domain;
using ErpCore.Modules.Ledger.Endpoints;
using ErpCore.Modules.Ledger.Handlers;
using ErpCore.Modules.Ledger.Infrastructure;
using Wolverine.Attributes;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace ErpCore.Modules.Ledger;

public sealed class LedgerModule : IModule
{
    public string Name => "Ledger";

    public void Register(IServiceCollection services, IConfiguration config)
    {
        services.AddModuleDbContext<LedgerDbContext>(config);
        services.AddPermissions(LedgerPermissions.All);
        services.AddScoped<ChartProvisioner>();
        services.AddScoped<JournalWriter>();
        services.AddScoped<LedgerPostingService>();
        services.AddScoped<ILedgerPosting, LedgerPostingService>();
        services.AddScoped<ILedgerService, LedgerService>();
        // The entry of a sale or a receipt carries its cost, and a refused posting keeps the whole event. Who may read the journal sees
        // both there, so the audit log shows them to the same people and to nobody else (ERPCO-816).
        services.AddSingleton(new AuditFieldMask(
            nameof(JournalLineRow), [nameof(JournalLineRow.Debit), nameof(JournalLineRow.Credit)], LedgerPermissions.Read));
        services.AddSingleton(new AuditFieldMask(
            nameof(PostingFailure), [nameof(PostingFailure.Payload), nameof(PostingFailure.ErrorMessage)], LedgerPermissions.Read));
        services.AddScoped<ILedgerBalanceQuery, LedgerBalanceQuery>();
        services.AddScoped<UnpostedDocuments>();
        services.AddSingleton<UnpostedStatus>();
        services.AddSingleton<UnpostedCheck>();
        services.AddHostedService<UnpostedCheckService>();
        services.AddHealthChecks().AddCheck<UnpostedStatus>("unposted_documents", tags: ["ready"]);
        services.AddSingleton<JournalTotalsStatus>();
        services.AddScoped<JournalSums>();
        services.AddSingleton<JournalTotalsCheck>();
        services.AddHostedService<JournalTotalsCheckService>();
        services.AddHealthChecks().AddCheck<JournalTotalsStatus>("ledger_totals", tags: ["ready"]);
        services.AddSingleton<IOwnerCommand, RebuildJournalTotals>();
        services.AddScoped<IOpeningStockReadiness, OpeningBalanceReadiness>();
        services.AddScoped<IOpeningDebtReadiness, OpeningBalanceReadiness>();
        services.AddScoped<ISupplierOpeningReadiness, OpeningBalanceReadiness>();
        services.AddScoped<ICustomerAdvanceReadiness, CustomerAdvanceReadiness>();
    }

    public void MapEndpoints(IEndpointRouteBuilder app) => app.MapGroup("/api/ledger").ScopeRefused().MapLedger();
}
