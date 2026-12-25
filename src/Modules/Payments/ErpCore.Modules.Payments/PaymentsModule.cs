using ErpCore.Infrastructure.Authorization;
using ErpCore.Infrastructure.Modules;
using ErpCore.Infrastructure.Idempotency;
using ErpCore.Infrastructure.Persistence;
using ErpCore.Modules.Ledger.Contracts;
using ErpCore.Modules.Payments.Application;
using ErpCore.Modules.Payments.Contracts;
using ErpCore.Modules.Payments.Endpoints;
using ErpCore.Modules.Payments.Infrastructure;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace ErpCore.Modules.Payments;

public sealed class PaymentsModule : IModule
{
    public string Name => "Payments";

    public void Register(IServiceCollection services, IConfiguration config)
    {
        services.AddModuleDbContext<PaymentsDbContext>(config);
        services.AddIdempotency<PaymentsDbContext>(config, "payments", "payments");
        services.AddPermissions(PaymentsPermissions.All);
        services.AddScoped<TillReader>();
        services.AddScoped<IPaymentsService, PaymentsService>();
        services.AddScoped<IExpenseService, ExpenseService>();
        services.AddScoped<ExpenseArticleService>();
        services.AddScoped<IExpenseArticleService>(provider => provider.GetRequiredService<ExpenseArticleService>());
        services.AddScoped<IReceivableQuery, ReceivableQuery>();
        services.AddScoped<IJournalDueQuery, PaymentsJournalDue>();
    }

    public void MapEndpoints(IEndpointRouteBuilder app) => app.MapGroup("/api/payments").MapPayments().MapPaymentsExports().MapExpenses().MapExpenseArticles();
}
